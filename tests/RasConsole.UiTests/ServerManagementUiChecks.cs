using System.Data;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class ServerManagementUiChecks
{
    internal static async Task RunAsync(string root, string rac, Action<bool, string> check)
    {
        var directory = Path.Combine(root, "artifacts", "test-results", "server-management", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        var main = new MainWindow(directory);
        object? Field(string name) => typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main);
        OperatorPreferences Prefs() => (OperatorPreferences)Field("preferences")!;
        TreeViewItem Root() => (TreeViewItem)main.Navigation.Items[0];
        ServerConnectionDialog Card() => main.Dialogs.Children.OfType<ServerConnectionDialog>().Single();
        async Task Idle() => await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        async Task Until(Func<bool> ready) { var until = DateTime.UtcNow.AddSeconds(10); while (!ready()) { if (DateTime.UtcNow > until) throw new Exception("Server management action did not finish"); await Task.Delay(20); } await Idle(); }
        bool HasPanel(DependencyObject node)
        { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) { var child = VisualTreeHelper.GetChild(node, i); if (child is ConnectionPanel || HasPanel(child)) return true; } return false; }
        void Fill(ConnectionPanel panel, string name)
        { panel.Configure(new() { RacPath = rac, RasPath = Path.Combine(Path.GetDirectoryName(rac)!, "ras.exe"), Endpoint = "127.0.0.1:2546", AgentEndpoint = "127.0.0.1:2540", ClusterUser = "Admin", ClusterPassword = "private-copy-test" }); panel.ServerName.Text = name; panel.ReserveAddresses.Text = "reserve:1545"; }
        try
        {
            check(!HasPanel((DependencyObject)main.Content) && Root().Items.Count == 0 && main.CreateButton.IsEnabled && main.AddServerButton.IsEnabled, "main workspace has no connection panel and adding is available with an empty server list");
            foreach (var theme in new[] { "Dark", "Light" }) { App.SetTheme(theme); Program.Render(main, Path.Combine(root, "artifacts", "ui", "management-empty-" + theme.ToLowerInvariant() + ".png"), 1100, 760); }
            main.AddServerButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle(); var card = Card(); var panel = main.ConnectionPane;
            check(main.Dialogs.Depth == 1 && card.Body.Children.Contains(panel) && panel.PanelHeader.Visibility == Visibility.Collapsed && panel.FooterRow.Visibility == Visibility.Collapsed, "add server opens one settings card without a duplicated header or footer");
            Fill(panel, "Базовый сервер"); panel.RasTab.IsSelected = true; panel.LaunchRas.IsChecked = true;
            foreach (var size in new[] { 1000, 1100, 1440 }) foreach (var theme in new[] { "Dark", "Light" })
            {
                App.SetTheme(theme); Program.Render(main, Path.Combine(root, "artifacts", "ui", $"management-add-{theme.ToLowerInvariant()}-{size}.png"), size, 760);
                var button = panel.Submit.TranslatePoint(new Point(0, panel.Submit.ActualHeight), (UIElement)main.Content);
                check(ReferenceEquals(panel.Submit.Parent, card.Actions) && ReferenceEquals(panel.SaveProfile.Parent, card.Actions) && button.Y <= 760 && panel.Submit.ActualHeight == 32, "server card actions remain pinned and aligned " + theme + " " + size);
            }
            card.Close(); await Until(() => main.Dialogs.Depth == 0 && Root().Items.Count == 0);
            check(Prefs().Connections.Count == 0, "cancelling an unsaved server removes only its draft branch");
            main.CreateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle(); card = Card(); panel = main.ConnectionPane; Fill(panel, "Базовый сервер"); await panel.SaveProfileAsync!();
            var originalId = Prefs().Connections.Single().Id;
            check(((System.Collections.IDictionary)Field("connections")!).Count == 0 && Prefs().Connections.Count == 1, "save in the server card does not connect automatically");
            panel.Endpoint.Text = "unsaved-original:1545"; card.Close(); await Until(() => main.Dialogs.Depth == 0);
            main.CopyServerButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle(); card = Card(); var copy = main.ConnectionPane;
            check((string)Field("selectedServerId")! != originalId && copy.ServerName.Text.Contains("копия", StringComparison.Ordinal) && copy.Endpoint.Text == "127.0.0.1:2546" && copy.ClusterPassword.Password.Length == 0 && copy.AgentPassword.Password.Length == 0 && copy.InfobasePassword.Password.Length == 0, "copy creates a new identity from saved settings and excludes passwords and unsaved source changes");
            App.SetTheme("Dark"); Program.Render(main, Path.Combine(root, "artifacts", "ui", "management-copy-dark.png"), 1100, 760);
            card.Close(); await Until(() => main.Dialogs.Depth == 0 && Root().Items.Count == 1);
            Root().Items.OfType<TreeViewItem>().Single(n => n.Uid == originalId).IsSelected = true; await Idle(); main.CopyServerButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle(); copy = main.ConnectionPane; card = Card(); await copy.SaveProfileAsync!();
            check(Prefs().Connections.Count == 2 && ((System.Collections.IDictionary)Field("connections")!).Count == 0, "saving a copy keeps two independent disconnected servers");
            var gate = new TaskCompletionSource<string>(); var attempts = 0; copy.ClusterPassword.Password = "memory-password";
            copy.ConnectAsync = (_, _, progress, token) => { attempts++; progress.Report("Ожидаем тестовый RAS…"); return gate.Task.WaitAsync(token); };
            copy.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Until(() => copy.IsConnecting && copy.CancelConnect.Visibility == Visibility.Visible);
            Program.Render(main, Path.Combine(root, "artifacts", "ui", "management-pending-dark.png"), 1100, 760);
            check(main.Dialogs.Depth == 1 && !copy.AreInputsEnabled && copy.HeaderSpinner.Visibility == Visibility.Visible, "connect keeps the settings card open and shows waiting and cancellation");
            card.Close(); await Until(() => main.Dialogs.Depth == 0); check(copy.IsConnecting, "closing a settings card leaves its connection attempt running");
            var reopened = main.OpenCurrentServerEditor(); await Idle(); card = Card();
            check(ReferenceEquals(copy, main.ConnectionPane) && copy.IsConnecting && attempts == 1 && copy.ClusterPassword.Password == "memory-password", "reopening a pending server restores its same attempt and in-memory fields");
            copy.CancelConnect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Until(() => !copy.IsConnecting);
            check(copy.StageText.Text.Contains("отменено", StringComparison.Ordinal) && attempts == 1, "cancel in the reopened card stops only that attempt");
            copy.ConnectAsync = (_, _, _, _) => throw new IOException("Тестовая ошибка подключения"); await copy.SubmitAsync();
            Program.Render(main, Path.Combine(root, "artifacts", "ui", "management-error-dark.png"), 1100, 760);
            check(main.Dialogs.Depth == 1 && copy.DetailText.Text.Contains("Тестовая ошибка", StringComparison.Ordinal) && copy.ClusterPassword.Password == "memory-password", "connection error stays in the server card without losing entered values");
            card.Close(); await reopened;
            Root().IsSelected = true; await Idle();
            check(main.Records.Items.Count == 2 && main.CopyServerButton.Visibility == Visibility.Visible && main.Records.Items.OfType<DataRowView>().All(v => v["state"].ToString() == "Не подключён"), "server section lists saved server addresses and independent connection states");
            foreach (var theme in new[] { "Dark", "Light" }) { App.SetTheme(theme); Program.Render(main, Path.Combine(root, "artifacts", "ui", "management-list-" + theme.ToLowerInvariant() + ".png"), 1100, 760); }
            var copyId = Prefs().Connections.Single(p => p.Id != originalId).Id;
            main.Records.SelectedIndex = 1; main.EditButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle(); card = Card();
            copy.ServerName.Text = "Копия после редактирования"; await copy.SaveProfileAsync!(); card.Close();
            await Until(() => main.Dialogs.Depth == 0 && main.SectionTitle.Text == "Серверы" && main.Records.Items.Count == 2 && main.Records.SelectedItem is DataRowView selected && selected["name"].ToString() == "Копия после редактирования");
            check(Root().IsSelected, "closing a server editor restores the server list and selected row");
            Root().Items.OfType<TreeViewItem>().Single(n => n.Uid == originalId).IsSelected = true; await Idle(); var sourcePanel = main.ConnectionPane;
            Root().IsSelected = true; await Idle(); main.Records.SelectedItem = main.Records.Items.OfType<DataRowView>().Single(row => row["name"].ToString() == "Копия после редактирования");
            copy.ClusterPassword.Password = ""; var before = attempts;
            main.ServerConnectButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Until(() => main.Dialogs.Depth == 1 && ReferenceEquals(main.ConnectionPane, copy));
            check(!ReferenceEquals(sourcePanel, copy) && !copy.IsConnecting && attempts == before, "connect from a different server row opens that server's authorization before a missing password attempt");
            copy.ClusterPassword.Password = "retry-password"; await copy.SubmitAsync();
            check(copy.DetailText.Text.Contains("Тестовая ошибка", StringComparison.Ordinal) && main.Dialogs.Depth == 1, "connection failure from the server list is visible in the correct server card");
            Card().Close(); await Until(() => main.Dialogs.Depth == 0 && Root().IsSelected && main.SectionTitle.Text == "Серверы");
        }
        finally { main.Close(); App.SetTheme("Dark"); }
    }
}


