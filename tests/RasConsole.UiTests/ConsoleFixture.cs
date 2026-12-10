using System.Text;
using System.IO;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

internal sealed class ConsoleFixture : IRacTransport
{
    public int CounterValueReads { get; private set; }
    public string LastCounter { get; private set; } = "";
    public static readonly RacRecord[] Counters = [new() { ["name"]="Потребление по пользователям",["descr"]="Значения по потребителям",["collection-time"]="60000",["group"]="users",["filter-type"]="all",["filter"]="",["duration"]="analyze",["cpu-time"]="analyze" },new() { ["name"]="Счётчик без потребителей",["collection-time"]="60000",["group"]="users",["filter-type"]="all",["filter"]="" }];
    public const string ClusterId = "11111111-2222-3333-4444-555555555555";
    public IReadOnlyList<RacRecord> Clusters { get; } =
    [
        new(){["cluster"]=ClusterId,["host"]="srv-hrm-01",["port"]="1541",["name"]="Локальный кластер",["security-level"]="0",["load-balancing-mode"]="performance"}
    ];
    public AdministrationService Service(string root)
    {
        var caps = new PlatformCapabilities { Version = "8.3.27.2342" };
        foreach (var file in Directory.GetFiles(Path.Combine(root, "tests", "Fixtures", "rac-help", "8.3.27.2342"), "*.txt"))
            if (Path.GetFileName(file) != "root.txt") CapabilityProvider.ParseHelp(caps, Path.GetFileNameWithoutExtension(file), File.ReadAllText(file));
        return new(this, caps, new ConnectionSettings { Endpoint = "127.0.0.1:2545" });
    }
    public Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = string.Join(' ', command.Where(c => !c.StartsWith("--", StringComparison.Ordinal)));
        if(path=="counter values") { CounterValueReads++; LastCounter=options!["counter"]; }
        RacRecord[] rows = path switch
        {
            "counter list" => Counters,
            "counter info" => [Counters.Single(c=>c.Get("name")==options!["counter"])],
            "counter values" => LastCounter==Counters[1].Get("name") ? [] : [new() { ["object"]="infobase=accounting;user=Оператор",["duration"]=(900+CounterValueReads).ToString(),["cpu-time"]="12",["memory"]="1048576",["number-of-sessions"]="2" },new() { ["object"]="infobase=accounting;user=Администратор",["duration"]="10000",["cpu-time"]="100",["memory"]="2097152",["number-of-sessions"]="1" }],
            "cluster list" => Clusters.ToArray(),
            "infobase summary list" => [
                new(){["infobase"]="21111111-2222-3333-4444-555555555555",["name"]="Зарплата и управление персоналом",["descr"]="Рабочая информационная база",["dbms"]="PostgreSQL",["db-server"]="db-hrm-01",["db-name"]="hrm",["security-profile-name"]="Типовой профиль"},
                new(){["infobase"]="31111111-2222-3333-4444-555555555555",["name"]="Бухгалтерия предприятия",["descr"]="Регламентированный учёт",["dbms"]="PostgreSQL",["db-server"]="db-acc-01",["db-name"]="accounting",["security-profile-name"]="Типовой профиль"}],
            "server list" => [new() { ["server"] = "41111111-2222-3333-4444-555555555555", ["name"] = "Рабочий сервер 01", ["agent-host"] = "srv-hrm-01", ["agent-port"] = "1540", ["cluster-port"] = "1541", ["using"] = "main" }],
            "session list" => [
                new(){["session"]="51111111-2222-3333-4444-555555555555",["session-id"]="42",["infobase"]="21111111-2222-3333-4444-555555555555",["user-name"]="Администратор",["app-id"]="1CV8C",["host"]="ws-018",["started-at"]="2026-12-03T09:10:22",["last-active-at"]="2026-12-03T12:42:05",["hibernate"]="no"},
                new(){["session"]="61111111-2222-3333-4444-555555555555",["session-id"]="43",["infobase"]="31111111-2222-3333-4444-555555555555",["user-name"]="Бухгалтер",["app-id"]="1CV8C",["host"]="ws-024",["started-at"]="2026-12-03T10:06:14",["last-active-at"]="2026-12-03T12:42:01",["hibernate"]="no"}],
            "profile list" => [
                new(){["name"]="Типовой профиль",["descr"]="Ограничения для повседневной работы",["config"]="yes",["directory"]="list",["com"]="list",["addin"]="list",["module"]="list",["app"]="list",["inet"]="list",["crypto"]="no"},
                new(){["name"]="Изолированные расширения",["descr"]="Разрешённые внешние модули и каталоги",["config"]="yes",["directory"]="list",["com"]="list",["addin"]="list",["module"]="list",["app"]="list",["inet"]="list",["crypto"]="no"}],
            "profile acl directory list" => [new() { ["alias"] = "/temp", ["descr"] = "Временные файлы", ["physicalPath"] = @"D:\1C\Temp", ["allowedRead"] = "yes", ["allowedWrite"] = "yes" }],
            "cluster admin list" => [new() { ["name"] = "Администратор", ["descr"] = "Администрирование кластера", ["auth"] = "pwd" }],
            "agent admin list" => [new() { ["name"] = "Администратор", ["descr"] = "Администрирование центрального сервера", ["auth"] = "pwd" }],
            _ when path.EndsWith(" list", StringComparison.Ordinal) => [],
            _ => throw new InvalidOperationException("The read-only UI fixture forbids command: " + path)
        };
        var output = new StringBuilder();
        foreach (var row in rows) { foreach (var p in row) output.Append(p.Key.PadRight(28)).Append(": ").AppendLine(p.Value); output.AppendLine(); }
        return Task.FromResult(output.ToString());
    }
}

