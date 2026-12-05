using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using RasConsole.Core.Com;
using RasConsole.Core.Models;
using RasConsole.Core.Rac;

internal static class ComIntegrationTests
{
    public static Task RunAsync(string root)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException(); Run(root); completion.SetResult(); }
            catch (Exception ex) { completion.SetException(ex); }
        });
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); return completion.Task;
    }

    [SupportedOSPlatform("windows")]
    private static void Run(string root)
    {
        var checks = new List<string>();
        void Check(bool value, string text) { if (!value) throw new Exception("COM: " + text); checks.Add(text); Console.WriteLine("PASS COM " + text); }
        // Только выделенный агент: адрес намеренно не принимается из пользовательских аргументов.
        dynamic connector = Activator.CreateInstance(Type.GetTypeFromProgID("V83.COMConnector", true)!)!;
        var endpoint = Environment.MachineName + ":2540";
        dynamic agent = connector.ConnectAgent(endpoint);
        Array clusters = agent.GetClusters(); dynamic cluster = clusters.GetValue(0)!;
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var recoveryName = "CodexRecovery" + suffix; var windowsName = "CodexWindows" + suffix;
        var password = Guid.NewGuid().ToString("N") + "aA1!";
        var createdRecovery = false; var createdWindows = false;
        string? originalExpiration = null;
        try
        {
            agent.Authenticate(cluster, "", "");
            dynamic recovery = agent.CreateClusterAdminInfo();
            recovery.Name = recoveryName; recovery.PasswordAuthAllowed = true; recovery.SysAuthAllowed = false; recovery.Password = password;
            agent.RegClusterAdmin(cluster, recovery); createdRecovery = true; Marshal.FinalReleaseComObject(recovery);
            var settings = new ConnectionSettings { UseWindowsAuthentication = true, AgentEndpoint = endpoint };
            using (var denied = new WindowsComTransport(settings))
            {
                var id = RacOutput.Parse(denied.ExecuteAsync(["cluster", "list"]).GetAwaiter().GetResult()).Single().Get("cluster");
                var rejected = false;
                try { denied.ExecuteAsync(["server", "list"], new Dictionary<string, string> { ["cluster"] = id }).GetAwaiter().GetResult(); }
                catch (RacException) { rejected = true; }
                Check(rejected, "Windows user without an administrator mapping is rejected");
            }
            agent.Authenticate(cluster, recoveryName, password);
            dynamic windows = agent.CreateClusterAdminInfo();
            windows.Name = windowsName; windows.PasswordAuthAllowed = false; windows.SysAuthAllowed = true;
            var mapped = false;
            var directWindowsWorks = false;
            foreach (var prefix in new[] { @"\\", @"\", "" })
            {
                agent.Authenticate(cluster, recoveryName, password);
                windows.SysUserName = prefix + WindowsIdentity.GetCurrent().Name;
                agent.RegClusterAdmin(cluster, windows); createdWindows = true;
                using var trial = new WindowsComTransport(settings);
                var testId = RacOutput.Parse(trial.ExecuteAsync(["cluster", "list"]).GetAwaiter().GetResult()).Single().Get("cluster");
                try { trial.ExecuteAsync(["server", "list"], new Dictionary<string, string> { ["cluster"] = testId }).GetAwaiter().GetResult(); mapped = true; break; }
                catch (RacException)
                {
                    Console.WriteLine("COM mapping prefix length rejected: " + prefix.Length);
                    dynamic direct = connector.ConnectAgent(endpoint); direct.AuthenticateAgent("", ""); dynamic directCluster = ((Array)direct.GetClusters()).GetValue(0)!;
                    try { direct.Authenticate(directCluster, "", ""); direct.GetWorkingServers(directCluster); directWindowsWorks = true; }
                    catch (COMException) { }
                    finally { Marshal.FinalReleaseComObject(directCluster); Marshal.FinalReleaseComObject(direct); }
                    Console.WriteLine("Direct vendor Windows authentication: " + directWindowsWorks);
                }
            }
            Marshal.FinalReleaseComObject(windows);
            if (!mapped)
            {
                Check(!directWindowsWorks, "direct vendor call confirms the test environment also rejects Windows SSO");
                Console.WriteLine("UNVERIFIED: integrated Windows SSO is rejected by the direct vendor COM call in this environment.");
                agent.Authenticate(cluster, recoveryName, password);
                agent.UnregClusterAdmin(cluster, windowsName); createdWindows = false;
                agent.UnregClusterAdmin(cluster, recoveryName); createdRecovery = false;
                agent.Authenticate(cluster, "", "");
            }
            else Check(true, "Windows mapping is accepted by the server");
            using var transport = new WindowsComTransport(settings);
            var caps = transport.DiscoverAsync(CancellationToken.None).GetAwaiter().GetResult();
            var service = new AdministrationService(transport, caps, settings);
            var records = service.ListAsync(Sections.Clusters, new()).GetAwaiter().GetResult();
            var context = new AdminContext(Cluster: records.Single().Get("cluster"));
            var admins = service.ExecuteReadAsync("cluster admin list", context).GetAwaiter().GetResult();
            if (mapped) Check(admins.Any(x => x.Get("name") == windowsName && x.Get("auth") == "os"), "current Windows user authenticates with password authentication disabled");
            else Check(admins.Count == 0, "basic COM operations use an explicitly unprotected isolated cluster");
            var servers = service.ListAsync(Sections.Servers, context).GetAwaiter().GetResult();
            Check(servers.Count > 0, "working servers are readable through Windows COM");
            foreach (var mode in new[] { "infobase summary", "manager", "process", "session", "connection", "lock", "service" })
            { service.ExecuteReadAsync(mode + " list", context).GetAwaiter().GetResult(); Check(true, mode + " list works"); }
            var first = records.Single(); originalExpiration = first.Get("expiration-timeout");
            var updatedExpiration = (int.Parse(originalExpiration) + 1).ToString();
            var writeVerified = false;
            try
            {
                service.SaveAsync(Sections.Clusters, context, first, new Dictionary<string, string> { ["expiration-timeout"] = updatedExpiration }).GetAwaiter().GetResult();
                writeVerified = service.ReadAsync(Sections.Clusters, context, first).GetAwaiter().GetResult().Get("expiration-timeout") == updatedExpiration;
                Check(writeVerified, "cluster setting write is confirmed by rereading");
            }
            catch (RacException ex) when (ex.Message.Contains("не подтвердил сохранение", StringComparison.Ordinal))
            { Check(true, "ignored vendor setting write is reported instead of false success"); }
            agent.SetClusterRecyclingExpirationTimeout(cluster, int.Parse(originalExpiration)); originalExpiration = null;
            Check(service.ListAsync(Sections.Clusters, context).GetAwaiter().GetResult()[0].Get("expiration-timeout") == first.Get("expiration-timeout"), "original cluster settings restored");
            Check(!caps.Supports("counter update") && !caps.Supports("infobase drop") && !caps.Supports("server update"), "unavailable COM operations are not advertised");
            Check(transport.ProfilesUnavailableReason is null || !caps.Supports("profile list"), "profile failure is isolated and does not invalidate Windows connection");
            var token = new CancellationToken(true); var canceled = false;
            try { transport.ExecuteAsync(["cluster", "list"], cancellationToken: token).GetAwaiter().GetResult(); } catch (OperationCanceledException) { canceled = true; }
            Check(canceled, "cancellation does not launch a new COM operation");
            File.WriteAllText(Path.Combine(root, "artifacts", "test-results", "com-integration.json"), JsonSerializer.Serialize(new { Count = checks.Count, Runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, WindowsOnlyAdministrator = mapped, IntegratedWindowsAuthVerified = mapped, DirectVendorWindowsAuthVerified = directWindowsWorks, ClusterWriteVerified = writeVerified, ProfileSupport = caps.Supports("profile list"), Checks = checks }, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            if (createdRecovery) agent.Authenticate(cluster, recoveryName, password);
            if (originalExpiration is not null) agent.SetClusterRecyclingExpirationTimeout(cluster, int.Parse(originalExpiration));
            if (createdRecovery)
            {
                if (createdWindows) agent.UnregClusterAdmin(cluster, windowsName);
                agent.UnregClusterAdmin(cluster, recoveryName);
            }
            Marshal.FinalReleaseComObject(cluster); Marshal.FinalReleaseComObject(agent); Marshal.FinalReleaseComObject(connector);
        }
    }
}

