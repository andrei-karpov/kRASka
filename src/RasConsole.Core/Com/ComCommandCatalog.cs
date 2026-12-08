using RasConsole.Core.Platform;

namespace RasConsole.Core.Com;

public static class ComCommandCatalog
{
    public static readonly Dictionary<string, Dictionary<string, string>> Fields = new()
    {
        ["cluster"] = Map("name:ClusterName host:HostName port:MainPort expiration-timeout:ExpirationTimeout lifetime-limit:LifeTimeLimit max-memory-size:MaxMemorySize max-memory-time-limit:MaxMemoryTimeLimit security-level:SecurityLevel errors-count-threshold:ErrorsCountThreshold kill-problem-processes:KillProblemProcesses kill-by-memory-with-dump:KillByMemoryWithDump load-balancing-mode:LoadBalancingMode session-fault-tolerance-level:SessionFaultToleranceLevel ping-period:PingPeriod ping-timeout:PingTimeout restart-schedule:RestartSchedule"),
        ["server"] = Map("name:Name agent-host:HostName agent-port:MainPort cluster-port:ClusterMainPort using:MainServer infobases-limit:InfoBasesPerWorkingProcessLimit connections-limit:ConnectionsPerWorkingProcessLimit main-server-service:ServicePrincipalName working-process-memory-limit:WorkingProcessMemoryLimit safe-working-processes-memory-limit:SafeWorkingProcessesMemoryLimit critical-processes-total-memory:CriticalProcessesTotalMemory temporary-allowed-processes-total-memory:TemporaryAllowedProcessesTotalMemory temporary-allowed-processes-total-memory-time-limit:TemporaryAllowedProcessesTotalMemoryTimeLimit safe-call-memory-limit:SafeCallMemoryLimit restart-schedule:RestartSchedule"),
        ["infobase"] = Map("name:Name descr:Descr"),
        ["manager"] = Map("host:HostName port:MainPort pid:PID descr:Descr using:MainManager"),
        ["process"] = Map("host:HostName port:MainPort pid:PID running:Running is-enable:IsEnable memory-size:MemorySize started-at:StartedAt capacity:Capacity connections:Connections memory-excess-time:MemoryExcessTime avg-call-time:AvgCallTime avg-db-call-time:AvgDBCallTime avg-lock-call-time:AvgLockCallTime avg-server-call-time:AvgServerCallTime avg-threads:AvgThreads selection-size:SelectionSize available-perfomance:AvailablePerfomance"),
        ["session"] = Map("session-id:SessionID user-name:UserName app-id:AppID host:Host started-at:StartedAt last-active-at:LastActiveAt hibernate:Hibernate locale:Locale blocked-by-dbms:blockedByDBMS blocked-by-ls:blockedByLS bytes-all:bytesAll bytes-last-5min:bytesLast5Min calls-all:callsAll calls-last-5min:callsLast5Min dbms-bytes-all:dbmsBytesAll dbms-bytes-last-5min:dbmsBytesLast5Min db-proc-info:dbProcInfo db-proc-took:dbProcTook db-proc-took-at:dbProcTookAt duration-all:durationAll duration-all-dbms:durationAllDBMS duration-current:durationCurrent duration-current-dbms:durationCurrentDBMS memory-current:MemoryCurrent memory-last-5min:MemoryLast5Min memory-total:MemoryAll cpu-time-current:cpuTimeCurrent cpu-time-last-5min:cpuTimeLast5Min cpu-time-total:cpuTimeAll current-service-name:CurrentServiceName"),
        ["connection"] = Map("conn-id:ConnID session-id:SessionID host:Host app-id:Application connected-at:ConnectedAt blocked-by-ls:blockedByLS"),
        ["lock"] = Map("descr:LockDescr locked-at:LockedAt object:Object"),
        ["service"] = Map("name:Name descr:Descr main-only:MainOnly"),
        ["admin"] = Map("name:Name descr:Descr os-user:SysUserName"),
        ["rule"] = Map("object-type:ObjectType infobase-name:InfoBaseName rule-type:RuleType priority:Priority application-ext:ApplicationExt"),
        ["profile"] = Map("name:Name descr:Descr config:SafeModeProfile priv:FullPrivilegedMode crypto:CryptographyAllowed all-modules-extension:AllModulesExtension right-extension:RightExtension privileged-mode-roles:PrivilegedModeRoles right-extension-definition-roles:RightExtensionDefinitionRoles modules-available-for-extension:ModulesAvailableForExtension modules-not-available-for-extension:ModulesNotAvailableForExtension directory:FileSystemFullAccess com:COMFullAccess addin:AddInFullAccess module:UnSafeExternalModuleFullAccess app:ExternalAppFullAccess inet:InternetFullAccess"),
        ["directory"] = Map("alias:Alias descr:Descr physicalPath:PhysicalPath allowedRead:AllowedRead allowedWrite:AllowedWrite"),
        ["com"] = Map("name:Name descr:Descr fileName:FileName id:ObjectUUID host:ComputerName"),
        ["addin"] = Map("name:Name descr:Descr hash:AddInHash"),
        ["module"] = Map("name:Name descr:Descr hash:ExternalModuleHash"),
        ["app"] = Map("name:Name descr:Descr wild:CommandMask"),
        ["inet"] = Map("name:Name descr:Descr protocol:Protocol url:Address port:Port")
    };
    public static readonly Dictionary<string, (string Get, string Create, string Register, string Remove)> Acl = new()
    {
        ["directory"] = ("GetSecurityProfileVirtualDirectories", "CreateSecurityProfileVirtualDirectory", "RegSecurityProfileVirtualDirectory", "UnregSecurityProfileVirtualDirectory"),
        ["com"] = ("GetSecurityProfileCOMClasses", "CreateSecurityProfileCOMClass", "RegSecurityProfileCOMClass", "UnregSecurityProfileCOMClass"),
        ["addin"] = ("GetSecurityProfileAddIns", "CreateSecurityProfileAddIn", "RegSecurityProfileAddIn", "UnregSecurityProfileAddIn"),
        ["module"] = ("GetSecurityProfileUnSafeExternalModules", "CreateSecurityProfileUnSafeExternalModule", "RegSecurityProfileUnSafeExternalModule", "UnregSecurityProfileUnSafeExternalModule"),
        ["app"] = ("GetSecurityProfileApplications", "CreateSecurityProfileApplication", "RegSecurityProfileApplication", "UnregSecurityProfileApplication"),
        ["inet"] = ("GetSecurityProfileInternetResources", "CreateSecurityProfileInternetResource", "RegSecurityProfileInternetResource", "UnregSecurityProfileInternetResource")
    };
    private static Dictionary<string, string> Map(string values) => values.Split(' ').Select(x => x.Split(':')).ToDictionary(x => x[0], x => x[1], StringComparer.Ordinal);
    public static bool IsRead(IReadOnlyList<string> command) => command.Count == 0 || command[^1] is "list" or "info" or "version";
    public static bool IsBoolean(string field) => field is "config" or "priv" or "crypto" or "all-modules-extension" or "right-extension" or "allowedRead" or "allowedWrite" or "kill-problem-processes" or "kill-by-memory-with-dump";
    public static bool IsAccess(string mode, string field) => mode == "profile" && Acl.ContainsKey(field);

