using System.Collections.ObjectModel;
using Avalonia.Data.Converters;
using System.Text.Json;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Profiles;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

internal sealed class Nav(string caption, string serverId = "", SectionSpec? section = null, AdminContext? context = null, RacRecord? record = null) : System.ComponentModel.INotifyPropertyChanged
{
    private string captionValue = caption;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public string Caption { get => captionValue; set { captionValue = value; PropertyChanged?.Invoke(this, new(nameof(Caption))); } }
    public string ServerId { get; } = serverId;
    public SectionSpec? Section { get; } = section;
    public AdminContext Context { get; } = context ?? new();
    public RacRecord? Record { get; } = record;
    public InfobaseStatus? Restrictions { get; } = section == Sections.Infobases && record is not null ? new() : null;
    public ObservableCollection<Nav> Children { get; } = [];
    public override string ToString() => Caption;
}
internal sealed record Runtime(AdministrationService Service, RasHost Host);

public sealed partial class MainWindow : Window
{
    private readonly string directory;
    private readonly string preferencesFile;
    private readonly OperatorPreferences preferences;
    private readonly CredentialVault vault;
    private readonly OperationJournal journal;
    private readonly Dictionary<string, Runtime> connections = [];
    private readonly Dictionary<string, CancellationTokenSource> attempts = [];
    private readonly Dictionary<string, RasHost> pendingHosts = [];
    private readonly Dictionary<string, Control> connectionCards = [];
    private readonly ObservableCollection<Nav> roots = [];
    private readonly TreeView tree = new() { MinWidth = 220 };
    private readonly DataGrid grid = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Extended, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal };
    private readonly TextBlock heading = Ui.Text("Серверы");
    private readonly TextBlock status = Ui.Text("Не подключено", true);
    private readonly TextBox search = Ui.Input();
    private readonly Grid overlay = new() { IsVisible = false, Background = new SolidColorBrush(Color.FromArgb(155, 0, 0, 0)) };
    private readonly Grid workspace = new() { RowDefinitions = new("48,*,28"), ColumnDefinitions = new("300,5,*") };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly string[] arguments;
    private readonly Button create, edit, remove, copy, connect, exportJson, importJson;
    private Nav? current;
    private IReadOnlyList<RacRecord> records = [];
    private string[] columns = [];
    private CancellationTokenSource? reading;
    private SessionCriteria sessionFilter = new();
    private bool writing, refreshing, closing;
    private DateTime nextRefresh = DateTime.Now;
    private (string Server, AdminContext Context, SessionCriteria Criteria, bool DryRun, int Minutes, TimeSpan? Daily, DateTime Next)? schedule;
    public MainWindow(string[] args)
    {
        arguments = args;
        var stateIndex = Array.IndexOf(args, "--state"); directory = stateIndex >= 0 && stateIndex + 1 < args.Length ? Path.GetFullPath(args[stateIndex + 1]) : AppContext.BaseDirectory;
        Directory.CreateDirectory(directory); preferencesFile = Path.Combine(directory, "workspace.json");
        preferences = OperatorPreferences.Load(preferencesFile); vault = new(preferences); journal = new(Path.Combine(directory, "logs"));
        Title = "kRASka · 1.12.0"; Width = 1440; Height = 900; MinWidth = 1000; MinHeight = 620; FontSize = 13;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://kRASka.Linux/Assets/kraska-logo.png")));
        Application.Current!.RequestedThemeVariant = ReadTheme() == "Light" ? ThemeVariant.Light : ThemeVariant.Dark;
        void Paint() { var light = ActualThemeVariant == ThemeVariant.Light; Background = new SolidColorBrush(Color.Parse(light ? "#F3F6FB" : "#111319")); Foreground = new SolidColorBrush(Color.Parse(light ? "#152039" : "#F1F3F8")); grid.Background = new SolidColorBrush(Color.Parse(light ? "#FFFFFF" : "#191C24")); tree.Background = Background; foreach (var card in overlay.Children.OfType<Border>()) PaintCard(card); }
        ActualThemeVariantChanged += (_, _) => Paint(); Paint();
        var shell = new Grid(); Content = shell; shell.Children.Add(workspace); shell.Children.Add(overlay);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new(16, 0), VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://kRASka.Linux/Assets/kraska-logo.png"))), Width = 24, Height = 24 }); brand.Children.Add(new TextBlock { Text = "kRASka", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        brand.Children.Add(Ui.Button("＋", async () => await ServerEditor(null))); workspace.Children.Add(brand);
        var actions = new Grid { ColumnDefinitions = new("*,Auto,180"), Margin = new(12, 0), VerticalAlignment = VerticalAlignment.Center }; var buttons = new StackPanel { Orientation = Orientation.Horizontal }; Grid.SetColumn(buttons, 1); actions.Children.Add(buttons);
        heading.FontSize = 16; heading.FontWeight = FontWeight.SemiBold; heading.TextWrapping = TextWrapping.NoWrap; heading.TextTrimming = TextTrimming.CharacterEllipsis; heading.Margin = new(0, 0, 16, 0); actions.Children.Add(heading);
        create = Action("＋", "Создать / добавить сервер", async () => { if (IsServerView) await ServerEditor(null); else await EditRecord(true); });
        edit = Action("✎", "Свойства", async () => { if (IsServerView) await ServerEditor(SelectedServer()); else await EditRecord(false); });
        copy = Action("⎘", "Копировать сервер", async () => { if (SelectedServer() is { } source) await ServerEditor(source, true); });
        connect = Action("↔", "Подключить / отключить сервер", async () => await ConnectSelected());
        remove = Action("×", "Удалить / завершить", async () => { if (IsServerView) await DeleteServer(); else await DeleteRecords(); });
        buttons.Children.Add(create); buttons.Children.Add(edit); buttons.Children.Add(copy); buttons.Children.Add(connect); buttons.Children.Add(remove); buttons.Children.Add(Action("↻", "Обновить (F5)", Refresh));
        exportJson = Action("⇧", "Сохранить профиль в JSON", ExportProfile); importJson = Action("⇩", "Загрузить профиль из JSON", ImportProfile);
        buttons.Children.Add(exportJson); buttons.Children.Add(importJson); buttons.Children.Add(Action("⋯", "Дополнительные действия", Tools));
        search.Watermark = "Поиск…"; search.Margin = new(12, 0, 0, 0); search.TextChanged += (_, _) => BindRecords(); Grid.SetColumn(search, 2); actions.Children.Add(search);
        Grid.SetColumn(actions, 2); workspace.Children.Add(actions);
        ScrollViewer.SetHorizontalScrollBarVisibility(tree, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        tree.ItemsSource = roots; tree.ItemTemplate = new FuncTreeDataTemplate<Nav>((node, _) => TreeHeader(node!), node => node.Children);
        overlay.SizeChanged += (_, _) => ResizeCards();
        var expand = new Style(x => x.OfType<TreeViewItem>()); expand.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty, true)); tree.Styles.Add(expand);
        tree.SelectionChanged += async (_, _) => { if (tree.SelectedItem is Nav node) { reading?.Cancel(); current = node; records = []; grid.SelectedItems.Clear(); heading.Text = node.Caption; search.Text = ""; BindRecords(); await Refresh(); } };
        Grid.SetRow(tree, 1); workspace.Children.Add(tree);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, HorizontalAlignment = HorizontalAlignment.Stretch, Background = new SolidColorBrush(Color.FromArgb(30, 128, 128, 128)) }; Grid.SetColumn(splitter, 1); Grid.SetRowSpan(splitter, 2); workspace.Children.Add(splitter);
        Grid.SetRow(grid, 1); Grid.SetColumn(grid, 2); workspace.Children.Add(grid);
        grid.SelectionChanged += (_, _) => UpdateButtons(); grid.DoubleTapped += async (_, _) => { if (Selected() is { } row && current?.Children.FirstOrDefault(n => n.Record?.Get(current.Section!.Key) == row.Get(current!.Section!.Key)) is { } child) tree.SelectedItem = child; else if (IsServerView) await ServerEditor(SelectedServer()); else await EditRecord(false); };
        status.Margin = new(12, 0); Grid.SetRow(status, 2); Grid.SetColumnSpan(status, 3); workspace.Children.Add(status);
        KeyDown += async (_, e) => { if (e.Key == Key.F5 && !overlay.IsVisible) { e.Handled = true; await Refresh(); } else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control && !overlay.IsVisible) { e.Handled = true; search.Focus(); } else if (e.Key == Key.Escape && overlay.IsVisible && !writing) HideCard(); };
        Closing += (_, e) => { if (writing) { e.Cancel = true; status.Text = "Дождитесь окончания записи."; return; } closing = true; reading?.Cancel(); foreach (var attempt in attempts.Values) attempt.Cancel(); foreach (var host in connections.Values.Select(c => c.Host).Concat(pendingHosts.Values).Distinct()) host.Dispose(); timer.Stop(); vault.Dispose(); SavePreferences().GetAwaiter().GetResult(); };
        Opened += async (_, _) => { var warnings = await vault.RestoreAsync(); if (warnings.Count > 0) status.Text = string.Join(" ", warnings.Distinct()); ServerTree(); await RunStartupMode(); };
        timer.Tick += async (_, _) => { if (writing || refreshing || overlay.IsVisible || closing) return; if (schedule is { } rule && DateTime.Now >= rule.Next) await RunSchedule(); if (preferences.AutoRefreshSeconds > 0 && DateTime.Now >= nextRefresh) await Refresh(); }; timer.Start();
    }
    private Button Action(string symbol, string tooltip, Func<Task> click)
    { var button = Ui.Button(symbol, async () => { try { await click(); } catch (Exception ex) { status.Text = ex.Message; } }); button.Width = 32; button.Margin = new(0, 0, 4, 0); ToolTip.SetTip(button, tooltip); Avalonia.Automation.AutomationProperties.SetName(button, tooltip); return button; }
    private string ReadTheme() { try { var file = Path.Combine(directory, "settings.json"); return File.Exists(file) ? JsonSerializer.Deserialize<ConnectionSettings>(File.ReadAllText(file))?.Theme ?? "Dark" : "Dark"; } catch (JsonException) { return "Dark"; } }
    private bool IsServerView => current?.Section is null;
    private bool ShowingCounterValues => current?.Section == Sections.Counters && current.Record is not null && Service?.Capabilities.Supports(Sections.CounterValues.ListCommand) == true;
    private string GridRowKey(RacRecord row) => ShowingCounterValues ? row.Get("object") is { Length: > 0 } key ? key : JsonSerializer.Serialize(row) : row.Get(current?.Section?.Key ?? "server-id");
    private AdministrationService? Service => current is null ? null : connections.GetValueOrDefault(current.ServerId)?.Service;
    private RacRecord? Selected() => current?.Record ?? grid.SelectedItem as RacRecord;
    private ConnectionBookmark? SelectedServer()
    { var id = current?.ServerId; if (string.IsNullOrEmpty(id)) id = Selected()?.Get("server-id"); return preferences.Connections.FirstOrDefault(c => c.Id == id); }
    private readonly SemaphoreSlim preferencesLock = new(1);
    private async Task SavePreferences() { await preferencesLock.WaitAsync().ConfigureAwait(false); try { await preferences.SaveAsync(preferencesFile).ConfigureAwait(false); } finally { preferencesLock.Release(); } }
    private void ServerTree()
    {
        var root = roots.FirstOrDefault(); if (root is null) { root = new Nav("Центральные серверы 1С"); roots.Add(root); }
        foreach (var removed in root.Children.Where(n => preferences.Connections.All(p => p.Id != n.ServerId)).ToArray()) root.Children.Remove(removed);
        foreach (var server in preferences.Connections)
        {
            var branch = root.Children.FirstOrDefault(n => n.ServerId == server.Id); if (branch is null) { branch = new Nav(server.Name, server.Id); root.Children.Add(branch); }
            branch.Caption = server.Name + (connections.ContainsKey(server.Id) ? " ●" : " ○");
            if (connections.TryGetValue(server.Id, out var runtime))
            {
                if (branch.Children.Count > 0) continue;
                var clusterList = new Nav("Кластеры", server.Id, Sections.Clusters); branch.Children.Add(clusterList);
                if (runtime.Service.Capabilities.Supports(Sections.AgentAdmins.ListCommand)) branch.Children.Add(new("Администраторы агента", server.Id, Sections.AgentAdmins));
            }
            else branch.Children.Clear();
        }
        if (current is null || current.ServerId.Length > 0 && !connections.ContainsKey(current.ServerId) && current.Section is not null || current.ServerId.Length > 0 && preferences.Connections.All(p => p.Id != current.ServerId)) tree.SelectedItem = root;
        else if (IsServerView) { records = preferences.Connections.Where(p => current.ServerId.Length == 0 || p.Id == current.ServerId).Select(p => new RacRecord { ["name"] = p.Name, ["address"] = p.Settings.Endpoint, ["state"] = connections.ContainsKey(p.Id) ? "Подключён" : "Не подключён", ["server-id"] = p.Id }).ToArray(); BindRecords(); }
    }
    private async Task Refresh()
    {
        if (current is null || writing) return; var node = current; reading?.Cancel(); reading = null;
        if (node.Section is null)
        {
            records = preferences.Connections.Where(p => node.ServerId.Length == 0 || p.Id == node.ServerId).Select(p => new RacRecord { ["name"] = p.Name, ["address"] = p.Settings.Endpoint, ["state"] = attempts.ContainsKey(p.Id) ? "Подключение…" : connections.ContainsKey(p.Id) ? "Подключён" : "Не подключён", ["platform"] = connections.GetValueOrDefault(p.Id)?.Service.Capabilities.Version ?? Path.GetFileName(Path.GetDirectoryName(p.Settings.RacPath)) ?? "", ["server-id"] = p.Id }).ToArray(); BindRecords(); return;
        }
        if (Service is not { } service) return; using var source = new CancellationTokenSource(); reading = source; refreshing = true; status.Text = "Чтение: " + node.Caption;
        try
        {
            if (node.Section == Sections.Counters && node.Record is not null && service.Capabilities.Supports(Sections.CounterValues.ListCommand))
            {
                if (service.Transport is ReadCacheTransport counterCache) counterCache.Invalidate();
                var values = await service.ReadCounterValuesAsync(node.Context, node.Record, source.Token);
                if (source.IsCancellationRequested || !ReferenceEquals(current, node)) return;
                records = values; BindRecords(); status.Text = "Потребителей: " + records.Count + " · " + node.Record.DisplayName; return;
            }
            if (node.Record is not null) { node.Restrictions?.BeginRead(); if (node.Restrictions is not null && service.Transport is ReadCacheTransport cache) cache.Invalidate(); var row = await service.ReadAsync(node.Section, node.Context, node.Record, source.Token); if (source.IsCancellationRequested || !ReferenceEquals(current, node)) { if (!ReferenceEquals(current,node)) node.Restrictions?.Unavailable(); return; } node.Restrictions?.Load(row); records = [row]; BindRecords(); status.Text = "Свойства: " + node.Record.DisplayName; return; }
            var rows = await service.ListAsync(node.Section, node.Context, source.Token); if (source.IsCancellationRequested || !ReferenceEquals(current, node)) return;
            if (node.Section.Mode == "session") { var bases = await service.ListAsync(Sections.Infobases, node.Context with { Infobase = null }, source.Token); foreach (var row in rows) row["infobase-name"] = bases.FirstOrDefault(b => b.Get("infobase") == row.Get("infobase"))?.Get("name") ?? row.Get("infobase"); if (source.IsCancellationRequested || !ReferenceEquals(current, node)) return; }
            if (node.Section == Sections.Clusters)
            {
                node.Children.Clear(); foreach (var row in rows) { var context = new AdminContext(Cluster: row.Get("cluster")); var cluster = new Nav(row.DisplayName, node.ServerId, Sections.Clusters, record: row); foreach (var section in Sections.ClusterSections.Append(Sections.Storages).Where(s => service.Capabilities.Supports(s.ListCommand))) cluster.Children.Add(new(section.Title, node.ServerId, section, context)); node.Children.Add(cluster); }
            }
            else if (node.Section == Sections.Infobases && node.Context.Infobase is null)
            { node.Children.Clear(); foreach (var row in rows) { var context = node.Context with { Infobase = row.Get("infobase") }; var database = new Nav(row.DisplayName, node.ServerId, node.Section, context, row); foreach (var section in Sections.ClusterSections.Where(s => s.Mode is "session" or "connection" or "lock" && service.Capabilities.Supports(s.ListCommand))) database.Children.Add(new(section.Title, node.ServerId, section, context)); node.Children.Add(database); } }
            else if (node.Section == Sections.Profiles)
            { node.Children.Clear(); foreach (var row in rows) { var profile = new Nav(row.DisplayName, node.ServerId, node.Section, node.Context with { Profile = row.Get("name") }, row); foreach (var kind in ProfileDocument.Kinds.Where(k => service.Capabilities.Supports(Sections.Acl(k).ListCommand))) profile.Children.Add(new(Sections.Acl(kind).Title, node.ServerId, Sections.Acl(kind), profile.Context)); node.Children.Add(profile); } }
            else if (node.Section == Sections.Servers)
            { node.Children.Clear(); foreach (var row in rows) { var server = new Nav(row.DisplayName, node.ServerId, node.Section, node.Context with { Server = row.Get("server") }, row); foreach (var section in new[] { Sections.Rules, Sections.ServiceSettings }.Where(s => service.Capabilities.Supports(s.ListCommand))) server.Children.Add(new(section.Title, node.ServerId, section, server.Context)); node.Children.Add(server); } }
            else if (node.Section == Sections.Counters)
            { node.Children.Clear(); foreach (var row in rows) node.Children.Add(new(row.DisplayName, node.ServerId, node.Section, node.Context, row)); }
            records = node.Record is null ? rows : [await service.ReadAsync(node.Section, node.Context, node.Record, source.Token)]; BindRecords(); status.Text = "Прочитано: " + records.Count + " · " + service.Capabilities.Version;
        }
        catch (OperationCanceledException) { if (ReferenceEquals(reading,source) || !ReferenceEquals(current,node)) node.Restrictions?.Unavailable(); }
        catch (Exception ex) { node.Restrictions?.Unavailable(); if (ReferenceEquals(current, node)) status.Text = ex.Message; }
        finally { if (ReferenceEquals(reading, source)) { reading = null; refreshing = false; } nextRefresh = DateTime.Now.AddSeconds(Math.Max(1, preferences.AutoRefreshSeconds)); UpdateButtons(); }
    }
    private void BindRecords()
    {
        var filtered = records.Where(r => (string.IsNullOrEmpty(search.Text) || r.Values.Any(v => v.Contains(search.Text, StringComparison.OrdinalIgnoreCase))) && (current?.Section?.Mode != "session" || sessionFilter.Matches(r, r.Get("infobase-name")))).ToArray();
        var names = records.SelectMany(r => r.Keys).Where(k => k != "server-id").Distinct().OrderBy(k => ShowingCounterValues && k == "object" ? -1 : k == "name" ? 0 : k == "descr" ? 1 : k == current?.Section?.Key ? 100 : 10).ToArray();
        var selected = grid.SelectedItems.OfType<RacRecord>().Select(GridRowKey).ToHashSet();
        if (!columns.SequenceEqual(names))
        {
            columns = names; grid.Columns.Clear();
            foreach (var name in names)
            {
                var consumer = ShowingCounterValues && name == "object";
                var label = consumer ? "Потребитель" : Ui.Label(name);
                var header = new TextBlock { Text=label,TextTrimming=TextTrimming.CharacterEllipsis };ToolTip.SetTip(header,label+" ("+name+")");
                DataGridColumn column;
                if (consumer)
                    column = new DataGridTemplateColumn { MinWidth=280, Width=new DataGridLength(1,DataGridLengthUnitType.Star), CellTemplate=new FuncDataTemplate<RacRecord>((record,_)=>
                    { var value=record?.Get(name)??"";var text=new TextBlock { Text=value,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center };ToolTip.SetTip(text,value);return text; }) };
                else column = new DataGridTextColumn { Binding = new Binding(".") { Converter = new FuncValueConverter<RacRecord, string>(r => r?.Get(name) ?? "") },Width=new DataGridLength(name=="name"?240:160) };
                column.Header=header;column.CustomSortComparer=Comparer<RacRecord>.Create((a,b)=>CompareField(a,b,name));grid.Columns.Add(column);
            }
        }
        if (preferences.Grids.TryGetValue(GridKey, out var saved)) for (var i = 0; i < columns.Length; i++) { grid.Columns[i].IsVisible = !saved.Hidden.Contains(columns[i]); if(saved.Stretch.Contains(columns[i]))grid.Columns[i].Width=new DataGridLength(1,DataGridLengthUnitType.Star);else if (saved.Widths.TryGetValue(columns[i], out var width)) grid.Columns[i].Width = new DataGridLength(Math.Max(40, width)); }
        grid.ItemsSource = new DataGridCollectionView(filtered); foreach (var row in filtered) if (selected.Contains(GridRowKey(row))) grid.SelectedItems.Add(row); UpdateButtons();
    }
    private void UpdateButtons()
    {
        var service = Service; var section = current?.Section; var selected = Selected();
        create.IsEnabled = IsServerView || section?.CreateCommand is { } add && service?.Capabilities.Supports(add) == true;
        edit.IsEnabled = IsServerView ? SelectedServer() is not null : selected is not null;
        ToolTip.SetTip(edit, ShowingCounterValues ? "Свойства счётчика" : "Свойства");
        ToolTip.SetTip(remove, ShowingCounterValues ? "Удалить счётчик" : "Удалить / завершить");
        remove.IsEnabled = IsServerView ? SelectedServer() is not null : selected is not null && section?.DeleteCommand is { } drop && service?.Capabilities.Supports(drop) == true;
        copy.IsVisible = connect.IsVisible = IsServerView; copy.IsEnabled = connect.IsEnabled = SelectedServer() is not null;
        exportJson.IsVisible = importJson.IsVisible = section == Sections.Profiles; exportJson.IsEnabled = selected is not null && service is not null; importJson.IsEnabled = service is not null;
    }
    private static int CompareField(RacRecord left, RacRecord right, string field)
    {
        var a = left.Get(field); var b = right.Get(field);
        if (RecordTypes.Numeric(field) && RecordTypes.TryNumber(a, out var first) && RecordTypes.TryNumber(b, out var second)) return first.CompareTo(second);
        if (RecordTypes.Date(field) && RecordTypes.TryDate(a, out var start) && RecordTypes.TryDate(b, out var end)) return start.CompareTo(end);
        return StringComparer.CurrentCultureIgnoreCase.Compare(a, b);
    }
    private TaskCompletionSource<bool>? cardCompletion;
    private async Task<bool> ShowCard(string title, Control body, params Button[] buttons)
    {
        if (overlay.IsVisible) throw new InvalidOperationException("Закройте текущую карточку.");
        var source = new TaskCompletionSource<bool>(); cardCompletion = source;
        var card = BuildCard(title, body, buttons); overlay.Children.Add(card); overlay.IsVisible = true; workspace.IsEnabled = false;
        return await source.Task;
    }
    private Border BuildCard(string title, Control body, IEnumerable<Button> buttons)
    {
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto") }; var close = Ui.Button("Закрыть", () => { HideCard(); return Task.CompletedTask; }); var actions = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(20, 14, 20, 16) }; actions.Children.Add(close); foreach (var button in buttons) actions.Children.Add(button); Grid.SetRow(actions, 2); layout.Children.Add(actions);
        var heading = Ui.Text(title); heading.FontWeight = FontWeight.SemiBold; heading.FontSize = 17; heading.Margin = new(20, 16); layout.Children.Add(heading);
        var scroll = new ScrollViewer { Content = body, Margin = new(20, 0), VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }; Grid.SetRow(scroll, 1); layout.Children.Add(scroll);
        var card = new Border { Child = layout, Width = 940, MaxWidth = Math.Max(200, overlay.Bounds.Width - 48), MaxHeight = Math.Max(200, overlay.Bounds.Height - 48), MinHeight = 220, CornerRadius = new(10), BorderThickness = new(1), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        PaintCard(card); return card;
    }
    private event Action? CardClosed;
    private void ResizeCards() { foreach (var card in overlay.Children.OfType<Border>()) { card.MaxWidth = Math.Max(200, overlay.Bounds.Width - 48); card.MaxHeight = Math.Max(200, overlay.Bounds.Height - 48); } }
    private void PaintCard(Border card) { card.Background = new SolidColorBrush(Color.Parse(ActualThemeVariant == ThemeVariant.Light ? "#FFFFFF" : "#191B23")); card.BorderBrush = new SolidColorBrush(Color.Parse(ActualThemeVariant == ThemeVariant.Light ? "#7B8DA5" : "#475069")); }
    private void HideCard(bool result = false) { if (writing) return; CardClosed?.Invoke(); overlay.Children.Clear(); overlay.IsVisible = false; workspace.IsEnabled = true; var complete = cardCompletion; cardCompletion = null; complete?.TrySetResult(result); }
    private async Task<bool> Confirm(string text, string action)
    { var apply = Ui.Button(action, () => { HideCard(true); return Task.CompletedTask; }); return await ShowCard("Подтверждение", Ui.Text(text), apply); }
    private partial Task RunStartupMode();
}
