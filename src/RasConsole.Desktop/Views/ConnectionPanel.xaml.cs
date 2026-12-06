using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RasConsole.Core.Com;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;

namespace RasConsole.Desktop.Views;

public partial class ConnectionPanel : UserControl
{
    public static readonly DependencyProperty TrailingActionsProperty = DependencyProperty.Register(nameof(TrailingActions), typeof(object), typeof(ConnectionPanel));
    public object? TrailingActions { get => GetValue(TrailingActionsProperty); set => SetValue(TrailingActionsProperty, value); }
    private CancellationTokenSource? attempt;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch elapsed = new();
    private string stage = "";
    private bool expanded = true;
    private ConnectionSettings initial = new();
    public bool IsConnecting { get; private set; }
    public bool IsExpanded => expanded;
    public bool IsDirty { get; private set; }
    public Func<Task>? SaveProfileAsync { get; set; }
    internal Func<Task>? DeleteProfileAsync { get; set; }
    private bool configuring;
    private string? activeAddress;
    private bool savedPending;
    private bool editorMode;
    internal bool AreInputsEnabled => ConnectionLocation.IsEnabled;
    private void SetInputsEnabled(bool value)
    {
        ConnectionLocation.IsEnabled = ClusterCredentials.IsEnabled = AgentCredentials.IsEnabled = InfobaseCredentials.IsEnabled = RasTools.IsEnabled = SavePasswords.IsEnabled = value;
    }
    internal void SetEditorMode(bool value)
    {
        editorMode = value; PanelHeader.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        CancelConnect.Content = value ? "Отменить подключение" : "Отмена";
        var surface = (Border)Content; surface.SetResourceReference(Border.BackgroundProperty, value ? "Surface" : "Bg"); surface.BorderThickness = value ? new(0) : new(0, 0, 0, 1);
        FooterRow.Visibility = value ? Visibility.Collapsed : IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        if (value) { Fields.Visibility = Visibility.Visible; if (IsConnecting || StageText.Text.StartsWith("Подключено", StringComparison.Ordinal)) ProgressDetails.Visibility = Visibility.Visible; }
    }
    public Func<ConnectionSettings, bool, IProgress<string>, CancellationToken, Task<string>>? ConnectAsync { get; set; }
    public TextBox AgentUser => AgentCredentials.UserName;
    public PasswordBox AgentPassword => AgentCredentials.Secret;
    public TextBox AgentKey => AgentCredentials.KeyPath;
    public TextBox ClusterUser => ClusterCredentials.UserName;
    public PasswordBox ClusterPassword => ClusterCredentials.Secret;
    public TextBox ClusterKey => ClusterCredentials.KeyPath;
    public TextBox InfobaseUser => InfobaseCredentials.UserName;
    public PasswordBox InfobasePassword => InfobaseCredentials.Secret;

