using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation.Peers;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--com-worker") return RasConsole.Core.Com.WindowsComWorker.Run();
        var app = new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/kRASka;component/Themes/Dark.xaml", UriKind.Relative) });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/kRASka;component/Themes/Controls.xaml", UriKind.Relative) });
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var result = 1;
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (args.Contains("--counters-only")) await CounterUiChecks.Run(Path.GetFullPath(args[0]), (ok,name) => { if(!ok) throw new Exception("FAILED: "+name); Console.WriteLine("PASS "+name); });
                else if (args.Contains("--properties-only")) await PropertyUiChecks.Run(Path.GetFullPath(args[0]), (ok,name) => { if(!ok) throw new Exception("FAILED: "+name); Console.WriteLine("PASS "+name); });
                else if (args.Contains("--infobase-auth-only")) await InfobaseAuthUiChecks.RunAsync(Path.GetFullPath(args[0]), (ok, name) => { if (!ok) throw new Exception("FAILED: " + name); Console.WriteLine("PASS " + name); });
                else if (args.Contains("--server-native-only"))
                {
                    var root = Path.GetFullPath(args[0]); var checks = new List<string>();
                    await NativeServerConnectionChecks.RunAsync(root, @"C:\Program Files\1cv8\8.3.27.2342\bin\rac.exe", (ok, name) => { if (!ok) throw new Exception("FAILED: " + name); checks.Add(name); Console.WriteLine("PASS " + name); });
                    await File.WriteAllTextAsync(Path.Combine(root, "artifacts", "test-results", "server-native-only.json"), JsonSerializer.Serialize(new { Count = checks.Count, Checks = checks }, new JsonSerializerOptions { WriteIndented = true }));
                }
                else if (args.Contains("--interactive")) await InteractiveUiPreview.RunAsync(Path.GetFullPath(args[0]), args.Contains("--backup"));
                else await CheckAsync(Path.GetFullPath(args[0]), args.Contains("--native")); result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(); }
        });
        app.Run(); return result;
    }

    private static async Task CheckAsync(string root, bool native)
    {
        var checks = new List<string>();
        void Check(bool condition, string name)
        {
            if (!condition) throw new Exception("FAILED: " + name);
            checks.Add(name); Console.WriteLine("PASS " + name);
        }
        var stateDirectory = Path.Combine(root, "artifacts", "test-results", "ui-state", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stateDirectory);
        var main = new MainWindow(stateDirectory);
        Check(new ButtonAutomationPeer(main.RefreshButton).GetName() == "Обновить (F5)" && new ButtonAutomationPeer(main.CreateButton).GetName() == "Добавить сервер", "icon commands expose meaningful accessible names");
        var panel = (ConnectionPanel)main.FindName("ConnectionPane");
        var nativeConnect = panel.ConnectAsync;
        var rac = @"C:\Program Files\1cv8\8.3.27.2342\bin\rac.exe";
        var settings = new ConnectionSettings { RacPath = File.Exists(rac) ? rac : Environment.ProcessPath!, Endpoint = "127.0.0.1:2545", AgentUser = "TestAgent", AgentPassword = "test-password" };
        panel.Configure(settings);
        var windowsSettings = settings.Clone(); windowsSettings.UseWindowsAuthentication = true; windowsSettings.AgentEndpoint = "127.0.0.1:2540";
        panel.Configure(windowsSettings);
        Check(panel.WindowsConnectionFields.Visibility == Visibility.Visible && panel.ConnectionTabs.Visibility == Visibility.Collapsed, "Windows mode shows agent address and hides RAS credentials");
        ConnectionSettings? capturedWindows = null;
        panel.ConnectAsync = (candidate, _, _, _) => { capturedWindows = candidate; return Task.FromResult("Windows"); };
        await panel.SubmitAsync();
        Check(capturedWindows?.UseWindowsAuthentication == true && capturedWindows.AgentEndpoint == "127.0.0.1:2540", "Windows mode submits the agent endpoint");
        panel.Configure(settings);
        Check(panel.RasConnectionFields.Visibility == Visibility.Visible && panel.AgentPassword.Password == "test-password", "switching back restores RAS inputs");
        var gate = new TaskCompletionSource<string>();
        panel.ConnectAsync = (_, _, progress, token) => { progress.Report("Проверка с задержкой…"); return gate.Task.WaitAsync(token); };
        var connect = panel.SubmitAsync();
        await Task.Delay(50);
        Check(panel.IsConnecting && !panel.AreInputsEnabled && panel.HeaderSpinner.Visibility == Visibility.Visible, "connect shows spinner and disables fields");
        panel.SetExpanded(false);
        Check(panel.IsConnecting && panel.HeaderSpinner.Visibility == Visibility.Visible && !panel.IsExpanded, "collapse preserves running connection");
        var windows = Application.Current.Windows.Count;
        await panel.SubmitAsync();
        Check(Application.Current.Windows.Count == windows && !connect.IsCompleted, "second connect creates no window and no duplicate attempt");
        gate.SetResult("Агент 8.3 · Кластеров: 1"); await connect;
        Check(!panel.IsConnecting && !panel.IsExpanded && panel.StageText.Text.StartsWith("Подключено", StringComparison.Ordinal), "success preserves panel expansion state");
        panel.SetExpanded(true);
        Check(panel.AgentPassword.Password == "test-password" && panel.Endpoint.Text == settings.Endpoint, "collapse and success preserve credentials and address");
        panel.ConnectAsync = (_, _, _, _) => throw new IOException("Сервер недоступен");
        await panel.SubmitAsync();
        Check(panel.IsExpanded && panel.DetailText.Text == "Сервер недоступен" && panel.Submit.IsEnabled, "failure stays inline and allows retry");
        panel.ConnectAsync = async (_, _, _, token) => { await Task.Delay(Timeout.Infinite, token); return ""; };
        connect = panel.SubmitAsync(); panel.Cancel(); await connect;
        Check(!panel.IsConnecting && panel.StageText.Text.Contains("отменено", StringComparison.Ordinal) && panel.AreInputsEnabled, "cancel restores form");
        gate = new(); panel.ConnectAsync = (_, _, _, token) => gate.Task.WaitAsync(token);
        connect = panel.SubmitAsync();
        Check(panel.CancelConnect.IsEnabled, "cancel button is usable on a later attempt");
        panel.Cancel(); await connect;
        panel.ConnectAsync = async (_, _, progress, token) => { progress.Report("Подключаемся к RAS…"); await Task.Delay(Timeout.Infinite, token); return ""; };
        connect = panel.SubmitAsync(); await Task.Delay(30);
        var output = Path.Combine(root, "artifacts", "ui"); Directory.CreateDirectory(output);
        panel.Cancel(); await connect;
        panel.Configure(windowsSettings); panel.SetExpanded(true);
        panel.WindowsAccount.Text = @"DOMAIN\user";
        Render(main, Path.Combine(output, "connection-windows-dark.png"), 1440, 1000);
        panel.Configure(settings);
        Render(main, Path.Combine(output, "connection-dark.png"), 1440, 1000);
        panel.Cancel(); await connect;

        var connectionEditor = main.OpenCurrentServerEditor();
        await AuthUiChecks.RunAsync(main, root, rac, Check, Render);
        await ConnectionTabsUiChecks.RunAsync(main, root, rac, Check);
        panel.Configure(settings);
        main.Dialogs.Children.OfType<ServerConnectionDialog>().Single().Close(); await connectionEditor;

        var editor = new FormDialog(main, "Параметры профиля");
        var opened = editor.ShowAsync();
        Check(main.Dialogs.Depth == 1 && Application.Current.Windows.Count == windows, "editor is embedded without another OS window");
        var confirm = new FormDialog(main, "Подтвердить изменение", "Применить") { Height = 300 };
        var nested = confirm.ShowAsync();
        Check(main.Dialogs.Depth == 2 && !editor.IsEnabled, "confirmation stacks over editor");
        confirm.Close();
        Check(!await nested && main.Dialogs.Depth == 1 && editor.IsEnabled, "dismiss nested confirmation restores editor");
        editor.IsBusy = true; editor.Close();
        Check(!opened.IsCompleted && main.Dialogs.HasBusyDialog, "busy editor refuses to close");
        main.Close();
        Check(Application.Current.Windows.Cast<Window>().Contains(main) && !opened.IsCompleted, "main window refuses close while card writes");
        editor.IsBusy = false; editor.Close(true);
        Check(await opened && main.Dialogs.Depth == 0, "completed editor closes without losing workspace");
        var saved = new TaskCompletionSource();
        var properties = new EditorDialog(main, "Проверка записи", [new OptionSpec("name", "<name>", "required")], null, "name", _ => saved.Task);
        var editing = properties.ShowAsync();
        var field = (TextBox)properties.Form.FieldInput("name");
        Check(field.ToolTip?.ToString()?.Contains("required",StringComparison.Ordinal) == true, "field help remains available as a tooltip without an extra row");
        field.Text = "Example";
        properties.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(properties.IsBusy && properties.IsLoading && !properties.BodyScroll.IsEnabled, "saving editor freezes fields until completion");
        saved.SetResult(); await editing;

        main.BeginNewServer(false); connectionEditor = main.OpenCurrentServerEditor();
        await FileDialogChecks.RunAsync(main, root, Check);
        main.Dialogs.Children.OfType<ServerConnectionDialog>().Single().Close(); await connectionEditor;

        panel.SetExpanded(false); App.SetTheme("Light");
        var text = new TextDialog(main, "Возможности выбранной версии", "cluster list\nprofile update\nprofile acl directory update");
        var shown = text.ShowAsync();
        Render(main, Path.Combine(output, "dialog-light.png"), 1440, 1000);
        text.Close(); await shown;
        App.SetTheme("Dark"); panel.SetExpanded(true);
        Render(main, Path.Combine(output, "connection-error-dark.png"), 1100, 760);
        Check(Application.Current.Windows.Count == windows, "all tested flows use one OS window");
        main.Notification.Visibility = Visibility.Collapsed;
        var fixture = new ConsoleFixture(); main.InstallWorkspace(fixture.Service(root), fixture.Clusters);
        panel = main.ConnectionPane;
        panel.Summary.Text = "127.0.0.1:2545"; panel.Submit.Content = "Подключить";
        panel.SetExpanded(false); main.ConnectionBadge.Text = "●  Тестовый контур"; main.PlatformMetric.Text = "RAC 8.3.27";
        var treeRoot = (TreeViewItem)main.Navigation.Items[0]; var agentNode = (TreeViewItem)treeRoot.Items[0]; var clusterFolder = (TreeViewItem)agentNode.Items[0];
        Check(ConsolePresentation.HeaderText(treeRoot) == "Центральные серверы 1С" && ConsolePresentation.HeaderText(clusterFolder) == "Кластеры", "central server and cluster hierarchy follows the console");
        var clusterNode = (TreeViewItem)clusterFolder.Items[0];
        async Task Idle() => await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        clusterNode.IsExpanded = true; clusterNode.IsSelected = true; await Idle();
        Check(main.Records.Items.Count == RasConsole.Core.Rac.Sections.ClusterSections.Length && main.ProfileActionsMenu.Visibility == Visibility.Collapsed, "cluster opens section overview without profile JSON actions");
        async Task SelectSection(string mode)
        {
            var title = RasConsole.Core.Rac.Sections.ClusterSections.Single(s => s.Mode == mode).Title;
            var node = clusterNode.Items.OfType<TreeViewItem>().First(n => ConsolePresentation.HeaderText(n) == title);
            node.IsExpanded = true; node.IsSelected = true; await Idle();
        }
        await SelectSection("infobase");
        Check(main.Records.Columns[0].SortMemberPath == "name" && main.Records.Items.Count == 2, "infobase table puts names before identifiers");
        Check(!main.ImportButton.IsEnabled && main.ProfileActionsMenu.Visibility == Visibility.Collapsed, "infobase view has no JSON transfer actions");
        foreach (var theme in new[] { "Light", "Dark" })
        {
            App.SetTheme(theme);
            double Luminance(Color color)
            {
                double Linear(byte value) { var s = value / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
                return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
            }
            double Ratio(string foreground, string background)
            {
                var a = Luminance(((SolidColorBrush)main.FindResource(foreground)).Color); var b = Luminance(((SolidColorBrush)main.FindResource(background)).Color);
                return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
            }
            Check(Ratio("Ink", "Surface") >= 4.5 && Ratio("Muted", "Surface") >= 4.5 && Ratio("Muted", "Surface2") >= 4.5 && Ratio("PrimaryInk", "PrimaryFill") >= 4.5, "text and action contrast " + theme);
            Check(Ratio("ControlBorder", "Surface2") >= 3 && Ratio("Accent", "Surface2") >= 3, "input boundary and focus contrast " + theme);
        }
        main.Search.Text = "Бухгалтерия";
        Check(main.Records.Items.Count == 1 && main.CountMetric.Text == "1 / 2", "search shows the matching count");
        main.ClearSearchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(main.Records.Items.Count == 2 && main.Search.Text.Length == 0, "clear search restores the complete list");
        foreach (var size in new[] { (1100, 760), (1440, 900), (1920, 1080) })
            foreach (var theme in new[] { "Light", "Dark" })
            {
                App.SetTheme(theme); Render(main, Path.Combine(output, $"console-{theme.ToLowerInvariant()}-{size.Item1}.png"), size.Item1, size.Item2);
                Check(main.CreateButton.ActualHeight >= 32 && main.CreateButton.ActualWidth >= 32, "icon commands retain usable pointer targets " + theme + " " + size.Item1);
                Check(main.Records.ActualHeight > size.Item2 * 0.72 && panel.ActualHeight <= 48, "table dominates with a single collapsed connection bar " + theme + " " + size.Item1);
            }
        await SelectSection("session"); main.Records.SelectedIndex = 0;
        Render(main, Path.Combine(output, "console-dark-200pct.png"), 928, 620, 192);
        Check(main.Search.TranslatePoint(new Point(main.Search.ActualWidth, 0), (UIElement)main.Content).X <= 928, "toolbar remains inside a short high-DPI workspace");
        Check(main.DeleteButton.Content.ToString() == "Завершить" && main.ProfileActionsMenu.Visibility == Visibility.Collapsed, "session actions are explicit and profile-independent");
        await SelectSection("profile"); main.Records.SelectedIndex = 0;
        Check(main.ExportButton.IsEnabled && main.ImportButton.IsEnabled && main.ProfileActionsMenu.Visibility == Visibility.Visible, "JSON transfer is scoped to profile context");
        main.EditButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        var profileEditor = main.Dialogs.Children.OfType<FormDialog>().Single();
        App.SetTheme("Dark");
        Render(main, Path.Combine(output, "properties-quiet-dark.png"), 1440, 900);
        App.SetTheme("Light");
        Render(main, Path.Combine(output, "properties-quiet-light.png"), 1440, 900);
        Check(profileEditor.Body.Children.OfType<Expander>().Any(e => e.Header.ToString()!.Contains("JSON", StringComparison.Ordinal)), "profile properties contain secondary JSON transfer");
        profileEditor.Close(); await Idle();
        await MenuUiChecks.RunAsync(main, root, Check);
        Check(Application.Current.Windows.Count == windows, "console navigation creates no extra windows");
        await OperatorUiChecks.RunAsync(main, root, rac, Check);
        await ServerProfileUiChecks.RunAsync(root, rac, Check);
        await InfobaseAuthUiChecks.RunAsync(root, Check);
        await ServerManagementUiChecks.RunAsync(root, rac, Check);
        App.SetTheme("Dark");
        if (native)
        {
            main.BeginNewServer(false); panel = main.ConnectionPane;
            panel.ServerName.Text = "Native RAS UI";
            panel.Configure(new ConnectionSettings
            {
                RacPath = rac,
                RasPath = Path.Combine(Path.GetDirectoryName(rac)!, "ras.exe"),
                Endpoint = "127.0.0.1:2546",
                AgentEndpoint = "127.0.0.1:2540"
            });
            panel.LaunchRas.IsChecked = true;
            panel.SetExpanded(true);
            await panel.SubmitAsync();
            Console.WriteLine("Native connection: " + panel.StageText.Text + " / " + panel.DetailText.Text);
            Check(panel.StageText.Text.StartsWith("Подключено", StringComparison.Ordinal) && panel.IsExpanded, "native connection starts owned RAS and leaves panel open");
            await panel.SubmitAsync();
            Check(panel.StageText.Text.StartsWith("Подключено", StringComparison.Ordinal) && Application.Current.Windows.Count == windows, "native reconnect reuses owned RAS without extra windows");
            main.Notification.Visibility = Visibility.Collapsed;
            Render(main, Path.Combine(output, "connection-native-dark.png"), 1440, 1000);
            await NativeJsonUiChecks.RunAsync(main, root, rac, Check);
            await NativeOperatorUiChecks.RunAsync(main, root, rac, Check);
            await NativeServerConnectionChecks.RunAsync(root, rac, Check);
            panel.Configure(new ConnectionSettings { UseWindowsAuthentication = true, AgentEndpoint = "127.0.0.1:2540" });
            await panel.SubmitAsync();
            Check(panel.StageText.Text.StartsWith("Подключено", StringComparison.Ordinal) && panel.DetailText.Text.Contains("Windows", StringComparison.Ordinal), "native COM default access connects in the same inline panel");
            Check(main.PlatformMetric.Text.StartsWith("COM", StringComparison.Ordinal) && Application.Current.Windows.Count == windows, "native COM profile fault leaves the console alive without extra windows");
        }
        await File.WriteAllTextAsync(Path.Combine(root, "artifacts", "test-results", "ui.json"), JsonSerializer.Serialize(new { Count = checks.Count, Checks = checks }, new JsonSerializerOptions { WriteIndented = true }));
        main.Close(); Console.WriteLine("PASS " + checks.Count + " UI checks");
    }

    internal static void Render(MainWindow main, string path, int width, int height, int dpi = 96)
    {
        main.MinWidth = Math.Min(main.MinWidth, width); main.MinHeight = Math.Min(main.MinHeight, height);
        main.Width = width; main.Height = height; main.UpdateLayout();
        var visual = (FrameworkElement)main.Content;
        visual.Measure(new Size(width, height)); visual.Arrange(new Rect(0, 0, width, height)); visual.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width * dpi / 96, height * dpi / 96, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path); png.Save(stream);
    }
}


