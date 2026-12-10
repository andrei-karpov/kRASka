using System.ComponentModel;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Models;

public enum InfobaseRestrictionState { Unknown, Free, Jobs, Sessions, All }

public sealed record InfobaseRestrictionVisual(string Kind, string Path, string Summary);

public sealed class InfobaseStatus : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool? ScheduledJobsDenied { get; private set; }
    public bool? SessionsDenied { get; private set; }
    public string Message { get; private set; } = "Выберите базу, чтобы прочитать состояние блокировок";
    public InfobaseRestrictionState State => (ScheduledJobsDenied, SessionsDenied) switch
    { (false, false) => InfobaseRestrictionState.Free, (true, false) => InfobaseRestrictionState.Jobs, (false, true) => InfobaseRestrictionState.Sessions, (true, true) => InfobaseRestrictionState.All, _ => InfobaseRestrictionState.Unknown };
    public InfobaseRestrictionVisual Icon => State switch
    {
        InfobaseRestrictionState.Free => new("restriction-free", "M5,7 L5,4 A3,3 0 0 1 11,4 M3,7 L13,7 13,15 3,15Z M8,10 L8,12", "Ограничений нет"),
        InfobaseRestrictionState.Jobs => new("restriction-jobs", "M8,2 A6,6 0 1 1 8,14 A6,6 0 1 1 8,2 M8,5 L8,8 11,10", "Регламентные задания запрещены"),
        InfobaseRestrictionState.Sessions => new("restriction-sessions", "M3,15 L3,1 12,1 12,15 M6,15 L6,4 12,1 M9,8 L10,8 M1,15 L15,15", "Начало новых сеансов запрещено"),
        InfobaseRestrictionState.All => new("restriction-all", "M5,7 L5,4 A3,3 0 0 1 11,4 L11,7 M3,7 L13,7 13,15 3,15Z M6,10 L10,13 M10,10 L6,13", "Задания и начало новых сеансов запрещены"),
        _ => new("restriction-unknown", "M5,5 C5,1 12,1 12,5 C12,8 8,7 8,10 M8,13 L8,14", "Состояние ограничений неизвестно")
    };
    public string RestrictionToolTip => Icon.Summary + "\n" + Details;
    public string Details => "Блокировка заданий включена: " + FlagState(ScheduledJobsDenied) + "\nБлокировка начала сеансов включена: " + FlagState(SessionsDenied) + "\n" + Message;
    private static string FlagState(bool? value) => value is null ? "неизвестно" : value == true ? "да" : "нет";
    public void BeginRead() => Set(null, null, "Чтение состояния блокировок…");
    public void Unavailable() => Set(null, null, "Состояние недоступно: проверьте доступ и реквизиты администратора базы в её свойствах");
    public void Load(RacRecord record) => Set(Parse(record.Get("scheduled-jobs-deny")), Parse(record.Get("sessions-deny")), "Состояние на " + DateTime.Now.ToString("HH:mm:ss") + ". Индикаторы доступны только для чтения");
    private static bool? Parse(string value) => value.ToLowerInvariant() switch { "on" or "yes" or "true" or "1" => true, "off" or "no" or "false" or "0" => false, _ => null };
    private void Set(bool? jobs, bool? sessions, string message)
    {
        ScheduledJobsDenied = jobs; SessionsDenied = sessions; Message = message;
        PropertyChanged?.Invoke(this, new(nameof(ScheduledJobsDenied))); PropertyChanged?.Invoke(this, new(nameof(SessionsDenied))); PropertyChanged?.Invoke(this, new(nameof(Message)));
        PropertyChanged?.Invoke(this, new(nameof(Details)));
        PropertyChanged?.Invoke(this, new(nameof(State))); PropertyChanged?.Invoke(this, new(nameof(Icon))); PropertyChanged?.Invoke(this, new(nameof(RestrictionToolTip)));
    }
}
