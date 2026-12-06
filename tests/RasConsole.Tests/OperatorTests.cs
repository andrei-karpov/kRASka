using System.Data;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Platform;
using RasConsole.Core.Rac;

internal static class OperatorTests
{
    public static async Task RunAsync(string root, PlatformCapabilities caps, Action<bool, string> check)
    {
        var output = Path.Combine(root, "artifacts", "test-results", "operator"); Directory.CreateDirectory(output);
        RacRecord[] rows = [new() { ["name"] = "=SUM(A1)\nКириллица;\" 😀", ["session-id"] = "10", ["started-at"] = "2026-12-01T10:00:00" }, new() { ["name"] = "beta", ["session-id"] = "2", ["started-at"] = "2026-11-01T10:00:00" }];
        check(RecordTypes.ColumnType("session-id", rows) == typeof(decimal) && RecordTypes.ColumnType("started-at", rows) == typeof(DateTime) && RecordTypes.ColumnType("name", rows) == typeof(string), "table types distinguish numbers dates and names");
        var table = new DataTable(); table.Columns.Add("session-id", typeof(decimal)); foreach (var row in rows) table.Rows.Add(RecordTypes.Value(row.Get("session-id"), typeof(decimal))); table.DefaultView.Sort = "[session-id] ASC";
        check((decimal)table.DefaultView[0][0] == 2, "numeric table sorting orders 2 before 10");
        RecordSearch.Apply(table, "2", ["session-id"]); check(table.DefaultView.Count == 1, "literal search supports typed columns");
        var session = new RacRecord { ["session"] = "s1", ["started-at"] = "2026-01-01", ["hibernate"] = "yes", ["hibernate-duration"] = "7200", ["app-id"] = "Designer", ["user-name"] = "Тест", ["infobase"] = "base1", ["call-duration-total"] = "999999" };
        check(new SessionCriteria().Matches(session), "session browsing does not hide Designer by default");
        check(!new SessionCriteria(State: "long").Matches(session) && !new SessionCriteria(MinCurrentCallSeconds: 30).Matches(session), "cumulative duration never qualifies as a long current call");
        session["call-duration-current"] = "30";
        check(new SessionCriteria(Base: "Зарплата", State: "sleeping", MinSleepMinutes: 90, MinCurrentCallSeconds: 30).Matches(session, "Зарплата"), "session filters combine names state and thresholds");
        check(!new SessionCriteria(ExcludedApps: "Designer,BackgroundJob").Matches(session) && !new SessionCriteria(ExcludedBases: "Зарплата").Matches(session, "Зарплата"), "cleanup exclusions are exact and include base names");
        var fields = new[] { "name", "session-id", "started-at" };
        foreach (var ext in new[] { "csv", "json", "jsonl", "xlsx" }) await RecordExport.SaveAsync(Path.Combine(output, "records." + ext), rows, fields);
        var csv = await File.ReadAllBytesAsync(Path.Combine(output, "records.csv")); var text = System.Text.Encoding.UTF8.GetString(csv);
        check(csv.Take(3).SequenceEqual(new byte[] { 239, 187, 191 }) && text.Contains("\"'=SUM(A1)", StringComparison.Ordinal) && text.Contains("\"\"", StringComparison.Ordinal), "CSV uses BOM quotes and guards spreadsheet formulas");
        check(JsonSerializer.Deserialize<RacRecord[]>(await File.ReadAllTextAsync(Path.Combine(output, "records.json")))![0].SameAs(rows[0]), "JSON table export preserves raw strings and Unicode");
        check((await File.ReadAllLinesAsync(Path.Combine(output, "records.jsonl"))).All(line => JsonSerializer.Deserialize<RacRecord>(line) is not null), "JSONL contains one complete record per line");
        using (var zip = ZipFile.OpenRead(Path.Combine(output, "records.xlsx")))
        {
            foreach (var entry in zip.Entries) using (var stream = entry.Open()) _ = XDocument.Load(stream);
            using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(); var xml = XDocument.Load(sheet); XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            check(xml.Descendants(ns + "f").Count() == 0 && xml.Descendants(ns + "c").Any(c => (string?)c.Attribute("r") == "B2" && c.Element(ns + "v")?.Value == "10") && xml.ToString().Contains("😀", StringComparison.Ordinal), "XLSX exports numeric cells and Unicode text without formulas");
            using var rel = zip.GetEntry("xl/_rels/workbook.xml.rels")!.Open(); check(XDocument.Load(rel).Descendants().Any(e => ((string?)e.Attribute("Type"))?.EndsWith("/worksheet", StringComparison.Ordinal) == true), "XLSX worksheet relationship is valid");
        }
        var settings = new ConnectionSettings { RacPath = "C:\\Platform\\rac.exe", Endpoint = "localhost:1545", AgentPassword = "long secret", ClusterPassword = "other-secret" };
        var executable = settings.Clone(); executable.RacPath = Environment.ProcessPath!;
        using (var cancellation = new CancellationTokenSource(300))
        {
            try { await new RacTransport(executable).ExecuteAsync(["--hold"], cancellationToken: cancellation.Token); throw new Exception("Expected cancellation"); }
            catch (RacException ex) { check(ex.OutcomeUnknown, "cancelling a started mutation reports an unknown outcome rather than a safe retry"); }
        }
        check(CommandTools.Expand("${base}/literal", new Dictionary<string, string> { ["base"] = "Зарплата" }) == "Зарплата/literal", "variables expand without shell interpretation");
        var preview = CommandTools.Preview(settings, ["profile", "update"], new Dictionary<string, string> { ["name"] = "O'Brien;$(whoami)", ["pwd"] = "new password" });
        check(preview.Contains("O''Brien;$(whoami)", StringComparison.Ordinal) && !preview.Contains("new password", StringComparison.Ordinal), "command preview quotes literals and masks new secrets");
        var journal = new OperationJournal(); journal.Changed += () => throw new Exception("broken observer");
        var sink = new TestTransport((_, _) => Task.FromResult("private output")); var logged = new JournalTransport(sink, settings, journal);
        await logged.ExecuteAsync(["profile", "update"], new Dictionary<string, string> { ["pwd"] = "new password" });
        check(journal.Snapshot().Count == 1 && !JsonSerializer.Serialize(journal.Snapshot()).Contains("new password", StringComparison.Ordinal), "journal masks secrets and observer failure cannot alter successful write");
        sink.Handler = (_, _) => throw new RacException("long secret and new password", outcomeUnknown: true);
        try { await logged.ExecuteAsync(["profile", "update"], new Dictionary<string, string> { ["pwd"] = "new password" }); } catch (RacException) { }
        check(journal.Snapshot()[0].Outcome == "Неопределённо" && !journal.Snapshot()[0].Details.Contains("secret", StringComparison.Ordinal) && !journal.Snapshot()[0].Details.Contains("password", StringComparison.Ordinal), "unknown command outcome is journaled with redacted errors");
        for (var i = 0; i < 1002; i++) await journal.AppendAsync(new(DateTimeOffset.Now, "local", "read", "ok", 0, "", "")); check(journal.Snapshot().Count == 1000, "journal memory is bounded to 1000 entries");
        sink.Handler = (_, _) => Task.FromResult("ok"); sink.Calls = 0; var cached = new ReadCacheTransport(sink, TimeSpan.FromMinutes(1));
        await cached.ExecuteAsync(["session", "list"]); await cached.ExecuteAsync(["session", "list"]); check(sink.Calls == 1, "read cache reuses only read results");
        cached.Invalidate(); await cached.ExecuteAsync(["session", "list"]); await cached.ExecuteAsync(["session", "terminate"]); await cached.ExecuteAsync(["session", "list"]); check(sink.Calls == 4, "explicit refresh and writes invalidate cached reads");
        var prefs = new OperatorPreferences { Connections = [new() { Name = "test", Settings = settings }] }; await prefs.SaveAsync(Path.Combine(output, "workspace.json"));
        check(!File.ReadAllText(Path.Combine(output, "workspace.json")).Contains("secret", StringComparison.Ordinal) && OperatorPreferences.Load(Path.Combine(output, "workspace.json")).Connections[0].Name == "test", "saved connections round trip without passwords");
        var other = settings.Clone(); other.ClusterUser = "another"; check(OperatorPreferences.ConnectionKey(settings) != OperatorPreferences.ConnectionKey(other), "connection keys isolate authentication contexts");
        if (OperatingSystem.IsWindows()) check(InstalledRasService.IsRasConfiguration("BINARY_PATH_NAME : \"C:\\Program Files\\1cv8\\ras.exe\" cluster --port=1545") && !InstalledRasService.IsRasConfiguration("C:\\1cv8\\ragent.exe -agent") && !InstalledRasService.IsRasConfiguration("C:\\1cv8\\myras.exe"), "service controls accept a RAS executable and reject other services");
        if (OperatingSystem.IsWindows()) check(!InstalledRasService.IsRasConfiguration("BINARY_PATH_NAME : C:\\other.exe --file C:\\ras.exe\nDISPLAY_NAME : C:\\ras.exe"), "service validation checks the actual executable rather than an argument or label");
        var release = "{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v1.7.0\",\"html_url\":\"https://github.com/andrei-karpov/ras-console/releases/tag/v1.7.0\",\"assets\":[{\"name\":\"RasConsole-1.7.0-win-x64-net8-no-dotnet.zip\",\"browser_download_url\":\"https://github.com/andrei-karpov/ras-console/releases/download/v1.7.0/RasConsole.zip\"}]}";
        if (OperatingSystem.IsLinux()) release = release.Replace("win-x64-net8-no-dotnet.zip", "linux-x64-net8-no-dotnet.tar.gz", StringComparison.Ordinal);
        check(ReleaseUpdates.Parse(release, new(1, 6, 0))?.Download is not null && ReleaseUpdates.Parse(release, new(1, 8, 0)) is null && ReleaseUpdates.Parse(release.Replace("\"prerelease\":false", "\"prerelease\":true", StringComparison.Ordinal), new(1, 0)) is null, "update discovery selects newer stable .NET8 portable assets only");
        check(ReleaseUpdates.Parse(release.Replace("RasConsole-", "kRASka-", StringComparison.Ordinal), new(1, 6, 0))?.FileName?.StartsWith("kRASka-", StringComparison.Ordinal) == true, "update discovery accepts kRASka asset names");
        var sessionSection = Sections.ClusterSections.Single(s => s.Mode == "session"); var s2 = new RacRecord(session) { ["session"] = "s2" }; var s3 = new RacRecord(session) { ["session"] = "s3" };
        sink.Calls = 0; var deletes = 0;
        sink.Handler = (args, _) => args.Last() == "list" ? Task.FromResult(RasConsole.Core.Com.ComRecordWire.Encode([new RacRecord(session) { ["hibernate"] = "no" }, s2, s3])) : ++deletes == 1 ? Task.FromResult("") : throw new RacException("lost reply", outcomeUnknown: true);
        var service = new AdministrationService(new ReadCacheTransport(sink), caps, settings); var ctx = new AdminContext(Cluster: "cluster");
        var dry = await BatchOperations.DeleteAsync(service, sessionSection, ctx, [session, s2], true); check(sink.Calls == 0 && dry.All(r => r.Outcome == "Проверка"), "Dry-Run executes no server writes");
        var guarded = await BatchOperations.DeleteAsync(service, sessionSection, ctx, [session], guard: SessionCriteria.Sleeping); check(guarded[0].Outcome == "Пропущено" && deletes == 0, "cleanup rechecks current state and skips a woken session");
        var batch = await BatchOperations.DeleteAsync(service, sessionSection, ctx, [session, s2, s3]); check(batch.Select(r => r.Outcome).SequenceEqual(new[] { "Успешно", "Неопределённо", "Пропущено" }) && deletes == 2, "batch reports partial results and stops after an unknown write outcome");
        IReadOnlyDictionary<string, string>? written = null; sink.Handler = (args, values) => { if (args.Last() == "create") written = values; return Task.FromResult(""); };
        var physical = new Dictionary<string, string> { ["name"] = "new", ["dbms"] = "PostgreSQL", ["db-server"] = "localhost", ["db-name"] = "test" };
        await service.CreatePhysicalInfobaseAsync(ctx, physical); check(written?.GetValueOrDefault("create-database") == RacTransport.Flag, "physical creation uses the explicit create-database flag");
        physical["create-database"] = RacTransport.Flag; await service.SaveAsync(Sections.Infobases, ctx, null, physical); check(written?.ContainsKey("create-database") == false, "ordinary infobase registration never creates a physical database");
        check(!service.PreviewSave(Sections.Infobases, ctx, null, physical).Contains("create-database", StringComparison.Ordinal), "registration command preview uses the same physical-creation exclusion as saving");
    }
    private sealed class TestTransport(Func<IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, Task<string>> handler) : IRacTransport
    {
        public int Calls { get; set; }
        public Func<IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, Task<string>> Handler { get; set; } = handler;
        public Task<string> ExecuteAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? options = null, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Calls++; return Handler(command, options); }
    }
}

