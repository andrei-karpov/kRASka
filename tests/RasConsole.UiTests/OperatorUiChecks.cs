using System.Data;
using System.IO;
using System.Reflection;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Rac;
using RasConsole.Core.Platform;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class OperatorUiChecks
{
    public static async Task RunAsync(MainWindow main, string root, string rac, Action<bool, string> check)
    {
        object? Field(string name) => typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main);
        void Call(string name) => typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, [main, new RoutedEventArgs()]);
        async Task Idle() { await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); for (var i = 0; i < 100 && (bool)Field("refreshing")!; i++) await Task.Delay(20); }
        var fixture = new ConsoleFixture(); var service = fixture.Service(root); main.InstallWorkspace(service, fixture.Clusters); await Idle();
        var output = Path.Combine(root, "artifacts", "ui");
        TreeViewItem Agent(string endpoint) => ((TreeViewItem)main.Navigation.Items[0]).Items.OfType<TreeViewItem>().Single(n => n.ToolTip!.ToString()!.Contains(endpoint, StringComparison.Ordinal));
        TreeViewItem Cluster(string endpoint) => (TreeViewItem)((TreeViewItem)Agent(endpoint).Items[0]).Items[0];
        async Task Select(string endpoint, string mode)
        {
            var cluster = Cluster(endpoint); cluster.IsExpanded = true;
            var node = cluster.Items.OfType<TreeViewItem>().Single(n => ConsolePresentation.HeaderText(n) == Sections.ClusterSections.Single(s => s.Mode == mode).Title);
            node.IsExpanded = true; node.IsSelected = true; await Idle();
        }
        await Select(service.Settings.Endpoint, "session");
        main.Records.SelectedIndex = 0; var view = (DataView)main.Records.ItemsSource; view.Sort = "[session-id] DESC";
        var selected = ((DataRowView)main.Records.SelectedItem)["session"].ToString();
        main.RefreshButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        check(((DataRowView)main.Records.SelectedItem)["session"].ToString() == selected && ((DataView)main.Records.ItemsSource).Sort == "[session-id] DESC" && Cluster(service.Settings.Endpoint).IsExpanded, "refresh preserves selection numeric sort and expanded cluster");
        check(((DataView)main.Records.ItemsSource).Table!.Columns["session-id"]!.DataType == typeof(decimal) && ((DataView)main.Records.ItemsSource).Table!.Columns["started-at"]!.DataType == typeof(DateTime), "session grid uses numeric and date values without changing raw records");
        main.Records.SelectAll();
        check(!main.EditButton.IsEnabled && main.DeleteButton.IsEnabled && main.DeleteButton.Content.ToString() == "Завершить (2)", "multiple sessions expose one explicit batch action and disable arbitrary editing");
        main.DeleteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        var dialog = main.Dialogs.Children.OfType<FormDialog>().Single();
        check(dialog.Body.Children.OfType<TextBlock>().Any(t => t.Text.Contains("Выбрано: 2", StringComparison.Ordinal)) && dialog.Body.Children.OfType<TextBox>().Single().Text.Contains("51111111", StringComparison.Ordinal), "batch confirmation lists server count and exact selected identifiers");
        foreach (var theme in new[] { "Dark", "Light" }) { App.SetTheme(theme); Program.Render(main, Path.Combine(output, "operator-batch-" + theme.ToLowerInvariant() + ".png"), 1100, 760); }
        dialog.Close(); await Idle();
        main.FilterButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle(); dialog = main.Dialogs.Children.OfType<FormDialog>().Single();
        foreach (var theme in new[] { "Dark", "Light" }) { App.SetTheme(theme); Program.Render(main, Path.Combine(output, "operator-filter-" + theme.ToLowerInvariant() + ".png"), 1000, 760); }
        dialog.Body.Children.OfType<TextBox>().ElementAt(1).Text = "Бухгалтер"; dialog.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        check(main.Records.Items.Count == 1 && main.Records.SelectedItems.Count == 0 && main.CountMetric.Text == "1 / 2", "session filters update counts and clear hidden selections");
        main.FilterButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle(); dialog = main.Dialogs.Children.OfType<FormDialog>().Single(); dialog.Actions.Children.OfType<Button>().Single(b => b.Content?.ToString() == "Сбросить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        check(main.Records.Items.Count == 2, "resetting session filters restores every row");
        main.Records.SelectedIndex = 0; main.Search.Text = "Бухгалтер"; check(main.Records.SelectedItems.Count == 0, "search cannot leave a hidden destructive selection"); main.Search.Clear();
        main.Records.SelectedIndex = 0;
        var picker = main.FileDialogs; var file = Path.Combine(root, "artifacts", "test-results", "operator", "selected.jsonl");
        main.FileDialogs = new TestFileDialogs(_ => file);
        try
        {
            main.ExportTableMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Idle(); dialog = main.Dialogs.Children.OfType<FormDialog>().Single();
            dialog.Body.Children.OfType<ComboBox>().Last().SelectedItem = "JSONL"; dialog.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            var lines = await File.ReadAllLinesAsync(file); check(lines.Length == 1 && JsonSerializer.Deserialize<RacRecord>(lines[0])!.ContainsKey("session"), "table export respects selected scope and uses raw identifiers");
        }
        finally { main.FileDialogs = picker; }
        var settings = service.Settings.Clone(); settings.Endpoint = "fixture-second:1545"; settings.ClusterUser = "another-user";
        var second = new AdministrationService(fixture, service.Capabilities, settings); main.InstallWorkspace(second, fixture.Clusters, true); await Idle();
        check(((TreeViewItem)main.Navigation.Items[0]).Items.Count == 2, "adding a connection keeps both server branches");
        await Select(service.Settings.Endpoint, "session"); check(ReferenceEquals(Field("admin"), service) && main.ConnectionPane.CaptureSettings().Endpoint == service.Settings.Endpoint, "selecting first server restores its isolated service and connection form");
        await Select(settings.Endpoint, "session"); check(ReferenceEquals(Field("admin"), second) && main.ConnectionPane.CaptureSettings().ClusterUser == "another-user", "selecting second server restores its own credentials context");
        Call("Disconnect_Click"); await Idle(); check(((TreeViewItem)main.Navigation.Items[0]).Items.Count == 1 && ReferenceEquals(Field("admin"), service), "disconnecting one server preserves the remaining active server");
        var sameAddress = service.Settings.Clone(); sameAddress.ClusterUser = "same-address-other-account";
        var alias = new AdministrationService(fixture, service.Capabilities, sameAddress); main.InstallWorkspace(alias, fixture.Clusters, true); await Idle();
        var overview = (TreeViewItem)main.Navigation.Items[0]; overview.IsSelected = true; await Idle(); main.Records.SelectedIndex = 0; ((TreeViewItem)typeof(MainWindow).GetMethod("SelectedChild", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, null)!).IsSelected = true; await Idle();
        check(ReferenceEquals(Field("admin"), service), "server overview distinguishes identical addresses with different credentials");
        overview.IsSelected = true; await Idle(); main.Records.SelectedIndex = 1; ((TreeViewItem)typeof(MainWindow).GetMethod("SelectedChild", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, null)!).IsSelected = true; await Idle();
        check(ReferenceEquals(Field("admin"), alias), "second identical address opens its own branch rather than the first match"); Call("Disconnect_Click"); await Idle();
        var preferences = (OperatorPreferences)Field("preferences")!;
        var interval = preferences.AutoRefreshSeconds; preferences.AutoRefreshSeconds = 5;
        typeof(MainWindow).GetField("nextRefresh", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, DateTime.MinValue);
        var beforeAuto = (int)Field("generation")!; await Task.Delay(1500);
        check((int)Field("generation")! > beforeAuto, "enabled auto refresh rereads the open view");
        var pause = new FormDialog(main, "Редактирование"); var paused = pause.ShowAsync();
        typeof(MainWindow).GetField("nextRefresh", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, DateTime.MinValue); var pausedGeneration = (int)Field("generation")!; await Task.Delay(1300);
        check((int)Field("generation")! == pausedGeneration, "auto refresh pauses while a card is open"); preferences.AutoRefreshSeconds = interval; pause.Close(); await paused;
        await Select(service.Settings.Endpoint, "session");
        main.CleanupMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Idle(); dialog = main.Dialogs.Children.OfType<FormDialog>().Single();
        check(dialog.Body.Children.OfType<CheckBox>().First().IsChecked == true && dialog.Submit.Content.ToString() == "Проверить" && Field("scheduledCleanup") is null, "cleanup starts in Dry-Run with scheduling unarmed");
        var scheduleExpander = dialog.Body.Children.OfType<Expander>().Single(e => e.Header.ToString()!.StartsWith("Расписание", StringComparison.Ordinal));
        var scheduleCheck = ((StackPanel)scheduleExpander.Content).Children.OfType<CheckBox>().Single(); scheduleCheck.IsChecked = true;
        check(dialog.Submit.Content.ToString() == "Включить Dry-Run" && scheduleExpander.Header.ToString()!.Contains("подтверждения", StringComparison.Ordinal), "cleanup schedule label makes the pending mode explicit"); scheduleCheck.IsChecked = false;
        foreach (var theme in new[] { "Dark", "Light" }) { App.SetTheme(theme); Program.Render(main, Path.Combine(output, "operator-cleanup-" + theme.ToLowerInvariant() + ".png"), 1100, 760); }
        scheduleCheck.IsChecked = true; dialog.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        check(main.Dialogs.Depth == 2, "arming a cleanup schedule requires its own confirmation");
        main.Dialogs.Children.OfType<FormDialog>().Last().Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        var armed = Field("scheduledCleanup")!; check(armed is not null && main.Dialogs.Depth == 0, "confirmed Dry-Run schedule is armed for the selected connection");
        armed!.GetType().GetProperty("NextRun")!.SetValue(armed, DateTime.Now.AddSeconds(-1)); await Task.Delay(1500);
        check(((OperationJournal)Field("journal")!).Snapshot().Any(entry => entry.Command == "Очистка по расписанию" && entry.Outcome == "Проверка") && Field("scheduledCleanup") is not null, "scheduled Dry-Run runs locally and records its result without a write");
        main.CleanupMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Idle(); dialog = main.Dialogs.Children.OfType<FormDialog>().Single();
        dialog.Body.Children.OfType<Button>().Single(b => b.Content?.ToString()?.StartsWith("Остановить расписание", StringComparison.Ordinal) == true).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        check(Field("scheduledCleanup") is null, "cleanup schedule can be explicitly stopped");
        await ((OperationJournal)Field("journal")!).AppendAsync(new(DateTimeOffset.Now, "test", "session list", "Успешно", 12, "rac session list", "2 записи"));
        Call("Journal_Click"); await Idle(); check(main.JournalPanel.Visibility == Visibility.Visible && main.JournalRecords.Items.Count > 0, "operation journal opens as a workspace panel");
        main.JournalRecords.SelectedIndex = 0;
        main.JournalRecords.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); await Idle();
        check(main.Dialogs.Children.OfType<TextDialog>().Any(), "journal details are accessible with Enter"); main.Dialogs.Children.OfType<TextDialog>().Single().Close(); await Idle();
        main.Notification.Visibility = Visibility.Collapsed;
        foreach (var size in new[] { 1000, 1100, 1440 }) foreach (var theme in new[] { "Dark", "Light" })
        { App.SetTheme(theme); Program.Render(main, Path.Combine(output, $"operator-journal-{theme.ToLowerInvariant()}-{size}.png"), size, 760); check(main.Search.TranslatePoint(new Point(main.Search.ActualWidth, 0), (UIElement)main.Content).X <= size, "operator toolbar fits " + theme + " " + size); }
        main.TreeColumn.Width = new GridLength(600); Program.Render(main, Path.Combine(output, "operator-wide-tree-1000.png"), 1000, 760);
        check(main.Records.ActualWidth >= 560 && main.TreeColumn.ActualWidth < 600 && main.Search.TranslatePoint(new Point(main.Search.ActualWidth, 0), (UIElement)main.Content).X <= 1000, "restored wide tree shrinks to preserve the right workspace"); main.TreeColumn.Width = new GridLength(320);
        Call("Journal_Click");
        var failing = new FailureTransport(fixture); var failService = new AdministrationService(failing, service.Capabilities, service.Settings); main.InstallWorkspace(failService, fixture.Clusters); await Idle(); await Select(service.Settings.Endpoint, "session");
        failing.Fail = true; main.RefreshButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        check(main.Records.Items.Count == 2 && main.Status.Text.Contains("прежние данные", StringComparison.Ordinal), "failed refresh keeps the last successful data visible");
        App.SetTheme("Dark"); Program.Render(main, Path.Combine(output, "operator-refresh-error-dark.png"), 1100, 760);
        await Select(service.Settings.Endpoint, "infobase"); check(main.Records.Items.Count == 0 && !main.DeleteButton.IsEnabled && !main.EditButton.IsEnabled, "failed navigation clears rows from the previous context before enabling actions");
        failing.Fail = false; main.Notification.Visibility = Visibility.Collapsed;
        main.InstallWorkspace(service, fixture.Clusters); await Idle(); App.SetTheme("Dark");
        var culture = CultureInfo.CurrentCulture; Dictionary<string, string>? previewValues = null, savedValues = null;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            var editor = new EditorDialog(main, "Предпросмотр", [new("name", "<name>", "required"), new("timeout", "<seconds>", "required"), new("pwd", "<password>", "")], null, "name", values => { savedValues = values; return Task.CompletedTask; }, preview: values => { previewValues = values; return CommandTools.Preview(service.Settings, ["test", "update"], values); }, variables: new Dictionary<string, string> { ["base"] = "TestBase" });
            var opened = editor.ShowAsync(); var inputs = editor.Body.Children.OfType<StackPanel>().ToArray(); inputs[0].Children.OfType<TextBox>().Single().Text = "${base}"; inputs[1].Children.OfType<TextBox>().Single().Text = "1,5";
            inputs[2].Children.OfType<DockPanel>().Single().Children.OfType<CheckBox>().Single().IsChecked = true; inputs[2].Children.OfType<PasswordBox>().Single().Password = "${base}";
            var previewPanel = (StackPanel)editor.Body.Children.OfType<Expander>().Single().Content; previewPanel.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(previewValues?.GetValueOrDefault("timeout") == "1.5" && previewValues.GetValueOrDefault("name") == "TestBase" && !previewPanel.Children.OfType<TextBox>().Single().Text.Contains("${base}", StringComparison.Ordinal), "preview expands variables normalizes decimal input and masks the literal password");
            editor.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await opened;
            check(savedValues is not null && previewValues is not null && savedValues.OrderBy(v => v.Key).SequenceEqual(previewValues.OrderBy(v => v.Key)) && savedValues["pwd"] == "${base}", "preview and save share exactly the same validated values without expanding passwords");
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }
    private sealed class FailureTransport(IRacTransport inner) : IRacTransport
    {
        public bool Fail { get; set; }
        public Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default) => Fail ? throw new IOException("Тест: сервер недоступен") : inner.ExecuteAsync(command, options, cancellationToken);
    }
}

