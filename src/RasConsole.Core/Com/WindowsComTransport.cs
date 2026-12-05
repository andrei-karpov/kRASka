using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Com;

public sealed record ComConnectorInfo(string Path, string Version);
public sealed record ComRequest(string Endpoint, string[] Command, Dictionary<string, string> Options);
public sealed record ComResponse(string? Output, string? Error, bool OutcomeUnknown = false);

public sealed class WindowsComTransport : IRacTransport, IDisposable
{
    public const string Protocol = "RasConsole.Com/1 ";
    private readonly ConnectionSettings settings;
    private readonly string executable;
    private readonly SemaphoreSlim gate = new(1);
    private Process? worker;
    private readonly object workerSync = new();
    private readonly CancellationTokenSource lifetime = new();
    private volatile bool disposed;
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(45);
    public ComConnectorInfo Connector { get; }
    public string? ProfilesUnavailableReason { get; private set; }
    public bool ProtectedClusterWindowsAuthentication { get; private set; }

    public WindowsComTransport(ConnectionSettings settings, string? executable = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows-вход через COM доступен только в Windows.");
        this.settings = settings.Clone();
        this.executable = executable ?? Environment.ProcessPath ?? throw new InvalidOperationException("Не определён путь к приложению.");
        Connector = RegisteredConnector();
    }

    [SupportedOSPlatform("windows")]
    public static ComConnectorInfo RegisteredConnector()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64);
        using var clsid = root.OpenSubKey(@"V83.COMConnector\CLSID");
        var id = clsid?.GetValue(null)?.ToString();
        using var registration = id is null ? null : root.OpenSubKey(@"CLSID\" + id + @"\InprocServer32");
        var path = registration?.GetValue(null)?.ToString()?.Trim('"');
        if (path is null || !File.Exists(path)) throw new InvalidOperationException("Не найден COM-интерфейс 1С x64 (V83.COMConnector). Установите компонент COM-соединения платформы той же версии, что и сервер.");
        return new(path, FileVersionInfo.GetVersionInfo(path).FileVersion ?? "неизвестна");
    }

    public async Task<PlatformCapabilities> DiscoverAsync(CancellationToken token)
    {
        var clusters = RacOutput.Parse(await ExecuteAsync(["cluster", "list"], cancellationToken: token));
        // Аутентификация проверяется на самом кластере, а не только на открытом порту агента.
        if (clusters.Count > 0)
        {
            RacRecord? accessible = null; Exception? denied = null;
            foreach (var cluster in clusters)
            {
                try { await ExecuteAsync(["server", "list"], new Dictionary<string, string> { ["cluster"] = cluster.Get("cluster") }, token); accessible = cluster; break; }
                catch (RacException ex) { denied = ex; }
            }
            if (accessible is null) throw new InvalidOperationException("Текущий пользователь Windows не прошёл аутентификацию администратора ни одного кластера. Проверьте привязку пользователя ОС в свойствах администратора.", denied);
            // Доступ без зарегистрированных администраторов — это вход по умолчанию, а не доказательство SSO.
            ProtectedClusterWindowsAuthentication = RacOutput.Parse(await ExecuteAsync(["cluster", "admin", "list"], new Dictionary<string, string> { ["cluster"] = accessible.Get("cluster") }, token)).Count > 0;
            var timeout = Timeout;
            try { Timeout = TimeSpan.FromSeconds(5); await ExecuteAsync(["profile", "list"], new Dictionary<string, string> { ["cluster"] = accessible.Get("cluster") }, token); }
            catch (RacException ex)
            {
                ProfilesUnavailableReason = "Профили безопасности недоступны через выбранный COM-интерфейс: " + ex.Message;
            }
            finally { Timeout = timeout; }
        }
        return ComCommandCatalog.Capabilities(Connector.Version, ProfilesUnavailableReason is null);
    }

    public async Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        deadline.CancelAfter(Timeout);
        await gate.WaitAsync(deadline.Token).ConfigureAwait(false);
        var sent = false;
        try
        {
            Process process;
            lock (workerSync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (worker is null || worker.HasExited)
                {
                Reset();
                var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
                var platformDirectory = Path.GetDirectoryName(Connector.Path)!;
                start.WorkingDirectory = platformDirectory;
                start.Environment["PATH"] = platformDirectory + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
                start.ArgumentList.Add("--com-worker");
                worker = Process.Start(start) ?? throw new IOException("Не удалось запустить процесс COM-подключения.");
                // Вывод библиотеки не сохраняется: учётные данные Windows в протокол не передаются.
                worker.ErrorDataReceived += (_, _) => { }; worker.BeginErrorReadLine();
                }
                process = worker;
            }
            var request = new ComRequest(settings.AgentEndpoint, command.ToArray(), options is null ? new() : new(options));
            sent = true; // При прерванной передаче запрос мог уже попасть в COM; запись не повторяем.
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request)).WaitAsync(deadline.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(deadline.Token).ConfigureAwait(false);
            for (var ignored = 0; ignored < 64; ignored++)
            {
                var line = await process.StandardOutput.ReadLineAsync(deadline.Token).ConfigureAwait(false);
                if (line is null)
                {
                    await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                    throw new IOException("Модуль COM 1С завершил процесс подключения (0x" + process.ExitCode.ToString("X8") + "). Версия: " + Connector.Version + ". Повторите чтение или используйте RAC/RAS для этой операции.");
                }
                if (!line.StartsWith(Protocol, StringComparison.Ordinal)) continue;
                var response = JsonSerializer.Deserialize<ComResponse>(line[Protocol.Length..]) ?? throw new IOException("Пустой ответ COM.");
                if (response.Error is not null)
                {
                    var message = response.Error;
                    foreach (var (name, value) in options ?? new Dictionary<string, string>())
                        if (value.Length > 0 && (name.Contains("pwd", StringComparison.OrdinalIgnoreCase) || name.Contains("password", StringComparison.OrdinalIgnoreCase))) message = message.Replace(value, "••••", StringComparison.Ordinal);
                    throw new RacException(message, outcomeUnknown: response.OutcomeUnknown);
                }
                return response.Output ?? "";
            }
            throw new IOException("Некорректный ответ процесса COM.");
        }
        catch (OperationCanceledException)
        {
            Reset();
            if ((cancellationToken.IsCancellationRequested || lifetime.IsCancellationRequested) && ComCommandCatalog.IsRead(command)) throw;
            throw new RacException("COM-вызов прерван. Перед повтором изменения перечитайте объект.", outcomeUnknown: sent && !ComCommandCatalog.IsRead(command));
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or JsonException or ObjectDisposedException)
        { Reset(); throw new RacException(ex.Message, outcomeUnknown: sent && !ComCommandCatalog.IsRead(command)); }
        finally { gate.Release(); }
    }

    private void Reset()
    {
        Process? process;
        lock (workerSync) { process = worker; worker = null; }
        if (process is null) return;
        try { if (!process.HasExited) process.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }
    public void Dispose() { disposed = true; lifetime.Cancel(); Reset(); }
}
