using System.Data;
using System.Globalization;
using RasConsole.Core.Models;

namespace RasConsole.Core.Operations;

public static class RecordTypes
{
    private static readonly HashSet<string> Numbers = new(StringComparer.OrdinalIgnoreCase)
    { "port", "agent-port", "cluster-port", "session-id", "conn-id", "pid", "memory-size", "memory-current", "memory-last-5min", "memory-total", "call-duration-current", "call-duration-last-5min", "call-duration-total", "cpu-time-current", "cpu-time-total", "cpu-time-last-5min", "hibernate-duration", "connections", "sessions", "capacity", "selection-size", "infobases-limit", "memory-limit", "expiration-timeout", "lifetime-limit", "available-perfomance", "available-performance" };
    public static bool Numeric(string field) => Numbers.Contains(field) || field is "duration" or "cpu-time" or "memory" or "read" or "write" or "duration-dbms" or "dbms-bytes" or "service" or "call" or "number-of-active-sessions" or "number-of-sessions";
    public static bool Date(string field) => field is "started-at" or "last-active-at" or "connected-at" or "denied-from" or "denied-to" or "time";
    public static bool TryNumber(string text, out decimal value) => decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    public static bool TryDate(string text, out DateTime value) => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out value);
    public static Type ColumnType(string field, IEnumerable<RacRecord> records)
    {
        var values = records.Select(r => r.Get(field)).Where(v => v.Length > 0).ToArray();
        if (values.Length > 0 && Numeric(field) && values.All(v => TryNumber(v, out _))) return typeof(decimal);
        if (values.Length > 0 && Date(field) && values.All(v => TryDate(v, out _))) return typeof(DateTime);
        return typeof(string);
    }
    public static object Value(string text, Type type) => text.Length == 0 && type != typeof(string) ? DBNull.Value
        : type == typeof(decimal) ? decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)
        : type == typeof(DateTime) ? DateTime.Parse(text, CultureInfo.InvariantCulture) : text;
}

public sealed record SessionCriteria(string Base = "", string User = "", string App = "", string State = "all", decimal MinCurrentCallSeconds = 0,
    decimal MinSleepMinutes = 0, string ExcludedUsers = "", string ExcludedBases = "", string ExcludedApps = "")
{
    private static bool Contains(string value, string filter) => filter.Length == 0 || value.Contains(filter, StringComparison.OrdinalIgnoreCase);
    private static bool Excludes(string list, params string[] values) => list.Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Any(item => values.Any(v => string.Equals(item, v, StringComparison.OrdinalIgnoreCase)));
    public static bool Sleeping(RacRecord r) => r.Get("hibernate") is "yes" or "true" or "1";
    public static decimal Number(RacRecord r, string field) => RecordTypes.TryNumber(r.Get(field), out var value) ? value : 0;
    public bool Matches(RacRecord record, string baseName = "", DateTime? now = null)
    {
        if (!Contains(record.Get("infobase") + " " + baseName + " " + record.Get("infobase-name"), Base) || !Contains(record.Get("user-name"), User) || !Contains(record.Get("app-id"), App)) return false;
        if (Excludes(ExcludedUsers, record.Get("user-name")) || Excludes(ExcludedBases, record.Get("infobase"), baseName, record.Get("infobase-name")) || Excludes(ExcludedApps, record.Get("app-id"))) return false;
        var sleeping = Sleeping(record);
        // RAC call-duration-current is in seconds; cumulative call-duration-total
        // must never qualify an otherwise idle session for termination.
        if (State == "sleeping" && !sleeping || State == "active" && sleeping || State == "long" && Number(record, "call-duration-current") <= 0) return false;
        if (MinCurrentCallSeconds > 0 && Number(record, "call-duration-current") < MinCurrentCallSeconds) return false;
        if (MinSleepMinutes > 0)
        {
            if (!sleeping) return false;
            var seconds = Number(record, "hibernate-duration");
            if (seconds == 0 && RecordTypes.TryDate(record.Get("last-active-at"), out var last)) seconds = (decimal)((now ?? DateTime.Now) - last).TotalSeconds;
            if (seconds < MinSleepMinutes * 60) return false;
        }
        return true;
    }
    public bool Active => Base.Length + User.Length + App.Length > 0 || State != "all" || MinCurrentCallSeconds > 0 || MinSleepMinutes > 0 || ExcludedUsers.Length + ExcludedBases.Length + ExcludedApps.Length > 0;
}
