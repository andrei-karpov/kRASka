using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using RasConsole.Core.Models;
using RasConsole.Desktop;

internal static class AuthUiChecks
{
    public static async Task RunAsync(MainWindow main, string root, string rac, Action<bool, string> check, Action<MainWindow, string, int, int, int> render)
    {
        var panel = main.ConnectionPane;
        var originalCallback = panel.ConnectAsync;
        var settings = new ConnectionSettings { RacPath = rac, Endpoint = "127.0.0.1:2545", ClusterUser = "Администратор", ClusterPassword = "demo-password" };
        ConnectionSettings? captured = null;
        panel.ConnectAsync = (value, _, _, _) => { captured = value; return Task.FromResult("Тестовое подключение"); };
        var output = Path.Combine(root, "artifacts", "ui");
        var key = Path.Combine(output, "picker", "auth-demo.key");
        Directory.CreateDirectory(Path.GetDirectoryName(key)!); await File.WriteAllTextAsync(key, "UI fixture only, not a private key");
        Rect Bounds(FrameworkElement element) => new(element.TranslatePoint(new Point(), (UIElement)main.Content), new Size(element.ActualWidth, element.ActualHeight));
        bool Aligned(params FrameworkElement[] controls)
        {
            var boxes = controls.Select(Bounds).ToArray();
            return boxes.All(b => Math.Abs(b.Height - 32) <= 1 && Math.Abs(b.Top - boxes[0].Top) <= 1 && Math.Abs(b.Bottom - boxes[0].Bottom) <= 1);
        }
        try
        {
            main.Notification.Visibility = Visibility.Collapsed;
            panel.Configure(settings); panel.SetExpanded(true); panel.ClusterTab.IsSelected = true;
            foreach (var theme in new[] { "Dark", "Light" })
                foreach (var size in new[] { (1100, 760), (1440, 900) })
                {
                    App.SetTheme(theme);
                    render(main, Path.Combine(output, $"auth-password-{theme.ToLowerInvariant()}-{size.Item1}.png"), size.Item1, size.Item2, 96);
                    check(panel.ClusterTab.IsSelected && main.Dialogs.Children.OfType<RasConsole.Desktop.Views.ServerConnectionDialog>().Single().BodyScroll.ScrollableHeight <= 1, "daily cluster login needs no technical section or scrolling " + theme + " " + size.Item1);
                    check(Aligned(panel.ServerName, panel.AuthenticationMode, panel.Endpoint) && Aligned(panel.ClusterUser, panel.ClusterPassword, panel.ClusterCredentials.Reveal), "connection and credential rows align within one DIP " + theme + " " + size.Item1);
                }
            panel.ClusterCredentials.Reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(panel.ClusterCredentials.VisibleSecret.Text == "demo-password" && panel.ClusterCredentials.Secret.Visibility == Visibility.Collapsed, "password reveal preserves the entered value");
            panel.ClusterCredentials.Reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.ClusterKey.Text = key; panel.ClusterCredentials.Mode.SelectedIndex = 2;
            await panel.SubmitAsync();
            check(captured?.ClusterKey == key && captured.ClusterPassword.Length == 0 && panel.ClusterCredentials.Secret.Visibility == Visibility.Collapsed, "key authentication excludes the inactive password");
            App.SetTheme("Dark"); render(main, Path.Combine(output, "auth-key-dark-1100.png"), 1100, 760, 96);
            check(Aligned(panel.ClusterUser, panel.ClusterKey, panel.ClusterCredentials.BrowseKey), "private key path and browse button align");
            var caption = new System.Windows.Media.FormattedText(panel.Submit.Content.ToString()!, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new System.Windows.Media.Typeface(panel.Submit.FontFamily, panel.Submit.FontStyle, panel.Submit.FontWeight, panel.Submit.FontStretch), panel.Submit.FontSize, System.Windows.Media.Brushes.Black, 1);
            check(caption.WidthIncludingTrailingWhitespace + panel.Submit.Padding.Left + panel.Submit.Padding.Right <= panel.Submit.ActualWidth, "reconnect caption fits the connection button");
            panel.ClusterCredentials.Mode.SelectedIndex = 1; await panel.SubmitAsync();
            check(captured?.ClusterPassword == "demo-password" && captured.ClusterKey.Length == 0, "switching back restores the password and excludes the key");
            panel.ClusterCredentials.Mode.SelectedIndex = 0; await panel.SubmitAsync();
            check(captured?.ClusterUser.Length == 0 && captured.ClusterPassword.Length == 0 && captured.ClusterKey.Length == 0, "no credentials mode sends no stale cluster credentials");

            var extra = settings.Clone(); extra.AgentUser = "Агент"; extra.AgentPassword = "agent-demo"; extra.InfobaseUser = "Администратор базы"; extra.InfobasePassword = "base-demo";
            panel.Configure(extra); await panel.SubmitAsync();
            check(captured?.AgentPassword == "agent-demo" && captured.InfobasePassword.Length == 0 && captured.InfobaseUser.Length == 0 && captured.ClusterPassword == "demo-password" && panel.InfobaseTab.Visibility == Visibility.Collapsed, "RAS settings contain agent and cluster credentials and exclude infobase credentials");
            await main.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            render(main, Path.Combine(output, "auth-extra-dark-1440.png"), 1440, 900, 96);
            foreach (var role in new[] { panel.AgentCredentials })
            {
                (ReferenceEquals(role, panel.AgentCredentials) ? panel.AgentTab : panel.InfobaseTab).IsSelected = true; main.UpdateLayout();
                check(role.CredentialInputs.Visibility == Visibility.Visible && role.Secret.Visibility == Visibility.Visible && role.ActualHeight >= 92 && Aligned(role.UserName, role.Secret, role.Reveal), "expanded credentials expose aligned usable fields " + role.Purpose);
            }
            panel.ClusterTab.IsSelected = true;
            check(panel.AgentTab.Header.ToString()!.Contains("задан", StringComparison.Ordinal), "inactive agent credential tab discloses its use");
            panel.AuthenticationMode.SelectedIndex = 1; panel.WindowsAccount.Text = @"DOMAIN\user"; await panel.SubmitAsync();
            check(captured?.UseWindowsAuthentication == true && captured.ClusterPassword.Length == 0 && captured.ClusterKey.Length == 0 && captured.AgentPassword.Length == 0 && captured.InfobasePassword.Length == 0 && panel.ConnectionTabs.Visibility == Visibility.Collapsed && panel.ComDetails.Visibility == Visibility.Visible, "Windows mode hides and excludes all 1C credentials");
            render(main, Path.Combine(output, "auth-windows-dark-1100.png"), 1100, 760, 96);
            check(panel.WindowsAccount.Visibility == Visibility.Visible && panel.WindowsAccount.ActualHeight > 0 && panel.WindowsAccount.Text == @"DOMAIN\user", "Windows account remains visible without credential tabs");

            panel.Configure(settings); panel.AgentCredentials.Mode.SelectedIndex = 2; panel.AgentKey.Text = key + ".missing"; panel.ClusterTab.IsSelected = true;
            captured = null; await panel.SubmitAsync();
            check(captured is null && panel.AgentTab.IsSelected && panel.IsExpanded && panel.DetailText.Text.Contains("приватного ключа", StringComparison.Ordinal), "invalid hidden agent key reveals the field before reconnecting");

            panel.Configure(settings); panel.RasTab.IsSelected = true; panel.LaunchRas.IsChecked = true;
            render(main, Path.Combine(output, "auth-local-ras-dark-1440.png"), 1440, 900, 96);
            check(Aligned(panel.AgentEndpoint, panel.RasPath, panel.BrowseRas), "local RAS file and address controls align");
            panel.Configure(settings);
            check(panel.LaunchRas.IsChecked == false && !panel.LocalFields.IsEnabled, "loading another connection resets local RAS launch");
            panel.ClusterTab.IsSelected = true;
            var gate = new TaskCompletionSource<string>(); var attempts = 0;
            panel.ConnectAsync = (_, _, _, token) => { attempts++; return gate.Task.WaitAsync(token); };
            var handle = new WindowInteropHelper(main).EnsureHandle();
            var source = HwndSource.FromHwnd(handle)!;
            void Enter() => panel.ClusterPassword.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Enter(); Enter();
            check(attempts == 1 && panel.IsConnecting && panel.CancelConnect.IsEnabled && panel.CancelConnect.Visibility == Visibility.Visible, "Enter in password starts exactly one attempt and keeps cancel reachable");
            gate.SetResult("Тест"); await Task.Delay(20);
            panel.ConnectAsync = (_, _, _, _) => throw new IOException("Ошибка входа: проверьте имя и пароль администратора кластера.");
            await panel.SubmitAsync();
            check(panel.IsExpanded && panel.ClusterUser.Text == "Администратор" && panel.ClusterPassword.Password == "demo-password" && panel.DetailText.Text.Contains("Ошибка входа", StringComparison.Ordinal), "login failure preserves credentials and leaves the form open");
            render(main, Path.Combine(output, "auth-error-dark-1100.png"), 1100, 760, 96);
            App.SetTheme("Light"); render(main, Path.Combine(output, "auth-error-light-1100.png"), 1100, 760, 96);
        }
        finally { panel.Cancel(); panel.ConnectAsync = originalCallback; panel.Configure(settings); panel.ShowDisconnected(); App.SetTheme("Dark"); }
    }
}


