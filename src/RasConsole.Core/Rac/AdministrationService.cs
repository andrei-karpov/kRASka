using RasConsole.Core.Models;
using RasConsole.Core.Platform;

namespace RasConsole.Core.Rac;

public sealed record SectionSpec(string Title, string ListCommand, string Key, string? CreateCommand = null, string? UpdateCommand = null, string? DeleteCommand = null, string? InfoCommand = null)
{
    public string Mode => ListCommand.Split(' ')[0];
}
public static class Sections
{
    public static readonly SectionSpec Clusters = new("Кластеры", "cluster list", "cluster", "cluster insert", "cluster update", "cluster remove", "cluster info");
    public static readonly SectionSpec AgentAdmins = new("Администраторы агента", "agent admin list", "name", "agent admin register", "agent admin register", "agent admin remove");
    public static readonly SectionSpec Infobases = new("Информационные базы", "infobase summary list", "infobase", "infobase create", "infobase update", "infobase drop", "infobase info");
    public static readonly SectionSpec Servers = new("Рабочие серверы", "server list", "server", "server insert", "server update", "server remove", "server info");
    public static readonly SectionSpec Profiles = new("Профили безопасности", "profile list", "name", "profile update", "profile update", "profile remove");
    public static readonly SectionSpec Counters = new("Счётчики потребления", "counter list", "name", "counter update", "counter update", "counter remove", "counter info");
    public static readonly SectionSpec CounterValues = new("Потребители счётчика", "counter values", "object");
    public static readonly SectionSpec[] ClusterSections = [Infobases,Servers,
        new("Администраторы кластера","cluster admin list","name","cluster admin register","cluster admin register","cluster admin remove"),
        new("Менеджеры кластера","manager list","manager"),new("Рабочие процессы","process list","process"),
        new("Сеансы","session list","session",DeleteCommand:"session terminate"),new("Блокировки","lock list","lock"),
        new("Соединения","connection list","connection",DeleteCommand:"connection disconnect"),Profiles,new("Сервисы менеджеров","service list","service"),
        Counters,
        new("Ограничения потребления","limit list","name","limit update","limit update","limit remove","limit info")];
    public static readonly SectionSpec Rules = new("Требования назначения", "rule list", "rule", "rule insert", "rule update", "rule remove", "rule info");
    public static readonly SectionSpec ServiceSettings = new("Настройки сервисов", "service-setting list", "setting", "service-setting insert", "service-setting update", "service-setting remove", "service-setting info");
    public static readonly SectionSpec Storages = new("Двоичные хранилища", "binary-data-storage list", "storage", InfoCommand: "binary-data-storage info");
    public static SectionSpec Acl(string kind) => new(kind switch { "directory" => "Виртуальные каталоги", "com" => "COM-классы", "addin" => "Внешние компоненты", "module" => "Внешние модули", "app" => "Внешние приложения", _ => "Интернет-ресурсы" },
        $"profile acl {kind} list", kind == "directory" ? "alias" : "name", $"profile acl {kind} update", $"profile acl {kind} update", $"profile acl {kind} remove");
}

