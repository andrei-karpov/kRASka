using System.Diagnostics;
using System.Text.RegularExpressions;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Platform;

public sealed record RasServiceStatus(string Name, int State, string Configuration)
{
    public string Description => State switch { 1 => "Остановлена", 2 => "Запускается", 3 => "Останавливается", 4 => "Работает", _ => "Состояние " + State };
}
public static class InstalledRasService
{
    private static async Task<string> ScAsync(string command, string name, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Службы RAS доступны в Windows.");
        if (!Regex.IsMatch(name, @"^[\p{L}\p{N}_:. ()-]{1,256}$")) throw new ArgumentException("Укажите имя службы Windows.");
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(command); start.ArgumentList.Add(name);
        using var process = Process.Start(start) ?? throw new IOException("Не удалось запустить sc.exe.");
        var output = new MemoryStream(); var error = new MemoryStream();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token), process.StandardError.BaseStream.CopyToAsync(error, timeout.Token), process.WaitForExitAsync(timeout.Token));
            var text = RacTransport.Decode(output.ToArray()) + RacTransport.Decode(error.ToArray());
            if (process.ExitCode != 0) throw new InvalidOperationException(text.Trim());
            return text;
        }
        catch { if (!process.HasExited) process.Kill(true); throw; }
    }
    public static bool IsRasConfiguration(string text)
    {
        var match = Regex.Match(text, @"(?im)^\s*BINARY_PATH_NAME\s*:\s*(?:""(?<exe>[^""]+)""|(?<exe>[^\r\n]*?\.exe))(?=\s|$)");
        return match.Success && Path.GetFileName(match.Groups["exe"].Value).Equals("ras.exe", StringComparison.OrdinalIgnoreCase);
    }
    public static async Task<RasServiceStatus> QueryAsync(string name, CancellationToken token = default)
    {
        var config = await ScAsync("qc", name, token);
        if (!IsRasConfiguration(config)) throw new InvalidOperationException("Выбранная служба не запускает ras.exe. Её изменение из консоли запрещено.");
        var state = await ScAsync("query", name, token); var match = Regex.Match(state, @"STATE\s*:\s*(\d+)");
        if (!match.Success) throw new InvalidOperationException("Не удалось определить состояние службы: " + state.Trim());
        return new(name, int.Parse(match.Groups[1].Value), config);
    }
    public static async Task<RasServiceStatus> ChangeAsync(string name, string action, CancellationToken token = default)
    {
        if (action is not "start" and not "stop" and not "restart") throw new ArgumentException("Неизвестное действие службы.");
        var status = await QueryAsync(name, token);
        async Task Control(string command, int target)
        {
            await ScAsync(command, name, token);
            var until = DateTime.UtcNow.AddSeconds(25);
            do { await Task.Delay(350, token); status = await QueryAsync(name, token); if (status.State == target) return; } while (DateTime.UtcNow < until);
            throw new TimeoutException("Служба не достигла ожидаемого состояния. Перечитайте её статус.");
        }
        if (action is "stop" or "restart" && status.State != 1) await Control("stop", 1);
        if (action is "start" or "restart" && status.State != 4) await Control("start", 4);
        return status;
    }
}
