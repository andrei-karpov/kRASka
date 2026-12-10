using System.Globalization;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Models;

public sealed class PropertyField(OptionSpec spec, string key, string kind)
{
    private readonly BooleanOptionValues? booleanValues = spec.BooleanValues;
    public OptionSpec Spec { get; } = spec;
    public string Name => Spec.Name;
    public string Label => Boolean && Yes.Equals("analyze", StringComparison.OrdinalIgnoreCase) && Spec.Description.StartsWith("анализировать ", StringComparison.OrdinalIgnoreCase)
        ? char.ToUpper(Spec.Description[0], CultureInfo.CurrentCulture) + Spec.Description[1..] : FieldLabels.Label(Name);
    public bool IsKey => Name == key;
    public bool Boolean => booleanValues is not null;
    public string Yes => booleanValues?.Yes ?? throw new InvalidOperationException("Field is not boolean");
    public string No => booleanValues?.No ?? throw new InvalidOperationException("Field is not boolean");
    public bool FullWidth => Name is "descr" or "publickey" or "physicalPath" or "wild" or "url" or "hash" or "denied-message" or "cluster" or "infobase" or "server" or "process" or "session" or "connection" or "manager" || Spec.Syntax == "<uuid>" || Name.Contains("roles", StringComparison.Ordinal) || Name.Contains("modules-", StringComparison.Ordinal) || Name.Contains("connection-string", StringComparison.Ordinal) || Name.Contains("path", StringComparison.OrdinalIgnoreCase);
    public string Group => Boolean && Yes.Equals("analyze", StringComparison.OrdinalIgnoreCase) ? "Показатели" : PropertySchema.Group(kind, Name);
    public bool Present { get; private set; }
    public string Original { get; private set; } = "";
    public string? Value { get; private set; }
    public bool Touched { get; private set; }
    public void Load(RacRecord? record)
    {
        var source = Name == "full-privileged-mode" && record?.ContainsKey(Name) != true ? "priv" : Name;
        Present = record?.ContainsKey(source) == true;
        Original = record?.Get(source) ?? "";
        if (Boolean) Original = string.Equals(Original, Yes, StringComparison.OrdinalIgnoreCase) ? Yes : string.Equals(Original, No, StringComparison.OrdinalIgnoreCase) ? No : Original.ToLowerInvariant() switch { "1" or "yes" or "true" or "on" => Yes, "0" or "no" or "false" or "off" => No, _ => Original };
        Value = Spec.Secret ? "" : Boolean && Original != Yes && Original != No ? null : Original; Touched = false;
    }
    public void Change(string? value) { Value = value; Touched = true; }
    public string? Read(bool creating, IReadOnlyDictionary<string, string>? variables)
    {
        if (Value is null) { if (Spec.Required) throw new ArgumentException("Заполните «" + Label + "»."); return null; }
        var value = !Spec.Secret && variables is not null ? CommandTools.Expand(Value, variables) : Value;
        if (Spec.IsFlag) return value == RacTransport.Flag ? value : null;
        if (Spec.Secret && !Touched && value.Length == 0 && !Spec.Required) return null;
        if (!creating && !Spec.Secret && !Spec.Required && !IsKey && (!Present && !Touched || value == Original)) return null;
        if (!Spec.Required && !Present && !Touched && value.Length == 0) return null;
        if (Spec.Required && Name != "filter" && value.Length == 0) throw new ArgumentException("Заполните «" + Label + "».");
        if (Spec.Syntax == "<uuid>" && value.Length > 0 && !Guid.TryParse(value, out _)) throw new ArgumentException("Укажите UUID: " + Label);
        if (value.Length > 0 && value != "current-call" && (Spec.Syntax.StartsWith("<number", StringComparison.Ordinal) || Spec.Syntax is "<seconds>" or "<milliseconds>" or "<bytes>" or "<port>" or "<Kb>" or "<num>" or "<priority>"))
        {
            if (!decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !decimal.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out number)) throw new ArgumentException("Укажите число: " + Label);
            if (Spec.Syntax == "<port>" && (number < 0 || number > 65535 || decimal.Truncate(number) != number)) throw new ArgumentException("Порт: целое число от 0 до 65535.");
            value = number.ToString(CultureInfo.InvariantCulture);
        }
        return value;
    }
}

