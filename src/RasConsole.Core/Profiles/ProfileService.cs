using System.Text.Json.Nodes;
using RasConsole.Core.Models;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Profiles;

public sealed record ProfileChange(string Kind, string Key, JsonObject? Before, JsonObject? After);
public sealed record ImportPlan(AdminContext Context, string Name, bool Update, JsonObject Desired, JsonObject? Before, IReadOnlyList<ProfileChange> Changes)
{
    public bool NoChanges => Update && JsonNode.DeepEquals(Before, Desired);
    public string Summary => string.Join(Environment.NewLine, new[] { (Update ? "Обновить" : "Создать") + " профиль «" + Name + "»" }.Concat(ProfileDocument.Kinds.Select(k =>
        $"{Sections.Acl(k).Title}: добавить {Changes.Count(x => x.Kind == k && x.Before is null)}, изменить {Changes.Count(x => x.Kind == k && x.Before is not null && x.After is not null)}, удалить {Changes.Count(x => x.Kind == k && x.After is null)}")))
        + Environment.NewLine + Environment.NewLine + (NoChanges ? "Профиль уже соответствует JSON. Изменений нет." : "JSON задаёт полное состояние профиля: отсутствующие записи удаляются, пустой items очищает список. Перед обновлением сохраните копию.")
        + (ProfileDocument.HashNotice(Desired) is { Length: > 0 } note ? Environment.NewLine + Environment.NewLine + note : "");
}
public sealed class ProfileService(AdministrationService admin)
{
    private async Task<JsonObject?> ReadOnceAsync(AdminContext context, string name, CancellationToken token)
    {
        // Сравнение перед импортом и двойное чтение экспорта требуют свежего состояния.
        if (admin.Transport is Operations.ReadCacheTransport cache) cache.Invalidate();
        var record = (await admin.ListAsync(Sections.Profiles, context, token)).FirstOrDefault(x => x.Get("name") == name);
        if (record is null) return null;
        var profile = new JsonObject { ["descr"] = record.Get("descr") };
        foreach (var field in ProfileDocument.Booleans) profile[field] = record.Get(field == "full-privileged-mode" ? "priv" : field) is "yes" or "1";
        foreach (var field in ProfileDocument.Lists) profile[field] = new JsonArray(record.Get(field).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).Select(x => JsonValue.Create(x)).Cast<JsonNode>().ToArray());
        var acl = new JsonObject(); var aclContext = context with { Profile = name };
        var sections = await Task.WhenAll(ProfileDocument.Kinds.Select(async kind =>
        {
            var items = new JsonArray(); var section = Sections.Acl(kind);
            if (admin.Capabilities.Supports(section.ListCommand))
                foreach (var row in await admin.ListAsync(section, aclContext, token))
                {
                    var item = new JsonObject();
                    foreach (var field in ProfileDocument.Fields(kind))
                    {
                        if (field is "allowedRead" or "allowedWrite") item[field] = row.Get(field) is "yes" or "1";
                        else if (field == "port") item[field] = int.Parse(row.Get(field), System.Globalization.CultureInfo.InvariantCulture);
                        else if (field == "hash" && !row.ContainsKey(field)) continue;
                        else item[field] = row.Get(field);
                    }
                    items.Add(item);
                }
            return (kind, value: new JsonObject { ["access"] = record.Get(kind) == "full" ? "full" : "list", ["items"] = items });
        }));
        foreach (var section in sections) acl[section.kind] = section.value;
        profile["acl"] = acl;
        return ProfileDocument.FromServer(profile);
    }
    public async Task<JsonObject> ExportAsync(AdminContext context, string name, CancellationToken token = default)
    {
        var first = await ReadOnceAsync(context, name, token) ?? throw new InvalidOperationException("Профиль не найден. Обновите список.");
        var second = await ReadOnceAsync(context, name, token);
        if (!JsonNode.DeepEquals(first, second)) throw new InvalidOperationException("Профиль изменился во время чтения. Повторите операцию.");
        return first;
    }
    public async Task<ImportPlan> PlanAsync(AdminContext context, string name, bool update, JsonObject document, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim() != name || name.IndexOfAny(['\r', '\n', '\0']) >= 0) throw new ArgumentException("Укажите имя профиля без крайних пробелов и перевода строки.");
        var desired = ProfileDocument.Parse(document.ToJsonString());
        CheckCapabilities(desired);
        var found = await ReadOnceAsync(context, name, token);
        if (update && found is null) throw new InvalidOperationException("Профиль не найден. Выберите создание или другое имя.");
        if (!update && found is not null) throw new InvalidOperationException("Профиль уже существует. Выберите обновление или другое имя.");
        var before = update ? await ExportAsync(context, name, token) : null;
        var changes = new List<ProfileChange>();
        foreach (var kind in ProfileDocument.Kinds)
        {
            var old = before is null ? new Dictionary<string, JsonObject>() : ProfileDocument.Index(before, kind); var next = ProfileDocument.Index(desired, kind);
            foreach (var (key, item) in next)
                if (!old.TryGetValue(key, out var prior) || !JsonNode.DeepEquals(prior, item)) changes.Add(new(kind, key, prior, item));
            foreach (var (key, item) in old) if (!next.ContainsKey(key)) changes.Add(new(kind, key, item, null));
        }
        return new(context, name, update, desired, before, changes);
    }
    private void CheckCapabilities(JsonObject desired)
    {
        var options = admin.Capabilities.OptionsFor("profile update");
        foreach (var field in ProfileDocument.Profile(desired))
        {
            if (field.Key == "acl") continue;
            var key = field.Key == "full-privileged-mode" && !options.ContainsKey(field.Key) ? "priv" : field.Key;
            if (!options.ContainsKey(key) && ProfileDocument.Scalar(field.Value) is not "" and not "no") throw new NotSupportedException("RAC не поддерживает поле профиля «" + field.Key + "». Данные не будут отброшены: выберите другую платформу.");
        }
        foreach (var kind in ProfileDocument.Kinds)
            if (!admin.Capabilities.Supports(Sections.Acl(kind).CreateCommand!) && (((JsonArray)ProfileDocument.Acl(desired, kind)["items"]!).Count > 0 || ProfileDocument.Acl(desired, kind)["access"]!.GetValue<string>() == "full"))
                throw new NotSupportedException("RAC не поддерживает ACL «" + kind + "». Выберите другую версию.");
    }
    private Dictionary<string, string> ScalarFields(JsonObject document)
    {
        var supported = admin.Capabilities.OptionsFor("profile update"); var result = new Dictionary<string, string>();
        foreach (var field in ProfileDocument.Profile(document))
        {
            if (field.Key == "acl") continue;
            var key = field.Key == "full-privileged-mode" && !supported.ContainsKey(field.Key) ? "priv" : field.Key;
            if (supported.ContainsKey(key)) result[key] = ProfileDocument.Scalar(field.Value);
        }
        return result;
    }
    public async Task<string> ApplyAsync(ImportPlan plan, string? backupPath, string? sourcePath = null, IProgress<string>? progress = null, CancellationToken token = default)
    {
        var before = await ReadOnceAsync(plan.Context, plan.Name, token);
        if (!JsonNode.DeepEquals(before, plan.Before)) throw new InvalidOperationException("Профиль изменился после проверки. Проверьте изменения заново.");
        if (plan.NoChanges) return "Профиль уже соответствует JSON. Изменений нет.";
        if (plan.Update)
        {
            if (string.IsNullOrWhiteSpace(backupPath)) throw new ArgumentException("Выберите файл резервной копии.");
            if (sourcePath is not null && string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(backupPath), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Файл копии должен отличаться от исходного JSON.");
            await ProfileDocument.SaveAsync(plan.Before!, backupPath, false, token);
            if (!JsonNode.DeepEquals(await ExportAsync(plan.Context, plan.Name, token), plan.Before)) throw new InvalidOperationException("Профиль изменился во время сохранения копии. Проверьте изменения заново.");
        }
        var journal = new List<ProfileChange>(); JsonObject? baseline = plan.Before; bool created = false; var scalarsBefore = new Dictionary<string, string>(); var scalarsAfter = new Dictionary<string, string>();
        var accessJournal = new List<(string kind, string before, string after)>();
        try
        {
            if (!plan.Update)
            {
                await admin.ExecuteAsync("profile update", plan.Context, new Dictionary<string, string> { { "name", plan.Name } }, token);
                created = true; baseline = await ReadOnceAsync(plan.Context, plan.Name, token) ?? throw new InvalidOperationException("Созданный профиль не прочитан.");
            }
            var ctx = plan.Context with { Profile = plan.Name }; int n = 0;
            foreach (var change in plan.Changes)
            {
                token.ThrowIfCancellationRequested(); progress?.Report($"Разрешения: {++n} / {plan.Changes.Count}");
                journal.Add(change);
                var command = $"profile acl {change.Kind} " + (change.After is null ? "remove" : "update");
                var fields = change.After is null ? new Dictionary<string, string> { { change.Kind == "directory" ? "alias" : "name", change.Key } } : ProfileDocument.RecordFields(change.After);
                await admin.ExecuteAsync(command, ctx, fields, token);
            }
            var fresh = await ReadOnceAsync(plan.Context, plan.Name, token) ?? throw new InvalidOperationException("Профиль удалён во время импорта.");
            scalarsBefore = ScalarFields(baseline!); var freshFields = ScalarFields(fresh);
            if (scalarsBefore.Any(p => freshFields.GetValueOrDefault(p.Key) != p.Value)) throw new InvalidOperationException("Параметры профиля изменились во время загрузки.");
            foreach (var kind in ProfileDocument.Kinds)
            {
                var oldAccess = ProfileDocument.Acl(baseline!, kind)["access"]!.GetValue<string>(); var nextAccess = ProfileDocument.Acl(plan.Desired, kind)["access"]!.GetValue<string>();
                if (oldAccess == nextAccess) continue;
                if (ProfileDocument.Acl(fresh, kind)["access"]!.GetValue<string>() != oldAccess) throw new InvalidOperationException("Режим доступа изменён во время импорта.");
                accessJournal.Add((kind, oldAccess, nextAccess));
                await admin.ExecuteAsync("profile acl " + kind, ctx, new Dictionary<string, string> { { "access", nextAccess } }, token);
            }
            var desiredFields = ScalarFields(plan.Desired);
            foreach (var p in desiredFields) if (scalarsBefore.GetValueOrDefault(p.Key) != p.Value) scalarsAfter[p.Key] = p.Value;
            if (scalarsAfter.Count > 0) await admin.ExecuteAsync("profile update", plan.Context, new Dictionary<string, string>(scalarsAfter) { { "name", plan.Name } }, token);
            var actual = await ExportAsync(plan.Context, plan.Name, token);
            if (!JsonNode.DeepEquals(actual, plan.Desired))
            { var mismatch = new InvalidOperationException("Профиль после записи отличается от JSON."); mismatch.Data["ActualJson"] = actual.ToJsonString(); throw mismatch; }
            return "Профиль «" + plan.Name + "» " + (plan.Update ? "обновлён" : "создан") + "." + (plan.Update ? " Копия: " + backupPath : "");
        }
        catch (Exception ex)
        {
            progress?.Report("Восстановление после ошибки…"); var issues = new List<string>();
            try
            {
                var current = await ReadOnceAsync(plan.Context, plan.Name, CancellationToken.None);
                if (current is not null)
                {
                    var ctx = plan.Context with { Profile = plan.Name }; var indices = ProfileDocument.Kinds.ToDictionary(k => k, k => ProfileDocument.Index(current, k));
                    foreach (var change in journal.AsEnumerable().Reverse())
                    {
                        indices[change.Kind].TryGetValue(change.Key, out var actual);
                        if (JsonNode.DeepEquals(actual, change.Before)) continue;
                        if (!JsonNode.DeepEquals(actual, change.After)) { issues.Add("Чужая правка «" + change.Key + "» сохранена."); continue; }
                        try
                        {
                            var command = $"profile acl {change.Kind} " + (change.Before is null ? "remove" : "update");
                            var fields = change.Before is null ? new Dictionary<string, string> { { change.Kind == "directory" ? "alias" : "name", change.Key } } : ProfileDocument.RecordFields(change.Before);
                            await admin.ExecuteAsync(command, ctx, fields);
                        }
                        catch (Exception undo) { issues.Add(undo.Message); }
                    }
                    foreach (var (kind, prior, next) in accessJournal.AsEnumerable().Reverse())
                    {
                        var actual = ProfileDocument.Acl(current, kind)["access"]!.GetValue<string>();
                        if (actual == next) await admin.ExecuteAsync("profile acl " + kind, ctx, new Dictionary<string, string> { { "access", prior } });
                        else if (actual != prior) issues.Add("Чужая правка access «" + kind + "» сохранена.");
                    }
                    var raw = ScalarFields(current); var restore = new Dictionary<string, string> { { "name", plan.Name } };
                    foreach (var p in scalarsAfter)
                        if (raw.GetValueOrDefault(p.Key) == p.Value) restore[p.Key] = scalarsBefore[p.Key]; else if (raw.GetValueOrDefault(p.Key) != scalarsBefore[p.Key]) issues.Add("Чужая правка «" + p.Key + "» сохранена.");
                    if (restore.Count > 1) await admin.ExecuteAsync("profile update", plan.Context, restore);
                    current = await ReadOnceAsync(plan.Context, plan.Name, CancellationToken.None);
                    if (!plan.Update && created && issues.Count == 0 && JsonNode.DeepEquals(current, baseline))
                    { await admin.ExecuteAsync("profile remove", plan.Context, new Dictionary<string, string> { { "name", plan.Name } }); current = await ReadOnceAsync(plan.Context, plan.Name, CancellationToken.None); }
                }
                if (!JsonNode.DeepEquals(current, plan.Before)) issues.Add("Состояние отличается от исходного. Проверьте профиль и восстановите его из копии.");
            }
            catch (Exception undo) { issues.Add(undo.Message); }
            throw new InvalidOperationException(ex.Message + Environment.NewLine + (issues.Count == 0 ? "Исходное состояние восстановлено и проверено." : string.Join(Environment.NewLine, issues)) + (plan.Update ? Environment.NewLine + "Копия: " + backupPath : ""), ex);
        }
    }
}
