using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace Kraska.Linux;

public sealed partial class MainWindow
{
    private async Task ServerEditor(ConnectionBookmark? existing, bool duplicate = false)
    {
        var profile = existing;
        if (profile is null || duplicate)
        {
            var candidate = profile?.Settings.Clone() ?? new ConnectionSettings(); candidate.UseWindowsAuthentication = false;
            candidate.AgentPassword = candidate.ClusterPassword = candidate.InfobasePassword = "";
            profile = new ConnectionBookmark { Name = existing is null ? "" : existing.Name + " — копия", Settings = candidate, ReserveEndpoints = existing?.ReserveEndpoints.ToList() ?? [] };
        }
        var selectedProfile = profile;
        if (connectionCards.TryGetValue(profile.Id, out var cached)) { await ShowExisting(cached); return; }
        var settings = profile.Settings;
        var name = Ui.Input(profile.Name); var endpoint = Ui.Input(settings.Endpoint); var rac = Ui.Input(settings.RacPath); var ras = Ui.Input(settings.RasPath); var agent = Ui.Input(settings.AgentEndpoint); var reserves = Ui.Input(string.Join(", ", profile.ReserveEndpoints));
        var clusterCredentials = new CredentialFields(this, "Администратор кластера", settings.ClusterUser, settings.ClusterPassword, settings.ClusterKey);
        var agentCredentials = new CredentialFields(this, "Администратор агента", settings.AgentUser, settings.AgentPassword, settings.AgentKey);
        var savePasswords = new CheckBox { Content = "Сохранять пароли", IsChecked = profile.SavePasswords, Margin = new(0, 8) };
        var local = new CheckBox { Content = "Запустить локальный RAS", IsChecked = settings.LaunchLocalRas, Margin = new(0, 8) };
        var installations = new ComboBox { ItemsSource = PlatformDiscovery.Find(), HorizontalAlignment = HorizontalAlignment.Stretch };
        installations.SelectionChanged += (_, _) => { if (installations.SelectedItem is PlatformInstallation platform) { rac.Text = platform.RacPath; ras.Text = platform.RasPath; } };
        installations.SelectedItem = installations.Items.OfType<PlatformInstallation>().FirstOrDefault(p => p.RacPath == settings.RacPath);
        var racRow = new Grid { ColumnDefinitions = new("*,8,32") }; racRow.Children.Add(rac); var chooseRac = Ui.Button("…", async () => { if (await Ui.Pick(this, false, "Выбрать rac") is { } path) { rac.Text = path; var adjacent = Path.Combine(Path.GetDirectoryName(path)!, Path.GetExtension(path) == ".exe" ? "ras.exe" : "ras"); if (File.Exists(adjacent)) ras.Text = adjacent; } }); chooseRac.Margin = new(0); Grid.SetColumn(chooseRac, 2); racRow.Children.Add(chooseRac);
        var rasRow = new Grid { ColumnDefinitions = new("*,8,32") }; rasRow.Children.Add(ras); var chooseRas = Ui.Button("…", async () => { if (await Ui.Pick(this, false, "Выбрать ras") is { } path) ras.Text = path; }); chooseRas.Margin = new(0); Grid.SetColumn(chooseRas, 2); rasRow.Children.Add(chooseRas);
        var localFields = Ui.Pair(Ui.Field("Агент 1С · сервер:порт", agent), Ui.Field("Файл ras", rasRow)); localFields.IsEnabled = local.IsChecked == true; local.IsCheckedChanged += (_, _) => localFields.IsEnabled = local.IsChecked == true;
        var tools = new StackPanel { Spacing = 0, Children = { Ui.Pair(Ui.Field("Платформа 1С", installations), Ui.Field("Файл rac", racRow)), local, localFields, Ui.Field("Резервные адреса RAS · через запятую", reserves) } };
        var clusterTab = new TabItem { Header = "Кластер", Content = clusterCredentials }; var agentTab = new TabItem { Header = "Агент", Content = agentCredentials }; var toolsTab = new TabItem { Header = "Платформа и RAS", Content = tools };
        var tabs = new TabControl { ItemsSource = new[] { clusterTab, agentTab, toolsTab }, SelectedIndex = 0, MinHeight = 210, Margin = new(0, 8, 0, 0) };
        var feedback = Ui.Text("Настройки этого сервера", true); var body = new StackPanel { Children = { Ui.Pair(Ui.Field("Имя сервера", name), Ui.Field("Адрес RAS · сервер:порт", endpoint)), tabs, savePasswords, feedback } };
        Button save = null!, submit = null!, cancel = null!;
        async Task<ConnectionSettings> Save()
        {
            var cluster = clusterCredentials.Read(); var central = agentCredentials.Read();
            var candidate = new ConnectionSettings { Endpoint = endpoint.Text?.Trim() ?? "", RacPath = rac.Text?.Trim() ?? "", RasPath = ras.Text?.Trim() ?? "", AgentEndpoint = agent.Text?.Trim() ?? "", LaunchLocalRas = local.IsChecked == true, AgentUser = central.User, AgentPassword = central.Password, AgentKey = central.Key, ClusterUser = cluster.User, ClusterPassword = cluster.Password, ClusterKey = cluster.Key, AgentAuthentication = new[] { "none", "password", "key" }[agentCredentials.Mode.SelectedIndex], ClusterAuthentication = new[] { "none", "password", "key" }[clusterCredentials.Mode.SelectedIndex] };
            if (!File.Exists(candidate.RacPath)) { tabs.SelectedItem = toolsTab; throw new ArgumentException("Выберите существующий rac."); }
            if (candidate.LaunchLocalRas && !File.Exists(candidate.RasPath)) { tabs.SelectedItem = toolsTab; throw new ArgumentException("Выберите существующий ras."); }
            candidate.Validate();
            var backup = (reserves.Text ?? "").Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            try { foreach (var address in backup) ConnectionSettings.ValidateEndpoint(address); } catch { tabs.SelectedItem = toolsTab; throw; }
            var caption = name.Text?.Trim() ?? ""; if (caption.Length == 0) caption = candidate.Endpoint;
            if (preferences.Connections.Any(p => p.Id != selectedProfile.Id && p.Name.Equals(caption, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Укажите другое имя сервера.");
            await vault.SaveServerAsync(selectedProfile, candidate, savePasswords.IsChecked == true);
            selectedProfile.Name = caption; selectedProfile.Settings = candidate; selectedProfile.ReserveEndpoints = backup;
            if (!preferences.Connections.Contains(selectedProfile)) preferences.Connections.Add(selectedProfile);
            await SavePreferences(); ServerTree(); return candidate;
        }
        save = Ui.Button("Сохранить", async () => { try { await Save(); feedback.Text = "Сохранено"; } catch (Exception ex) { feedback.Text = ex.Message; } });
        cancel = Ui.Button("Отменить подключение", () => { attempts.GetValueOrDefault(selectedProfile.Id)?.Cancel(); return Task.CompletedTask; }); cancel.IsVisible = false;
        submit = Ui.Button("Подключить", async () =>
        {
            if (attempts.ContainsKey(selectedProfile.Id)) return;
            try
            {
                var candidate = await Save();
                save.IsEnabled = submit.IsEnabled = clusterCredentials.IsEnabled = agentCredentials.IsEnabled = tools.IsEnabled = name.IsEnabled = endpoint.IsEnabled = savePasswords.IsEnabled = false; cancel.IsVisible = true;
                await ConnectServer(selectedProfile, candidate, text => feedback.Text = text); feedback.Text = "Подключено: " + candidate.Endpoint;
            }
            catch (OperationCanceledException) { feedback.Text = "Подключение отменено. Данные сохранены."; }
            catch (Exception ex) { feedback.Text = ex.Message; }
            finally { save.IsEnabled = submit.IsEnabled = clusterCredentials.IsEnabled = agentCredentials.IsEnabled = tools.IsEnabled = name.IsEnabled = endpoint.IsEnabled = savePasswords.IsEnabled = true; cancel.IsVisible = false; UpdateButtons(); }
        });
        var card = BuildCard(existing is null ? "Добавить сервер" : duplicate ? "Копировать сервер" : "Настройки сервера: " + selectedProfile.Name, body, [save, cancel, submit]);
        connectionCards[selectedProfile.Id] = card; await ShowExisting(card);
        if (!preferences.Connections.Contains(selectedProfile) && !attempts.ContainsKey(selectedProfile.Id)) connectionCards.Remove(selectedProfile.Id);
    }
    private async Task ShowExisting(Control card)
    {
        if (overlay.IsVisible) throw new InvalidOperationException("Закройте текущую карточку.");
        var completion = new TaskCompletionSource<bool>(); cardCompletion = completion; overlay.Children.Add(card); overlay.IsVisible = true; workspace.IsEnabled = false; await completion.Task;
    }
    private async Task ConnectServer(ConnectionBookmark profile, ConnectionSettings candidate, Action<string> progress)
    {
        using var source = new CancellationTokenSource(); attempts[profile.Id] = source;
        var host = connections.Values.Select(c => c.Host).FirstOrDefault(h => h.Matches(candidate)) ?? new RasHost(); pendingHosts[profile.Id] = host;
        try
        {
            ServerTree();
            progress("Чтение возможностей RAC…");
            if (PlatformDiscovery.MissingComponent(candidate.RacPath) is { } missing) throw new InvalidOperationException(missing);
            if (candidate.LaunchLocalRas && !host.Running) { progress("Запуск локального RAS…"); await host.StartAsync(candidate, source.Token); }
            var capabilities = await CapabilityProvider.DiscoverCachedAsync(candidate.RacPath, new RacTransport(candidate), source.Token); capabilities.Version = PlatformDiscovery.Find().FirstOrDefault(p => p.RacPath == candidate.RacPath)?.Version ?? "RAC";
            AdministrationService? service = null; Exception? error = null;
            foreach (var endpoint in new[] { candidate.Endpoint }.Concat(candidate.LaunchLocalRas ? [] : profile.ReserveEndpoints).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                source.Token.ThrowIfCancellationRequested();
                try
                {
                    var target = candidate.Clone(); target.Endpoint = endpoint;
                    var trial = new AdministrationService(new ReadCacheTransport(new JournalTransport(new RacTransport(target), target, journal)), capabilities, target);
                    trial.InfobaseAuthentication = context => context.Cluster is { } cluster && context.Infobase is { } database ? vault.Find(profile.Id, cluster, database) : null;
                    progress("Проверка " + endpoint + "…"); await trial.ListAsync(Sections.Clusters, new(), source.Token); service = trial; break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { error = ex; }
            }
            if (service is null) throw error ?? new InvalidOperationException("RAS недоступен.");
            source.Token.ThrowIfCancellationRequested();
            if (connections.Remove(profile.Id, out var previous) && !ReferenceEquals(previous.Host, host) && !connections.Values.Any(c => ReferenceEquals(c.Host, previous.Host))) previous.Host.Dispose();
            connections[profile.Id] = new(service, host);
            var branch = roots.FirstOrDefault()?.Children.FirstOrDefault(n => n.ServerId == profile.Id);
            if (branch is not null) { branch.Children.Clear(); if (current?.ServerId == profile.Id && current.Section is not null) tree.SelectedItem = branch; }
            ServerTree(); status.Text = "Подключено: " + profile.Name;
        }
        catch { if (!connections.Values.Any(c => ReferenceEquals(c.Host, host)) && !pendingHosts.Any(p => p.Key != profile.Id && ReferenceEquals(p.Value, host))) host.Dispose(); throw; }
        finally { attempts.Remove(profile.Id); pendingHosts.Remove(profile.Id); if(!closing)ServerTree(); }
    }
    private async Task ConnectSelected()
    {
        if (SelectedServer() is not { } profile) return;
        if (attempts.TryGetValue(profile.Id, out var attempt)) { attempt.Cancel(); return; }
        if (connections.Remove(profile.Id, out var connection)) { if (!connections.Values.Any(c => ReferenceEquals(c.Host, connection.Host)) && !pendingHosts.Values.Any(h => ReferenceEquals(h, connection.Host))) connection.Host.Dispose(); if (schedule?.Server == profile.Id) schedule = null; ServerTree(); return; }
        await ServerEditor(profile);
    }
    private async Task DeleteServer()
    {
        if (SelectedServer() is not { } profile || !await Confirm("Удалить сервер «" + profile.Name + "» и его сохранённые настройки?", "Удалить сервер")) return;
        attempts.GetValueOrDefault(profile.Id)?.Cancel();
        if (connections.Remove(profile.Id, out var connected) && !connections.Values.Any(c => ReferenceEquals(c.Host, connected.Host)) && !pendingHosts.Any(p => p.Key != profile.Id && ReferenceEquals(p.Value, connected.Host))) connected.Host.Dispose();
        preferences.Connections.Remove(profile); preferences.InfobaseAuthentication.RemoveAll(e => e.ConnectionId == profile.Id); connectionCards.Remove(profile.Id); await SavePreferences(); current = null; ServerTree();
    }
}
