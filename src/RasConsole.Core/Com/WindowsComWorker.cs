using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RasConsole.Core.Models;

namespace RasConsole.Core.Com;

[SupportedOSPlatform("windows")]
public static class WindowsComWorker
{
    // Весь COM живёт в STA-потоке отдельного процесса. Нативный сбой не затрагивает GUI.
    public static int Run()
    {
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        ComSession? session = null;
        try
        {
            string? line;
            while ((line = input.ReadLine()) is not null)
            {
                ComResponse response;
                ComRequest? request = null;
                try
                {
                    request = JsonSerializer.Deserialize<ComRequest>(line) ?? throw new FormatException("Пустой запрос COM.");
                    ConnectionSettings.ValidateEndpoint(request.Endpoint);
                    session ??= new(request.Endpoint);
                    response = new(session.Execute(request.Command, request.Options), null);
                }
                catch (Exception ex) { response = new(null, ex.GetBaseException().Message, request is not null && !ComCommandCatalog.IsRead(request.Command)); }
                output.WriteLine(WindowsComTransport.Protocol + JsonSerializer.Serialize(response)); output.Flush();
            }
            return 0;
        }
        finally { session?.Dispose(); }
    }
}

[SupportedOSPlatform("windows")]
internal sealed class ComSession : IDisposable
{
    private static void Trace(string text)
    {
        if (Environment.GetEnvironmentVariable("RASCONSOLE_COM_TRACE") is { Length: > 0 } path) File.AppendAllText(path, text + Environment.NewLine);
    }
    private readonly object connector;
    private readonly object agent;
    private readonly List<object> temporary = [];
    private readonly HashSet<object> owned = new(ReferenceEqualityComparer.Instance);
    public ComSession(string endpoint)
    {
        Trace("Create COM connector");
        connector = Activator.CreateInstance(Type.GetTypeFromProgID("V83.COMConnector", true)!) ?? throw new InvalidOperationException("Не удалось создать COM-соединение 1С.");
        try { agent = Invoke(connector, "ConnectAgent", endpoint)!; }
        catch { Marshal.FinalReleaseComObject(connector); throw; }
    }
    private object? Own(object? value)
    {
        if (value is Array array) foreach (var item in array) Own(item);
        else if (value is not null && Marshal.IsComObject(value) && !ReferenceEquals(value, agent) && !ReferenceEquals(value, connector) && owned.Add(value)) temporary.Add(value);
        return value;
    }
    private static object? Invoke(object target, string name, params object?[] args) { Trace("Call " + name); return target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args, CultureInfo.InvariantCulture); }
    private object? Call(object target, string name, params object?[] args) => Own(Invoke(target, name, args));
    private object? Get(object target, string property) { Trace("Get " + property); return Own(target.GetType().InvokeMember(property, BindingFlags.GetProperty, null, target, null, CultureInfo.InvariantCulture)); }
    private void Put(object target, string property, object? value) { Trace("Put " + property); target.GetType().InvokeMember(property, BindingFlags.SetProperty, null, target, [value], CultureInfo.InvariantCulture); }
    private object[] Many(string method, params object?[] args) => Call(agent, method, args) is Array a ? a.Cast<object>().ToArray() : [];
    private object? TryGet(object value, string property)
    { try { return Get(value, property); } catch (Exception ex) when (ex is MissingMemberException || ex.GetBaseException() is COMException ce && ce.HResult is unchecked((int)0x80020003) or unchecked((int)0x80020006)) { return null; } }
    private static string Text(object? value) => value switch
    {
        null => "", bool b => b ? "yes" : "no", DateTime d => d == DateTime.MinValue ? "" : d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
        byte[] bytes => Convert.ToHexString(bytes).ToLowerInvariant(), Guid id => id.ToString(),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };
    private string Key(string mode, object value)
    {
        string[] fields = mode switch { "cluster" => ["HostName", "MainPort"], "server" => ["HostName", "MainPort"], "process" or "manager" => ["HostName", "MainPort", "PID"], "session" => ["SessionID", "StartedAt"], "connection" => ["ConnID", "ConnectedAt"], "infobase" or "profile" or "admin" => ["Name"], _ => ["Name", "Descr", "LockedAt", "LockDescr"] };
        var identity = string.Join('\0', fields.Select(f => Text(TryGet(value, f))));
        return "com:" + mode + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant()[..24];
    }
    private RacRecord Record(string mode, object value)
    {
        var row = new RacRecord();
        foreach (var (field, property) in ComCommandCatalog.Fields[mode])
        {
            var raw = TryGet(value, property); if (raw is null) continue;
            row[field] = ComCommandCatalog.IsAccess(mode, field) ? Convert.ToBoolean(raw, CultureInfo.InvariantCulture) ? "full" : "list"
                : field == "using" ? Convert.ToBoolean(raw, CultureInfo.InvariantCulture) ? "main" : "normal" : Text(raw);
        }
        if (mode == "admin") row["auth"] = string.Join(',', new[] { Text(TryGet(value, "PasswordAuthAllowed")) == "yes" ? "pwd" : null, Text(TryGet(value, "SysAuthAllowed")) == "yes" ? "os" : null }.Where(x => x is not null));
        var key = mode switch { "cluster" or "server" or "process" or "manager" or "session" or "connection" or "infobase" or "lock" => mode, _ => null };
        if (key is not null) row[key] = Key(mode, value);
        if (mode is "session" or "connection")
            foreach (var (field, property) in new[] { ("infobase", "InfoBase"), ("process", "Process") })
                if (TryGet(value, property) is { } related && Marshal.IsComObject(related)) row[field] = Key(field, related);
        return row;
    }
    private static string Output(IEnumerable<RacRecord> rows)
        => ComRecordWire.Encode(rows);
    private void SetFields(string mode, object value, IReadOnlyDictionary<string, string> options)
    {
        foreach (var (field, property) in ComCommandCatalog.Fields[mode])
        {
            if (!options.TryGetValue(field, out var text)) continue;
            object parsed;
            var current = TryGet(value, property);
            if (ComCommandCatalog.IsAccess(mode, field)) parsed = text == "full";
            else if (field == "using") parsed = text == "main";
            else if (ComCommandCatalog.IsBoolean(field) || current is bool) parsed = text is "yes" or "1";
            else if (current is short) parsed = short.Parse(text, CultureInfo.InvariantCulture);
            else if (current is int) parsed = int.Parse(text, CultureInfo.InvariantCulture);
            else if (current is long) parsed = long.Parse(text, CultureInfo.InvariantCulture);
            else if (current is double) parsed = double.Parse(text, CultureInfo.InvariantCulture);
            else parsed = text;
            Put(value, property, parsed);
        }
    }
    private object Find(string mode, object[] items, string id) => items.FirstOrDefault(x => Key(mode, x) == id) ?? throw new InvalidOperationException("Объект больше не существует. Обновите список.");

    public string Execute(string[] args, Dictionary<string, string> options)
    {
        try { return ExecuteCore(args, options); }
        finally
        {
            // Ссылки используются только внутри запроса; повторные COM-return могут увеличить счётчик RCW.
            for (var i = temporary.Count - 1; i >= 0; i--) if (Marshal.IsComObject(temporary[i])) Marshal.FinalReleaseComObject(temporary[i]);
            temporary.Clear(); owned.Clear();
        }
    }
    private string ExecuteCore(string[] args, Dictionary<string, string> options)
    {
        var command = string.Join(' ', args); var mode = args[0]; var operation = args[^1];
        string Opt(string name) => options.GetValueOrDefault(name, "");
        if (command == "agent version") return WindowsComTransport.RegisteredConnector().Version;
        if (command == "cluster list") return Output(Many("GetClusters").Select(x => Record("cluster", x)));
        if (command.StartsWith("agent admin ", StringComparison.Ordinal))
        { Call(agent, "AuthenticateAgent", "", ""); return Admin(null, operation, options); }
        if (command == "cluster insert")
        { Call(agent, "AuthenticateAgent", "", ""); var clusterInfo = Call(agent, "CreateClusterInfo")!; SetFields("cluster", clusterInfo, options); Call(agent, "RegCluster", clusterInfo); return ""; }
        var cluster = Find("cluster", Many("GetClusters"), Opt("cluster"));
        Call(agent, "Authenticate", cluster, "", "");
        if (command.StartsWith("cluster admin ", StringComparison.Ordinal)) return Admin(cluster, operation, options);
        if (command == "cluster info") return Output([Record("cluster", cluster)]);
        if (command == "cluster remove") { Call(agent, "UnregCluster", cluster); return ""; }
        if (command == "cluster update")
        {
            void Set(string option, string method) { if (options.TryGetValue(option, out var val)) Call(agent, method, cluster, long.Parse(val, CultureInfo.InvariantCulture)); }
            Set("security-level", "SetClusterSecurityLevel"); Set("lifetime-limit", "SetClusterRecyclingByTime"); Set("expiration-timeout", "SetClusterRecyclingExpirationTimeout"); Set("errors-count-threshold", "SetClusterRecyclingErrorsCountThreshold");
            if (options.ContainsKey("max-memory-size") || options.ContainsKey("max-memory-time-limit")) Call(agent, "SetClusterRecyclingByMemory", cluster, long.Parse(options.GetValueOrDefault("max-memory-size", Text(Get(cluster, "MaxMemorySize"))), CultureInfo.InvariantCulture), long.Parse(options.GetValueOrDefault("max-memory-time-limit", Text(Get(cluster, "MaxMemoryTimeLimit"))), CultureInfo.InvariantCulture));
            if (options.ContainsKey("kill-problem-processes")) Call(agent, "SetClusterRecyclingKillProblemProcesses", cluster, Opt("kill-problem-processes") == "yes");
            var actual = Record("cluster", Find("cluster", Many("GetClusters"), Opt("cluster")));
            foreach (var field in new[] { "security-level", "lifetime-limit", "expiration-timeout", "max-memory-size", "max-memory-time-limit", "errors-count-threshold", "kill-problem-processes" })
                if (options.TryGetValue(field, out var expected) && actual.Get(field) != expected)
                    throw new NotSupportedException("COM 1С не подтвердил сохранение параметра «" + field + "». Перечитайте свойства и используйте RAC/RAS для изменения.");
            return "";
        }
        if (mode == "profile") return Profile(cluster, args, options);
        if (command == "infobase info") return InfobaseDetails(cluster, options);
        if (mode == "rule") return Rule(cluster, operation, options);
        var method = mode switch { "server" => "GetWorkingServers", "infobase" => "GetInfoBases", "manager" => "GetClusterManagers", "process" => "GetWorkingProcesses", "session" => "GetSessions", "connection" => "GetConnections", "lock" => "GetLocks", "service" => "GetClusterServices", _ => throw new NotSupportedException("Эта команда недоступна через COM. Используйте RAC/RAS.") };
        if (mode == "server" && operation == "insert")
        { var server = Call(agent, "CreateWorkingServerInfo")!; SetFields(mode, server, options); Call(agent, "RegWorkingServer", cluster, server, true); return ""; }
        var items = Many(method, cluster);
        if (operation == "list")
        {
            var rows = items.Select(x => Record(mode, x));
            if (Opt("infobase").Length > 0) rows = rows.Where(x => x.Get("infobase") == Opt("infobase"));
            if (Opt("server").Length > 0 && mode == "process")
            { var server = Find("server", Many("GetWorkingServers", cluster), Opt("server")); var host = Text(Get(server, "HostName")); rows = rows.Where(x => x.Get("host") == host); }
            return Output(rows);
        }
        var selected = Find(mode, items, Opt(mode));
        if (operation == "info") return Output([Record(mode, selected)]);
        if (mode == "server" && operation == "update") throw new NotSupportedException("Для изменения существующего рабочего сервера используйте RAC/RAS.");
        if (mode == "server" && operation == "remove") { Call(agent, "UnregWorkingServer", cluster, selected); return ""; }
        if (mode == "infobase" && operation == "update") { SetFields(mode, selected, options); Call(agent, "UpdateInfoBase", cluster, selected); return ""; }
        if (mode == "session" && operation == "terminate") { Call(agent, "TerminateSession", cluster, selected, Opt("error-message")); return ""; }
        throw new NotSupportedException("Эта операция недоступна через COM. Используйте RAC/RAS.");
    }
    private string InfobaseDetails(object cluster, IReadOnlyDictionary<string,string> options)
    {
        var selected=Find("infobase",Many("GetInfoBases",cluster),options["infobase"]);var name=Text(Get(selected,"Name"));
        var process=Many("GetWorkingProcesses",cluster).FirstOrDefault(p=>TryGet(p,"Running") is true) ?? throw new InvalidOperationException("Нет доступного рабочего процесса для чтения параметров базы.");
        var host=Text(Get(process,"HostName"));if(host.Contains(':')&&!host.StartsWith('['))host="["+host+"]";
        var connection=Invoke(connector,"ConnectWorkingProcess","tcp://"+host+":"+Text(Get(process,"MainPort")))!;
        try
        {
            Invoke(connection,"AddAuthentication",options.GetValueOrDefault("infobase-user",""),options.GetValueOrDefault("infobase-pwd",""));
            var bases=Invoke(connection,"GetInfoBases") as Array ?? throw new InvalidOperationException("Не получен список баз рабочего процесса.");
            try
            {
                var database=bases.Cast<object>().FirstOrDefault(b=>Text(Get(b,"Name"))==name) ?? throw new InvalidOperationException("База больше не зарегистрирована.");
                var row=Record("infobase",database);row["infobase"]=options["infobase"];
                row["scheduled-jobs-deny"]=Text(Get(database,"ScheduledJobsDenied"));row["sessions-deny"]=Text(Get(database,"SessionsDenied"));
                return Output([row]);
            }
            finally { foreach(var database in bases) if(database is not null&&Marshal.IsComObject(database)) Marshal.FinalReleaseComObject(database); }
        }
        finally { if(Marshal.IsComObject(connection))Marshal.FinalReleaseComObject(connection); }
    }
    private string Admin(object? cluster, string operation, Dictionary<string, string> options)
    {
        if (operation is not ("list" or "register" or "remove")) throw new NotSupportedException("Неизвестная команда администраторов COM.");
        var items = cluster is null ? Many("GetAgentAdmins") : Many("GetClusterAdmins", cluster);
        if (operation == "list") return Output(items.Select(x => Record("admin", x)));
        var name = options.GetValueOrDefault("name", ""); if (name.Length == 0) throw new ArgumentException("Укажите имя администратора.");
        if (operation == "remove") { if (cluster is null) Call(agent, "UnregAgentAdmin", name); else Call(agent, "UnregClusterAdmin", cluster, name); return ""; }
        var old = items.FirstOrDefault(x => Text(Get(x, "Name")) == name);
        var admin = old ?? Call(agent, "CreateClusterAdminInfo")!;
        var auth = options.GetValueOrDefault("auth", old is null ? "pwd" : Record("admin", old).Get("auth")).Split(',');
        if (auth.Except(["pwd", "os"]).Any()) throw new NotSupportedException("COM поддерживает в этой карточке только pwd и os. Для открытого ключа используйте RAC/RAS.");
        if (auth.Contains("pwd") && !options.ContainsKey("pwd")) throw new ArgumentException("Для регистрации администратора с паролем укажите пароль явно. Существующий пароль не считывается из COM.");
        SetFields("admin", admin, options); Put(admin, "PasswordAuthAllowed", auth.Contains("pwd")); Put(admin, "SysAuthAllowed", auth.Contains("os"));
        if (options.TryGetValue("pwd", out var password)) Put(admin, "Password", password);
        if (cluster is null) Call(agent, "RegAgentAdmin", admin); else Call(agent, "RegClusterAdmin", cluster, admin);
        return "";
    }
    private string Profile(object cluster, string[] args, Dictionary<string, string> options)
    {
        var operation = args[^1];
        if (operation is not ("list" or "update" or "remove")) throw new NotSupportedException("Неизвестная команда профилей COM.");
        var inline = args.FirstOrDefault(x => x.StartsWith("--name=", StringComparison.Ordinal));
        var profile = inline is null ? options.GetValueOrDefault("name", "") : inline[7..];
        if (args.Length == 2)
        {
            var items = Many("GetSecurityProfiles", cluster);
            if (operation == "list") return Output(items.Select(x => Record("profile", x)));
            if (operation == "remove") { Call(agent, "UnregSecurityProfile", cluster, profile); return ""; }
            var value = items.FirstOrDefault(x => Text(Get(x, "Name")) == profile) ?? Call(agent, "CreateSecurityProfile")!;
            SetFields("profile", value, options); Call(agent, "RegSecurityProfile", cluster, value); return "";
        }
        var kind = args.FirstOrDefault(ComCommandCatalog.Acl.ContainsKey) ?? throw new ArgumentException("Неизвестный вид ACL.");
        var api = ComCommandCatalog.Acl[kind]; var key = kind == "directory" ? "alias" : "name";
        if (operation == "list") return Output(Many(api.Get, cluster, profile).Select(x => Record(kind, x)));
        if (operation == "remove") { Call(agent, api.Remove, cluster, profile, options.GetValueOrDefault(key, "")); return ""; }
        var record = Call(agent, api.Create)!; SetFields(kind, record, options); Call(agent, api.Register, cluster, profile, record); return "";
    }
    private string Rule(object cluster, string operation, Dictionary<string, string> options)
    {
        if (operation is not ("list" or "info" or "insert" or "update" or "remove")) throw new NotSupportedException("Неизвестная команда требований COM.");
        var server = Find("server", Many("GetWorkingServers", cluster), options.GetValueOrDefault("server", ""));
        var items = Many("GetAssignmentRules", cluster, server);
        var rows = items.Select((x, i) => { var row = Record("rule", x); row["rule"] = i.ToString(CultureInfo.InvariantCulture); row["position"] = row["rule"]; return row; }).ToArray();
        if (operation == "list") return Output(rows);
        var index = int.Parse(options.GetValueOrDefault("rule", "-1"), CultureInfo.InvariantCulture);
        if (operation != "insert" && (index < 0 || index >= items.Length)) throw new InvalidOperationException("Требование изменилось. Обновите список.");
        if (operation == "info") return Output([rows[index]]);
        if (operation == "remove") Call(agent, "UnregAssignmentRule", cluster, server, items[index]);
        else { var item = operation == "insert" ? Call(agent, "CreateAssignmentRule")! : items[index]; SetFields("rule", item, options); var position = int.Parse(options.GetValueOrDefault("position", (operation == "insert" ? items.Length : index).ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture); Call(agent, "RegAssignmentRule", cluster, server, item, position); }
        return "";
    }
    public void Dispose() { Marshal.FinalReleaseComObject(agent); Marshal.FinalReleaseComObject(connector); }
}
