using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RasConsole.Core.Models;
using RasConsole.Core.Platform;
using RasConsole.Core.Profiles;
using RasConsole.Core.Rac;

if (args.Length == 1 && args[0] == "--com-worker" && OperatingSystem.IsWindows())
{
    var code = 1; var sta = new Thread(() => { if (OperatingSystem.IsWindows()) code = RasConsole.Core.Com.WindowsComWorker.Run(); });
    sta.SetApartmentState(ApartmentState.STA); sta.Start(); sta.Join(); Environment.Exit(code); return;
}

if (args.Length > 0 && args[0] == "--echo") { Console.OutputEncoding = new UTF8Encoding(false); Console.Write(JsonSerializer.Serialize(args.Skip(1))); return; }
if (args.Length > 0 && args[0] == "--hold") { await Task.Delay(TimeSpan.FromSeconds(30)); return; }
if (args.Length > 0 && args[0] == "--error")
{
    Console.Error.Write(args.Length > 1 ? args[1] : ""); Environment.ExitCode = 7; return;
}
try
{
    var root = Path.GetFullPath(args.FirstOrDefault(x => !x.StartsWith("--", StringComparison.Ordinal)) ?? ".");
    var passed = new List<string>();
    void Check(bool condition, string name) { if (!condition) throw new Exception("FAILED: " + name); passed.Add(name); Console.WriteLine("PASS " + name); }
    async Task Throws(Func<Task> action, string name, string? contains = null)
    { try { await action(); } catch (Exception ex) { if (contains is not null && !ex.Message.Contains(contains, StringComparison.Ordinal)) throw new Exception(name + ": " + ex); Check(true, name); return; } throw new Exception("Expected rejection: " + name); }
    PlatformCapabilities Fixture(string version)
    {
        var cap = new PlatformCapabilities { Version = version };
        foreach (var file in Directory.GetFiles(Path.Combine(root, "tests", "Fixtures", "rac-help", version), "*.txt"))
            if (Path.GetFileName(file) != "root.txt") CapabilityProvider.ParseHelp(cap, Path.GetFileNameWithoutExtension(file), File.ReadAllText(file));
        return cap;
    }
    if (args.Contains("--credential-check")) { await CredentialTests.RunAsync(Fixture("8.3.27.2342"), Check); return; }
    var fullRun = args.Contains("--full");
    if (!fullRun && args.Any(a => a.EndsWith("-integration", StringComparison.Ordinal) || a == "--integration"))
        throw new ArgumentException("Для интеграционных сценариев укажите --full и флаг нужного стенда.");
    var quickCaps = Fixture("8.3.27.2342");
    Check(quickCaps.Supports("cluster list") && quickCaps.Supports("profile acl module list"), "quick: RAC command discovery");
    Check(RacOutput.Parse("name : База\n").Single().Get("name") == "База", "quick: RAC output");
    Task<JsonObject> ExportSample(string output) =>
        new ProfileService(new AdministrationService(new ChecksumOutput(output), quickCaps, new ConnectionSettings()))
            .ExportAsync(new AdminContext(Cluster: Guid.Empty.ToString()), "Example");
    var valid = await ExportSample("hash  : qZk+NkcGgWq6PiVxeFDCbJzQ2J0=\n");
    Check(ProfileDocument.HashNotice(valid) == "" && JsonNode.DeepEquals(ProfileDocument.Parse(valid.ToJsonString()), valid),
        "quick: ordinary profile round trip");
    var wide = Convert.ToBase64String(new byte[32]);
    var unusual = await ExportSample($"hash  : {wide}\n");
    Check(ProfileDocument.HashNotice(unusual).Contains("ExampleEntry") && JsonNode.DeepEquals(ProfileDocument.Parse(unusual.ToJsonString()), unusual),
        "quick: preserve non-SHA1 bytes with object details");
    var opaque = await ExportSample("hash  : not!base64\n");
    var note = ProfileDocument.HashNotice(opaque);
    Check(ProfileDocument.Acl(opaque, "module")["items"]![0]!["hash"]!.GetValue<string>() == "not!base64"
        && note.Contains("ExampleEntry") && note.Contains("module.items[0].hash") && !note.Contains("not!base64"),
        "quick: export raw RAC checksum without leaking it in warning");
    await Throws(() => Task.FromResult(ProfileDocument.Parse(opaque.ToJsonString())), "quick: invalid input identifies permission", "ExampleEntry");
    if (!fullRun)
    {
        Console.WriteLine($"PASS {passed.Count} quick checks");
        return;
    }
    Directory.CreateDirectory(Path.Combine(root, "artifacts", "test-results"));
    foreach (var version in new[] { "8.3.24.1586", "8.3.25.1633", "8.3.27.2342" })
    {
        var cap = Fixture(version);
        Check(cap.Supports("cluster list") && cap.Supports("agent version") && cap.Supports("profile acl directory update"), version + " nested commands");
        Check(cap.OptionsFor("profile acl directory update").ContainsKey("physicalPath") && cap.OptionsFor("profile acl directory").ContainsKey("access"), version + " scoped options");
        Check(cap.OptionsFor("profile update")["config"].Choices.SequenceEqual(new[] { "yes", "no" }), version + " typed options");
        Check(cap.OptionsFor("profile update").ContainsKey("cluster-key") == version.StartsWith("8.3.27", StringComparison.Ordinal), version + " key authentication capabilities");
    }
    Check(!Fixture("8.3.24.1586").Supports("service-setting list") && Fixture("8.3.27.2342").Supports("service-setting list"), "version-specific sections");
    Check(!Fixture("8.3.27.2342").OptionsFor("infobase update")["external-session-manager-required"].Required && new OptionSpec("name", "<name>", "(обязательный) имя").Required, "required value in description does not make an optional RAC parameter mandatory");
    var future = new PlatformCapabilities { Version = "8.5.99.1000" }; CapabilityProvider.ParseHelp(future, "future", "Commands:\n    list\n        read future records\n    update\n        --new-feature=yes|no\n            future feature\n");
    Check(future.Supports("future update") && future.OptionsFor("future update").ContainsKey("new-feature"), "synthetic future capability has no version ceiling (not a vendor runtime test)");
    var parsed = RacOutput.Parse(File.ReadAllText(Path.Combine(root, "tests", "Fixtures", "rac-help", "profile-output-tricky.txt")));
    Check(parsed.Last().Get("descr") == "Строка 1\n\nСтрока 2: \"кавычки\" C:\\Temp\\file", "RAC multiline, blank lines, quotes, colon and path");
    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); Check(RacTransport.Decode(Encoding.GetEncoding(866).GetBytes("Кириллица")) == "Кириллица", "OEM 866 decoding");
    var settings = new ConnectionSettings { RacPath = Environment.ProcessPath!, Endpoint = "127.0.0.1:2545", AgentPassword = "secret-A", ClusterPassword = "secret-C", InfobasePassword = "secret-I" };
    var json = JsonSerializer.Serialize(settings); Check(!json.Contains("secret-", StringComparison.Ordinal), "portable settings never serialize passwords");
    var transport = new RacTransport(settings);
    var marker = "Юникод \"quoted\" C:\\Path With Spaces\\ & ; $(literal)";
    var echo = await transport.ExecuteAsync(["--echo"], new Dictionary<string, string> { { "descr", marker } });
    var argv = JsonSerializer.Deserialize<string[]>(echo)!; Check(argv[0] == "--descr=" + marker && argv[1] == settings.Endpoint, "argument list preserves text without a shell");
    Check(!transport.Redact("secret-A secret-C secret-I").Contains("secret", StringComparison.Ordinal), "error redaction");
    try { await transport.ExecuteAsync(["--error"], new Dictionary<string, string> { ["pwd"] = "temporary private password" }); throw new Exception("Expected child error"); }
    catch (RacException ex) { Check(!ex.Message.Contains("private", StringComparison.Ordinal) && ex.Message.Contains("••••", StringComparison.Ordinal), "new object password with spaces is redacted"); }
    var source = File.ReadAllText(Path.Combine(root, "tests", "RasConsole.Tests", "Fixtures", "profile-example.json"));
    var document = ProfileDocument.Parse(source);
    Check(ProfileDocument.Acl(document, "com")["items"]![0]!["id"]!.GetValue<string>() == "11111111-2222-3333-4444-555555555555", "JSON COM UUID");
    await Throws(() => Task.Run(() => ProfileDocument.Parse(source.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"schemaVersion\": 1", StringComparison.Ordinal))), "JSON duplicate property rejected");
    await Throws(() => Task.Run(() => ProfileDocument.Parse(source + " {}")), "JSON trailing object rejected");
    foreach (var test in new[] { "port", "hash", "type", "unknown", "duplicate" })
    {
        var invalid = (JsonObject)document.DeepClone();
        if (test == "port") ProfileDocument.Acl(invalid, "inet")["items"]![0]!["port"] = 65536;
        if (test == "hash") ProfileDocument.Acl(invalid, "module")["items"]![0]!["hash"] = "bad";
        if (test == "type") ProfileDocument.Profile(invalid)["crypto"] = "false";
        if (test == "unknown") ProfileDocument.Profile(invalid)["extra"] = true;
        if (test == "duplicate") ((JsonArray)ProfileDocument.Acl(invalid, "module")["items"]!).Add(ProfileDocument.Acl(invalid, "module")["items"]![0]!.DeepClone());
        await Throws(() => Task.Run(() => ProfileDocument.Parse(invalid.ToJsonString())), "JSON invalid " + test + " rejected");
    }
    var large = (JsonObject)document.DeepClone(); var addins = (JsonArray)ProfileDocument.Acl(large, "addin")["items"]!; addins.Clear();
    for (var n = 0; n < 601; n++) addins.Add(new JsonObject { ["name"] = "Component" + n.ToString("D4"), ["descr"] = "Компонента " + n, ["hash"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAA=" });
    Check(((JsonArray)ProfileDocument.Acl(ProfileDocument.Parse(large.ToJsonString()), "addin")["items"]!).Count == 601, "601 items validate without an artificial limit");
    var sameHash = (JsonObject)document.DeepClone(); var modules = (JsonArray)ProfileDocument.Acl(sameHash, "module")["items"]!; var second = modules[0]!.DeepClone(); second["name"] = "Second.epf"; modules.Add(second);
    Check(((JsonArray)ProfileDocument.Acl(ProfileDocument.Parse(sameHash.ToJsonString()), "module")["items"]!).Count == 2, "distinct module names may share SHA1");
    foreach (var kind in new[] { "module", "addin" })
    {
        foreach (var length in new[] { 32, 16, 20, 3, 0 })
        {
            var sample = (JsonObject)document.DeepClone();
            var hash = Convert.ToBase64String(Enumerable.Range(1, length).Select(x => (byte)x).ToArray());
            ProfileDocument.Acl(sample, kind)["items"]![0]!["hash"] = hash;
            var restored = ProfileDocument.Parse(sample.ToJsonString());
            Check(ProfileDocument.Acl(restored, kind)["items"]![0]!["hash"]!.GetValue<string>() == hash,
                $"JSON preserves {kind} checksum of {length} bytes from RAC");
        }
        var invalid = (JsonObject)document.DeepClone();
        var entry = ProfileDocument.Acl(invalid, kind)["items"]![0]!.AsObject();
        entry["name"] = "MockEntry";
        foreach (var hash in new[] { "!!!=", "AB==", "AA== ", "AAAA\n", "AA", "   " })
        {
            entry["hash"] = hash;
            await Throws(() => Task.Run(() => ProfileDocument.Parse(invalid.ToJsonString())), $"invalid {kind} checksum rejected with record name", "MockEntry");
        }
        entry.Remove("hash");
        await Throws(() => Task.Run(() => ProfileDocument.Parse(invalid.ToJsonString())), $"missing {kind} checksum rejected", "hash");
    }
    var raw = await ExportSample("hash  : qZk+NkcGgWq6Pi VxeFDCbJzQ2J1=\n");
    Check(ProfileDocument.Acl(raw, "module")["items"]![0]!["hash"]!.GetValue<string>() == "qZk+NkcGgWq6Pi VxeFDCbJzQ2J1=",
        "export preserves server representation without re-encoding");
    var missing = await ExportSample("");
    Check(ProfileDocument.HashNotice(missing).Contains("ExampleEntry") && !ProfileDocument.Acl(missing, "module")["items"]![0]!.AsObject().ContainsKey("hash"),
        "missing field remains absent with a warning");
    await Throws(() => Task.FromResult(ProfileDocument.Parse(missing.ToJsonString())), "missing hash rejected on import", "ExampleEntry");
    var data = new System.Data.DataTable(); data.Columns.Add("name"); data.Columns.Add("descr");
    for (var n = 0; n < 10000; n++) data.Rows.Add("Object" + n, "Описание " + n);
    var filterWatch = Stopwatch.StartNew(); RecordSearch.Apply(data, "9999"); var filtered = data.DefaultView.Count; filterWatch.Stop();
    Check(filtered == 1, "search across 10000 rows"); Console.WriteLine("10000-row filter elapsed: " + filterWatch.Elapsed);

    foreach (var value in new[] { "[", "]", "*", "%", "'", "C:\\Temp", "[a]%*'" })
    {
        var special = new System.Data.DataTable(); special.Columns.Add("name"); special.Rows.Add(value); special.Rows.Add("other");
        RecordSearch.Apply(special, value); Check(special.DefaultView.Count == 1, "literal search: " + value);
    }
    await OperatorTests.RunAsync(root, Fixture("8.3.27.2342"), Check);
    await CredentialTests.RunAsync(Fixture("8.3.27.2342"), Check);
    PropertyFormTests.Run(root, Check);
    await CounterTests.RunAsync(root, Check);
    if (args.Contains("--admin-integration"))
    {
        var st = new ConnectionSettings { RacPath = "C:\\Program Files\\1cv8\\8.3.27.2342\\bin\\rac.exe", Endpoint = "127.0.0.1:2545" }; var tr = new RacTransport(st); var cap = await CapabilityProvider.DiscoverAsync(tr); var svc = new AdministrationService(tr, cap, st);
        var clusters = await svc.ListAsync(Sections.Clusters, new()); Check(clusters.Count == 1 && clusters[0].Get("port") == "2541", "admin isolated cluster guard"); var ctx = new AdminContext(Cluster: clusters[0].Get("cluster"));
        var prefix = "RasDotNetAdmin_" + Guid.NewGuid().ToString("N")[..8];
        var counter = Sections.ClusterSections.Single(s => s.Mode == "counter"); var limit = Sections.ClusterSections.Single(s => s.Mode == "limit");
        async Task<RacRecord> Create(SectionSpec section, Dictionary<string, string> values)
        { await svc.SaveAsync(section, ctx, null, values); var row = (await svc.ListAsync(section, ctx)).Single(r => r.Get("name") == values["name"]); return await svc.ReadAsync(section, ctx, row); }
        var c = await Create(counter, new() { { "name", prefix + "Counter" }, { "collection-time", "60" }, { "group", "users" }, { "filter-type", "all" }, { "filter", "" }, { "duration", "analyze" }, { "memory", "not-analyze" } });
        try
        {
            Check(c.Get("filter-type") == "all", "runtime counter create and full info");
            var counterFields = PropertySchema.Fields(cap.OptionsFor("counter update").Values, c, "name", "counter");
            Check(counterFields.Single(f=>f.Name=="duration").Value=="analyze"&&counterFields.Single(f=>f.Name=="memory").Value=="not-analyze", "runtime counter flags load as boolean states");
            Check((await svc.ReadCounterValuesAsync(ctx,c)).Count==0,"runtime counter values support an empty isolated cluster");
            await svc.SaveAsync(counter, ctx, c, new Dictionary<string, string> { { "name", c.Get("name") }, { "collection-time", "60" }, { "group", "users" }, { "filter-type", "all" }, { "filter", "" }, { "descr", "Обновлённый счётчик" } });
            Check((await svc.ReadAsync(counter, ctx, c)).Get("descr") == "Обновлённый счётчик", "runtime counter update");
            var l = await Create(limit, new() { { "name", prefix + "Limit" }, { "action", "none" }, { "counter", c.Get("name") }, { "duration", "120" } });
            try { await svc.SaveAsync(limit, ctx, l, new Dictionary<string, string> { { "action", "none" }, { "descr", "Проверка ограничения" } }); Check((await svc.ReadAsync(limit, ctx, l)).Get("descr") == "Проверка ограничения", "runtime limit create update"); }
            finally { await svc.DeleteAsync(limit, ctx, await svc.ReadAsync(limit, ctx, l)); }
            var server = await Create(Sections.Servers, new() { { "name", prefix + "Server" }, { "agent-host", "127.0.0.1" }, { "agent-port", "3540" }, { "port-range", "3560:3591" }, { "using", "normal" } });
            try
            {
                await svc.SaveAsync(Sections.Servers, ctx, server, new Dictionary<string, string> { { "infobases-limit", "12" } }); server = await svc.ReadAsync(Sections.Servers, ctx, server); Check(server.Get("infobases-limit") == "12", "runtime working server create update");
                var ruleCtx = ctx with { Server = server.Get("server") }; await svc.SaveAsync(Sections.Rules, ruleCtx, null, new Dictionary<string, string> { { "position", "0" }, { "object-type", "0" }, { "infobase-name", prefix + "NoBase" }, { "rule-type", "never" } });
                var rule = (await svc.ListAsync(Sections.Rules, ruleCtx)).Single(); rule = await svc.ReadAsync(Sections.Rules, ruleCtx, rule);
                await svc.SaveAsync(Sections.Rules, ruleCtx, rule, new Dictionary<string, string> { { "position", "0" }, { "rule-type", "auto" } }); rule = await svc.ReadAsync(Sections.Rules, ruleCtx, rule); Check(rule.Get("rule-type") == "auto" && rule.Get("infobase-name") == prefix + "NoBase", "runtime assignment rule update preserves scope"); await svc.DeleteAsync(Sections.Rules, ruleCtx, rule);
            }
            finally { await svc.DeleteAsync(Sections.Servers, ctx, await svc.ReadAsync(Sections.Servers, ctx, server)); }
        }
        finally { await svc.DeleteAsync(counter, ctx, await svc.ReadAsync(counter, ctx, c)); }
        Check(!(await svc.ListAsync(counter, ctx)).Any(r => r.Get("name").StartsWith(prefix, StringComparison.Ordinal)), "runtime administration cleanup");
        await svc.SaveAsync(Sections.Profiles, ctx, null, new Dictionary<string, string> { { "name", prefix + "Profile" } });
        try
        {
            var pc = ctx with { Profile = prefix + "Profile" }; var acl = Sections.Acl("directory");
            await svc.SaveAsync(acl, pc, null, new Dictionary<string, string> { { "alias", "test" }, { "descr", "До" }, { "physicalPath", "C:\\Temp" }, { "allowedRead", "yes" }, { "allowedWrite", "no" } });
            var entry = (await svc.ListAsync(acl, pc)).Single(); await svc.SaveAsync(acl, pc, entry, new Dictionary<string, string> { { "descr", "После" } });
            entry = await svc.ReadAsync(acl, pc, entry); Check(entry.Get("descr") == "После" && entry.Get("physicalPath") == "C:\\Temp" && entry.Get("allowedRead") is "1" or "yes" && entry.Get("allowedWrite") is "0" or "no", "runtime ACL edit preserves path and flags");
        }
        finally { var p = (await svc.ListAsync(Sections.Profiles, ctx)).Single(r => r.Get("name") == prefix + "Profile"); await svc.DeleteAsync(Sections.Profiles, ctx, p); }
    }

    if (args.Contains("--integration"))
    {
        var bin = "C:\\Program Files\\1cv8\\8.3.27.2342\\bin";
        var realSettings = new ConnectionSettings { RacPath = Path.Combine(bin, "rac.exe"), RasPath = Path.Combine(bin, "ras.exe"), Endpoint = "127.0.0.1:2545", AgentEndpoint = "127.0.0.1:2540" };
        var real = new RacTransport(realSettings); var cap = await CapabilityProvider.DiscoverAsync(real); cap.Version = "8.3.27.2342";
        var admin = new AdministrationService(real, cap, realSettings); var clusters = await admin.ListAsync(Sections.Clusters, new());
        Check(clusters.Count == 1 && clusters[0].Get("port") == "2541", "isolated cluster guard");
        var ctx = new AdminContext(Cluster: clusters[0].Get("cluster")); var name = "RasDotNet_" + Guid.NewGuid().ToString("N")[..10];
        var log = Path.Combine(root, "artifacts", "integration"); Directory.CreateDirectory(log); var profiles = new ProfileService(admin);
        try
        {
            var oldExport = Path.Combine(root, "tests", "RasConsole.Tests", "Fixtures", "profile-full.json");
            var full = ProfileDocument.Parse(File.ReadAllText(oldExport));
            var plan = await profiles.PlanAsync(ctx, name, false, full);
            try { await profiles.ApplyAsync(plan, null); } catch (Exception ex) { if (ex.InnerException?.Data["ActualJson"] is string actual) await File.WriteAllTextAsync(Path.Combine(log, "mismatch-actual.json"), actual); await File.WriteAllTextAsync(Path.Combine(log, "mismatch-expected.json"), full.ToJsonString()); throw; }
            Check(JsonNode.DeepEquals(full, await profiles.ExportAsync(ctx, name)), "runtime create and six ACL roundtrip including full-mode lists and Cyrillic");
            var savedProfilePath = Path.Combine(log, name + "-export.json");
            await ProfileDocument.SaveAsync(await profiles.ExportAsync(ctx, name), savedProfilePath, true);
            var savedProfile = ProfileDocument.Parse(await File.ReadAllTextAsync(savedProfilePath));
            Check(JsonNode.DeepEquals(full, savedProfile), "runtime saved JSON file preserves the complete profile");
            var current = (await admin.ListAsync(Sections.Profiles, ctx)).Single(x => x.Get("name") == name);
            await admin.SaveAsync(Sections.Profiles, ctx, current, new Dictionary<string, string> { { "descr", "Изменение из редактора" } });
            await Throws(() => admin.SaveAsync(Sections.Profiles, ctx, current, new Dictionary<string, string> { { "descr", "stale" } }), "runtime editor conflict rejected");
            var changed = (JsonObject)full.DeepClone(); ProfileDocument.Profile(changed)["descr"] = "Обновлено: \"кавычки\"\n\nСледующая строка";
            ((JsonArray)ProfileDocument.Acl(changed, "directory")["items"]!).Clear(); ProfileDocument.Acl(changed, "directory")["access"] = "list";
            ProfileDocument.Acl(changed, "module")["items"]![0]!["hash"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAA=";
            plan = await profiles.PlanAsync(ctx, name, true, changed); await profiles.ApplyAsync(plan, Path.Combine(log, Guid.NewGuid() + "-backup.json"));
            Check(JsonNode.DeepEquals(changed, await profiles.ExportAsync(ctx, name)), "runtime update clears list and changes module SHA1");
            plan = await profiles.PlanAsync(ctx, name, true, changed); Check(plan.NoChanges, "runtime idempotent plan"); await profiles.ApplyAsync(plan, null);
            plan = await profiles.PlanAsync(ctx, name, true, full); await admin.ExecuteAsync("profile update", ctx, new Dictionary<string, string> { { "name", name }, { "descr", "Foreign" } });
            await Throws(() => profiles.ApplyAsync(plan, Path.Combine(log, "not-written.json")), "runtime stale import rejected", "после проверки");
            var faulty = new FaultTransport(real); var faultAdmin = new AdministrationService(faulty, cap, realSettings); var faultService = new ProfileService(faultAdmin);
            var before = await profiles.ExportAsync(ctx, name); plan = await faultService.PlanAsync(ctx, name, true, full); faulty.FailAfterAcl = 2;
            await Throws(() => faultService.ApplyAsync(plan, Path.Combine(log, Guid.NewGuid() + "-rollback.json")), "runtime partial write reports rollback", "восстановлено");
            Check(JsonNode.DeepEquals(before, await profiles.ExportAsync(ctx, name)), "runtime rollback restored exact JSON state");
            plan = await faultService.PlanAsync(ctx, name, true, full); faulty.FailAfterProfile = true;
            await Throws(() => faultService.ApplyAsync(plan, Path.Combine(log, Guid.NewGuid() + "-scalar-rollback.json")), "runtime scalar write reports rollback", "восстановлено");
            Check(JsonNode.DeepEquals(before, await profiles.ExportAsync(ctx, name)), "runtime scalar flags and ACL rollback");
            plan = await profiles.PlanAsync(ctx, name, true, savedProfile);
            await profiles.ApplyAsync(plan, Path.Combine(log, name + "-before-restore.json"));
            Check(JsonNode.DeepEquals(savedProfile, await profiles.ExportAsync(ctx, name)), "runtime existing profile restored from the exported JSON file");
            var watch = Stopwatch.StartNew(); plan = await profiles.PlanAsync(ctx, name, true, large); await profiles.ApplyAsync(plan, Path.Combine(log, Guid.NewGuid() + "-601-backup.json")); watch.Stop();
            var exported = await profiles.ExportAsync(ctx, name); Check(JsonNode.DeepEquals(large, exported), "runtime 601 ACL imported and exported without truncation");
            await ProfileDocument.SaveAsync(exported, Path.Combine(log, "profile-601.json"), true); Console.WriteLine("601 import elapsed: " + watch.Elapsed);
            var restoredName = name + "_FromFile";
            try
            {
                var fromFile = ProfileDocument.Parse(await File.ReadAllTextAsync(Path.Combine(log, "profile-601.json")));
                var createFromFile = await profiles.PlanAsync(ctx, restoredName, false, fromFile);
                await profiles.ApplyAsync(createFromFile, null);
                Check(JsonNode.DeepEquals(fromFile, await profiles.ExportAsync(ctx, restoredName)), "runtime new profile restored from saved JSON with 601 ACL entries");
            }
            finally
            {
                var restored = (await admin.ListAsync(Sections.Profiles, ctx)).FirstOrDefault(r => r.Get("name") == restoredName);
                if (restored is not null) await admin.DeleteAsync(Sections.Profiles, ctx, restored);
            }
            foreach (var older in new[] { "8.3.24.1586", "8.3.25.1633" })
            {
                var oldSettings = realSettings.Clone(); oldSettings.RacPath = Path.Combine("C:\\Program Files\\1cv8", older, "bin", "rac.exe");
                var oldTransport = new RacTransport(oldSettings); var oldCap = await CapabilityProvider.DiscoverAsync(oldTransport); var oldAdmin = new AdministrationService(oldTransport, oldCap, oldSettings);
                Check((await oldAdmin.ListAsync(Sections.Clusters, new())).Count == 1, "runtime older RAC " + older + " to 8.3.27 RAS");
            }
            using var host = new RasHost(); var local = realSettings.Clone(); local.Endpoint = "127.0.0.1:2546"; await host.StartAsync(local); Check(host.Running, "local RAS owned process started"); host.Stop(); Check(!host.Running, "only owned RAS stopped");
        }
        finally
        {
            var found = (await admin.ListAsync(Sections.Profiles, ctx)).FirstOrDefault(r => r.Get("name") == name);
            if (found is not null) await admin.DeleteAsync(Sections.Profiles, ctx, found);
        }
    }
    Directory.CreateDirectory(Path.Combine(root, "artifacts", "test-results"));
    var windowsSettings = settings.Clone(); windowsSettings.UseWindowsAuthentication = true; windowsSettings.RacPath = "missing-rac.exe";
    windowsSettings.Validate(); Check(true, "Windows mode validates without a RAC executable");
    var remoteRas = settings.Clone(); remoteRas.AgentEndpoint = "unfinished-agent-draft"; remoteRas.Validate();
    Check(remoteRas.AgentEndpoint == "unfinished-agent-draft", "remote RAS ignores an inactive local agent address draft");
    remoteRas.LaunchLocalRas = true;
    await Throws(() => Task.Run(remoteRas.Validate), "local RAS validates its agent address", "сервер:порт");
    windowsSettings.AgentEndpoint = "unfinished-agent-draft";
    await Throws(() => Task.Run(windowsSettings.Validate), "COM validates its agent address", "сервер:порт");
    windowsSettings.AgentEndpoint = "localhost:1540";
    Check(JsonSerializer.Deserialize<ConnectionSettings>(JsonSerializer.Serialize(windowsSettings))!.UseWindowsAuthentication, "Windows mode survives settings serialization");
    var comCaps = RasConsole.Core.Com.ComCommandCatalog.Capabilities("8.3.27.2342", false);
    Check(!comCaps.Supports("profile list") && !comCaps.Supports("counter update") && !comCaps.Supports("server update"), "COM does not advertise unavailable operations");
    var comRecord = new RacRecord { ["cluster"] = "com:cluster:123", ["name"] = "Имя \"с кавычками\"", ["descr"] = "Начало\n\nname : это описание\nКонец" };
    Check(RacOutput.Parse(RasConsole.Core.Com.ComRecordWire.Encode([comRecord])).Single().SameAs(comRecord), "COM records preserve identifiers, Cyrillic and multiline descriptions");
    var sink = new ComOptionsCapture(); var windowsService = new AdministrationService(sink, comCaps, windowsSettings);
    await windowsService.ExecuteAsync("server list", new AdminContext(Cluster: "test"));
    Check(!sink.Options.Keys.Any(k => k.Contains("user", StringComparison.Ordinal) || k.Contains("pwd", StringComparison.Ordinal) || k.Contains("key", StringComparison.Ordinal)), "Windows mode does not forward saved 1C credentials");
    Check(comCaps.Supports("infobase info")&&comCaps.OptionsFor("infobase info").ContainsKey("infobase-pwd"),"COM exposes explicit per-base detail authentication");
    var baseWindows=new AdministrationService(sink,comCaps,windowsSettings){InfobaseAuthentication=c=>c.Infobase=="base-id"?new RasConsole.Core.Operations.InfobaseAuthentication{UserName="BaseAdmin",Password="base-secret"}:null};
    await baseWindows.ExecuteAsync("infobase info",new AdminContext(Cluster:"cluster-id",Infobase:"base-id"));
    Check(sink.Options.GetValueOrDefault("infobase-user")=="BaseAdmin"&&sink.Options.GetValueOrDefault("infobase-pwd")=="base-secret"&&!sink.Options.ContainsKey("cluster-pwd")&&!sink.Options.ContainsKey("agent-pwd"),"COM base details use only explicitly scoped base credentials");
    if (args.Contains("--com-integration")) await ComIntegrationTests.RunAsync(root);
    await File.WriteAllTextAsync(Path.Combine(root, "artifacts", "test-results", args.Contains("--integration") ? "integration.json" : args.Contains("--admin-integration") ? "admin.json" : "unit.json"), JsonSerializer.Serialize(new { passed.Count, Checks = passed }, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"PASS {passed.Count} checks");

}
catch (Exception ex) { Console.Error.WriteLine(ex.ToString()); Environment.ExitCode = 1; }

sealed class ChecksumOutput(string field) : IRacTransport
{
    public Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null,
        CancellationToken cancellationToken = default)
    {
        if (command.SequenceEqual(new[] { "profile", "list" })) return Task.FromResult("name  : Example\n");
        if (command.Contains("module")) return Task.FromResult("name  : ExampleEntry\ndescr : Sample\n" + field);
        return Task.FromResult("");
    }
}

sealed class ComOptionsCapture : IRacTransport
{
    public Dictionary<string, string> Options { get; private set; } = new();
    public Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default)
    { Options = options is null ? new() : new(options); return Task.FromResult(""); }
}

sealed class FaultTransport(IRacTransport inner) : IRacTransport
{
    public int FailAfterAcl { get; set; }
    public bool FailAfterProfile { get; set; }
    public async Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default)
    {
        var result = await inner.ExecuteAsync(command, options, cancellationToken);
        if (command.Count > 3 && command[0] == "profile" && command[1] == "acl" && command[^1] == "update" && FailAfterAcl > 0 && --FailAfterAcl == 0)
            throw new RacException("Simulated lost reply after actual ACL write", outcomeUnknown: true);
        if (command.SequenceEqual(new[] { "profile", "update" }) && options?.Count > 2 && FailAfterProfile)
        { FailAfterProfile = false; throw new RacException("Simulated lost reply after actual scalar write", outcomeUnknown: true); }
        return result;
    }
}




