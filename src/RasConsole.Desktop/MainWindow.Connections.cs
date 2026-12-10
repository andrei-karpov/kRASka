using System.Text.Json;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using RasConsole.Core.Com;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Profiles;
using RasConsole.Core.Rac;
using RasConsole.Desktop.Views;

namespace RasConsole.Desktop;

public partial class MainWindow
{
    private sealed record WorkspaceConnection(string Id, AdministrationService Service, TreeViewItem Agent, RasHost Host, WindowsComTransport? Com);
    private readonly Dictionary<string, WorkspaceConnection> connections = new();
    private readonly Dictionary<string, ConnectionPanel> serverPanels = new();
    private readonly Dictionary<string, ConnectionBookmark> drafts = new();
    private readonly HashSet<RasHost> pendingHosts = [];
    private readonly Dictionary<string, RasHost> connectingHosts = new();
    private readonly HashSet<WindowsComTransport> pendingComs = [];
    private WorkspaceConnection? activeConnection;
    private string selectedServerId = "";
    private bool workspaceClosing;
    private readonly Dictionary<string, ServerConnectionDialog> serverEditors = new();
    private bool IsServersView => Navigation.SelectedItem is TreeViewItem node && ServerId(node) is null && node.Tag is Nav { Container: true };
    private bool IsServerNodeSelected => Navigation.SelectedItem is TreeViewItem node && ServerId(node) is { } id && node.Uid == id;
    private bool IsServerManagement => IsServersView || IsServerNodeSelected;
    private string? SelectedServer => IsServersView ? SelectedChild()?.Uid : IsServerNodeSelected && Navigation.SelectedItem is TreeViewItem node ? node.Uid : null;
    private static string Address(ConnectionSettings value) => value.UseWindowsAuthentication ? value.AgentEndpoint : value.Endpoint;
    private ConnectionBookmark? ServerProfile(string id) => preferences.Connections.FirstOrDefault(b => b.Id == id) ?? drafts.GetValueOrDefault(id);
    private static string ServerName(ConnectionBookmark profile) => profile.Name.Length > 0 ? profile.Name : "Новый сервер";
    private static Grid ServerHeader(string name, bool connected)
    { var header = ConsolePresentation.TreeHeader(name, "server"); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); var state = Ui.Text(connected ? "●" : "○", 12, true); state.Margin = new(8, 0, 0, 0); state.ToolTip = connected ? "Подключён" : "Не подключён"; state.SetResourceReference(TextBlock.ForegroundProperty, connected ? "Good" : "Muted"); Grid.SetColumn(state, 2); header.Children.Add(state); return header; }
    private TreeViewItem ServerRoot()
    {
        if (Navigation.Items.OfType<TreeViewItem>().FirstOrDefault() is { } existing) return existing;
        var root = Node("Центральные серверы 1С", new(Sections.Clusters, new(), Container: true, Caption: "Серверы"), "server"); root.IsExpanded = true; Navigation.Items.Add(root); return root;
    }
    private TreeViewItem? ServerNode(string id) => Navigation.Items.OfType<TreeViewItem>().FirstOrDefault()?.Items.OfType<TreeViewItem>().FirstOrDefault(n => n.Uid == id);
    private string? ServerId(TreeViewItem node)
    {
        ItemsControl? currentNode = node;
        while (currentNode is TreeViewItem item) { if (ServerProfile(item.Uid) is not null || connections.ContainsKey(item.Uid)) return item.Uid; currentNode = ItemsControl.ItemsControlFromItemContainer(item); }
        return null;
    }
    private WorkspaceConnection? OwnerOf(TreeViewItem node) => ServerId(node) is { } id ? connections.GetValueOrDefault(id) : null;
    private void AddSavedServer(ConnectionBookmark profile)
    {
        if (ServerNode(profile.Id) is not null) return;
        var title = ServerName(profile); var node = Node(title, new(Sections.Clusters, new(), Container: true, Caption: title), "server"); node.Header = ServerHeader(title, false); node.Uid = profile.Id;
        node.ToolTip = "Не подключено · " + Address(profile.Settings);
        if (node.Header is Panel header) foreach (var text in header.Children.OfType<TextBlock>()) text.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        ServerRoot().Items.Add(node);
    }
    private void InitializeServerConnections()
    {
        if (preferences.ServerProfilesVersion == 0 && preferences.Connections.Count == 0 && File.Exists(settingsFile) && settings.RacPath.Length > 0)
        { preferences.Connections.Add(new() { Name = Address(settings), Settings = settings.Clone() }); }
        preferences.ServerProfilesVersion = 1;
        var ids = new HashSet<string>();
        foreach (var profile in preferences.Connections) { if (profile.Id.Length == 0 || !ids.Add(profile.Id)) { profile.Id = Guid.NewGuid().ToString("N"); ids.Add(profile.Id); } AddSavedServer(profile); }
        var selected = preferences.Connections.FirstOrDefault(b => b.Id == preferences.SelectedConnectionId) ?? preferences.Connections.FirstOrDefault();
        if (selected is not null) { RegisterPanel(selected, ConnectionPane); ShowServerSettings(selected.Id, true); }
        else { var draft = new ConnectionBookmark { Settings = settings.Clone() }; drafts[draft.Id] = draft; RegisterPanel(draft, ConnectionPane); selectedServerId = draft.Id; }
        ServerRoot().IsSelected = true;
    }
    private ConnectionPanel RegisterPanel(ConnectionBookmark profile, ConnectionPanel? panel = null)
    {
        panel ??= new ConnectionPanel(); panel.Configure(profile.Settings); panel.ConfigureProfile(profile.Name, profile.ReserveEndpoints, profile.SavePasswords);
        panel.ConnectAsync = (candidate, launch, progress, token) => ConnectServer(profile.Id, panel, candidate, launch, progress, token);
        panel.SaveProfileAsync = async () => { await SaveServerProfile(profile.Id, panel, panel.CaptureSettings()); };
        panel.DeleteProfileAsync = () => DeleteServerConfirmedAsync(profile.Id);
        panel.Completed += async () => { if (workspaceClosing) return; if (ReferenceEquals(panel, ConnectionPane)) { SetBusy(false); UpdateButtons(); } if (IsServersView) await Refresh(false, true); };
        serverPanels[profile.Id] = panel; return panel;
    }
    private ConnectionPanel PanelFor(string id)
    { if (serverPanels.TryGetValue(id, out var panel)) return panel; return RegisterPanel(ServerProfile(id) ?? throw new InvalidOperationException("Сервер не найден.")); }
    private void SelectPanel(string id)
    {
        var panel = PanelFor(id);
        if (!ReferenceEquals(panel, ConnectionPane))
        {
            ConnectionPane = panel;
            UnregisterName("ConnectionPane"); RegisterName("ConnectionPane", panel);
        }
        selectedServerId = id; preferences.SelectedConnectionId = id;
    }
    private async Task<ConnectionBookmark> SaveServerProfile(string id, ConnectionPanel panel, ConnectionSettings candidate)
    {
        candidate.Validate(); var reserves = panel.CaptureReserves();
        var name = panel.ServerName.Text.Trim(); if (name.Length == 0) name = Address(candidate);
        if (preferences.Connections.Any(b => b.Id != id && b.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Укажите другое имя: сервер с таким названием уже сохранён.");
        var profile = ServerProfile(id) ?? throw new InvalidOperationException("Профиль сервера не найден.");
        await credentialVault.SaveServerAsync(profile, candidate, panel.SavePasswords.IsChecked == true);
        profile.Name = name; profile.Settings = candidate.Clone(); profile.ReserveEndpoints = reserves.ToList();
        if (!preferences.Connections.Contains(profile)) preferences.Connections.Add(profile); drafts.Remove(id);
        AddSavedServer(profile);
        if (ServerNode(id) is { } node) { node.Header = ServerHeader(name, connections.ContainsKey(id)); node.Tag = ((Nav)node.Tag) with { Caption = name }; if (ReferenceEquals(Navigation.SelectedItem, node)) { current = (Nav)node.Tag; SectionTitle.Text = name; } if (!connections.ContainsKey(id)) node.ToolTip = "Не подключено · " + Address(candidate); }
        await SavePreferences(true);
        var runtime = connections.GetValueOrDefault(id); var changed = runtime is not null && !SameSettings(candidate, runtime.Service.Settings);
        panel.MarkProfileSaved(changed); return profile;
    }
    private static bool SameSettings(ConnectionSettings a, ConnectionSettings b)
    { var left = a.Clone(); var right = b.Clone(); left.Theme = right.Theme = ""; return JsonSerializer.Serialize(left) == JsonSerializer.Serialize(right) && left.AgentPassword == right.AgentPassword && left.ClusterPassword == right.ClusterPassword && left.InfobasePassword == right.InfobasePassword; }
    internal void BeginNewServer(bool showEditor = true)
    {
        if (writing) return;
        var previousId = SelectedServer;
        var profile = new ConnectionBookmark { Settings = new() { RacPath = settings.RacPath, RasPath = settings.RasPath, Theme = settings.Theme } }; drafts[profile.Id] = profile;
        RegisterPanel(profile); AddSavedServer(profile); ShowServerSettings(profile.Id, true); ServerNode(profile.Id)!.IsSelected = true; ConnectionPane.ServerName.Focus();
        if (showEditor) _ = OpenServerEditor(profile.Id, "Добавить сервер", true, previousId);
    }
    private void NewServer_Click(object sender, RoutedEventArgs e) => BeginNewServer();
    internal async Task OpenServerEditor(string id, string? title = null, bool returnToServerList = false, string? returnSelection = null)
    {
        if (writing || ServerProfile(id) is not { } profile) return;
        if (serverEditors.TryGetValue(id, out var existing)) { existing.Focus(); return; }
        var restoreList = returnToServerList || IsServersView; var restoreId = returnSelection ?? SelectedServer ?? id; var wasNew = !preferences.Connections.Any(p => p.Id == id);
        ShowServerSettings(id, false); var panel = PanelFor(id);
        var dialog = new ServerConnectionDialog(this, title ?? "Настройки сервера: " + ServerName(profile), panel); serverEditors[id] = dialog;
        try { await dialog.ShowAsync(); }
        finally
        {
            dialog.ReleasePanel(); serverEditors.Remove(id);
            if (!workspaceClosing && !preferences.Connections.Any(b => b.Id == id) && !panel.IsConnecting)
            {
                drafts.Remove(id); serverPanels.Remove(id); if (ServerNode(id) is { } node) ServerRoot().Items.Remove(node);
                if (selectedServerId == id) ServerRoot().IsSelected = true;
            }
            if (!workspaceClosing && restoreList)
            {
                var root = ServerRoot(); current = (Nav)root.Tag; SectionTitle.Text = "Серверы"; root.IsSelected = true; await Refresh(false, true);
                var targetId = wasNew && preferences.Connections.Any(p => p.Id == id) ? id : restoreId;
                Records.SelectedItem = table.DefaultView.Cast<DataRowView>().FirstOrDefault(row => row.Row.Table.Columns.Contains("__record") && row.Row["__record"] is RacRecord record && childTargets.TryGetValue(record.Get("__target"), out var node) && node.Uid == targetId);
            }
        }
    }
    internal Task OpenCurrentServerEditor() => OpenServerEditor(selectedServerId);
    internal void CopyServer(string id, bool showEditor = true)
    {
        if (writing || ServerProfile(id) is not { } original) return;
        var candidate = original.Settings.Clone(); candidate.AgentPassword = candidate.ClusterPassword = candidate.InfobasePassword = "";
        var prefix = ServerName(original) + " — копия"; var name = prefix; var number = 2;
        while (preferences.Connections.Concat(drafts.Values).Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) name = prefix + " " + number++;
        var profile = new ConnectionBookmark { Name = name, Settings = candidate, ReserveEndpoints = original.ReserveEndpoints.ToList() }; drafts[profile.Id] = profile;
        RegisterPanel(profile); AddSavedServer(profile); ShowServerSettings(profile.Id, true); ServerNode(profile.Id)!.IsSelected = true;
        if (showEditor) _ = OpenServerEditor(profile.Id, "Копировать сервер", true, id);
    }
    private void CopyServer_Click(object sender, RoutedEventArgs e) { if (SelectedServer is { } id) CopyServer(id); }
    private async void ServerConnect_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedServer is not { } id) return;
        var panel = PanelFor(id); if (panel.IsConnecting) panel.Cancel(); else if (connections.TryGetValue(id, out var value)) { RemoveConnection(value); if (IsServersView) await Refresh(); else ShowServerSettings(id, false); } else await ConnectServerFromInterface(id);
        if (IsServersView) await Refresh();
    }
    private async Task ConnectServerFromInterface(string id)
    {
        _ = OpenServerEditor(id); var panel = PanelFor(id);
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        foreach (var credential in new[] { panel.ClusterCredentials, panel.AgentCredentials })
            if (panel.AuthenticationMode.SelectedIndex == 0 && credential.Mode.SelectedIndex == 1 && credential.UserName.Text.Length > 0 && credential.Secret.Password.Length == 0)
            { panel.FocusCredential(credential); return; }
        await panel.SubmitAsync();
    }
    private void ShowServerSettings(string id, bool expand)
    {
        SelectPanel(id);
        if (connections.TryGetValue(id, out var connected)) ActivateConnection(connected);
        else
        {
            activeConnection = null; admin = null; profiles = null; windowsTransport = null; host = new(); current = new(Sections.Clusters, new(), Container: true, Caption: ServerProfile(id)?.Name);
            ++generation; reading?.Cancel(); refreshing = false; rows = []; childTargets.Clear(); showingChildren = false; lastRead = null; BindRows();
            var theme = settings.Theme; settings = ServerProfile(id)!.Settings.Clone(); settings.Theme = theme; ConnectionBadge.Text = "●  Не подключено"; PlatformMetric.Text = "RAC / COM"; SectionTitle.Text = ServerName(ServerProfile(id)!);
            WelcomeTitle.Text = "Сервер не подключён"; WelcomeHint.Text = "Нажмите «Подключить сервер» или откройте его настройки."; Welcome.Visibility = Visibility.Visible; Status.Text = "Сервер не подключён. Параметры восстановлены.";
        }
        if (expand) ConnectionPane.SetExpanded(true); UpdateButtons();
    }
    private void ActivateConnection(WorkspaceConnection value)
    {
        var changed = activeConnection != value; SelectPanel(value.Id);
        activeConnection = value; admin = value.Service; profiles = new(admin); host = value.Host; windowsTransport = value.Com;
        var theme = settings.Theme; settings = admin.Settings.Clone(); settings.Theme = theme; if (changed) baseNames.Clear();
        ConnectionPane.SetActiveConnection(Address(settings), ServerProfile(value.Id) is { } profile && !SameSettings(profile.Settings, settings)); EndpointLabel.Text = Address(settings);
        PlatformMetric.Text = (settings.UseWindowsAuthentication ? "COM " : "RAC ") + admin.Capabilities.Version;
        ConnectionBadge.Text = "●  " + ConsolePresentation.HeaderText(value.Agent); ConnectionBadge.SetResourceReference(TextBlock.ForegroundProperty, "Good"); Welcome.Visibility = Visibility.Collapsed;
    }
    private string ConnectionTitle(ConnectionSettings value) => preferences.Connections.FirstOrDefault(b => OperatorPreferences.ConnectionKey(b.Settings) == OperatorPreferences.ConnectionKey(value))?.Name ?? Address(value);
    private void RemoveConnection(WorkspaceConnection value)
    {
        if (scheduledCleanup?.Service == value.Service) { scheduledCleanup = null; Notify("Расписание остановлено: целевое подключение отключено."); }
        connections.Remove(value.Id); value.Com?.Dispose();
        if (!connections.Values.Any(c => ReferenceEquals(c.Host, value.Host)) && !connectingHosts.Values.Any(h => ReferenceEquals(h, value.Host))) value.Host.Dispose();
        value.Agent.Items.Clear(); value.Agent.ToolTip = "Не подключено · " + Address(ServerProfile(value.Id)?.Settings ?? value.Service.Settings);
        value.Agent.Header = ServerHeader(ServerProfile(value.Id) is { } profile ? ServerName(profile) : Address(value.Service.Settings), false);
        if (serverPanels.TryGetValue(value.Id, out var panel)) { panel.SetActiveConnection(null); if (!panel.IsConnecting) panel.ShowDisconnected(); }
        if (!preferences.Connections.Any(b => b.Id == value.Id) && ItemsControl.ItemsControlFromItemContainer(value.Agent) is ItemsControl parent) { parent.Items.Remove(value.Agent); drafts.Remove(value.Id); }
    }
    private Task DeleteServerAsync(string id)
    {
        if (ServerProfile(id) is not { } profile || writing) return Task.CompletedTask;
        if (serverPanels.GetValueOrDefault(id)?.IsConnecting == true) { Notify("Сначала отмените подключение этого сервера.", true); return Task.CompletedTask; }
        ShowServerSettings(id, true); _ = OpenServerEditor(id, "Удалить сервер"); ConnectionPane.RequestDeletion(ServerName(profile), connections.ContainsKey(id)); return Task.CompletedTask;
    }
    private async Task DeleteServerConfirmedAsync(string id)
    {
        if (ServerProfile(id) is not { } profile || writing || serverPanels.GetValueOrDefault(id)?.IsConnecting == true) return;
        if (connections.TryGetValue(id, out var runtime)) RemoveConnection(runtime);
        preferences.Connections.Remove(profile); drafts.Remove(id); serverPanels.Remove(id);
        preferences.InfobaseAuthentication.RemoveAll(entry => entry.ConnectionId == id);
        if (ServerNode(id) is { } node) ServerRoot().Items.Remove(node);
        if (serverEditors.TryGetValue(id, out var editor)) editor.Close(true);
        if (selectedServerId == id) ServerRoot().IsSelected = true;
        await SavePreferences();
    }
    private void SelectRemainingConnection()
    {
        if (connections.Values.FirstOrDefault() is { } next) { ActivateConnection(next); next.Agent.IsSelected = true; }
        else if (ServerProfile(selectedServerId) is not null) ShowServerSettings(selectedServerId, false);
        else ResetEmptyWorkspace();
    }
    private void ResetEmptyWorkspace()
    {
        activeConnection = null; admin = null; profiles = null; windowsTransport = null; host = new(); current = null;
        rows = []; childTargets.Clear(); BindRows(); ConnectionBadge.Text = "●  Не подключено"; Welcome.Visibility = Visibility.Visible;
        ConnectionPane.ShowDisconnected(); SectionTitle.Text = "Кластеры и профили"; PlatformMetric.Text = "RAC / COM"; UpdateButtons();
    }
    private void DisposeConnections()
    {
        foreach (var value in connections.Values) value.Com?.Dispose();
        foreach (var ownedHost in connections.Values.Select(c => c.Host).Append(host).Distinct()) ownedHost.Dispose(); connections.Clear();
    }
}
