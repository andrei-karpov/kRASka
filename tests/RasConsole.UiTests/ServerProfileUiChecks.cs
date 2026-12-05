using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Interop;
using RasConsole.Core.Rac;
using RasConsole.Desktop.Views;
using System.Windows.Media;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Desktop;

internal static class ServerProfileUiChecks
{
    internal static async Task RunAsync(string root, string rac, Action<bool, string> check)
    {
        var directory = Path.Combine(root, "artifacts", "test-results", "server-profiles", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        object? Field(MainWindow main, string name) => typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main);
        OperatorPreferences Prefs(MainWindow main) => (OperatorPreferences)Field(main, "preferences")!;
        async Task Idle(MainWindow main) => await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        TreeViewItem Node(MainWindow main, string id) => ((TreeViewItem)main.Navigation.Items[0]).Items.OfType<TreeViewItem>().Single(n => n.Uid == id);
        var first = new MainWindow(directory); var panelA = first.ConnectionPane;
        panelA.Configure(new() { RacPath = rac, RasPath = Path.Combine(Path.GetDirectoryName(rac)!, "ras.exe"), Endpoint = "127.0.0.1:2546", AgentEndpoint = "127.0.0.1:2540", ClusterUser = "Admin-A", ClusterPassword = "private-A", LaunchLocalRas = true }); panelA.ServerName.Text = "Сервер A"; panelA.ReserveAddresses.Text = "reserve-A:1545";
        await panelA.SaveProfileAsync!(); var idA = Prefs(first).Connections.Single().Id;
        check(((System.Collections.IDictionary)Field(first, "connections")!).Count == 0 && first.Navigation.Items.Count == 1, "saving a server creates its disconnected branch without a connection");
        first.BeginNewServer(false); var panelB = first.ConnectionPane;
        check(panelB.ClusterPassword.Password.Length == 0 && panelB.AgentPassword.Password.Length == 0 && !ReferenceEquals(panelA, panelB), "new server uses its own panel and no previous passwords");
        check(Field(first, "admin") is null && first.Records.Items.Count == 0 && first.DeleteButton.Content.ToString() == "Удалить сервер" && first.EditButton.Content.ToString() == "Настройки сервера", "new server clears the former working context and exposes only server actions");
        panelB.Configure(new() { RacPath = rac, Endpoint = "remote-B:1545", AgentEndpoint = "agent-B:1540", ClusterUser = "Admin-B", ClusterPassword = "private-B" }); panelB.ServerName.Text = "Сервер B"; await panelB.SaveProfileAsync!(); var idB = Prefs(first).Connections.Single(b => b.Name == "Сервер B").Id;
        var fixture = new ConsoleFixture(); var caps = fixture.Service(root).Capabilities;
        first.InstallWorkspace(new AdministrationService(fixture, caps, Prefs(first).Connections.Single(p => p.Id == idA).Settings), fixture.Clusters, true, idA);
        panelA.Endpoint.Text = "saved-A:1545"; await panelA.SaveProfileAsync!();
        Node(first, idA).IsSelected = true; await Idle(first); panelA.Endpoint.Text = "draft-A:1545";
        Node(first, idB).IsSelected = true; await Idle(first); check(ReferenceEquals(first.ConnectionPane, panelB) && panelB.CaptureSettings().Endpoint == "remote-B:1545" && panelB.ClusterPassword.Password == "private-B", "switching to B keeps B's fields and credentials isolated");
        Node(first, idA).IsSelected = true; await Idle(first);
        check(ReferenceEquals(first.ConnectionPane, panelA) && panelA.Endpoint.Text == "draft-A:1545" && panelA.IsDirty && panelA.ClusterPassword.Password == "private-A", "A to B to A preserves the unsaved draft and in-memory password");
        check(panelA.ProfileHint.Text.Contains("несохранённые", StringComparison.Ordinal), "reactivating an active server never marks a newer draft as saved");
        var callback = panelA.ConnectAsync; var attempts = 0; panelA.ConnectAsync = (_, _, _, _) => { attempts++; return Task.FromResult("test"); };
        var source = HwndSource.FromHwnd(new WindowInteropHelper(first).EnsureHandle())!;
        foreach (var field in new[] { panelA.ServerName, panelA.ReserveAddresses }) field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        check(attempts == 0, "Enter in server name or reserve addresses never starts a connection"); panelA.ConnectAsync = callback;
        panelA.Endpoint.Text = "127.0.0.1:2546"; await panelA.SaveProfileAsync!();
        var editorShown = first.OpenCurrentServerEditor();
        foreach (var size in new[] { 1000, 1100, 1440 }) foreach (var theme in new[] { "Dark", "Light" })
        { App.SetTheme(theme); Program.Render(first, Path.Combine(root, "artifacts", "ui", $"server-profile-{theme.ToLowerInvariant()}-{size}.png"), size, 900); check(panelA.SaveProfile.ActualHeight == 32 && panelA.Submit.ActualHeight == 32 && panelA.ServerProfileFields.Visibility == Visibility.Visible, "server profile actions align " + theme + " " + size); }
        first.Dialogs.Children.OfType<ServerConnectionDialog>().Single().Close(); await editorShown;
        first.Close();
        var json = await File.ReadAllTextAsync(Path.Combine(directory, "workspace.json")); check(!json.Contains("private-", StringComparison.Ordinal), "saved server profiles never contain passwords");
        var restored = new MainWindow(directory); await Idle(restored);
        check(((TreeViewItem)restored.Navigation.Items[0]).Items.Count == 2 && ((System.Collections.IDictionary)Field(restored, "connections")!).Count == 0, "restart restores both branches disconnected and performs no automatic connection");
        Node(restored, idA).IsSelected = true; await Idle(restored); var a = restored.ConnectionPane.CaptureSettings();
        check(a.Endpoint == "127.0.0.1:2546" && a.LaunchLocalRas && a.RasPath.EndsWith("ras.exe", StringComparison.Ordinal) && restored.ConnectionPane.CaptureReserves().Single() == "reserve-A:1545" && a.ClusterUser == "Admin-A" && a.ClusterPassword.Length == 0, "restart restores A's RAS tools launch mode reserves and username without its password");
        Node(restored, idB).IsSelected = true; await Idle(restored); var b = restored.ConnectionPane.CaptureSettings();
        check(b.Endpoint == "remote-B:1545" && !b.LaunchLocalRas && b.AgentEndpoint == "agent-B:1540" && b.ClusterUser == "Admin-B" && b.ClusterPassword.Length == 0, "restart independently restores B's server parameters");
        typeof(MainWindow).GetMethod("Navigation_ContextMenu", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(restored, [restored, null]);
        restored.Navigation.ContextMenu.Items.OfType<MenuItem>().Single(m => m.Header.ToString() == "Настройки подключения…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        check(restored.Dialogs.Depth == 1 && restored.ConnectionPane.PanelHeader.Visibility == Visibility.Collapsed, "server settings open in one card with no duplicate header");
        restored.Navigation.ContextMenu.Items.OfType<MenuItem>().Single(m => m.Header.ToString() == "Удалить сервер…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        foreach (var theme in new[] { "Dark", "Light" })
        { App.SetTheme(theme); Program.Render(restored, Path.Combine(root, "artifacts", "ui", "server-inline-delete-" + theme.ToLowerInvariant() + ".png"), 1000, 760); check(restored.Dialogs.Depth == 1 && restored.ConnectionPane.DeleteConfirmation.Visibility == Visibility.Visible && !restored.ConnectionPane.AreInputsEnabled, "delete confirmation stays in the server panel " + theme); }
        restored.ConnectionPane.CancelDelete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); check(Prefs(restored).Connections.Count == 2 && restored.ConnectionPane.DeleteConfirmation.Visibility == Visibility.Collapsed, "cancelling inline deletion preserves both servers");
        restored.ConnectionPane.ServerName.Text = "Сервер B переименован"; await restored.ConnectionPane.SaveProfileAsync!(); check(Prefs(restored).Connections.Single(p => p.Name == "Сервер B переименован").Id == idB && ((TreeViewItem)restored.Navigation.Items[0]).Items.Count == 2, "rename retains server identity and does not add another branch");
        restored.ConnectionPane.ClusterCredentials.Mode.SelectedIndex = 0; await restored.ConnectionPane.SaveProfileAsync!();
        var missing = Prefs(restored).Connections.Single(p => p.Id == idA); missing.Settings.RacPath = Path.Combine(directory, "missing-platform", "rac.exe"); await Prefs(restored).SaveAsync(Path.Combine(directory, "workspace.json")); restored.Close();
        // Close saves preferences too, preserving the intentionally unavailable path.
        var unavailable = new MainWindow(directory); Node(unavailable, idA).IsSelected = true; await Idle(unavailable);
        check(unavailable.ConnectionPane.RacPath.Text == missing.Settings.RacPath && unavailable.ConnectionPane.Installations.SelectedItem is null, "unavailable saved platform remains visible and is never replaced silently");
        Node(unavailable, idB).IsSelected = true; await Idle(unavailable); check(unavailable.ConnectionPane.ClusterCredentials.Mode.SelectedIndex == 0, "explicit no-credentials mode is restored for its server");
        typeof(MainWindow).GetMethod("Navigation_ContextMenu", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(unavailable, [unavailable, null]);
        unavailable.Navigation.ContextMenu.Items.OfType<MenuItem>().Single(m => m.Header.ToString() == "Удалить сервер…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var deleting = unavailable.ConnectionPane; deleting.ConfirmDelete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (var attempt = 0; attempt < 100 && !deleting.ConfirmDelete.IsEnabled; attempt++) await Task.Delay(20);
        check(Prefs(unavailable).Connections.Count == 1 && unavailable.Dialogs.Depth == 0 && ((TreeViewItem)unavailable.Navigation.Items[0]).Items.Count == 1, "inline confirmation deletes only the selected server without opening a dialog"); unavailable.Close();
        var afterDelete = new MainWindow(directory); check(Prefs(afterDelete).Connections.Count == 1 && Prefs(afterDelete).Connections[0].Id == idA, "inline server deletion is preserved after restarting"); afterDelete.Close();
        var legacyDirectory = Path.Combine(directory, "legacy"); Directory.CreateDirectory(legacyDirectory);
        await File.WriteAllTextAsync(Path.Combine(legacyDirectory, "settings.json"), JsonSerializer.Serialize(new ConnectionSettings { RacPath = rac, Endpoint = "legacy:1545" }));
        var legacy = new MainWindow(legacyDirectory); check(Prefs(legacy).Connections.Single().Settings.Endpoint == "legacy:1545", "legacy single-server settings migrate to a saved server");
        Prefs(legacy).Connections.Clear(); legacy.Close();
        var deleted = new MainWindow(legacyDirectory); check(Prefs(deleted).Connections.Count == 0 && ((TreeViewItem)deleted.Navigation.Items[0]).Items.Count == 0, "deleted servers are not resurrected by repeated legacy migration"); deleted.Close();
        App.SetTheme("Dark");
    }
}


