internal sealed partial class Engine
{
    ReleaseUpdate? update;
    static AdminContext Context(JsonObject input) => input["ctx"]?.Deserialize<AdminContext>(Program.Wire) ?? new();
    static HashSet<string> Exclude(AdminContext ctx)
    {
        var set = new HashSet<string> { "agent-user", "agent-pwd", "agent-key", "cluster-user", "cluster-pwd", "cluster-key", "infobase-user", "infobase-pwd", "create-database", "drop-database" };
        if (ctx.Cluster != null) set.Add("cluster");
        if (ctx.Server != null) set.Add("server");
        if (ctx.Infobase != null) set.Add("infobase");
        if (ctx.Manager != null) set.Add("manager");
        return set;
    }

    public async Task<object> Handle(string op, JsonObject data, CancellationToken token)
    {
        await restored;
        var id = data.Str("id");
        switch (op)
        {
            case "startup":
            case "preferences":
            case "saveServer":
            case "baseAuth":
                return await Config(op, data, id);
            case "journal": return journal.Snapshot();
            case "journalSave":
                await File.WriteAllLinesAsync(data.Str("file"), journal.Snapshot().Select(r => JsonSerializer.Serialize(r)), token); return true;
            case "service":
                var svc = data.Str("service");
                return data.Str("action") == "" ? await InstalledRasService.QueryAsync(svc, token) : await InstalledRasService.ChangeAsync(svc, data.Str("action"), token);
            case "updates":
                update = await ReleaseUpdates.CheckAsync(data.Str("repository"), new Version(1, 12, 1), token);
                return new { update };
            case "download":
                await ReleaseUpdates.DownloadAsync(update ?? throw new InvalidOperationException("Сначала проверьте наличие обновлений."), data.Str("file"), token); return true;
            case "export":
                await RecordExport.SaveAsync(data.Str("file"), data.Get<List<RacRecord>>("rows"), data.Get<List<string>>("fields"), FieldLabels.Label, token); return true;
        }

        if (!saved.ContainsKey(id)) throw new ArgumentException("Сначала сохраните настройки сервера.");
        var gate = perServer.GetOrAdd(id, _ => new(1));
        await gate.WaitAsync(token);
        try
        {
            if (op == "removeServer") return await Config(op, data, id);
            if (op == "disconnect") { await Disconnect(id); return true; }
            if (op == "connect") return await Connect(id, token);
            if (!active.TryGetValue(id, out var session) || data.Str("generation") != session.Generation)
                throw new InvalidOperationException("Подключение изменилось. Обновите список.");
            if (session.Service.Transport is ReadCacheTransport cache) cache.Invalidate();
            return await Admin(op, id, session, data, token);
        }
        finally { gate.Release(); }
    }

