using System.Diagnostics;
using System.Net.Sockets;
using RasConsole.Core.Models;

namespace RasConsole.Core.Platform;

public sealed class RasHost : IDisposable
{
    private Process? owned;
    private ConnectionSettings? ownedSettings;
    public bool Running => owned is not null && !owned.HasExited;
    public bool Matches(ConnectionSettings settings) => Running && ownedSettings is not null
        && string.Equals(ownedSettings.RasPath, settings.RasPath, StringComparison.OrdinalIgnoreCase)
        && string.Equals(ownedSettings.Endpoint, settings.Endpoint, StringComparison.OrdinalIgnoreCase)
        && string.Equals(ownedSettings.AgentEndpoint, settings.AgentEndpoint, StringComparison.OrdinalIgnoreCase);
    public async Task StartAsync(ConnectionSettings settings, CancellationToken token = default)
    {
        if (Running) throw new InvalidOperationException("Приложение уже запустило локальный RAS. Остановите его перед новым запуском.");
        settings.Validate();
        if (!File.Exists(settings.RasPath)) throw new FileNotFoundException("Выберите ras.exe из той же версии, что и агент кластера.");
        var uri = new Uri("tcp://" + settings.Endpoint);
        if (uri.Host is not "localhost" and not "127.0.0.1" and not "[::1]" and not "::1") throw new ArgumentException("Запуск локального RAS требует адреса localhost или 127.0.0.1.");
        using (var probe = new TcpClient())
        {
            try { await probe.ConnectAsync(uri.Host.Trim('[', ']'), uri.Port, token); throw new InvalidOperationException("Этот порт RAS уже занят. Подключитесь к работающему RAS или укажите другой порт."); }
            catch (SocketException) { }
        }
        var start = new ProcessStartInfo(settings.RasPath) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("cluster"); start.ArgumentList.Add("--port=" + uri.Port); start.ArgumentList.Add(settings.AgentEndpoint);
        owned = Process.Start(start) ?? throw new InvalidOperationException("Не удалось запустить RAS.");
        ownedSettings = settings.Clone();
        try
        {
            var until = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < until)
            {
                token.ThrowIfCancellationRequested();
                if (owned.HasExited) throw new InvalidOperationException("RAS завершился при запуске. Проверьте версию и адрес агента.");
                using var client = new TcpClient();
                try { await client.ConnectAsync(uri.Host.Trim('[', ']'), uri.Port, token); return; } catch (SocketException) { }
                await Task.Delay(150, token);
            }
            throw new TimeoutException("RAS не открыл порт за 15 секунд. Проверьте адрес агента.");
        }
        catch { Stop(); throw; }
    }
    public void Stop() { if (owned is not null) { try { if (!owned.HasExited) owned.Kill(true); } finally { owned.Dispose(); owned = null; ownedSettings = null; } } }
    public void Dispose() => Stop();
}
