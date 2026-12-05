using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using RasConsole.Core.Models;

namespace RasConsole.Core.Rac;

public interface IRacTransport
{
    Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null,
        CancellationToken cancellationToken = default);
}

public sealed class RacException(string message, int? exitCode = null, bool outcomeUnknown = false) : Exception(message)
{
    public int? ExitCode { get; } = exitCode;
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}

public sealed class RacTransport : IRacTransport
{
    private readonly ConnectionSettings settings;
    private readonly SemaphoreSlim slots = new(4);
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(45);
    public RacTransport(ConnectionSettings settings) { this.settings = settings.Clone(); }
    public async Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null,
        CancellationToken cancellationToken = default)
    {
        await slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var args = new List<string>(command);
            if (options is not null)
                foreach (var (name, value) in options)
                {
                    if (!Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9-]*$")) throw new ArgumentException("Недопустимый параметр RAC.");
                    args.Add(value == Flag ? "--" + name : "--" + name + "=" + value);
                }
            if (command.Count == 0 || command[0] != "help") args.Add(settings.Endpoint);
            return await RunAsync(settings.RacPath, args, Timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (RacException ex)
        {
            var message = ex.Message;
            if (options is not null)
                foreach (var (name, value) in options)
                    if (value.Length > 0 && (name.Contains("pwd", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("password", StringComparison.OrdinalIgnoreCase) && !name.Contains("auth", StringComparison.OrdinalIgnoreCase)))
                        message = message.Replace(value, "••••", StringComparison.Ordinal);
            throw new RacException(Redact(message), ex.ExitCode, ex.OutcomeUnknown);
        }
        catch (OperationCanceledException) when (!Operations.CommandTools.Read(command))
        { throw new RacException("Выполнение отменено. Результат записи не подтверждён: перечитайте объект перед повтором.", outcomeUnknown: true); }
        finally { slots.Release(); }
    }
    public const string Flag = "\u0001";
    public string Redact(string message)
    {
        foreach (var secret in new[] { settings.AgentPassword, settings.ClusterPassword, settings.InfobasePassword })
            if (secret.Length > 0) message = message.Replace(secret, "••••", StringComparison.Ordinal);
        return Regex.Replace(message, @"(--[\w-]*(?:pwd|password)[\w-]*=)[^\s]+", "$1••••", RegexOptions.IgnoreCase);
    }
    public static async Task<string> RunAsync(string path, IEnumerable<string> args, TimeSpan timeout, CancellationToken token)
    {
        PrivateConsole.EnsureUtf8();
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        try
        {
            if (!process.Start()) throw new RacException("Не удалось запустить RAC. Проверьте путь и права на файл.");
            using var stdout = new MemoryStream(); using var stderr = new MemoryStream();
            var outTask = process.StandardOutput.BaseStream.CopyToAsync(stdout, deadline.Token);
            var errTask = process.StandardError.BaseStream.CopyToAsync(stderr, deadline.Token);
            await Task.WhenAll(process.WaitForExitAsync(deadline.Token), outTask, errTask).ConfigureAwait(false);
            var output = Decode(stdout.ToArray()); var error = Decode(stderr.ToArray());
            if (process.ExitCode != 0) throw new RacException(string.IsNullOrWhiteSpace(error) ? output : error, process.ExitCode);
            return output;
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
            if (token.IsCancellationRequested) throw;
            throw new RacException("RAC не ответил вовремя. Проверьте адрес RAS и доступность сервера. Перед повтором записи перечитайте объект.", outcomeUnknown: true);
        }
        catch (System.ComponentModel.Win32Exception ex) { throw new RacException("Не удалось запустить RAC: " + ex.Message); }
    }
    public static string Decode(byte[] bytes)
    {
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\ufeff'); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(866).GetString(bytes);
        }
    }
}

public static class RacOutput
{
    public static IReadOnlyList<RacRecord> Parse(string text)
    {
        if (text.StartsWith(Com.ComRecordWire.Prefix, StringComparison.Ordinal)) return Com.ComRecordWire.Decode(text);
        var rows = new List<RacRecord>(); var row = new RacRecord(); string? last = null; int blanks = 0; int column = -1;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            if (raw.Length == 0) { blanks++; continue; }
            var match = Regex.Match(raw, @"^\s*([A-Za-z][A-Za-z0-9_-]*)\s*:\s?(.*)$");
            if (match.Success && (column < 0 || raw.IndexOf(':') == column))
            {
                var key = match.Groups[1].Value; var value = match.Groups[2].Value.TrimEnd();
                if (row.ContainsKey(key)) { rows.Add(row); row = new(); }
                else if (blanks > 0 && last is not null) row[last] += new string('\n', blanks);
                column = raw.IndexOf(':'); blanks = 0;
                row[key] = key is "name" or "host" or "user-name" or "os-user" or "infobase-name" ? Unquote(value) : value; last = key;
            }
            else if (last is not null) { row[last] += new string('\n', blanks + 1) + raw; blanks = 0; }
        }
        if (row.Count > 0) rows.Add(row);
        return rows;
    }
    private static string Unquote(string value) => value.Length >= 2 && value[0] == '"' && value[^1] == '"'
        ? value[1..^1].Replace("\"\"", "\"") : value;
}