    async Task<object> Admin(string op, string id, Session session, JsonObject d, CancellationToken token)
    {
        var admin = session.Service;
        var caps = admin.Capabilities;
        var ctx = Context(d);
        var section = SectionsAll.FirstOrDefault(x => x.ListCommand == d.Str("section")) ?? throw new ArgumentException("Раздел не найден.");
        var row = d["row"]?.Deserialize<RacRecord>(Program.Wire);
        var current = row ?? new RacRecord();
        var key = current.Get(section.Key);
        var vars = new Dictionary<string, string>(variables)
        {
            ["cluster"] = ctx.Cluster ?? "",
            ["infobase"] = ctx.Infobase ?? "",
            ["server"] = ctx.Server ?? "",
            ["profile"] = ctx.Profile ?? "",
            ["endpoint"] = admin.Settings.UseWindowsAuthentication ? admin.Settings.AgentEndpoint : admin.Settings.Endpoint,
            ["rac"] = admin.Settings.RacPath
        };
        var file = d.Str("file");
        switch (op)
        {
            case "capabilities":
                return string.Join("\n\n", caps.Commands.Values.OrderBy(c => c.Path).Select(c => c.Path + " · " + c.Description + "\n" + string.Join(", ", caps.OptionsFor(c.Path).Keys.Select(k => "--" + k))));
            case "list":
                if (section == Sections.CounterValues)
                    return await admin.ReadCounterValuesAsync(ctx, new() { ["name"] = d.Str("counter") }, token);
                if (section.ListCommand == "service list" && ctx.Manager == null && caps.Supports("manager list"))
                {
                    var managers = await admin.ExecuteReadAsync("manager list", ctx, token: token);
                    var sets = await Task.WhenAll(managers.Select(async m => await admin.ListAsync(section, ctx with { Manager = m.Get("manager") }, token)));
                    return sets.SelectMany(set => set).ToArray();
                }
                if (section.Mode == "session" && d["criteria"] != null) return await Candidates(admin, ctx, d, token);
                return await admin.ListAsync(section, ctx, token);
            case "ibAuth":
                var entry = bases.GetValueOrDefault((id, ctx.Cluster ?? "", key));
                return new { user = entry?.UserName ?? "", remember = entry?.SavePasswords ?? false, stored = entry?.Password.Length > 0 };
            case "restrictions":
                var status = new InfobaseStatus();
                try { status.Load(await admin.ReadAsync(Sections.Infobases, ctx, current, token)); }
                catch (Exception e) when (e is not OperationCanceledException) { status.Unavailable(); }
                return new { state = status.State.ToString(), title = status.RestrictionToolTip };
            case "delete":
                await admin.DeleteAsync(section, ctx, current, token); return true;
            case "batch":
                return await BatchOperations.DeleteAsync(admin, section, ctx, d.Get<List<RacRecord>>("rows"), d.Flag("dry"), token: token);
            case "cleanup":
                if (section.Mode != "session") throw new InvalidOperationException();
                var criteria = d["criteria"]?.Deserialize<SessionCriteria>(Program.Wire) ?? new();
                if (criteria.MinCurrentCallSeconds <= 0 && (criteria.State != "sleeping" || criteria.MinSleepMinutes <= 0))
                    throw new ArgumentException("Задайте порог текущего вызова или время сна спящих сеансов.");
                var map = await BaseNames(admin, ctx, token);
                bool Match(RacRecord r) => criteria.Matches(r, map.GetValueOrDefault(r.Get("infobase"), ""));
                var matches = (await admin.ListAsync(section, ctx, token)).Where(Match).ToArray();
                return await BatchOperations.DeleteAsync(admin, section, ctx, matches, d.Flag("dry"), token: token, guard: Match);
            case "profileExport":
                var doc = await new ProfileService(admin).ExportAsync(ctx, key, token);
                await ProfileDocument.SaveAsync(doc, file, true, token); return true;
            case "profilePlan":
                var parsed = ProfileDocument.Parse(await File.ReadAllTextAsync(file, token));
                var plan = await new ProfileService(admin).PlanAsync(ctx, d.Str("name").Trim(), d.Flag("update"), parsed, token);
                var handle = Guid.NewGuid().ToString("N"); session.Import = (plan, file, handle);
                return new { plan.Summary, plan.NoChanges, plan.Update, handle };
            case "profileApply":
                if (session.Import is not { } savedPlan || savedPlan.Id != d.Str("handle")) throw new InvalidOperationException("Заново проверьте план.");
                session.Import = null;
                return await new ProfileService(admin).ApplyAsync(savedPlan.Plan, file, savedPlan.File, token: token);
            case "apply":
                if (section != Sections.Rules && section != Sections.ServiceSettings) throw new InvalidOperationException();
                return await admin.ExecuteAsync(section.Mode + " apply", ctx, token: token);
        }
        var custom = d.Str("command");
        var manual = custom.Length != 0;
        var creating = row == null;
        var physical = d.Flag("physical");
        var command = manual ? custom : creating ? section.CreateCommand : section.UpdateCommand;
        if (command != null && !caps.Supports(command))
        {
            if (manual || creating) caps.Require(command);
            command = null;
        }
        if (op == "properties" && !creating && !manual)
        {
            row = await admin.ReadAsync(section, ctx, current, token);
        }
        var options = command == null ? PropertySchema.ReadOnly(row ?? throw new InvalidOperationException("Раздел доступен только для чтения."))
            : caps.OptionsFor(command).Values.Where(x => !Exclude(ctx).Contains(x.Name)).ToArray();
        // Keep the checksum beside the permission name and description in both ACL editors.
        var kind = section.ListCommand is "profile acl module list" or "profile acl addin list" ? "acl" : section.Mode;
        var fields = PropertySchema.Fields(options, row, manual ? "" : section.Key, manual ? null : kind);
        if (op == "properties")
        {
            var descriptors = fields.Select(f => new
            {
                f.Name,
                f.Label,
                f.Group,
                f.FullWidth,
                f.Value,
                f.Spec.Required,
                f.Spec.Description,
                f.Spec.Syntax,
                f.Spec.Secret,
                f.Spec.IsFlag,
                f.Spec.Choices,
                yes = f.Boolean ? f.Yes : null,
                no = f.Boolean ? f.No : null,
                locked = command == null || (!creating && f.IsKey)
            }).ToArray();
            return new { row, fields = descriptors, readOnly = command == null, command, help = command == null ? "" : caps.Commands[command].Description };
        }
        if (op is not ("preview" or "save") || command == null) throw new InvalidOperationException("Операция недоступна.");
        var edits = d.Get<Dictionary<string, string>>("values");
        var values = new Dictionary<string, string>();
        foreach (var f in fields)
        {
            if (edits.TryGetValue(f.Name, out var text) && !(f.IsKey && !creating)) f.Change(text);
            if (f.Read(creating, vars) is { } val) values[f.Name] = val;
        }
        if (physical && (!creating || manual || section != Sections.Infobases)) throw new InvalidOperationException();
        if (op == "preview")
        {
            if (physical) values["create-database"] = RacTransport.Flag;
            return manual || physical ? admin.Preview(command, ctx, values) : admin.PreviewSave(section, ctx, row, values);
        }
        if (manual)
        {
            if (admin.Settings.UseWindowsAuthentication) throw new InvalidOperationException("Произвольные команды доступны через RAC.");
            return await admin.ExecuteAsync(command, ctx, values, token);
        }
        if (physical) await admin.CreatePhysicalInfobaseAsync(ctx, values, token);
        else await admin.SaveAsync(section, ctx, row, values, token);
        return "Изменения сохранены.";
    }

    static async Task<Dictionary<string, string>> BaseNames(AdministrationService admin, AdminContext ctx, CancellationToken token)
    {
        var rows = await admin.ListAsync(Sections.Infobases, new(Cluster: ctx.Cluster), token);
        return rows.ToDictionary(r => r.Get("infobase"), r => r.Get("name"));
    }
    static async Task<RacRecord[]> Candidates(AdministrationService admin, AdminContext ctx, JsonObject d, CancellationToken token)
    {
        var criteria = d["criteria"]?.Deserialize<SessionCriteria>(Program.Wire) ?? new();
        var names = await BaseNames(admin, ctx, token);
        var rows = await admin.ExecuteReadAsync("session list", ctx, token: token);
        return rows.Where(r => criteria.Matches(r, names.GetValueOrDefault(r.Get("infobase"), ""))).ToArray();
    }
}
