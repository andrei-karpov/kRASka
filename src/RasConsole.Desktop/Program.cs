using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;
namespace RasConsole.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--com-worker") return Core.Com.WindowsComWorker.Run();
        if (args.Length >= 3 && args[0] == "--self-check-com") return ComSelfCheckAsync(args).GetAwaiter().GetResult();
        if (args.Length >= 2 && args[0] == "--self-check")
            return SelfCheckAsync(args).GetAwaiter().GetResult();
        try { var app = new App(); app.InitializeComponent(); return app.Run(); }
        catch (Exception ex)
        {
            try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "startup-error.txt"), ex.ToString()); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            new Views.StartupFailureWindow(ex.Message).ShowDialog();
            return 1;
        }
    }

    private static async Task<int> ComSelfCheckAsync(string[] args)
    {
        var result = new Dictionary<string, object?> { ["Framework"] = RuntimeInformation.FrameworkDescription, ["Architecture"] = RuntimeInformation.ProcessArchitecture.ToString() };
        try
        {
            using var transport = new Core.Com.WindowsComTransport(new ConnectionSettings { UseWindowsAuthentication = true, AgentEndpoint = args[2] });
            var capabilities = await transport.DiscoverAsync(CancellationToken.None);
            result["ComVersion"] = transport.Connector.Version;
            result["ClusterCount"] = RacOutput.Parse(await transport.ExecuteAsync(["cluster", "list"])).Count;
            result["ProfilesAvailable"] = capabilities.Supports("profile list");
            result["ProtectedClusterWindowsAuthentication"] = transport.ProtectedClusterWindowsAuthentication;
            result["Success"] = true;
        }
        catch (Exception ex) { result["Success"] = false; result["Error"] = ex.Message; }
        await File.WriteAllTextAsync(args[1], JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return result["Success"] is true ? 0 : 1;
    }

    // Проверка переносимого выпуска без создания окон и без изменения кластера.
    private static async Task<int> SelfCheckAsync(string[] args)
    {
        var result = new Dictionary<string, object?>
        {
            ["Framework"] = RuntimeInformation.FrameworkDescription,
            ["Architecture"] = RuntimeInformation.ProcessArchitecture.ToString(),
            ["RuntimeDirectory"] = RuntimeEnvironment.GetRuntimeDirectory(),
            ["SchemaPresent"] = File.Exists(Path.Combine(AppContext.BaseDirectory, "security-profile.schema.json"))
        };
        try
        {
            if (args.Length >= 4)
            {
                var settings = new ConnectionSettings { RacPath = args[2], Endpoint = args[3] };
                settings.Validate();
                var transport = new RacTransport(settings);
                var capabilities = await CapabilityProvider.DiscoverCachedAsync(settings.RacPath, transport);
                var service = new AdministrationService(transport, capabilities, settings);
                result["AgentVersion"] = (await service.ExecuteAsync("agent version", new())).Trim();
                result["ClusterCount"] = (await service.ListAsync(Sections.Clusters, new())).Count;
                result["CommandCount"] = capabilities.Commands.Count;
            }
            result["Success"] = true;
            await File.WriteAllTextAsync(args[1], JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        catch (Exception ex)
        {
            result["Success"] = false;
            result["Error"] = ex.Message;
            try { await File.WriteAllTextAsync(args[1], JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true })); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            return 1;
        }
    }
}
