using RasConsole.Core.Models;
using RasConsole.Core.Platform;

internal static class PropertyFormTests
{
    internal static void Run(string root, Action<bool, string> check)
    {
        var slash = PropertySchema.Fields([new("kill-by-memory-with-dump", "<yes/no>", "")], new RacRecord { ["kill-by-memory-with-dump"] = "no" }, "cluster").Single(); check(slash.Boolean && slash.Value == "no", "vendor slash boolean syntax remains a checkbox");
        foreach (var (syntax, yes, no) in new[] { ("<analyze|not-analyze>", "analyze", "not-analyze"), ("<not-analyze | analyze>", "analyze", "not-analyze"), ("<analyze/not-analyze>", "analyze", "not-analyze"), ("<deny|allow>", "allow", "deny"), ("0|1", "1", "0"), ("<enabled|disabled>", "enabled", "disabled"), ("<cache|no-cache>", "cache", "no-cache"), ("<all|none>", "all", "none") })
        {
            var field = PropertySchema.Fields([new("option", syntax, "")], new RacRecord { ["option"] = no }, "name").Single();
            check(field.Boolean && field.Yes == yes && field.No == no && field.Value == no && field.Read(false, null) is null, "binary vocabulary loads its own false token without a write: " + syntax);
            field.Change(field.Yes); check(field.Read(false, null) == yes, "checking sends the original positive token: " + syntax);
            field.Load(new RacRecord { ["option"] = yes }); field.Change(field.No); check(field.Read(false, null) == no, "unchecking sends the original negative token: " + syntax);
            field.Load(new RacRecord()); check(field.Value is null && field.Read(false, null) is null, "missing binary state stays unknown and is omitted: " + syntax);
            field.Load(new RacRecord { ["option"] = "future-state" }); check(field.Value is null && field.Read(false, null) is null, "unrecognized binary output never becomes false: " + syntax);
        }
        foreach (var syntax in new[] { "users|data-separation", "performance|memory", "main|normal", "list|full", "<number|current-call>", "yes|no|auto", "yes|yes" })
            check(!new PropertyField(new("mode", syntax, ""), "name", "counter").Boolean, "modes and open-ended values are not mistaken for boolean: " + syntax);
        foreach (var version in new[] { "8.3.24.1586", "8.3.25.1633", "8.3.27.2342" })
        {
            var caps = new PlatformCapabilities(); CapabilityProvider.ParseHelp(caps, "counter", File.ReadAllText(Path.Combine(root, "tests", "Fixtures", "rac-help", version, "counter.txt")));
            var counterFields = PropertySchema.Fields(caps.OptionsFor("counter update").Values, new RacRecord(), "name", "counter");
            check(counterFields.Count(f => f.Boolean && f.Yes == "analyze" && f.No == "not-analyze" && f.Group == "Показатели") == 11, version + " all counter analysis switches are booleans");
            check(counterFields.Single(f => f.Name == "group").Spec.Choices.Length == 2 && !counterFields.Single(f => f.Name == "group").Boolean, version + " grouping stays a two-mode choice");
        }
        var status = new InfobaseStatus(); check(status.SessionsDenied is null && status.ScheduledJobsDenied is null, "unread infobase states remain unknown"); status.Load(new RacRecord { ["sessions-deny"] = "on", ["scheduled-jobs-deny"] = "off" }); check(status.SessionsDenied == true && status.ScheduledJobsDenied == false, "infobase states interpret both restriction values independently"); status.Unavailable(); check(status.SessionsDenied is null && status.ScheduledJobsDenied is null, "read failure never presents a restriction as disabled");
        var original = new RacRecord { ["name"] = "Profile", ["descr"] = "Описание", ["config"] = "1", ["crypto"] = "0" };
        foreach (var (jobs, sessions, expected) in new[] { ("off", "off", InfobaseRestrictionState.Free), ("on", "off", InfobaseRestrictionState.Jobs), ("off", "on", InfobaseRestrictionState.Sessions), ("on", "on", InfobaseRestrictionState.All), ("on", "", InfobaseRestrictionState.Unknown), ("", "off", InfobaseRestrictionState.Unknown) })
        {
            status.Load(new RacRecord { ["scheduled-jobs-deny"] = jobs, ["sessions-deny"] = sessions });
            check(status.State == expected && status.RestrictionToolTip.StartsWith(status.Icon.Summary, StringComparison.Ordinal), "combined restriction icon preserves state and unknown: " + expected);
        }
        OptionSpec[] specs = [new("name", "<name>", "required"), new("descr", "<descr>", ""), new("config", "yes|no", ""), new("crypto", "yes|no", ""), new("right-extension", "yes|no", ""), new("pwd", "<pwd>", "")];
        var fields = PropertySchema.Fields(specs, original, "name");
        Dictionary<string,string> Values() => fields.Select(f => (f.Name, Value: f.Read(false, null))).Where(p => p.Value is not null).ToDictionary(p => p.Name, p => p.Value!);
        check(Values().Count == 1 && Values()["name"] == "Profile", "property save omits unchanged optional fields and untouched password");
        fields.Single(f => f.Name == "descr").Change(""); fields.Single(f => f.Name == "config").Change("no");
        check(Values()["descr"] == "" && Values()["config"] == "no" && !Values().ContainsKey("crypto"), "cleared text and true to false are explicit changes");
        check(fields.Single(f => f.Name == "right-extension").Value is null && !Values().ContainsKey("right-extension"), "missing boolean remains unknown and is not written as false");
        fields.Single(f => f.Name == "right-extension").Change("no"); check(Values()["right-extension"] == "no", "explicit false for an unknown boolean is preserved");
        fields.Single(f => f.Name == "pwd").Change(""); check(Values().ContainsKey("pwd"), "explicit password clear differs from untouched empty input");
        foreach (var field in fields) field.Load(original);
        check(Values().Count == 1, "rereading properties resets the change baseline");
        var created = PropertySchema.Fields(specs, null, "name"); check(created.Single(f => f.Name == "config").Value is null, "new optional boolean inherits the platform default until specified");
        var unknown = PropertySchema.Fields([new("future-option", "<value>", "")], original, "name", "profile").Single(); check(unknown.Group == "Дополнительно", "new platform fields remain available in additional properties");
        var port = PropertySchema.Fields([new("port", "<port>", "")], new RacRecord { ["port"] = "1541" }, "id").Single(); port.Change("70000"); bool rejected = false; try { port.Read(false, null); } catch (ArgumentException) { rejected = true; } check(rejected, "compact editor validates port bounds");
    }
}