public sealed class AdministrationService(IRacTransport transport, PlatformCapabilities capabilities, ConnectionSettings settings)
{
    public Func<AdminContext, Operations.InfobaseAuthentication?>? InfobaseAuthentication { get; set; }
    public IRacTransport Transport { get; } = transport;
    public PlatformCapabilities Capabilities { get; } = capabilities;
    public ConnectionSettings Settings { get; } = settings.Clone();
    public async Task<IReadOnlyList<RacRecord>> ExecuteReadAsync(string command, AdminContext context, IReadOnlyDictionary<string, string>? fields = null, CancellationToken token = default)
        => RacOutput.Parse(await ExecuteAsync(command, context, fields, token));
    public Task<string> ExecuteAsync(string command, AdminContext context, IReadOnlyDictionary<string, string>? fields = null, CancellationToken token = default)
    {
        var call = BuildInvocation(command, context, fields);
        return Transport.ExecuteAsync(call.Args, call.Options, token);
    }
    public string Preview(string command, AdminContext context, IReadOnlyDictionary<string, string>? fields = null)
    {
        var call = BuildInvocation(command, context, fields);
        return Operations.CommandTools.Preview(Settings, call.Args, call.Options);
    }
    private (IReadOnlyList<string> Args, IReadOnlyDictionary<string, string> Options) BuildInvocation(string command, AdminContext context, IReadOnlyDictionary<string, string>? fields)
    {
        Capabilities.Require(command);
        var supported = Capabilities.OptionsFor(command); var options = new Dictionary<string, string>(StringComparer.Ordinal);
        void Set(string name, string? value, bool required = false)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (supported.ContainsKey(name)) options[name] = value;
            else if (required) throw new NotSupportedException($"Выбранный RAC не поддерживает параметр --{name}. Выберите версию с этой возможностью.");
        }
        Set("cluster", context.Cluster, true); Set("infobase", context.Infobase); Set("server", context.Server); Set("manager", context.Manager);
        if (!Settings.UseWindowsAuthentication)
        {
        Set("agent-user", Settings.AgentUser); Set("agent-pwd", Settings.AgentPassword);
        if (supported.ContainsKey("agent-user")) Set("agent-key", Settings.AgentKey, true);
        Set("cluster-user", Settings.ClusterUser); Set("cluster-pwd", Settings.ClusterPassword);
        if (supported.ContainsKey("cluster-user")) Set("cluster-key", Settings.ClusterKey, true);
        }
        var authContext = context with { Cluster = fields?.GetValueOrDefault("cluster") ?? context.Cluster, Infobase = fields?.GetValueOrDefault("infobase") ?? context.Infobase };
        var database = InfobaseAuthentication?.Invoke(authContext);
        Set("infobase-user", InfobaseAuthentication is null ? Settings.UseWindowsAuthentication ? null : Settings.InfobaseUser : database?.UserName);
        Set("infobase-pwd", InfobaseAuthentication is null ? Settings.UseWindowsAuthentication ? null : Settings.InfobasePassword : database?.Password);
        if (fields is not null)
            foreach (var pair in fields)
            {
                if (!supported.ContainsKey(pair.Key)) throw new NotSupportedException($"Команда «{command}» не поддерживает --{pair.Key} в выбранном RAC.");
                options[pair.Key] = pair.Value;
            }
        var args = command.Split(' ').ToList();
        if (command.StartsWith("profile acl ", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(context.Profile)) throw new ArgumentException("Выберите профиль безопасности.");
            // --name принадлежит уровню acl, а --name записи — последней команде.
            args.Insert(2, "--name=" + context.Profile);
        }
        return (args, options);
    }
    public Task<IReadOnlyList<RacRecord>> ListAsync(SectionSpec section, AdminContext context, CancellationToken token = default)
        => ExecuteReadAsync(section.ListCommand, context, token: token);
    public Task<IReadOnlyList<RacRecord>> ReadCounterValuesAsync(AdminContext context, RacRecord counter, CancellationToken token = default)
    {
        var name = counter.Get("name");
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Выберите счётчик потребления.");
        return ExecuteReadAsync(Sections.CounterValues.ListCommand, context, new Dictionary<string, string> { ["counter"] = name }, token);
    }
    public async Task<RacRecord> ReadAsync(SectionSpec section, AdminContext context, RacRecord selected, CancellationToken token = default)
    {
        var key = selected.Get(section.Key);
        if (section.InfoCommand is not null && Capabilities.Supports(section.InfoCommand))
        {
            var option = section.Mode is "counter" or "limit" ? section.Mode : section.Key;
            return (await ExecuteReadAsync(section.InfoCommand, context, new Dictionary<string, string> { { option, key } }, token)).FirstOrDefault()
                ?? throw new InvalidOperationException("Объект больше не существует. Обновите список.");
        }
        return (await ListAsync(section, context, token)).FirstOrDefault(r => r.Get(section.Key) == key)
            ?? throw new InvalidOperationException("Объект удалён или изменился его ключ. Обновите список.");
    }
    public async Task SaveAsync(SectionSpec section, AdminContext context, RacRecord? original, IReadOnlyDictionary<string, string> values, CancellationToken token = default)
    {
        var command = original is null ? section.CreateCommand : section.UpdateCommand;
        if (command is null) throw new NotSupportedException("В этом разделе RAC предоставляет только чтение.");
        Capabilities.Require(command);
        if (Transport is Operations.ReadCacheTransport cache) cache.Invalidate();
        if (original is not null)
        {
            var current = await ReadAsync(section, context, original, token);
            if (!original.SameAs(current)) throw new InvalidOperationException("Объект изменён другим пользователем. Перечитайте свойства и повторите изменение.");
        }
        else if (values.TryGetValue(section.Key, out var key) && (await ListAsync(section, context, token)).Any(r => r.Get(section.Key) == key))
            throw new InvalidOperationException("Объект с таким ключом уже существует. Измените имя или откройте существующий объект.");
        var fields = SaveFields(section, original, values, command);
        await ExecuteAsync(command, context, fields, token);
    }
    public string PreviewSave(SectionSpec section, AdminContext context, RacRecord? original, IReadOnlyDictionary<string, string> values)
    {
        var command = (original is null ? section.CreateCommand : section.UpdateCommand) ?? throw new NotSupportedException("Раздел доступен только для чтения.");
        return Preview(command, context, SaveFields(section, original, values, command));
    }
    private Dictionary<string, string> SaveFields(SectionSpec section, RacRecord? original, IReadOnlyDictionary<string, string> values, string command)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        // Эти команды заново задают определение: сохраняем неизменённые поля,
        // чтобы пропущенный параметр не получил значение по умолчанию RAC.
        if (original is not null && (section.Mode is "counter" or "limit" or "rule" || command.StartsWith("profile acl ", StringComparison.Ordinal)))
            foreach (var pair in original)
                if (Capabilities.OptionsFor(command).TryGetValue(pair.Key, out var option) && !option.Secret)
                    fields[pair.Key] = option.Choices.Contains("yes") && option.Choices.Contains("no")
                        ? pair.Value is "1" ? "yes" : pair.Value is "0" ? "no" : pair.Value : pair.Value;
        foreach (var pair in values) fields[pair.Key] = pair.Value;
        if (original is not null && Capabilities.OptionsFor(command).ContainsKey(section.Key)) fields[section.Key] = original.Get(section.Key);
        // Регистрация ИБ никогда не создаёт физическую базу автоматически.
        fields.Remove("create-database");
        return fields;
    }
    public async Task CreatePhysicalInfobaseAsync(AdminContext context, IReadOnlyDictionary<string, string> values, CancellationToken token = default)
    {
        if (Transport is Operations.ReadCacheTransport cache) cache.Invalidate();
        if (Settings.UseWindowsAuthentication) throw new NotSupportedException("Физическое создание базы выполняется через RAC/RAS.");
        Capabilities.Require("infobase create");
        if (!Capabilities.OptionsFor("infobase create").ContainsKey("create-database")) throw new NotSupportedException("Выбранный RAC не поддерживает физическое создание базы.");
        foreach (var field in new[] { "name", "dbms", "db-server", "db-name" })
            if (!values.TryGetValue(field, out var value) || string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Заполните параметр " + field + ".");
        if ((await ListAsync(Sections.Infobases, context, token)).Any(r => r.Get("name").Equals(values["name"], StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("База с таким именем уже зарегистрирована.");
        var fields = new Dictionary<string, string>(values) { ["create-database"] = RacTransport.Flag }; fields.Remove("drop-database");
        await ExecuteAsync("infobase create", context, fields, token);
    }
    public async Task DeleteAsync(SectionSpec section, AdminContext context, RacRecord original, CancellationToken token = default, Func<RacRecord, bool>? guard = null)
    {
        if (section.DeleteCommand is null) throw new NotSupportedException("Удаление в этом разделе не поддерживается RAC.");
        if (Transport is Operations.ReadCacheTransport cache) cache.Invalidate();
        var current = await ReadAsync(section, context, original, token);
        if (guard is not null && !guard(current)) throw new Operations.OperationSkippedException("Запись больше не соответствует условиям очистки.");
        if (section.Mode is "session" or "connection")
        { if (original.Get(section.Key) != current.Get(section.Key) || original.Get("started-at") != current.Get("started-at")) throw new InvalidOperationException("Объект изменён. Обновите список перед выполнением действия."); }
        else if (!original.SameAs(current)) throw new InvalidOperationException("Объект изменён. Обновите список перед удалением.");
        var fields = new Dictionary<string, string> { { section.Key, original.Get(section.Key) } };
        await ExecuteAsync(section.DeleteCommand, context, fields, token);
    }
}
