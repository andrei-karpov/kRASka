internal sealed partial class Engine : IDisposable
{
    readonly string folder;
    readonly OperatorPreferences prefs;
    readonly CredentialVault vault;
    readonly OperationJournal journal;
    readonly Task<IReadOnlyList<string>> restored;
    readonly SemaphoreSlim io = new(1);
    readonly ConcurrentDictionary<string, SemaphoreSlim> perServer = new();
    readonly ConcurrentDictionary<string, Session> active = new();
    readonly Dictionary<string, (RasHost Host, int Uses)> hosts = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim hostLock = new(1);
    readonly ConcurrentDictionary<(string, string, string), InfobaseAuthentication> bases = new();
    readonly ConcurrentDictionary<string, ConnectionBookmark> saved = new();
    readonly ConcurrentDictionary<string, GridPreferences> grids = new();
    readonly ConcurrentDictionary<string, string> variables = new();
    readonly JsonObject settings;
    readonly string? loadError;
    static readonly SectionSpec[] SectionsAll = [Sections.Clusters, Sections.AgentAdmins, .. Sections.ClusterSections, Sections.CounterValues, Sections.Rules, Sections.ServiceSettings, Sections.Storages, .. ProfileDocument.Kinds.Select(Sections.Acl)];
    sealed class Session(AdministrationService service, string host, WindowsComTransport? com)
    {
        public readonly AdministrationService Service = service;
        public readonly string Owned = host;
        public readonly WindowsComTransport? Com = com;
        public readonly string Generation = Guid.NewGuid().ToString("N");
        public (ImportPlan Plan, string File, string Id)? Import;
    }
    string Workspace => Path.Combine(folder, "workspace.json");
    string SettingsFile => Path.Combine(folder, "settings.json");

    public Engine(string dir)
    {
        folder = dir;
        try
        {
            prefs = OperatorPreferences.Load(Workspace);
            settings = File.Exists(SettingsFile) ? JsonNode.Parse(File.ReadAllText(SettingsFile))!.AsObject() : new();
        }
        catch (Exception e) { loadError = "Не удалось прочитать настройки. Изменения заблокированы. " + e.Message; prefs = new(); settings = new(); }
        vault = new(prefs);
        restored = vault.RestoreAsync();
        journal = new(Path.Combine(dir, "logs"));
        foreach (var entry in prefs.InfobaseAuthentication) bases[(entry.ConnectionId, entry.Cluster, entry.Infobase)] = entry;
        foreach (var b in prefs.Connections) saved[b.Id] = b;
        foreach (var (k, v) in prefs.Grids) grids[k] = v;
        foreach (var (k, v) in prefs.Variables) variables[k] = v;
    }

    public void Dispose()
    {
        foreach (var session in active.Values) session.Com?.Dispose();
        foreach (var host in hosts.Values) host.Host.Dispose();
        vault.Dispose();
    }

    static object Bookmark(ConnectionBookmark b) => new
    {
        b.Id,
        b.Name,
        b.Settings,
        b.ReserveEndpoints,
        b.SavePasswords,
        agentStored = b.Settings.AgentPassword.Length > 0,
        clusterStored = b.Settings.ClusterPassword.Length > 0
    };

    async Task<object> Startup()
    {
        var warnings = await restored;
        return new
        {
            connections = prefs.Connections.Select(Bookmark).ToArray(),
            prefs.SelectedConnectionId,
            prefs.TreeWidth,
            prefs.AutoRefreshSeconds,
            prefs.RasServiceName,
            updateRepository = prefs.UpdateRepository == "" ? "andrei-karpov/kRASka" : prefs.UpdateRepository,
            grids,
            variables,
            theme = settings.Str("Theme", "Dark"),
            windows = OperatingSystem.IsWindows(),
            warnings = loadError is null ? warnings : new[] { loadError },
            labels = FieldLabels.Labels,
            sections = SectionsAll,
            flags = RacTransport.Flag,
        };
    }

    async Task<object> Config(string op, JsonObject data, string id)
    {
        if (loadError != null) throw new InvalidOperationException(loadError);
        await io.WaitAsync();
        try
        {
            if (op == "startup") return await Startup();
            if (op == "preferences")
            {
                if (data["theme"] != null)
                {
                    settings["Theme"] = data.Str("theme");
                    var tmp = SettingsFile + ".tmp";
                    await File.WriteAllTextAsync(tmp, settings.ToJsonString());
                    File.Move(tmp, SettingsFile, true);
                }
                if (data["seconds"] != null) prefs.AutoRefreshSeconds = Math.Clamp(data["seconds"]!.GetValue<int>(), 0, 86400);
                if (data["width"] != null) prefs.TreeWidth = data["width"]!.GetValue<double>();
                if (data["grid"] != null) grids[data.Str("section")] = prefs.Grids[data.Str("section")] = data.Get<GridPreferences>("grid");
                if (data["variables"] != null)
                {
                    var vars = data.Get<Dictionary<string, string>>("variables");
                    if (vars.Keys.Any(CommandTools.Secret)) throw new ArgumentException("Не сохраняйте пароли в переменных команд.");
                    variables.Clear(); foreach (var pair in vars) variables[pair.Key] = pair.Value;
                    prefs.Variables = vars;
                }
                if (data["service"] != null) prefs.RasServiceName = data.Str("service");
                if (data["repository"] != null) prefs.UpdateRepository = data.Str("repository");
                await prefs.SaveAsync(Workspace); return true;
            }
            if (op == "removeServer")
            {
                await Disconnect(id);
                prefs.Connections.RemoveAll(b => b.Id == id);
                prefs.InfobaseAuthentication.RemoveAll(b => b.ConnectionId == id);
                foreach (var k in bases.Keys.Where(k => k.Item1 == id)) bases.TryRemove(k, out _);
                saved.TryRemove(id, out _);
                if (prefs.SelectedConnectionId == id) prefs.SelectedConnectionId = "";
                await prefs.SaveAsync(Workspace);
                return true;
            }
            if (op == "baseAuth")
            {
                var ctx = Context(data);
                var key = data.Str("baseId");
                if (!saved.ContainsKey(id) || string.IsNullOrEmpty(ctx.Cluster) || key.Length == 0) throw new ArgumentException("Выберите информационную базу.");
                var old = vault.Find(id, ctx.Cluster, key);
                var secret = data["password"] != null ? data.Str("password") : old?.Password ?? "";
                await vault.SaveBaseAsync(id, ctx.Cluster, key, data.Str("user"), secret, data.Flag("remember"));
                bases[(id, ctx.Cluster, key)] = vault.Find(id, ctx.Cluster, key)!;
                await prefs.SaveAsync(Workspace);
                return true;
            }
            var before = saved.GetValueOrDefault(id);
            if (id != "" && before == null) throw new ArgumentException("Настройка удалена.");
            var cfg = data.Get<ConnectionSettings>("settings");
            if (cfg.UseWindowsAuthentication && !OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("COM доступен только на Windows.");
            cfg.Validate();
            if (!cfg.UseWindowsAuthentication)
            {
                if (Path.GetFileName(cfg.RacPath) != (OperatingSystem.IsWindows() ? "rac.exe" : "rac")) throw new ArgumentException("Выберите клиент RAC.");
                if (cfg.LaunchLocalRas && (!File.Exists(cfg.RasPath) || Path.GetFileName(cfg.RasPath) != (OperatingSystem.IsWindows() ? "ras.exe" : "ras"))) throw new ArgumentException("Выберите установленный RAS.");
                if (cfg.AgentKey != "" && !File.Exists(cfg.AgentKey) || cfg.ClusterKey != "" && !File.Exists(cfg.ClusterKey)) throw new ArgumentException("Не найден файл ключа.");
                cfg.AgentPassword = cfg.AgentUser == "" || cfg.AgentKey != "" ? "" : data["agentPassword"] != null ? data.Str("agentPassword") : before?.Settings.AgentPassword ?? "";
                cfg.ClusterPassword = cfg.ClusterUser == "" || cfg.ClusterKey != "" ? "" : data["clusterPassword"] != null ? data.Str("clusterPassword") : before?.Settings.ClusterPassword ?? "";
            }
            var endpoints = data.Get<List<string>>("reserves").Select(s => s.Trim()).Where(s => s != "").Distinct().ToList();
            foreach (var endpoint in endpoints) ConnectionSettings.ValidateEndpoint(endpoint);
            var b = new ConnectionBookmark { Settings = cfg, Name = data.Str("name").Trim(), ReserveEndpoints = endpoints };
            if (before != null) b.Id = before.Id;
            if (b.Name == "") b.Name = cfg.UseWindowsAuthentication ? cfg.AgentEndpoint : cfg.Endpoint;
            await vault.SaveServerAsync(b, cfg, !cfg.UseWindowsAuthentication && data.Flag("remember"));
            var index = prefs.Connections.FindIndex(c => c.Id == b.Id);
            if (index < 0) prefs.Connections.Add(b); else prefs.Connections[index] = b;
            prefs.SelectedConnectionId = b.Id; prefs.ServerProfilesVersion = 1;
            try { await prefs.SaveAsync(Workspace); }
            catch { if (index < 0) prefs.Connections.Remove(b); else prefs.Connections[index] = before!; throw; }
            saved[b.Id] = b;
            return Bookmark(b);
        }
        finally { io.Release(); }
    }

    async Task<string> Acquire(ConnectionSettings config, CancellationToken token)
    {
        if (!config.LaunchLocalRas || config.UseWindowsAuthentication) return "";
        await hostLock.WaitAsync(token);
        try
        {
            var key = config.Endpoint;
            if (hosts.TryGetValue(key, out var found) && found.Host.Running)
            {
                if (!found.Host.Matches(config)) throw new ArgumentException("Порт локального RAS уже используется для другого агента.");
                hosts[key] = (found.Host, found.Uses + 1);
            }
            else
            {
                var host = new RasHost();
                try { await host.StartAsync(config, token); hosts[key] = (host, 1); }
                catch { host.Dispose(); throw; }
            }
            return key;
        }
        finally { hostLock.Release(); }
    }

    async Task Release(string key)
    {
        if (key == "") return;
        await hostLock.WaitAsync();
        try
        {
            if (hosts.TryGetValue(key, out var found))
            {
                if (found.Uses > 1) hosts[key] = (found.Host, found.Uses - 1);
                else { hosts.Remove(key); found.Host.Dispose(); }
            }
        }
        finally { hostLock.Release(); }
    }
    async Task Disconnect(string id)
    {
        if (active.TryRemove(id, out var prior))
        {
            prior.Com?.Dispose();
            await Release(prior.Owned);
        }
    }

    async Task<object> Connect(string id, CancellationToken token)
    {
        var bookmark = saved[id]; var cfg = bookmark.Settings.Clone();
        cfg.Validate();
        var owned = await Acquire(cfg, token);
        WindowsComTransport? com = null;
        try
        {
            PlatformCapabilities caps;
            if (cfg.UseWindowsAuthentication)
            {
                if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
                com = new(cfg); caps = await com.DiscoverAsync(token);
            }
            else
            {
                caps = await CapabilityProvider.DiscoverCachedAsync(cfg.RacPath, new RustRac(cfg), token);
            }
            var endpoints = new[] { cfg.Endpoint }.Concat(!cfg.LaunchLocalRas && com == null ? bookmark.ReserveEndpoints : []).Distinct().ToArray();
            foreach (var endpoint in endpoints)
            {
                token.ThrowIfCancellationRequested();
                var target = cfg.Clone(); target.Endpoint = endpoint;
                IRacTransport transport = com is null ? new RustRac(target) : com;
                var admin = new AdministrationService(new ReadCacheTransport(new JournalTransport(transport, target, journal)), caps, target)
                {
                    InfobaseAuthentication = c => bases.GetValueOrDefault((id, c.Cluster ?? "", c.Infobase ?? ""))
                };
                try
                {
                    var version = (await admin.ExecuteAsync("agent version", new(), token: token)).Trim();
                    var rows = await admin.ListAsync(Sections.Clusters, new(), token);
                    token.ThrowIfCancellationRequested();
                    var next = new Session(admin, owned, com);
                    await Disconnect(id);
                    active[id] = next;
                    return new
                    {
                        next.Generation,
                        version,
                        endpoint = com != null ? cfg.AgentEndpoint : endpoint,
                        windows = com != null,
                        commands = caps.Commands.Keys.Order().ToArray(),
                        rows,
                        settings = target,
                        notice = com?.ProfilesUnavailableReason
                    };
                }
                catch (Exception ex) when (ex is not OperationCanceledException && endpoint != endpoints[^1]) { }
            }
            throw new InvalidOperationException("Сервер недоступен.");
        }
        catch { com?.Dispose(); await Release(owned); throw; }
    }
}