public static class PropertySchema
{
    public static string Infer(string key, IEnumerable<OptionSpec> specs)
    { var names = specs.Select(s => s.Name).ToHashSet(); return key is "cluster" or "infobase" or "server" or "session" or "process" or "manager" or "connection" ? key : names.Contains("config") ? "profile" : names.Contains("collection-time") ? "counter" : names.Contains("counter") ? "limit" : names.Contains("auth") || names.Contains("os-user") ? "admin" : "acl"; }
    public static string Group(string kind, string field)
    {
        if (field is "name" or "descr" or "host" or "port" or "cluster" or "server" or "infobase" or "session" or "connection" or "manager" or "process" or "alias" or "agent-host" or "agent-port" or "cluster-port") return "Основное";
        if (kind.Contains("acl", StringComparison.Ordinal) || kind == "acl") return field is "allowedRead" or "allowedWrite" or "access" ? "Доступ" : "Основное";
        if (kind == "profile") return field is "config" or "priv" or "full-privileged-mode" or "crypto" ? "Основное" : field.Contains("extension", StringComparison.Ordinal) || field.Contains("roles", StringComparison.Ordinal) ? "Расширения и роли" : "Дополнительно";
        if (field is "auth" or "pwd" or "os-user" or "publickey") return "Аутентификация";
        if (field.StartsWith("db-", StringComparison.Ordinal) || field is "dbms" or "locale") return "СУБД";
        if (field.Contains("security-profile", StringComparison.Ordinal) || field is "security-level" or "license-distribution") return "Безопасность";
        if (field.StartsWith("denied-", StringComparison.Ordinal) || field is "sessions-deny" or "scheduled-jobs-deny" or "permission-code") return "Ограничения сеансов";
        if (field is "group" or "filter" or "filter-type" or "collection-time" or "counter" or "action") return "Условия";
        if (field.Contains("memory", StringComparison.Ordinal) || field.Contains("cpu", StringComparison.Ordinal) || field.Contains("limit", StringComparison.Ordinal) || field.Contains("capacity", StringComparison.Ordinal) || field.Contains("performance", StringComparison.Ordinal)) return "Ресурсы";
        if (field.Contains("restart", StringComparison.Ordinal) || field.Contains("lifetime", StringComparison.Ordinal) || field.Contains("expiration", StringComparison.Ordinal) || field.Contains("ping-", StringComparison.Ordinal) || field.Contains("fault-tolerance", StringComparison.Ordinal) || field.Contains("kill-", StringComparison.Ordinal) || field.Contains("errors-", StringComparison.Ordinal)) return "Устойчивость";
        if (field is "user-name" or "app-id" or "started-at" or "last-active-at" or "connected-at" or "hibernate" or "session-id" or "conn-id" or "pid" or "using" or "running" or "is-enable") return "Основное";
        return "Дополнительно";
    }
    public static OptionSpec[] ReadOnly(RacRecord record) => record.Keys.Select(k => new OptionSpec(k, k is "hibernate" or "running" or "is-enable" or "main-only" ? "yes|no" : "<value>", "")).ToArray();
    public static PropertyField[] Fields(IEnumerable<OptionSpec> options, RacRecord? original, string key, string? kind = null)
    {
        var specs = options.ToArray(); kind ??= Infer(key, specs);
        return specs.Where(s => s.Name is not "create-database" and not "drop-database" && !(s.Name == "priv" && specs.Any(x => x.Name == "full-privileged-mode")))
            .OrderBy(s => s.Name == key ? 0 : s.Name == "name" ? 1 : s.Name == "descr" ? 2 : 3).Select(s => { var field = new PropertyField(s, key, kind); field.Load(original); return field; }).ToArray();
    }
}
