using RasConsole.Core.Models;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Operations;

public sealed record BatchResult(string Key, string Name, string Outcome, string Message);
public sealed class OperationSkippedException(string message) : InvalidOperationException(message);
public static class BatchOperations
{
    public static async Task<IReadOnlyList<BatchResult>> DeleteAsync(AdministrationService service, SectionSpec section, AdminContext context,
        IReadOnlyList<RacRecord> records, bool dryRun = false, IProgress<string>? progress = null, CancellationToken token = default, Func<RacRecord, bool>? guard = null)
    {
        if (section.Mode is not "session" and not "connection") throw new ArgumentException("Групповые действия доступны для сеансов и соединений.");
        var result = new List<BatchResult>();
        var stopped = false;
        foreach (var record in records.DistinctBy(r => r.Get(section.Key)))
        {
            if (stopped || token.IsCancellationRequested) { result.Add(new(record.Get(section.Key), record.DisplayName, "Пропущено", "Дальнейшие команды остановлены")); continue; }
            progress?.Report($"{result.Count + 1}/{records.Count} · {record.Get("user-name")} · {record.Get(section.Key)}");
            if (dryRun) { result.Add(new(record.Get(section.Key), record.DisplayName, "Проверка", "Команда не выполнялась")); continue; }
            try { await service.DeleteAsync(section, context, record, token, guard); result.Add(new(record.Get(section.Key), record.DisplayName, "Успешно", "")); }
            catch (Exception ex)
            {
                result.Add(new(record.Get(section.Key), record.DisplayName, ex is RacException { OutcomeUnknown: true } ? "Неопределённо" : ex is OperationSkippedException ? "Пропущено" : "Ошибка", CommandTools.Mask(ex.Message, service.Settings)));
                if (ex is RacException { OutcomeUnknown: true } || ex is OperationCanceledException) stopped = true;
            }
        }
        return result;
    }
}
