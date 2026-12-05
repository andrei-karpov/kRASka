using System.Diagnostics;
using RasConsole.Core.Com;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;
using RasConsole.Desktop.Views;

namespace RasConsole.Desktop;

public partial class MainWindow
{
    private async Task<string> ConnectServer(string id, ConnectionPanel source, ConnectionSettings candidate, bool launch, IProgress<string> progress, CancellationToken cancellationToken)
    {
        if (writing) throw new InvalidOperationException("Дождитесь окончания записи.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellationToken); var token = linked.Token;
        var saved = await SaveServerProfile(id, source, candidate);
        token.ThrowIfCancellationRequested();
        var candidateHost = connections.Values.Select(c => c.Host).FirstOrDefault(h => h.Matches(candidate)) ?? new RasHost();
        var sharedHost = connections.Values.Any(c => ReferenceEquals(c.Host, candidateHost));
        connectingHosts[id] = candidateHost;
        WindowsComTransport? candidateCom = null; var installed = false;
        if (!sharedHost) pendingHosts.Add(candidateHost);
        if (ReferenceEquals(source, ConnectionPane)) { ++generation; reading?.Cancel(); UpdateButtons(); SetBusy(true, "Подключение «" + saved.Name + "»…"); }
        try
        {
            candidate.Theme = settings.Theme;
            if (!candidate.UseWindowsAuthentication && PlatformDiscovery.MissingComponent(candidate.RacPath) is { } missing) throw new InvalidOperationException(missing);
            if (launch && !candidate.UseWindowsAuthentication && !candidateHost.Running)
            {
                var occupied = connections.Values.FirstOrDefault(c => c.Host.Running && c.Service.Settings.Endpoint.Equals(candidate.Endpoint, StringComparison.OrdinalIgnoreCase));
                if (occupied is not null) throw new InvalidOperationException("Адрес локального RAS " + candidate.Endpoint + " занят сервером «" + (ServerProfile(occupied.Id)?.Name ?? Address(occupied.Service.Settings)) + "». Укажите другой свободный порт. Действующее подключение сохранено.");
                progress.Report("Запускаем локальный RAS «" + saved.Name + "»…"); await candidateHost.StartAsync(candidate, token);
            }
            progress.Report("Читаем возможности выбранной платформы…");
            IRacTransport transport; PlatformCapabilities capabilities;
            if (candidate.UseWindowsAuthentication)
            {
                candidateCom = new WindowsComTransport(candidate); pendingComs.Add(candidateCom);
                capabilities = await candidateCom.DiscoverAsync(token); transport = candidateCom;
            }
            else
            {
                transport = new RacTransport(candidate); capabilities = await CapabilityProvider.DiscoverCachedAsync(candidate.RacPath, transport, token);
                capabilities.Version = FileVersionInfo.GetVersionInfo(candidate.RacPath).FileVersion ?? "неизвестна";
            }
            var service = new AdministrationService(new ReadCacheTransport(new JournalTransport(transport, candidate, journal)), capabilities, candidate);
            var endpoints = new[] { candidate.Endpoint }.Concat(!launch && !candidate.UseWindowsAuthentication ? saved.ReserveEndpoints : []).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            Exception? lastError = null; string version = ""; IReadOnlyList<RacRecord> clusters = [];
            foreach (var endpoint in endpoints)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var target = candidate.Clone(); target.Endpoint = endpoint;
                    if (!candidate.UseWindowsAuthentication) service = new(new ReadCacheTransport(new JournalTransport(new RacTransport(target), target, journal)), capabilities, target);
                    progress.Report("Проверяем " + Address(target) + "…");
                    version = await service.ExecuteAsync("agent version", new(), token: token); clusters = await service.ListAsync(Sections.Clusters, new(), token);
                    candidate = target; lastError = null; break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { lastError = ex; }
            }
            if (lastError is not null) throw lastError; token.ThrowIfCancellationRequested();
            var foreground = ReferenceEquals(source, ConnectionPane) && (serverEditors.ContainsKey(id) || Navigation.SelectedItem is System.Windows.Controls.TreeViewItem node && ServerId(node) == id);
            InstallWorkspace(service, clusters, true, id, candidateHost, candidateCom, foreground); installed = true;
            source.SetActiveConnection(Address(candidate));
            if (foreground)
            {
                settings = candidate.Clone(); PlatformMetric.Text = (candidate.UseWindowsAuthentication ? "COM " : "RAC ") + capabilities.Version;
                Status.Text = "Подключено: " + saved.Name + " · " + Address(candidate); SectionHint.Text = "Выберите кластер в дереве.";
                if (candidateCom?.ProfilesUnavailableReason is { } reason) Notify(reason, true);
            }
            return "Агент " + version.Trim() + " · " + (candidate.UseWindowsAuthentication ? "Windows / " : "RAC ") + capabilities.Version + " · Кластеров: " + clusters.Count;
        }
        catch
        {
            if (!installed) { candidateCom?.Dispose(); if (!sharedHost) candidateHost.Dispose(); }
            if (!workspaceClosing && ReferenceEquals(source, ConnectionPane))
            { Status.Text = token.IsCancellationRequested ? "Подключение отменено: " + saved.Name : "Не удалось подключиться: " + saved.Name + ". Действующие соединения сохранены."; }
            throw;
        }
        finally
        {
            pendingHosts.Remove(candidateHost); if (candidateCom is not null) pendingComs.Remove(candidateCom);
            connectingHosts.Remove(id);
            if (!installed && !connections.Values.Any(c => ReferenceEquals(c.Host, candidateHost)) && !connectingHosts.Values.Any(h => ReferenceEquals(h, candidateHost))) candidateHost.Dispose();
            if (!workspaceClosing && ReferenceEquals(source, ConnectionPane)) { SetBusy(false); UpdateButtons(); }
        }
    }
}