    public static PlatformCapabilities Capabilities(string version, bool profiles)
    {
        var caps = new PlatformCapabilities { Version = "COM " + version };
        void Add(string path, IEnumerable<string>? fields = null)
        {
            var parts = path.Split(' ');
            for (var n = 1; n <= parts.Length; n++) { var parent = string.Join(' ', parts.Take(n)); caps.Commands.TryAdd(parent, new(parent)); }
            var command = caps.Commands[path]; command.Description = "COM / Windows";
            foreach (var field in (fields ?? []).Concat(["cluster", "server", "infobase", "manager"]).Distinct())
                command.Options[field] = new(field, IsBoolean(field) ? "yes|no" : IsAccess(parts[0], field) ? "full|list" : field == "using" ? "main|normal" : "<value>", field);
        }
        Add("agent version"); Add("cluster list"); Add("cluster info");
        Add("cluster insert", Fields["cluster"].Keys); Add("cluster remove");
        Add("cluster update", ["security-level", "lifetime-limit", "expiration-timeout", "max-memory-size", "max-memory-time-limit", "errors-count-threshold", "kill-problem-processes"]);
        foreach (var mode in new[] { "agent", "cluster" })
        { Add(mode + " admin list"); Add(mode + " admin register", ["name", "descr", "auth", "os-user", "pwd"]); Add(mode + " admin remove", ["name"]); }
        Add("server list"); Add("server info");
        Add("server insert", Fields["server"].Keys); Add("server remove");
        Add("infobase summary list"); Add("infobase info", ["infobase-user", "infobase-pwd"]); Add("infobase update", ["descr"]);
        foreach (var mode in new[] { "manager", "process", "session", "connection", "lock", "service" }) Add(mode + " list");
        Add("session terminate", ["session", "error-message"]);
        Add("rule list"); Add("rule info", ["rule"]);
        Add("rule insert", Fields["rule"].Keys.Concat(["position"])); Add("rule update", Fields["rule"].Keys.Concat(["position", "rule"])); Add("rule remove", ["rule"]);
        if (profiles)
        {
            Add("profile list"); Add("profile update", Fields["profile"].Keys); Add("profile remove", ["name"]);
            foreach (var kind in Acl.Keys)
            {
                Add("profile acl " + kind + " list");
                Add("profile acl " + kind + " update", Fields[kind].Keys);
                Add("profile acl " + kind + " remove", [kind == "directory" ? "alias" : "name"]);
            }
        }
        caps.Help["COM"] = "Windows-вход использует текущую учётную запись ОС. Для изменения существующих рабочих серверов, счётчиков и ограничений ресурсов, физического создания/удаления ИБ и разрыва соединений используйте RAC/RAS.";
        return caps;
    }
}
