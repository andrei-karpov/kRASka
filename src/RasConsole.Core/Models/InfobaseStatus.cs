using System.ComponentModel;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Models;

public sealed class InfobaseStatus : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool? ScheduledJobsDenied { get; private set; }
    public bool? SessionsDenied { get; private set; }
    public string Message { get; private set; } = "Выберите базу, чтобы прочитать состояние блокировок";
    public string Details => "Блокировка заданий включена: " + State(ScheduledJobsDenied) + "\nБлокировка начала сеансов включена: " + State(SessionsDenied) + "\n" + Message;
    private static string State(bool? value) => value is null ? "неизвестно" : value == true ? "да" : "нет";
    public void BeginRead() => Set(null, null, "Чтение состояния блокировок…");
    public void Unavailable() => Set(null, null, "Состояние недоступно: проверьте доступ и реквизиты администратора базы в её свойствах");
    public void Load(RacRecord record) => Set(Parse(record.Get("scheduled-jobs-deny")), Parse(record.Get("sessions-deny")), "Состояние на " + DateTime.Now.ToString("HH:mm:ss") + ". Индикаторы доступны только для чтения");
    private static bool? Parse(string value) => value.ToLowerInvariant() switch { "on" or "yes" or "true" or "1" => true, "off" or "no" or "false" or "0" => false, _ => null };
    private void Set(bool? jobs, bool? sessions, string message)
    {
        ScheduledJobsDenied = jobs; SessionsDenied = sessions; Message = message;
        PropertyChanged?.Invoke(this, new(nameof(ScheduledJobsDenied))); PropertyChanged?.Invoke(this, new(nameof(SessionsDenied))); PropertyChanged?.Invoke(this, new(nameof(Message)));
        PropertyChanged?.Invoke(this, new(nameof(Details)));
    }
}
