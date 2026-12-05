using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Windows.Controls;
using System.Windows;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class NativeServerConnectionChecks
{
    internal static async Task RunAsync(string root, string rac, Action<bool, string> check)
    {
        var directory = Path.Combine(root, "artifacts", "test-results", "server-native", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        var main = new MainWindow(directory); var a = main.ConnectionPane;
        object? Field(string name) => typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main);
        ConnectionSettings Settings(int port) => new() { RacPath = rac, RasPath = Path.Combine(Path.GetDirectoryName(rac)!, "ras.exe"), Endpoint = "127.0.0.1:" + port, AgentEndpoint = "127.0.0.1:2540", LaunchLocalRas = true };
        AdministrationService? Active() => Field("admin") as AdministrationService;
        var listener = new TcpListener(IPAddress.Loopback, 2548); var clients = new List<TcpClient>(); using var stop = new CancellationTokenSource(); Task? accepts = null;
        try
        {
            a.Configure(Settings(2546)); a.ServerName.Text = "Native server A"; var editorA = main.OpenCurrentServerEditor(); await a.SubmitAsync();
            check(a.StageText.Text.StartsWith("Подключено", StringComparison.Ordinal) && Active()?.Settings.Endpoint == "127.0.0.1:2546", "server A starts its own local RAS on2546"); var oldA = Active()!;
            check(main.Dialogs.Depth == 1, "native connect leaves its settings card open with the result"); main.Dialogs.Children.OfType<ServerConnectionDialog>().Single().Close(); await editorA;
            a.Endpoint.Text = "127.0.0.1:2548"; a.LaunchRas.IsChecked = false;
            await a.SaveProfileAsync!();
            check(ReferenceEquals(Active(), oldA) && a.ProfileHint.Text.Contains("переподключения", StringComparison.Ordinal) && oldA.Settings.Endpoint == "127.0.0.1:2546", "saving new RAS parameters leaves the current server connection active");
            listener.Start(); accepts = Task.Run(async () => { try { while (!stop.IsCancellationRequested) { var client = await listener.AcceptTcpClientAsync(stop.Token); lock (clients) clients.Add(client); } } catch (OperationCanceledException) { } });
            var attemptA = a.SubmitAsync(); await Task.Delay(250);
            main.BeginNewServer(false); var b = main.ConnectionPane; b.Configure(Settings(2547)); b.ServerName.Text = "Native server B";
            var editorB = main.OpenCurrentServerEditor();
            await b.SubmitAsync();
            check(a.IsConnecting && b.StageText.Text.StartsWith("Подключено", StringComparison.Ordinal) && Active()?.Settings.Endpoint == "127.0.0.1:2547", "B connects independently while A is waiting for its RAS response");
            main.Dialogs.Children.OfType<ServerConnectionDialog>().Single().Close(); await editorB;
            a.Cancel(); await attemptA;
            check(ReferenceEquals(main.ConnectionPane, b) && Active()?.Settings.Endpoint == "127.0.0.1:2547" && a.StageText.Text.Contains("отменено", StringComparison.Ordinal), "cancelling A does not cancel B or switch the selected server");
            var active = (System.Collections.IDictionary)Field("connections")!; check(active.Count == 2, "cancelled A reconnect retains both successful connections");
            foreach (var endpoint in new[] { "127.0.0.1:2546", "127.0.0.1:2547" })
                check(RacOutput.Parse(await new RacTransport(new() { RacPath = rac, Endpoint = endpoint }).ExecuteAsync(["cluster", "list"])).Single().Get("port") == "2541", "independent local RAS remains available " + endpoint);
            a.Endpoint.Text = "127.0.0.1:2546"; a.AgentEndpoint.Text = "127.0.0.1:2542"; a.LaunchRas.IsChecked = true;
            await a.SubmitAsync(); check(a.DetailText.Text.Contains("занят", StringComparison.Ordinal) && Active()?.Settings.Endpoint == "127.0.0.1:2547", "changing a local RAS target on an occupied port reports the owning server and preserves B");
            var serverA = ((TreeViewItem)main.Navigation.Items[0]).Items.OfType<TreeViewItem>().Single(n => n.ToolTip!.ToString()!.Contains("2546", StringComparison.Ordinal)); serverA.IsSelected = true;
            check(ReferenceEquals(Active(), oldA), "failed A reconfiguration keeps its original service in the same branch");
            main.BeginNewServer(false); var c = main.ConnectionPane; c.Configure(Settings(2547)); c.ServerName.Text = "Native server C"; await c.SubmitAsync();
            check(Active()?.Settings.Endpoint == "127.0.0.1:2547" && ((System.Collections.IDictionary)Field("connections")!).Count == 3, "separate server profiles may share one RAS without overwriting their branches");
            var serverB = ((TreeViewItem)main.Navigation.Items[0]).Items.OfType<TreeViewItem>().Single(n => ConsolePresentation.HeaderText(n) == "Native server B"); serverB.IsSelected = true;
            typeof(MainWindow).GetMethod("Navigation_ContextMenu", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, [main, null]);
            main.Navigation.ContextMenu.Items.OfType<MenuItem>().Single(m => m.Header.ToString() == "Отключить").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            check(RacOutput.Parse(await new RacTransport(new() { RacPath = rac, Endpoint = "127.0.0.1:2547" }).ExecuteAsync(["cluster", "list"])).Count == 1, "disconnecting one profile retains the RAS still used by another profile");
        }
        finally
        {
            stop.Cancel(); listener.Stop(); if (accepts is not null) await accepts; lock (clients) foreach (var client in clients) client.Dispose();
            a.Cancel(); main.ConnectionPane.Cancel(); main.Close();
        }
    }
}

