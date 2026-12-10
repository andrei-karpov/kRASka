using System.Data;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Profiles;
using RasConsole.Core.Rac;
using RasConsole.Desktop.Views;
using RasConsole.Core.Com;
using RasConsole.Core.Operations;

namespace RasConsole.Desktop;

public partial class MainWindow : Window
{
    private sealed record Nav(SectionSpec Section, AdminContext Context, RacRecord? Object = null, bool Container = false, string? Caption = null, InfobaseStatus? Restrictions = null);
    private readonly Dictionary<string, TreeViewItem> childTargets = new(StringComparer.Ordinal);
    private bool showingChildren;
    private bool ShowingCounterValues => current is { Section: var section, Object: not null } && section == Sections.Counters && admin?.Capabilities.Supports(Sections.CounterValues.ListCommand) == true;
    private SectionSpec? TableSection => ShowingCounterValues ? Sections.CounterValues : current?.Section;
    private ConnectionSettings settings = new();
    private AdministrationService? admin;
    private ProfileService? profiles;
    private RasHost host = new();
    private WindowsComTransport? windowsTransport;
    private readonly string settingsFile;
    private Nav? current;
    private IReadOnlyList<RacRecord> rows = [];
    private DataTable table = new();
    private CancellationTokenSource? reading;
    private int generation;
    private bool writing;
    private bool connecting => ConnectionPane.IsConnecting;
    private bool refreshing;
    private CredentialVault credentialVault = null!;
    private readonly CancellationTokenSource lifetime = new();
    public DialogHost Dialogs { get; }
    internal IFileDialogs FileDialogs { get; set; } = new WindowsFileDialogs();
    internal ConnectionPanel ConnectionPane { get; private set; } = new();
    private readonly System.Windows.Threading.DispatcherTimer notificationTimer = new() { Interval = TimeSpan.FromSeconds(7) };
    public MainWindow() : this(AppContext.BaseDirectory) { }
    internal MainWindow(string stateDirectory)
    {
        settingsFile = Path.Combine(stateDirectory, "settings.json"); preferencesFile = Path.Combine(stateDirectory, "workspace.json"); journal = new(Path.Combine(stateDirectory, "logs"));
        InitializeComponent();
        RegisterName("ConnectionPane", ConnectionPane);
        Dialogs = new DialogHost(WorkspaceRoot);
        ModalLayer.Children.Add(Dialogs);
        Style = (Style)FindResource(typeof(Window));
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 32); Height = Math.Min(Height, SystemParameters.WorkArea.Height - 32);
        MinWidth = Math.Min(MinWidth, SystemParameters.WorkArea.Width - 32); MinHeight = Math.Min(MinHeight, SystemParameters.WorkArea.Height - 32);
        try { if (File.Exists(settingsFile)) settings = JsonSerializer.Deserialize<ConnectionSettings>(File.ReadAllText(settingsFile)) ?? new(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { Status.Text = "Не удалось прочитать настройки. Выберите подключение заново."; }
        App.SetTheme(settings.Theme);
        ConnectionPane.Configure(settings);
        InitializeOperatorWorkspace();
        credentialVault = new(preferences);
        var credentialWarnings = credentialVault.RestoreAsync().GetAwaiter().GetResult();
        if (credentialWarnings.Count > 0) Status.Text = string.Join(" ", credentialWarnings.Distinct());
        InitializeServerConnections();
        notificationTimer.Tick += (_, _) => { Notification.Visibility = Visibility.Collapsed; notificationTimer.Stop(); };
        PreviewKeyDown += async (_, e) => { if (e.Key == Key.F5 && !Dialogs.HasDialogs) { e.Handled = true; await Refresh(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && !Dialogs.HasDialogs) { e.Handled = true; Search.Focus(); Search.SelectAll(); } };
        PreviewKeyDown += async (_, e) =>
        {
            if (Dialogs.HasDialogs || Keyboard.FocusedElement is TextBox or PasswordBox) return;
            if ((Records.IsKeyboardFocusWithin || Navigation.IsKeyboardFocusWithin) && e.Key == Key.Enter) { e.Handled = true; await Edit(false); }
            else if ((Records.IsKeyboardFocusWithin || Navigation.IsKeyboardFocusWithin) && e.Key == Key.Delete && DeleteButton.IsEnabled) { e.Handled = true; Delete_Click(this, e); }
        };
        Closing += (_, e) =>
        {
            if (writing || Dialogs.HasBusyDialog) { Notify("Дождитесь окончания записи перед закрытием.", true); e.Cancel = true; return; }
            SaveGridPreferences(); SavePreferences().GetAwaiter().GetResult(); workspaceClosing = true; lifetime.Cancel(); operationCancellation?.Cancel(); foreach (var panel in serverPanels.Values) panel.Cancel(); foreach (var pending in pendingHosts.Concat(connectingHosts.Values).Distinct()) pending.Dispose(); foreach (var pending in pendingComs) pending.Dispose(); reading?.Cancel(); Dialogs.CloseAll(); notificationTimer.Stop(); operatorTimer.Stop(); DisposeConnections(); credentialVault.Dispose();
        };
#if DEBUG
        Loaded += async (_, _) =>
        {
            var args = Environment.GetCommandLineArgs();
            if (args.Contains("--test-connect"))
            {
                settings.RacPath = args[Array.IndexOf(args, "--test-connect") + 1]; settings.Endpoint = "127.0.0.1:2545";
                ConnectionPane.Configure(settings); await ConnectionPane.SubmitAsync();
            }
        };
#endif
    }
    private void Fail(Exception ex) { Status.Text = ex.Message; Notify(ex.Message, true); }
    public void Notify(string message, bool error = false)
    {
        notificationTimer.Stop();
        NotificationTitle.Text = error ? "Не удалось выполнить действие" : "Готово";
        NotificationTitle.SetResourceReference(TextBlock.ForegroundProperty, error ? "Danger" : "Good");
        NotificationText.Text = message; Notification.Visibility = Visibility.Visible;
        if (!error) notificationTimer.Start();
    }
    private void DismissNotification_Click(object sender, RoutedEventArgs e) { Notification.Visibility = Visibility.Collapsed; notificationTimer.Stop(); }
    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Maximize_Click(object sender, RoutedEventArgs e) { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void SetBusy(bool busy, string? text = null) { Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed; if (text is not null) Status.Text = text; }
    private void Connect_Click(object sender, RoutedEventArgs e) => ConnectionPane.Toggle();
    private static TreeViewItem Node(string title, Nav nav, string? kind = null) => new() { Header = ConsolePresentation.TreeHeader(title, kind ?? ConsolePresentation.Kind(nav.Section)), Tag = nav };
    internal void InstallWorkspace(AdministrationService service, IReadOnlyList<RacRecord> clusters, bool append = false, string? serverId = null, RasHost? serverHost = null, WindowsComTransport? serverCom = null, bool activate = true)
    {
        if (!append) { DisposeConnections(); Navigation.Items.Clear(); host = new(); windowsTransport = null; }
        var key = serverId ?? Guid.NewGuid().ToString("N"); var ownedHost = serverHost ?? new RasHost();
        service.InfobaseAuthentication = context => context.Cluster is { } cluster && context.Infobase is { } database ? credentialVault.Find(key, cluster, database) : null;
        if (ServerProfile(key) is null) { var draft = new ConnectionBookmark { Id = key, Name = ConnectionTitle(service.Settings), Settings = service.Settings.Clone() }; drafts[key] = draft; RegisterPanel(draft); }
        var hostName = ServerProfile(key)!.Name;
        var root = ServerRoot(); var agent = ServerNode(key) ?? Node(hostName, new(Sections.Clusters, new(), Container: true, Caption: hostName), "server");
        if (connections.Remove(key, out var old))
        { if (scheduledCleanup?.Service == old.Service) scheduledCleanup = null; if (!ReferenceEquals(old.Com, serverCom)) old.Com?.Dispose(); if (!ReferenceEquals(old.Host, ownedHost) && !connections.Values.Any(c => ReferenceEquals(c.Host, old.Host))) old.Host.Dispose(); }
        agent.Uid = key; agent.Items.Clear(); agent.Header = ServerHeader(hostName, true); agent.Tag = new Nav(Sections.Clusters, new(), Container: true, Caption: hostName);
        agent.ToolTip = Address(service.Settings) + " · " + service.Capabilities.Version;
        var clusterFolder = Node("Кластеры", new(Sections.Clusters, new()), "cluster");
        foreach (var cluster in clusters) clusterFolder.Items.Add(ObjectNode(Sections.Clusters, new(), cluster, service));
        agent.Items.Add(clusterFolder);
        if (service.Capabilities.Supports(Sections.AgentAdmins.ListCommand)) agent.Items.Add(Node("Администраторы", new(Sections.AgentAdmins, new()), "session"));
        var workspace = new WorkspaceConnection(key, service, agent, ownedHost, serverCom); connections[key] = workspace;
        if (!root.Items.Contains(agent)) root.Items.Add(agent); root.IsExpanded = agent.IsExpanded = clusterFolder.IsExpanded = true;
        if (activate)
        { SaveGridPreferences(); ActivateConnection(workspace); if (serverId is null) ConnectionPane.SetExpanded(false); childTargets.Clear(); showingChildren = false; current = (Nav)clusterFolder.Tag; clusterFolder.IsSelected = true; rows = clusters; BindRows(); CountMetric.Text = clusters.Count.ToString("N0"); }
    }
    private TreeViewItem ObjectNode(SectionSpec section, AdminContext ctx, RacRecord record, AdministrationService? owner = null)
    {
        owner ??= admin!;
        var item = Node(record.DisplayName, new(section, ctx, record, Restrictions: section == Sections.Infobases ? new() : null));
        if (((Nav)item.Tag).Restrictions is { } restrictions) item.Header = ConsolePresentation.InfobaseHeader(record.DisplayName, restrictions);
        if (section == Sections.Clusters)
        {
            var childCtx = new AdminContext(Cluster: record.Get("cluster"));
            foreach (var s in Sections.ClusterSections.Where(s => owner.Capabilities.Supports(s.ListCommand)))
                item.Items.Add(Folder(s, childCtx, owner));
        }
        else if (section == Sections.Profiles)
            foreach (var k in ProfileDocument.Kinds)
            { var s = Sections.Acl(k); if (owner.Capabilities.Supports(s.ListCommand)) item.Items.Add(Folder(s, ctx with { Profile = record.Get("name") }, owner)); }
        else if (section == Sections.Servers)
            foreach (var s in new[] { Sections.Rules, Sections.ServiceSettings }.Where(s => owner.Capabilities.Supports(s.ListCommand))) item.Items.Add(Folder(s, ctx with { Server = record.Get("server") }, owner));
        else if (section == Sections.Infobases)
        {
            foreach (var s in Sections.ClusterSections.Where(s => s.Mode is "session" or "connection" or "lock"))
                if (owner.Capabilities.Supports(s.ListCommand)) item.Items.Add(Folder(s, ctx with { Infobase = record.Get("infobase") }, owner));
            if (owner.Capabilities.Supports(Sections.Storages.ListCommand)) item.Items.Add(Folder(Sections.Storages, ctx with { Infobase = record.Get("infobase") }, owner));
        }
        else if (section.Mode == "manager" && owner.Capabilities.Supports("service list")) item.Items.Add(Folder(new("Сервисы менеджера", "service list", "service"), ctx with { Manager = record.Get("manager") }, owner));
        return item;
    }
    private TreeViewItem Folder(SectionSpec section, AdminContext ctx, AdministrationService? owner = null)
    {
        owner ??= admin!;
        var title = section.ListCommand.Contains("admin list", StringComparison.Ordinal) ? "Администраторы" : section.Title;
        var item = Node(title, new(section, ctx), section.ListCommand.Contains("admin list", StringComparison.Ordinal) ? "session" : null);
        if (section == Sections.Profiles || section == Sections.Servers || section == Sections.Infobases || section == Sections.Counters || section.Mode == "manager")
        {
            item.Items.Add(new TreeViewItem { Header = "…" });
            item.Expanded += async (_, e) =>
            {
                if (e.OriginalSource != item || item.Items.Count != 1 || ((TreeViewItem)item.Items[0]).Tag is not null) return;
                try { var list = await owner.ListAsync(section, ctx); Populate(item, section, ctx, list, owner); } catch (Exception ex) { Status.Text = ex.Message; }
            };
        }
        return item;
    }
    private void Populate(TreeViewItem folder, SectionSpec section, AdminContext ctx, IReadOnlyList<RacRecord> data, AdministrationService? owner = null)
    {
        if (section != Sections.Clusters && section != Sections.Profiles && section != Sections.Servers && section != Sections.Infobases && section != Sections.Counters && section.Mode != "manager") return;
        owner ??= admin!;
        var existing = folder.Items.OfType<TreeViewItem>().Where(n => n.Tag is Nav { Object: not null }).ToDictionary(n => ((Nav)n.Tag).Object!.Get(section.Key));
        foreach (var child in folder.Items.OfType<TreeViewItem>().ToArray()) if (child.Tag is not Nav { Object: not null } nav || !data.Any(r => r.Get(section.Key) == nav.Object!.Get(section.Key))) folder.Items.Remove(child);
        foreach (var record in data)
            if (existing.TryGetValue(record.Get(section.Key), out var node)) { node.Tag = ((Nav)node.Tag) with { Object = record }; node.Header = ((Nav)node.Tag).Restrictions is { } state ? ConsolePresentation.InfobaseHeader(record.DisplayName, state) : ConsolePresentation.TreeHeader(record.DisplayName, ConsolePresentation.Kind(section)); }
            else folder.Items.Add(ObjectNode(section, ctx, record, owner));
    }
    private async void Navigation_Selected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TreeViewItem { Tag: Nav nav } node || writing) return;
        SaveGridPreferences();
        if (ServerId(node) is { } id && !connections.ContainsKey(id)) { ShowServerSettings(id, true); return; }
        if (OwnerOf(node) is { } workspace && workspace != activeConnection) ActivateConnection(workspace);
        sessionFilter = new();
        current = nav; SectionTitle.Text = nav.Caption ?? nav.Object?.DisplayName ?? nav.Section.Title;
        if (boundIdentity != ViewIdentity) { lastRead = null; rows = []; childTargets.Clear(); showingChildren = false; BindRows(); UpdateButtons(); }
        SectionHint.Text = nav.Context.Profile is not null ? "Профиль «" + nav.Context.Profile + "» · " + nav.Section.Title : "Выберите строку и откройте свойства двойным нажатием.";
        await Refresh();
    }
    private async Task Refresh(bool force = true, bool quiet = false)
    {
        if (current is null || writing || connecting && !IsServersView) return;
        var nav = current; var service = admin; var request = ++generation; reading?.Cancel(); reading?.Dispose(); reading = new(); var token = reading.Token; refreshing = true;
        if (force && service?.Transport is ReadCacheTransport cache) cache.Invalidate();
        UpdateButtons(); SetBusy(true, "Чтение «" + nav.Section.Title + "»…");
        try
        {
            if (service is not null && nav.Object is not null && nav.Restrictions is { } restrictions)
            {
                restrictions.BeginRead();
                try { var info = await service.ReadAsync(nav.Section, nav.Context, nav.Object, token); if (request != generation) { if (!ReferenceEquals(current?.Restrictions,restrictions)) restrictions.Unavailable(); return; } restrictions.Load(info); }
                catch (OperationCanceledException) { if (request == generation || !ReferenceEquals(current?.Restrictions,restrictions)) restrictions.Unavailable(); throw; }
                catch { restrictions.Unavailable(); }
            }
            IReadOnlyList<RacRecord> data;
            var targets = new Dictionary<string, TreeViewItem>(StringComparer.Ordinal); var children = false;
            if ((nav.Container || nav.Object is not null) && Navigation.SelectedItem is TreeViewItem selectedNode && selectedNode.Items.OfType<TreeViewItem>().Any(n => n.Tag is Nav))
            {
                children = true;
                data = selectedNode.Items.OfType<TreeViewItem>().Where(n => n.Tag is Nav).Select(n =>
                {
                    var target = (Nav)n.Tag; var key = (ServerId(n) ?? "") + "|" + target.Section.ListCommand + "|" + target.Context + "|" + target.Object?.Get(target.Section.Key);
                    var name = ConsolePresentation.HeaderText(n); targets[key] = n;
                    if (IsServersView && ServerId(n) is { } id && ServerProfile(id) is { } profile)
                        return new RacRecord { ["name"] = name, ["address"] = Address(profile.Settings), ["platform"] = connections.GetValueOrDefault(id)?.Service.Capabilities.Version ?? Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(profile.Settings.RacPath))) ?? "", ["mode"] = profile.Settings.UseWindowsAuthentication ? "Windows / COM" : "RAS", ["state"] = PanelFor(id).IsConnecting ? "Подключение…" : connections.ContainsKey(id) ? "Подключён" : "Не подключён", ["__target"] = key };
                    return new RacRecord { ["name"] = name, ["__target"] = key, ["descr"] = target.Container ? "Центральный сервер" : "Раздел" };
                }).ToArray();
            }
            else if (service is null) data = [];
            else if (nav.Section == Sections.Counters && nav.Object is not null && service.Capabilities.Supports(Sections.CounterValues.ListCommand))
                data = await service.ReadCounterValuesAsync(nav.Context, nav.Object, token);
            else if (nav.Object is not null) data = [await service.ReadAsync(nav.Section, nav.Context, nav.Object, token)];
            else if (nav.Section.Mode == "service" && nav.Context.Manager is null)
            {
                var managers = await service.ExecuteReadAsync("manager list", nav.Context, token: token);
                data = (await Task.WhenAll(managers.Select(async m => await service.ListAsync(nav.Section, nav.Context with { Manager = m.Get("manager") }, token)))).SelectMany(x => x).ToArray();
            }
            else data = await service.ListAsync(nav.Section, nav.Context, token);
            if (request != generation) return;
            showingChildren = children; childTargets.Clear(); foreach (var target in targets) childTargets[target.Key] = target.Value;
            rows = data; BindRows(); if (IsServersView) { WelcomeTitle.Text = "Добавьте сервер"; WelcomeHint.Text = "Нажмите плюс в разделе «Серверы» и укажите параметры подключения."; Welcome.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed; } lastRead = DateTime.Now; nextRefresh = DateTime.Now.AddSeconds(preferences.AutoRefreshSeconds);
            Status.Text = (ShowingCounterValues ? "Потребителей: " : "Прочитано объектов: ") + data.Count + " · " + lastRead.Value.ToString("HH:mm:ss");
            if (!showingChildren && nav.Object is null && Navigation.SelectedItem is TreeViewItem folder) Populate(folder, nav.Section, nav.Context, data, service);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (request == generation) { Status.Text = "Обновление не удалось; показаны прежние данные" + (lastRead is null ? "" : " от " + lastRead.Value.ToString("HH:mm:ss")) + ": " + ex.Message; if (!quiet) Notify(Status.Text, true); } }
        finally { if (request == generation) { refreshing = false; SetBusy(false); UpdateButtons(); } }
    }
    private void BindRows() => BindOperatorRows();
    private TreeViewItem? SelectedChild() => showingChildren && Records.SelectedItem is DataRowView row && row.DataView.Table!.Columns.Contains("__target") && childTargets.TryGetValue(row["__target"].ToString() ?? "", out var target) ? target : null;
    private RacRecord? Selected() => ShowingCounterValues ? current?.Object : showingChildren ? SelectedChild() is null ? current?.Object : null
        : Records.SelectedItem is DataRowView selected && selected.Row.Table.Columns.Contains("__record") ? selected.Row["__record"] as RacRecord : current?.Object;
    private string? SelectedProfile() => current?.Context.Profile ?? (current?.Section == Sections.Profiles ? current.Object?.Get("name") ?? Selected()?.Get("name") : null);
    private void UpdateButtons()
    {
        var s = current?.Section; var selected = Selected(); var cap = admin?.Capabilities;
        AddServerButton.IsEnabled = !writing;
        RefreshButton.IsEnabled = admin is not null && !connecting && !writing;
        MoreButton.IsEnabled = !connecting && !writing;
        Navigation.IsEnabled = !writing;
        CommandsMenu.IsEnabled = admin is not null && current is not null;
        ExportTableMenu.IsEnabled = rows.Count > 0; ColumnsMenu.IsEnabled = Records.Columns.Count > 0;
        CleanupMenu.IsEnabled = admin is not null && ClusterContext() is not null && cap?.Supports(SessionSection.DeleteCommand!) == true;
        CleanupMenu.Header = scheduledCleanup is null ? "Очистка сеансов…" : "Очистка сеансов · расписание " + scheduledCleanup.NextRun.ToString("HH:mm") + "…";
        PhysicalCreateMenu.IsEnabled = admin is not null && !admin.Settings.UseWindowsAuthentication && ClusterContext() is not null && cap?.OptionsFor("infobase create").ContainsKey("create-database") == true;
        FilterButton.IsEnabled = current?.Section.Mode == "session" && !showingChildren;
        if (ConnectionPane.TrailingActions is Panel actions)
            foreach (var button in actions.Children.OfType<CommandButton>()) { if (button.Tag as string == "disconnect") button.IsEnabled = !writing && (admin is not null || connecting); else button.IsEnabled = !writing; }
        CreateButton.IsEnabled = !writing && !connecting && !refreshing && current?.Container != true && current?.Object is null && s?.CreateCommand is not null && cap?.Supports(s.CreateCommand) == true;
        EditButton.Content = SelectedChild() is null ? "Свойства" : "Открыть";
        EditButton.Icon = SelectedChild() is null ? "edit" : "open";
        EditButton.IsEnabled = !writing && !connecting && !refreshing && Records.SelectedItems.Count <= 1 && (SelectedChild() is not null || selected is not null);
        DeleteButton.Content = s?.Mode == "session" ? "Завершить" : s?.Mode == "connection" ? "Отключить" : "Удалить";
        DeleteButton.Icon = s?.Mode == "session" ? "stop" : s?.Mode == "connection" ? "disconnect" : "delete";
        var selectionCount = SelectedRecords().Count;
        if (selectionCount > 1 && s?.Mode is "session" or "connection") DeleteButton.Content += " (" + selectionCount + ")";
        DeleteButton.IsEnabled = !writing && !connecting && !refreshing && selected is not null && (selectionCount <= 1 || s?.Mode is "session" or "connection") && s?.DeleteCommand is not null && cap?.Supports(s.DeleteCommand) == true;
        if (ShowingCounterValues) { EditButton.Content = "Свойства счётчика"; DeleteButton.Content = "Удалить счётчик"; }
        var profileContext = current?.Section == Sections.Profiles || current?.Context.Profile is not null;
        ProfileActionsMenu.Visibility = ProfileActionsSeparator.Visibility = profileContext ? Visibility.Visible : Visibility.Collapsed;
        ExportButton.IsEnabled = !writing && !connecting && profileContext && !string.IsNullOrEmpty(SelectedProfile()); ImportButton.IsEnabled = !writing && !connecting && profileContext && current?.Context.Cluster is not null && cap?.Supports("profile update") == true;
        CopyServerButton.Visibility = ServerConnectButton.Visibility = IsServerManagement ? Visibility.Visible : Visibility.Collapsed;
        if (IsServerManagement)
        {
            var id = SelectedServer; var one = Records.SelectedItems.Count <= 1;
            CreateButton.Content = "Добавить сервер"; CreateButton.IsEnabled = !writing;
            CopyServerButton.IsEnabled = EditButton.IsEnabled = DeleteButton.IsEnabled = !writing && id is not null && one;
            EditButton.Content = "Настройки сервера"; EditButton.Icon = "edit"; DeleteButton.Content = "Удалить сервер"; DeleteButton.Icon = "delete";
            var pending = id is not null && PanelFor(id).IsConnecting; var online = id is not null && connections.ContainsKey(id);
            ServerConnectButton.Content = pending ? "Отменить подключение" : online ? "Отключить сервер" : "Подключить сервер";
            ServerConnectButton.Icon = pending ? "close" : online ? "disconnect" : "connect"; ServerConnectButton.IsEnabled = !writing && id is not null && one;
        }
        else CreateButton.Content = "Создать";
    }
    private void Filter() => ApplyOperatorFilter();
    private void ClearSearch_Click(object sender, RoutedEventArgs e) { Search.Clear(); Search.Focus(); }
    private void Search_Changed(object sender, TextChangedEventArgs e) { if (Records is not null) { Records.SelectedItems.Clear(); Filter(); UpdateButtons(); } }
    private void Records_Column(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (e.PropertyName.StartsWith("__", StringComparison.Ordinal)) { e.Cancel = true; return; }
        var label = ShowingCounterValues && e.PropertyName == "object" ? "Потребитель" : e.PropertyName == "name" && current?.Section == Sections.Clusters && !showingChildren ? "Кластер" :
            e.PropertyName == TableSection?.Key && e.PropertyName is not "name" and not "alias" ? "Идентификатор" : Ui.Label(e.PropertyName);
        if (e.PropertyName is "name" or "alias") e.Column = ConsolePresentation.NameColumn(e.PropertyName, label);
        else
        {
            e.Column.Header = label; e.Column.MinWidth = 80; e.Column.MaxWidth = 520;
            e.Column.Width = e.PropertyName.Contains("port", StringComparison.Ordinal) ? 80 : e.PropertyName is "host" or "agent-host" ? 190 : e.PropertyName == "descr" ? 260 : 150;
            if (e.Column is DataGridTextColumn column) column.Binding = new System.Windows.Data.Binding("[" + e.PropertyName + "]") { Converter = ConsoleValueConverter.Instance, ConverterParameter = e.PropertyName };
        }
        e.Column.SortMemberPath = e.PropertyName;
        if (IsServersView) e.Column.Width = e.PropertyName switch { "name" => 220, "address" => 170, "state" => 140, "platform" => 120, _ => 100 };
        else if (ShowingCounterValues)
        {
            var headerType=typeof(System.Windows.Controls.Primitives.DataGridColumnHeader);
            var headerStyle=new Style(headerType,TryFindResource(headerType) as Style);headerStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,label+" ("+e.PropertyName+")"));e.Column.HeaderStyle=headerStyle;
            if(e.Column is DataGridTextColumn textColumn)
            {
                var style=new Style(typeof(TextBlock));style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new System.Windows.Data.Binding("["+e.PropertyName+"]")));textColumn.ElementStyle=style;
            }
            if(e.PropertyName=="object") { e.Column.Width=new DataGridLength(1,DataGridLengthUnitType.Star);e.Column.MinWidth=280;e.Column.MaxWidth=double.PositiveInfinity; }
        }
    }
    private void Records_Selected(object sender, SelectionChangedEventArgs e) { UpdateSelectionLabel(); UpdateButtons(); }
    private void More_Click(object sender, RoutedEventArgs e)
    { MoreButton.ContextMenu.PlacementTarget = MoreButton; MoreButton.ContextMenu.IsOpen = true; }
    private void Records_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Records, d) is DataGridRow row) row.IsSelected = true;
    }
    private void Records_ContextMenu(object sender, ContextMenuEventArgs e)
    {
        var menu = Records.ContextMenu; menu.Items.Clear();
        MenuItem Add(string title, bool enabled, RoutedEventHandler action)
        { var item = new MenuItem { Header = title, IsEnabled = enabled }; item.Click += action; menu.Items.Add(item); return item; }
        Add(EditButton.Content.ToString() ?? "Свойства", EditButton.IsEnabled, Edit_Click);
        if (IsServerManagement) { Add("Копировать сервер…", CopyServerButton.IsEnabled, CopyServer_Click); Add(ServerConnectButton.Content.ToString()!, ServerConnectButton.IsEnabled, ServerConnect_Click); }
        Add(IsServerManagement ? "Добавить сервер…" : "Создать", CreateButton.IsEnabled, Create_Click);
        Add(DeleteButton.Content.ToString() ?? "Удалить", DeleteButton.IsEnabled, Delete_Click);
        menu.Items.Add(new Separator()); Add("Обновить", admin is not null, Refresh_Click);
        menu.Items.Add(new Separator());
        Add("Копировать значение", Records.CurrentCell.Column is not null && Records.SelectedItem is DataRowView, (_, _) => { if (Records.SelectedItem is DataRowView value && Records.CurrentCell.Column is { } column) Clipboard.SetText(value[column.SortMemberPath]?.ToString() ?? ""); });
        var copyRecord = ShowingCounterValues ? Records.SelectedItem is DataRowView value ? value.Row["__record"] as RacRecord : null : Selected();
        var copyKey = ShowingCounterValues ? "object" : current?.Section.Key ?? "";
        Add(ShowingCounterValues ? "Копировать потребителя" : "Копировать идентификатор", !string.IsNullOrEmpty(copyRecord?.Get(copyKey)), (_, _) => Clipboard.SetText(copyRecord!.Get(copyKey)));
        Add("Копировать строку JSON", copyRecord is not null, (_, _) => Clipboard.SetText(JsonSerializer.Serialize(copyRecord, new JsonSerializerOptions { WriteIndented = true })));
        if (ProfileActionsMenu.Visibility == Visibility.Visible)
        { menu.Items.Add(new Separator()); Add("Сохранить профиль в JSON…", ExportButton.IsEnabled, Export_Click); Add("Загрузить профиль из JSON…", ImportButton.IsEnabled, Import_Click); }
    }
    private void Navigation_RightClick(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is not null && element is not TreeViewItem) element = VisualTreeHelper.GetParent(element);
        if (element is TreeViewItem node) { Records.SelectedItem = null; node.IsSelected = true; node.Focus(); }
    }
    private void Navigation_ContextMenu(object sender, ContextMenuEventArgs e)
    {
        var menu = Navigation.ContextMenu; menu.Items.Clear();
        void Add(string title, bool enabled, RoutedEventHandler action) { var item = new MenuItem { Header = title, IsEnabled = enabled }; item.Click += action; menu.Items.Add(item); }
        if (Navigation.SelectedItem is TreeViewItem selected && ServerId(selected) is { } id && selected.Uid == id)
        {
            var panel = PanelFor(id);
            Add("Настройки подключения…", !writing, async (_, _) => await OpenServerEditor(id));
            Add("Копировать сервер…", !writing, (_, _) => CopyServer(id));
            Add(panel.IsConnecting ? "Подключение выполняется…" : connections.ContainsKey(id) ? "Переподключить" : "Подключить", !writing && !panel.IsConnecting, async (_, _) => { await ConnectServerFromInterface(id); });
            Add("Отменить подключение", panel.IsConnecting, (_, _) => panel.Cancel());
            Add("Отключить", !writing && connections.ContainsKey(id), (_, _) => { if (connections.TryGetValue(id, out var value)) { RemoveConnection(value); if (selectedServerId == id) ShowServerSettings(id, true); } });
            Add("Удалить сервер…", !writing && !panel.IsConnecting, async (_, _) => await DeleteServerAsync(id));
            menu.Items.Add(new Separator()); Add("Добавить сервер…", !writing, NewServer_Click); return;
        }
        if (Navigation.SelectedItem is TreeViewItem root && ServerId(root) is null) { Add("Добавить сервер…", !writing, NewServer_Click); return; }
        Add("Свойства", current?.Object is not null && !refreshing && !connecting, async (_, _) => { Records.SelectedItem = null; await Edit(false); });
        Add("Создать", CreateButton.IsEnabled, Create_Click);
        Add(DeleteButton.Content.ToString() ?? "Удалить", current?.Object is not null && DeleteButton.IsEnabled, Delete_Click);
        menu.Items.Add(new Separator()); Add("Обновить", admin is not null, Refresh_Click);
    }
    private async void Records_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject d || ItemsControl.ContainerFromElement(Records,d) is not DataGridRow) return;
        if(current is { Object:null } nav && nav.Section==Sections.Counters && Selected() is { } record && Navigation.SelectedItem is TreeViewItem folder && folder.Items.OfType<TreeViewItem>().FirstOrDefault(n=>n.Tag is Nav child && child.Object?.Get("name")==record.Get("name")) is { } counter)
        { counter.IsSelected=true;return; }
        await Edit(false);
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Refresh();
    private async void Create_Click(object sender, RoutedEventArgs e) => await Edit(true);
    private async void Edit_Click(object sender, RoutedEventArgs e) => await Edit(false);
    private async Task Edit(bool create)
    {
        if (IsServerManagement) { if (create) BeginNewServer(); else if (SelectedServer is { } id) await OpenServerEditor(id); return; }
        if (!create && SelectedChild() is { } target) { target.IsSelected = true; target.IsExpanded = true; return; }
        if (admin is null || current is null || writing || connecting || refreshing || !create && Records.SelectedItems.Count > 1) return; var nav = current; var service = admin; var selected = create ? null : Selected(); if (!create && selected is null) return;
        try
        {
            var databaseEditor = !create && nav.Section == Sections.Infobases;
            var original = selected;
            var command = create ? nav.Section.CreateCommand : nav.Section.UpdateCommand;
            if (command is null) { await ReadOnlyProperties(service, nav.Section, nav.Context, original!); return; }
            var options = service.Capabilities.OptionsFor(command).Values;
            var excluded = AuthExcluded(nav.Context); var editor = new EditorDialog(this, create ? "Создать: " + nav.Section.Title : "Свойства: " + original!.DisplayName, options, original, nav.Section.Key, async fields =>
            { writing = true; UpdateButtons(); SetBusy(true, "Запись объекта…"); try { await service.SaveAsync(nav.Section, nav.Context, original, fields); } finally { writing = false; SetBusy(false); UpdateButtons(); } }, excluded, fields => service.PreviewSave(nav.Section, nav.Context, original, fields), CommandVariables(nav.Context), nav.Section.ListCommand.Contains(" acl ", StringComparison.Ordinal) ? "acl" : nav.Section.Mode);
            if (databaseEditor && activeConnection is { } connection)
                AttachInfobaseAuthentication(editor, connection.Id, service, nav.Context, original!, loaded => original = loaded);
            if (nav.Section == Sections.Profiles && !create && profiles is { } profileService)
            {
                var name = original!.Get("name");
                var transfer = new Expander { Header = "Перенос настроек (JSON)", Margin = new(0, 8, 0, 0) };
                var buttons = new WrapPanel { Margin = new(0, 8, 0, 0) };
                buttons.Children.Add(Ui.Button("Сохранить в JSON…", async (_, _) => await ExportProfile(profileService, nav.Context, name)));
                buttons.Children.Add(Ui.Button("Загрузить из JSON…", async (_, _) => { if (await ImportProfile(profileService, nav.Context, name)) { editor.Close(); await Refresh(); } }));
                transfer.Content = buttons; editor.Body.Children.Add(transfer);
            }
            if (await (create || databaseEditor ? editor.ShowAsync() : ShowObjectProperties(editor, service, nav.Section, nav.Context, original!, loaded => { original = loaded; editor.ReloadValues(loaded); })))
            {
                if (nav.Object is not null && Navigation.SelectedItem is TreeViewItem node)
                {
                    var updated = await service.ReadAsync(nav.Section, nav.Context, original!);
                    current = nav with { Object = updated }; node.Tag = current; current.Restrictions?.Load(updated); node.Header = current.Restrictions is { } state ? ConsolePresentation.InfobaseHeader(updated.DisplayName, state) : ConsolePresentation.TreeHeader(updated.DisplayName, ConsolePresentation.Kind(nav.Section)); SectionTitle.Text = updated.DisplayName;
                }
                await Refresh();
            }
        }
        catch (Exception ex) { Fail(ex); }
    }
    private static HashSet<string> AuthExcluded(AdminContext ctx)
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { "agent-user", "agent-pwd", "agent-key", "cluster-user", "cluster-pwd", "cluster-key", "infobase-user", "infobase-pwd", "create-database", "drop-database" };
        if (ctx.Cluster is not null) set.Add("cluster"); if (ctx.Server is not null) set.Add("server"); if (ctx.Infobase is not null) set.Add("infobase"); if (ctx.Manager is not null) set.Add("manager"); return set;
    }
    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (IsServerManagement && SelectedServer is { } id) { await DeleteServerAsync(id); return; }
        if (admin is null || current is null || Selected() is not { } record || writing || connecting) return; var nav = current;
        var service = admin;
        if (nav.Section.Mode is "session" or "connection") { try { var selection = SelectedRecords(); await RunBatchAsync(service, nav.Section, nav.Context, selection.Count > 0 ? selection : [record]); } catch (Exception ex) { Fail(ex); } return; }
        if (Records.SelectedItems.Count > 1) return;
        TreeViewItem? returnTo = null;
        try
        {
            var fresh = await service.ReadAsync(nav.Section, nav.Context, record);
            if (!await Ui.ConfirmAsync(this, nav.Section == Sections.Infobases ? "Снять регистрацию базы «" + record.DisplayName + "»? Данные СУБД останутся на месте." : "Выполнить «" + nav.Section.DeleteCommand + "» для «" + record.DisplayName + "»?")) return;
            writing = true; UpdateButtons(); SetBusy(true, "Выполнение действия…"); await service.DeleteAsync(nav.Section, nav.Context, fresh);
            if (nav.Object is not null && Navigation.SelectedItem is TreeViewItem node && ItemsControl.ItemsControlFromItemContainer(node) is TreeViewItem parent) returnTo = parent;
        }
        catch (Exception ex) { Fail(ex); }
        finally { writing = false; SetBusy(false); if (returnTo is not null) returnTo.IsSelected = true; else await Refresh(); }
    }
    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (profiles is null || current is null || SelectedProfile() is not { } name || writing || connecting) return;
        await ExportProfile(profiles, current.Context, name);
    }
    private async Task ExportProfile(ProfileService service, AdminContext context, string name)
    {
        var suggested = Path.Combine(AppContext.BaseDirectory, "security-profile-" + string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".json");
        if (FileDialogs.Pick(this, new(true, ".json", suggested, Title: "Сохранить профиль в JSON")) is not { } path) return;
        SetBusy(true, "Чтение профиля и шести ACL…");
        try { await ProfileDocument.SaveAsync(await service.ExportAsync(context, name), path, true); Status.Text = "Сохранён профиль: " + path; Notify("Профиль сохранён: " + path); }
        catch (Exception ex) { Fail(ex); }
        finally { SetBusy(false); }
    }
    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (profiles is null || current is null || writing || connecting) return;
        if (await ImportProfile(profiles, current.Context, SelectedProfile())) await Refresh();
    }
    private async Task<bool> ImportProfile(ProfileService service, AdminContext context, string? name)
    {
        if (FileDialogs.Pick(this, new(false, ".json", Title: "Загрузить профиль из JSON")) is not { } path) return false;
        try
        {
            var doc = ProfileDocument.Parse(await File.ReadAllTextAsync(path));
            return await new ImportDialog(this, service, context, path, doc, name).ShowAsync();
        }
        catch (Exception ex) { Fail(ex); return false; }
    }
    private async void Theme_Click(object sender, RoutedEventArgs e)
    {
        settings.Theme = settings.Theme == "Light" ? "Dark" : "Light"; App.SetTheme(settings.Theme);
        try { await File.WriteAllTextAsync(settingsFile, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true })); } catch (Exception ex) { Fail(ex); }
    }
    private void StopRas_Click(object sender, RoutedEventArgs e)
    {
        try { if (writing || connecting) return; if (!host.Running) { Notify("Приложение не запускало локальный RAS."); return; } var owned = host; owned.Stop(); foreach (var connection in connections.Values.Where(c => ReferenceEquals(c.Host, owned)).ToArray()) RemoveConnection(connection); SelectRemainingConnection(); Notify("Запущенный приложением RAS остановлен."); }
        catch (Exception ex) { Fail(ex); }
    }
    private void ClearConnection()
    {
        ++generation; reading?.Cancel(); refreshing = false; if (activeConnection is { } value) RemoveConnection(value); SelectRemainingConnection();
    }
    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        if (writing) return;
        if (connecting) { ConnectionPane.Cancel(); return; }
        ClearConnection(); Status.Text = "Отключено"; if (admin is null) ConnectionPane.ShowDisconnected();
    }
    private async void Capabilities_Click(object sender, RoutedEventArgs e)
    {
        var title = admin is null ? "Совместимость" : admin.Capabilities.Version + " — возможности";
        var text = admin is null
            ? "Выберите RAC в настройках сервера. RAS должен соответствовать версии кластера.\n\nДоступные команды и поля определяются по справке выбранного RAC, включая ветки 8.5 и более новые."
            : string.Join("\n\n", admin.Capabilities.Help.Where(x => x.Key == "COM").Select(x => x.Value)) + "\n\n" + string.Join("\n", admin.Capabilities.Commands.Values.Where(c => c.Path.Contains(' ')).Select(c => c.Path + "  —  " + c.Description + "\n   " + string.Join(", ", admin.Capabilities.OptionsFor(c.Path).Keys.Select(x => "--" + x))));
        await new TextDialog(this, title, text).ShowAsync();
    }
    private async void Commands_Click(object sender, RoutedEventArgs e)
    {
        if (admin is null || current is null || writing || connecting) return;
        var service = admin; var ctx = current.Context with { Profile = SelectedProfile() };
        var dialog = new FormDialog(this, "Команды выбранной версии", "Открыть команду") { Height = 340 };
        var list = new ComboBox { ItemsSource = service.Capabilities.Commands.Keys.Where(k => k.Contains(' ')).Order().ToArray() };
        dialog.Body.Children.Add(Ui.Text("Доступны команды выбранной версии RAC. Выберите нужное действие.", 13, true)); dialog.Body.Children.Add(list);
        dialog.Submit.Click += (_, _) => { if (list.SelectedItem is string) dialog.Close(true); };
        if (!await dialog.ShowAsync() || list.SelectedItem is not string command) return;
        var editor = new EditorDialog(this, command, service.Capabilities.OptionsFor(command).Values, null, "", async fields =>
        {
            var read = command.Split(' ')[^1] is "list" or "info" or "version" or "values" or "get-service-data-dirs-for-transfer";
            if (!read && !await Ui.ConfirmAsync(this, "Выполнить «" + command + "»? Это действие может изменить данные кластера.", accept: "Выполнить")) throw new OperationCanceledException();
            writing = !read; UpdateButtons(); SetBusy(true, "Выполнение «" + command + "»…");
            try
            {
                var output = await service.ExecuteAsync(command, ctx, fields);
                if (output.Length > 0) await new TextDialog(this, "Результат: " + command, output).ShowAsync();
                else Notify("Команда выполнена: " + command);
            }
            finally { writing = false; UpdateButtons(); SetBusy(false); }
        }, AuthExcluded(ctx), fields => service.Preview(command, ctx, fields), CommandVariables(ctx));
        editor.Submit.Content = "Выполнить"; await editor.ShowAsync();
    }
}
