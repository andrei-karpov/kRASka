using System.IO;
using System.Reflection;
using System.Windows.Controls;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;
using RasConsole.Desktop;

internal static class NativeOperatorUiChecks
{
    public static async Task RunAsync(MainWindow main, string root, string rac, Action<bool, string> check)
    {
        object? Field(string name) => typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main);
        var panel = main.ConnectionPane;
        var agents = ((TreeViewItem)main.Navigation.Items[0]).Items.Count; var previous = (AdministrationService)Field("admin")!;
        var failed = new ConnectionSettings { RacPath = rac, Endpoint = "127.0.0.1:29999", AgentEndpoint = "127.0.0.1:2540" };
        panel.Configure(failed); await panel.SubmitAsync();
        check(((TreeViewItem)main.Navigation.Items[0]).Items.Count == agents && ReferenceEquals(Field("admin"), previous) && panel.DetailText.Text.Length > 0, "native failed connection preserves active servers and context");
        panel.ReserveAddresses.Text = "127.0.0.1:2545";
        try
        {
            panel.Configure(failed); await panel.SubmitAsync();
            check(panel.StageText.Text.StartsWith("Подключено", StringComparison.Ordinal) && ((AdministrationService)Field("admin")!).Settings.Endpoint == "127.0.0.1:2545", "native connection falls back to the configured reserve RAS during connection only");
        }
        finally { panel.ReserveAddresses.Clear(); }
        var settings = new ConnectionSettings { RacPath = rac, Endpoint = "127.0.0.1:2545", AgentEndpoint = "127.0.0.1:2540" };
        var transport = new RacTransport(settings) { Timeout = TimeSpan.FromSeconds(15) }; var caps = await CapabilityProvider.DiscoverAsync(transport); var service = new AdministrationService(transport, caps, settings);
        var cluster = (await service.ListAsync(Sections.Clusters, new())).Single(); if (cluster.Get("port") != "2541") throw new Exception("Requires isolated cluster2541");
        var context = new AdminContext(Cluster: cluster.Get("cluster")); var name = "OperatorPhysical_" + Guid.NewGuid().ToString("N")[..10];
        // Local port1 has no DBMS. Validate the real RAC rejection without a working database.
        try
        {
            try { await service.CreatePhysicalInfobaseAsync(context, new Dictionary<string, string> { ["name"] = name, ["dbms"] = "PostgreSQL", ["db-server"] = "127.0.0.1 port=1 connect_timeout=2", ["db-name"] = name, ["db-user"] = "isolated_test" }); throw new Exception("Expected a DBMS connection rejection"); }
            catch (RacException ex) { check(ex.ExitCode is not null && !ex.Message.Contains("Unknown option", StringComparison.OrdinalIgnoreCase), "native physical creation reaches the DBMS and reports its connection rejection"); }
            check(!(await service.ListAsync(Sections.Infobases, context)).Any(r => r.Get("name") == name), "failed physical creation leaves no registered test infobase");
        }
        finally { var record = (await service.ListAsync(Sections.Infobases, context)).FirstOrDefault(r => r.Get("name") == name); if (record is not null) await service.DeleteAsync(Sections.Infobases, context, record); }
        var copied = Path.Combine(root, "artifacts", "test-results", "operator", "rac-alone.exe"); File.Copy(rac, copied, true);
        check(PlatformDiscovery.MissingComponent(copied)?.Contains("библиотеки", StringComparison.Ordinal) == true && PlatformDiscovery.MissingComponent(rac) is null, "platform diagnostics reject a copied RAC without its DLLs"); File.Delete(copied);
    }
}