    public ConnectionPanel()
    {
        InitializeComponent();
        RacPath.TextChanged += (_, _) => UpdatePlatformSummary();
        SavePasswords.Checked += (_, _) => MarkDirty(); SavePasswords.Unchecked += (_, _) => MarkDirty();
        AgentCredentials.Changed += (_, _) => UpdateCredentialSummary();
        InfobaseCredentials.Changed += (_, _) => UpdateCredentialSummary();
        UpdateAuthenticationMode(); UpdateCredentialSummary(); UpdatePlatformSummary();
        Fields.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => MarkDirty()));
        Fields.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, e) => { if (e.OriginalSource is ComboBox) MarkDirty(); }));
        Fields.AddHandler(CheckBox.CheckedEvent, new RoutedEventHandler((_, _) => MarkDirty()));
        Fields.AddHandler(CheckBox.UncheckedEvent, new RoutedEventHandler((_, _) => MarkDirty()));
        timer.Tick += (_, _) => UpdateSummary();
    }

    public void Configure(ConnectionSettings settings)
    {
        if (IsConnecting) throw new InvalidOperationException("Дождитесь окончания подключения или отмените его.");
        configuring = true;
        ShowDisconnected();
        LaunchRas.IsChecked = settings.LaunchLocalRas;
        initial = settings.Clone();
        Endpoint.Text = settings.Endpoint; RacPath.Text = settings.RacPath; RasPath.Text = settings.RasPath; AgentEndpoint.Text = settings.AgentEndpoint;
        ClusterCredentials.Configure(settings.ClusterUser, settings.ClusterPassword, settings.ClusterKey, showPasswordByDefault: true);
        AgentCredentials.Configure(settings.AgentUser, settings.AgentPassword, settings.AgentKey);
        InfobaseCredentials.Configure("", "", allowKey: false);
        static void SetMode(CredentialFields fields, string mode) { if (mode is "none" or "password" or "key") fields.Mode.SelectedIndex = mode == "none" ? 0 : mode == "key" ? 2 : 1; }
        SetMode(ClusterCredentials, settings.ClusterAuthentication); SetMode(AgentCredentials, settings.AgentAuthentication);
        ClusterTab.IsSelected = true;
        var installations = PlatformDiscovery.Find(); Installations.ItemsSource = installations;
        var selected = installations.FirstOrDefault(p => string.Equals(p.RacPath, settings.RacPath, StringComparison.OrdinalIgnoreCase));
        if (selected is not null)
        {
            Installations.SelectedItem = selected;
            if (settings.RasPath.Length > 0) RasPath.Text = settings.RasPath;
        }
        else if (string.IsNullOrWhiteSpace(settings.RacPath) && installations.Count > 0) Installations.SelectedIndex = 0;
        WindowsAgentEndpoint.Text = settings.AgentEndpoint;
        AuthenticationMode.SelectedIndex = settings.UseWindowsAuthentication ? 1 : 0;
        UpdateAuthenticationMode(); UpdateCredentialSummary();
        Summary.Text = settings.UseWindowsAuthentication ? settings.AgentEndpoint + " · Windows" : settings.Endpoint;
        configuring = false; IsDirty = false;
    }
    internal void ConfigureProfile(string name, IEnumerable<string> reserves, bool savePasswords = false)
    {
        configuring = true; ServerProfileFields.Visibility = SaveProfile.Visibility = Visibility.Visible;
        ServerName.Text = name; ReserveAddresses.Text = string.Join(", ", reserves); SavePasswords.IsChecked = savePasswords; configuring = false;
        ReserveSection.Visibility = AuthenticationMode.SelectedIndex == 1 ? Visibility.Collapsed : Visibility.Visible;
        IsDirty = false; UpdateProfileHint();
    }
    private void MarkDirty() { if (configuring || ServerProfileFields.Visibility != Visibility.Visible) return; IsDirty = true; UpdateProfileHint(); }
    internal void MarkProfileSaved(bool reconnect = false) { IsDirty = false; savedPending = reconnect; UpdateProfileHint(); if (!reconnect) ProfileHint.Text = SavePasswords.IsChecked == true ? "Сохранено. Пароли защищены учётной записью ОС." : "Сохранено. Пароли действуют до закрытия приложения."; }
    internal void SetActiveConnection(string? address, bool reconnect = false)
    {
        activeAddress = address;
        if (address is not null && !IsConnecting) { Summary.Text = "Подключено: " + address; SetSubmitCaption("Переподключить"); }
        savedPending = reconnect; UpdateProfileHint();
    }
    private void UpdateProfileHint()
    {
        if (ServerProfileFields.Visibility == Visibility.Visible) ConnectionTitle.Text = ServerName.Text.Trim() is { Length: > 0 } name ? name : "Новый сервер";
        ProfileHint.Text = IsDirty ? "Есть несохранённые изменения" + (activeAddress is null ? "" : ". Работает: " + activeAddress) : savedPending ? "Сохранено. Изменения применятся после переподключения." : activeAddress is null ? "Настройки этого сервера · не подключён" : "Действующее подключение: " + activeAddress;
    }
    private async void SaveProfile_Click(object sender, RoutedEventArgs e)
    { if (SaveProfileAsync is null || IsConnecting) return; SaveProfile.IsEnabled = false; try { await SaveProfileAsync(); } catch (Exception ex) { ShowError(ex.Message); } finally { SaveProfile.IsEnabled = true; } }
    internal void RequestDeletion(string name, bool connected)
    { if (IsConnecting) return; DeleteQuestion.Text = connected ? "Отключить сервер «" + name + "» и удалить его сохранённые настройки?" : "Удалить сервер «" + name + "» из дерева и сохранённых настроек?"; DeleteConfirmation.Visibility = Visibility.Visible; SetInputsEnabled(false); FooterRow.IsEnabled = HeaderSubmit.IsEnabled = SaveProfile.IsEnabled = Submit.IsEnabled = false; CancelDelete.Focus(); }
    private void CancelDelete_Click(object sender, RoutedEventArgs e) => CloseDeletion();
    internal void CancelPendingDeletion() { if (DeleteConfirmation.Visibility == Visibility.Visible) CloseDeletion(); }
    private void CloseDeletion() { DeleteConfirmation.Visibility = Visibility.Collapsed; SetInputsEnabled(true); FooterRow.IsEnabled = HeaderSubmit.IsEnabled = SaveProfile.IsEnabled = Submit.IsEnabled = true; }
    private async void ConfirmDelete_Click(object sender, RoutedEventArgs e)
    { if (DeleteProfileAsync is null) return; ConfirmDelete.IsEnabled = CancelDelete.IsEnabled = false; try { await DeleteProfileAsync(); CloseDeletion(); } catch (Exception ex) { ShowError(ex.Message); } finally { ConfirmDelete.IsEnabled = CancelDelete.IsEnabled = true; } }

    public void Toggle() => SetExpanded(!expanded);
    public void SetExpanded(bool value)
    {
        expanded = value;
        Fields.Visibility = value || editorMode ? Visibility.Visible : Visibility.Collapsed; FooterRow.Visibility = value && !editorMode ? Visibility.Visible : Visibility.Collapsed;
        ToggleButton.Icon = value ? "up" : "down";
        ToggleButton.Content = value ? "Свернуть параметры" : "Развернуть параметры";
        UpdateActions();
    }
    private void UpdateActions()
    {
        HeaderSubmit.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        CancelConnect.Visibility = expanded && IsConnecting ? Visibility.Visible : Visibility.Collapsed;
        HeaderCancel.Visibility = !expanded && IsConnecting ? Visibility.Visible : Visibility.Collapsed;
    }
    private void SetSubmitCaption(string caption) => Submit.Content = HeaderSubmit.Content = caption;
    public void Cancel() => attempt?.Cancel();
    public void ShowDisconnected()
    {
        StageText.Text = "Отключено"; StageText.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        DetailText.Text = "Измените параметры или подключитесь снова."; SetSubmitCaption("Подключить"); Summary.Text = "Отключено"; ProgressDetails.Visibility = Visibility.Collapsed;
    }
    public async Task SubmitAsync()
    {
        if (IsConnecting || ConnectAsync is null || DeleteConfirmation.Visibility == Visibility.Visible) return;
        ConnectionSettings settings;
        try { settings = CaptureSettings(); }
        catch (Exception ex) { ShowError(ex.Message); return; }
        IsConnecting = true; SetInputsEnabled(false); SaveProfile.IsEnabled = Submit.IsEnabled = HeaderSubmit.IsEnabled = false; SetSubmitCaption("Подключение…");
        HeaderSpinner.Visibility = Visibility.Visible; UpdateActions();
        StageText.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        ProgressDetails.Visibility = editorMode ? Visibility.Visible : Visibility.Collapsed; elapsed.Restart(); timer.Start();
        attempt = new(); var source = attempt; var token = source.Token; CancelConnect.IsEnabled = HeaderCancel.IsEnabled = true;
        void Report(string text)
        {
            if (!IsConnecting || !ReferenceEquals(attempt, source) || token.IsCancellationRequested) return;
            stage = text; StageText.Text = text; DetailText.Text = editorMode ? "Можно закрыть карточку или отменить подключение." : "Можно свернуть панель или отменить подключение."; UpdateSummary();
        }
        Report("Проверяем параметры подключения…");
        try
        {
            var result = await ConnectAsync(settings, !settings.UseWindowsAuthentication && LaunchRas.IsChecked == true, new Progress<string>(Report), token);
            token.ThrowIfCancellationRequested();
            StageText.Text = "Подключено к " + (activeAddress ?? (settings.UseWindowsAuthentication ? settings.AgentEndpoint : settings.Endpoint)); StageText.SetResourceReference(TextBlock.ForegroundProperty, "Good");
            DetailText.Text = result; Summary.Text = StageText.Text; SetSubmitCaption("Переподключить");
            if (editorMode) ProgressDetails.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            StageText.Text = "Подключение отменено"; DetailText.Text = "Введённые данные сохранены. Можно повторить попытку."; Summary.Text = StageText.Text;
            SetSubmitCaption("Повторить");
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally
        {
            timer.Stop(); elapsed.Stop(); IsConnecting = false; SetInputsEnabled(true); SaveProfile.IsEnabled = Submit.IsEnabled = HeaderSubmit.IsEnabled = true;
            HeaderSpinner.Visibility = Visibility.Collapsed; UpdateActions();
            source.Dispose(); attempt = null; Completed?.Invoke();
        }
    }
    private void ShowError(string text)
    {
        SetExpanded(true);
        StageText.Text = "Не удалось подключиться"; StageText.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        ProgressDetails.Visibility = Visibility.Visible;
        DetailText.Text = text; Summary.Text = activeAddress is null ? "Проверьте адрес и данные входа" : "Работает: " + activeAddress + " · ошибка переподключения"; SetSubmitCaption("Повторить");
    }
    private void UpdateSummary() => Summary.Text = stage + " · " + elapsed.Elapsed.ToString(@"m\:ss");
    private ConnectionSettings ReadSettings()
    {
        var windows = AuthenticationMode.SelectedIndex == 1;
        CredentialValues Read(CredentialFields fields)
        {
            if (windows) return new();
            try { return fields.Read(); }
            catch (CredentialInputException ex)
            {
                FocusCredential(fields, ex.Field); throw;
            }
        }
        var cluster = Read(ClusterCredentials);
        var agent = Read(AgentCredentials);
        var infobase = new CredentialValues();
        return new()
        {
            RacPath = RacPath.Text.Trim(), RasPath = RasPath.Text.Trim(), Endpoint = Endpoint.Text.Trim(),
            AgentEndpoint = windows ? WindowsAgentEndpoint.Text.Trim() : AgentEndpoint.Text.Trim(), UseWindowsAuthentication = windows,
            AgentUser = agent.User, AgentPassword = agent.Password, AgentKey = agent.Key,
            ClusterUser = cluster.User, ClusterPassword = cluster.Password, ClusterKey = cluster.Key,
            InfobaseUser = infobase.User, InfobasePassword = infobase.Password, Theme = initial.Theme
            , LaunchLocalRas = !windows && LaunchRas.IsChecked == true
            , ClusterAuthentication = windows ? "none" : new[] { "none", "password", "key" }[Math.Max(0, ClusterCredentials.Mode.SelectedIndex)]
            , AgentAuthentication = windows ? "none" : new[] { "none", "password", "key" }[Math.Max(0, AgentCredentials.Mode.SelectedIndex)]
            , InfobaseAuthentication = windows ? "none" : new[] { "none", "password", "key" }[Math.Max(0, InfobaseCredentials.Mode.SelectedIndex)]
        };
    }
    internal void FocusCredential(CredentialFields fields, Control? field = null)
    {
        (ReferenceEquals(fields, AgentCredentials) ? AgentTab : ReferenceEquals(fields, InfobaseCredentials) ? InfobaseTab : ClusterTab).IsSelected = true;
        FocusField(field ?? (fields.Mode.SelectedIndex == 2 ? fields.KeyPath : fields.VisibleSecret.Visibility == Visibility.Visible ? fields.VisibleSecret : fields.Secret));
    }
    private void FocusField(Control field, bool rasTab = false)
    { SetExpanded(true); if (rasTab) RasTab.IsSelected = true; UpdateLayout(); field.BringIntoView(); field.Focus(); }
    internal ConnectionSettings CaptureSettings()
    {
        var result = ReadSettings();
        if (!result.UseWindowsAuthentication)
        {
            if (!File.Exists(result.RacPath)) { FocusField(RacPath, true); throw new InvalidOperationException("Выберите существующий rac.exe из платформы 1С."); }
            try { ConnectionSettings.ValidateEndpoint(result.Endpoint); } catch { FocusField(Endpoint); throw; }
            if (result.LaunchLocalRas && !File.Exists(result.RasPath)) { FocusField(RasPath, true); throw new FileNotFoundException("Выберите ras.exe из той же версии, что и агент кластера."); }
        }
        try { if (result.UseWindowsAuthentication || result.LaunchLocalRas) ConnectionSettings.ValidateEndpoint(result.AgentEndpoint); }
        catch { FocusField(result.UseWindowsAuthentication ? WindowsAgentEndpoint : AgentEndpoint, !result.UseWindowsAuthentication); throw; }
        return result;
    }
    internal IReadOnlyList<string> CaptureReserves()
    { var values = ReserveAddresses.Text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); try { if (AuthenticationMode.SelectedIndex == 0) foreach (var value in values) ConnectionSettings.ValidateEndpoint(value); } catch { FocusField(ReserveAddresses, true); throw; } return values; }
    internal event Action? Completed;
    private void AuthenticationMode_Changed(object sender, SelectionChangedEventArgs e) => UpdateAuthenticationMode();
    private void UpdateAuthenticationMode()
    {
        if (WindowsConnectionFields is null || RasConnectionFields is null || ConnectionTabs is null || ComDetails is null) return;
        var windows = AuthenticationMode.SelectedIndex == 1;
        WindowsConnectionFields.Visibility = ComDetails.Visibility = windows ? Visibility.Visible : Visibility.Collapsed;
        RasConnectionFields.Visibility = ConnectionTabs.Visibility = windows ? Visibility.Collapsed : Visibility.Visible;
        ConnectionTitle.Text = windows ? "Windows / COM" : "RAS";
        if (ServerProfileFields.Visibility == Visibility.Visible) ReserveSection.Visibility = windows ? Visibility.Collapsed : Visibility.Visible;
        UpdateProfileHint();
        UpdatePlatformSummary();
        if (!windows) return;
        using var identity = WindowsIdentity.GetCurrent();
        WindowsAccount.Text = identity.Name;
        try { var info = WindowsComTransport.RegisteredConnector(); ComInformation.Text = "COM 1С " + info.Version + " · " + info.Path; }
        catch (InvalidOperationException ex) { ComInformation.Text = ex.Message; }
    }
    private void UpdateCredentialSummary()
    {
        if (AgentTab is null || InfobaseTab is null) return;
        AgentTab.Header = AgentCredentials.Mode.SelectedIndex == 0 ? "Агент" : "Агент · задан";
        InfobaseTab.Header = InfobaseCredentials.Mode.SelectedIndex == 0 ? "База" : "База · задана";
        AgentTab.ToolTip = "Администратор агента: " + AgentCredentials.Summary;
        InfobaseTab.ToolTip = "Администратор базы: " + InfobaseCredentials.Summary;
    }
    private void UpdatePlatformSummary()
    {
        if (PlatformSummary is null || RacPath is null) return;
        var path = RacPath.Text.Trim();
        var selected = Installations.SelectedItem as PlatformInstallation;
        PlatformSummary.Text = AuthenticationMode.SelectedIndex == 1 ? "Windows / COM" : selected is not null && string.Equals(selected.RacPath, path, StringComparison.OrdinalIgnoreCase) ? "Платформа " + selected.Version : path.Length == 0 ? "Платформа не выбрана" : "Свой rac.exe";
        PlatformSummary.ToolTip = path;
    }
    private async void Fields_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DeleteConfirmation.Visibility == Visibility.Visible) { e.Handled = true; CloseDeletion(); return; }
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || IsConnecting || !IsExpanded) return;
        if (ReferenceEquals(e.OriginalSource, ServerName) || ReferenceEquals(e.OriginalSource, ReserveAddresses)) return;
        if (e.OriginalSource is TextBox or PasswordBox && Fields.IsAncestorOf((DependencyObject)e.OriginalSource))
        { e.Handled = true; await SubmitAsync(); }
    }
    private void Toggle_Click(object sender, RoutedEventArgs e) => Toggle();
    private async void Submit_Click(object sender, RoutedEventArgs e) => await SubmitAsync();
    private void Cancel_Click(object sender, RoutedEventArgs e) { Cancel(); CancelConnect.IsEnabled = HeaderCancel.IsEnabled = false; }
    private void Installation_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Installations.SelectedItem is PlatformInstallation p) { RacPath.Text = p.RacPath; RasPath.Text = p.RasPath; }
        UpdatePlatformSummary();
    }
    private void Launch_Changed(object sender, RoutedEventArgs e) { if (LocalFields is not null) LocalFields.IsEnabled = LaunchRas.IsChecked == true; }
    private void BrowseRac_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow owner && owner.FileDialogs.Pick(owner, new(false, ".exe", RacPath.Text, Title: "Выбрать rac.exe")) is { } path)
        { RacPath.Text = path; var ras = Path.Combine(Path.GetDirectoryName(path)!, "ras.exe"); if (File.Exists(ras)) RasPath.Text = ras; }
    }
    private void BrowseRas_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow owner && owner.FileDialogs.Pick(owner, new(false, ".exe", RasPath.Text, Title: "Выбрать ras.exe")) is { } path) RasPath.Text = path;
    }
}
