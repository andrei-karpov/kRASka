using System.Diagnostics;
using System.Text;
using System.Text.Json;
using RasConsole.Core.Models;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Operations;

public sealed record OperationEntry(DateTimeOffset Time, string Server, string Command, string Outcome, long Milliseconds, string Preview, string Details);
public sealed class OperationJournal(string? directory = null)
{
    private readonly Queue<OperationEntry> entries = new();
    private readonly SemaphoreSlim fileLock = new(1);
    public event Action? Changed;
    public string? LastFileError { get; private set; }
    public IReadOnlyList<OperationEntry> Snapshot() { lock (entries) return entries.Reverse().ToArray(); }
    public async Task AppendAsync(OperationEntry entry)
    {
        lock (entries) { entries.Enqueue(entry); while (entries.Count > 1000) entries.Dequeue(); }
        if (Changed is { } changed) foreach (Action subscriber in changed.GetInvocationList()) { try { subscriber(); } catch { /* Журнал не должен менять результат команды. */ } }
        if (directory is null) return;
        await fileLock.WaitAsync();
        try { Directory.CreateDirectory(directory); await File.AppendAllTextAsync(Path.Combine(directory, "operations-" + entry.Time.ToString("yyyy-MM-dd") + ".jsonl"), JsonSerializer.Serialize(entry) + Environment.NewLine, new UTF8Encoding(false)); LastFileError = null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LastFileError = ex.Message; }
        finally { fileLock.Release(); }
    }
}
public sealed class JournalTransport(IRacTransport inner, ConnectionSettings settings, OperationJournal journal) : IRacTransport
{
    public async Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default)
    {
        var start = Stopwatch.StartNew(); var outcome = "Успешно"; var detail = "";
        try { var output = await inner.ExecuteAsync(command, options, cancellationToken); detail = "Получено символов: " + output.Length; return output; }
        catch (Exception ex) { outcome = ex is RacException { OutcomeUnknown: true } ? "Неопределённо" : ex is OperationCanceledException ? "Отменено" : "Ошибка"; detail = CommandTools.Mask(ex.Message, settings, options); throw; }
        finally { await journal.AppendAsync(new(DateTimeOffset.Now, settings.UseWindowsAuthentication ? settings.AgentEndpoint : settings.Endpoint, string.Join(' ', command.Where(a => !a.StartsWith("--", StringComparison.Ordinal))), outcome, start.ElapsedMilliseconds, CommandTools.Preview(settings, command, options), detail)); }
    }
}
public sealed class ReadCacheTransport(IRacTransport inner, TimeSpan? ttl = null) : IRacTransport
{
    private readonly Dictionary<string, (DateTimeOffset Until, string Value)> cache = new();
    private long epoch;
    public void Invalidate() { lock (cache) { cache.Clear(); epoch++; } }
    public async Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CommandTools.Read(command)) { Invalidate(); try { return await inner.ExecuteAsync(command, options, cancellationToken); } finally { Invalidate(); } }
        var key = JsonSerializer.Serialize(new { command, options }); long version;
        lock (cache) { version = epoch; if (cache.TryGetValue(key, out var old) && old.Until > DateTimeOffset.UtcNow) return old.Value; }
        var result = await inner.ExecuteAsync(command, options, cancellationToken);
        lock (cache) { if (epoch == version) { if (cache.Count > 256) cache.Clear(); cache[key] = (DateTimeOffset.UtcNow + (ttl ?? TimeSpan.FromSeconds(3)), result); } }
        return result;
    }
}
