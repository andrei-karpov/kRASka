using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RasConsole.Core.Models;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class ConnectionTabsUiChecks
{
    internal static async Task RunAsync(MainWindow main, string root, string rac, Action<bool, string> check)
    {
        var panel = main.ConnectionPane;
        var card = main.Dialogs.Children.OfType<ServerConnectionDialog>().Single();
        var original = panel.ConnectAsync;
        var settings = new ConnectionSettings { RacPath = rac, RasPath = Path.Combine(Path.GetDirectoryName(rac)!, "ras.exe"), Endpoint = "127.0.0.1:2545", ClusterUser = "Администратор", ClusterPassword = "cluster-demo", AgentUser = "Агент", AgentPassword = "agent-demo", InfobaseUser = "База", InfobasePassword = "base-demo", LaunchLocalRas = true };
        var output = Path.Combine(root, "artifacts", "ui");
        Rect Box(FrameworkElement element) => new(element.TranslatePoint(new Point(), card), new Size(element.ActualWidth, element.ActualHeight));
        void Fits(string label)
        {
            var scroll = card.BodyScroll;
            check(scroll.ScrollableHeight <= 1 && scroll.ScrollableWidth <= 1, "settings fit without scrolling " + label + " (overflow " + scroll.ScrollableHeight + ")");
            var submit = Box(panel.Submit); var fields = Box(panel.ConnectionLocation);
            check(fields.Top > 0 && fields.Bottom < submit.Top && submit.Bottom < card.ActualHeight && panel.Submit.ActualHeight == 32, "visible common fields and pinned actions " + label);
        }
        try
        {
            panel.Configure(settings); panel.ConfigureProfile("Тестовый сервер", ["reserve1:1545", "reserve2:1545"]);
            foreach (var theme in new[] { "Dark", "Light" }) foreach (var size in new[] { (1000, 620), (1100, 760), (1440, 900) })
            {
                App.SetTheme(theme);
                foreach (var tab in new[] { panel.ClusterTab, panel.AgentTab, panel.InfobaseTab, panel.RasTab })
                {
                    tab.IsSelected = true;
                    Program.Render(main, Path.Combine(output, $"tabs-{tab.Name}-{theme.ToLowerInvariant()}-{size.Item1}.png"), size.Item1, size.Item2);
                    Fits(theme + " " + size.Item1 + "x" + size.Item2 + " " + tab.Name);
                    var target = tab == panel.ClusterTab ? (FrameworkElement)panel.ClusterPassword : tab == panel.AgentTab ? panel.AgentPassword : tab == panel.InfobaseTab ? panel.InfobasePassword : panel.ReserveAddresses;
                    var targetBox = Box(target);
                    check(targetBox.Height >= 32 && targetBox.Bottom <= Box(card.BodyScroll).Bottom + 1, "selected tab fields are fully in view " + theme + " " + size.Item1 + " " + tab.Name);
                }
            }
            check(!panel.IsDirty && panel.ClusterPassword.Password == "cluster-demo" && panel.AgentPassword.Password == "agent-demo" && panel.InfobasePassword.Password == "base-demo", "tab navigation changes no settings and preserves all credentials");
            check(panel.PlatformSummary.Text.Contains("8.3.27", StringComparison.Ordinal) && panel.AgentTab.Header.ToString()!.Contains("задан", StringComparison.Ordinal) && panel.InfobaseTab.Header.ToString()!.Contains("задана", StringComparison.Ordinal), "platform and separate authentication are discoverable from every tab");
            App.SetTheme("Dark"); panel.RasTab.IsSelected = true;
            Program.Render(main, Path.Combine(output, "tabs-ras-dark-150-percent.png"), 1000, 620, 144); Fits("150 percent render");

            ConnectionSettings? captured = null;
            panel.ConnectAsync = (value, _, _, _) => { captured = value; return Task.FromResult("Тест"); };
            panel.ClusterTab.IsSelected = true; panel.RacPath.Text = rac + ".missing"; await panel.SubmitAsync(); main.UpdateLayout();
            check(captured is null && panel.RasTab.IsSelected && panel.DetailText.Text.Contains("rac.exe", StringComparison.Ordinal) && panel.RacPath.ActualHeight == 32, "missing rac opens its settings tab before connecting");
            panel.Configure(settings); panel.RasPath.Text = rac + ".missing"; panel.ClusterTab.IsSelected = true; await panel.SubmitAsync(); main.UpdateLayout();
            check(captured is null && panel.RasTab.IsSelected && panel.RasPath.ActualHeight == 32 && panel.DetailText.Text.Contains("ras.exe", StringComparison.Ordinal), "missing local ras opens its file field before starting a process");
            panel.Configure(settings); panel.ClusterTab.IsSelected = true; panel.ReserveAddresses.Text = "invalid-without-port";
            try { panel.CaptureReserves(); throw new Exception("invalid reserve was accepted"); } catch (ArgumentException) { }
            check(panel.RasTab.IsSelected, "invalid reserve selects the RAS tab"); panel.ReserveAddresses.Text = "reserve1:1545";
            panel.Configure(settings); panel.RasTab.IsSelected = true; panel.Endpoint.Text = "invalid-without-port"; await panel.SubmitAsync();
            check(captured is null && panel.DetailText.Text.Contains("сервер:порт", StringComparison.Ordinal), "invalid common address remains editable from every tab");

            panel.Configure(settings); panel.AgentCredentials.Mode.SelectedIndex = 2; panel.AgentKey.Text = rac + ".missing"; panel.ClusterTab.IsSelected = true;
            await panel.SubmitAsync(); main.UpdateLayout();
            check(panel.AgentTab.IsSelected && panel.AgentKey.ActualHeight == 32 && panel.AgentKey.Text.EndsWith(".missing", StringComparison.Ordinal), "hidden agent key error reveals the correct role without losing the key path");
            panel.Configure(settings); panel.InfobaseCredentials.UserName.Text = ""; panel.ClusterTab.IsSelected = true; await panel.SubmitAsync();
            check(panel.InfobaseTab.IsSelected && panel.DetailText.Text.Contains("имя администратора", StringComparison.Ordinal), "hidden database credential error reveals the database tab");

            panel.Configure(settings); panel.AuthenticationMode.SelectedIndex = 1; panel.WindowsAccount.Text = @"DOMAIN\user";
            foreach (var theme in new[] { "Dark", "Light" })
            {
                App.SetTheme(theme); Program.Render(main, Path.Combine(output, "tabs-windows-" + theme.ToLowerInvariant() + "-1000.png"), 1000, 620); Fits(theme + " COM minimum");
                check(panel.ConnectionTabs.Visibility == Visibility.Collapsed && panel.ComDetails.Visibility == Visibility.Visible && panel.WindowsAccount.ActualHeight > 0, "COM presents Windows information without unused tabs " + theme);
            }
            panel.AuthenticationMode.SelectedIndex = 0;
            check(panel.ClusterPassword.Password == "cluster-demo" && panel.AgentPassword.Password == "agent-demo" && panel.InfobasePassword.Password == "base-demo", "switching COM and RAS preserves in-memory credentials");

            panel.ReserveAddresses.Text = "unfinished-ras-draft"; panel.AuthenticationMode.SelectedIndex = 1;
            await panel.SaveProfileAsync!();
            check(panel.ComDetails.Visibility == Visibility.Visible && panel.CaptureReserves().Single() == "unfinished-ras-draft", "inactive RAS reserve draft never blocks COM save and remains available for returning to RAS");
            panel.AuthenticationMode.SelectedIndex = 0;
            try { panel.CaptureReserves(); throw new Exception("invalid RAS reserve was accepted after returning"); } catch (ArgumentException) { }
            check(panel.RasTab.IsSelected, "returning to RAS validates its saved reserve draft and reveals the field");
            panel.ReserveAddresses.Text = "reserve1:1545"; panel.LaunchRas.IsChecked = false; panel.AgentEndpoint.Text = "unfinished-agent-draft";
            panel.CaptureSettings().Validate(); await panel.SaveProfileAsync!();
            check(!panel.LocalFields.IsEnabled && panel.CaptureSettings().AgentEndpoint == "unfinished-agent-draft", "inactive local RAS agent draft does not block remote RAS save");
            panel.LaunchRas.IsChecked = true; captured = null; await panel.SubmitAsync();
            check(captured is null && panel.RasTab.IsSelected && panel.LocalFields.IsEnabled && panel.AgentEndpoint.Text == "unfinished-agent-draft", "enabling local RAS validates and reveals its retained agent draft");

            App.SetTheme("Dark"); panel.Configure(settings); var gate = new TaskCompletionSource<string>();
            panel.ConnectAsync = (_, _, progress, token) => { progress.Report("Ожидаем ответ RAS…"); return gate.Task.WaitAsync(token); };
            var pending = panel.SubmitAsync();
            foreach (var tab in new[] { panel.ClusterTab, panel.AgentTab, panel.InfobaseTab, panel.RasTab })
            {
                tab.IsSelected = true; Program.Render(main, Path.Combine(output, "tabs-pending-" + tab.Name + ".png"), 1000, 620);
                Fits("pending " + tab.Name);
                check(panel.ConnectionTabs.IsEnabled && !panel.AreInputsEnabled && !panel.AgentCredentials.IsEnabled && !panel.RasTools.IsEnabled && panel.CancelConnect.Visibility == Visibility.Visible && panel.ProgressDetails.Visibility == Visibility.Visible, "pending permits tab inspection and cancellation without editing " + tab.Name);
            }
            panel.Cancel(); await pending;
            panel.ConnectAsync = (_, _, _, _) => throw new IOException("Сервер недоступен. Проверьте адрес RAS и доступность порта. " + string.Join(" ", Enumerable.Repeat("Диагностика подключения.", 25)));
            await panel.SubmitAsync(); Program.Render(main, Path.Combine(output, "tabs-error-minimum-dark.png"), 1000, 620); Fits("long error on RAS minimum");
            check(panel.DetailText.Text.Contains("Диагностика", StringComparison.Ordinal) && panel.AreInputsEnabled && main.Dialogs.Depth == 1, "long diagnostics remain available without scrolling the settings or opening another window");
        }
        finally { panel.Cancel(); panel.ConnectAsync = original; panel.Configure(settings); panel.ShowDisconnected(); App.SetTheme("Dark"); }
    }
}


