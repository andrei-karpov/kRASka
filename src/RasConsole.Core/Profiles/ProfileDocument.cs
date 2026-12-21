using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RasConsole.Core.Models;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Profiles;

public static class ProfileDocument
{
    public static readonly string[] Kinds = ["directory", "com", "addin", "module", "app", "inet"];
    public static readonly string[] Booleans = ["config", "full-privileged-mode", "crypto", "right-extension", "all-modules-extension"];
    public static readonly string[] Lists = ["privileged-mode-roles", "right-extension-definition-roles", "modules-available-for-extension", "modules-not-available-for-extension"];
    public static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string[] Fields(string kind) => kind switch
    {
        "directory" => ["alias", "descr", "physicalPath", "allowedRead", "allowedWrite"],
        "com" => ["name", "descr", "fileName", "id", "host"],
        "addin" or "module" => ["name", "descr", "hash"],
        "app" => ["name", "descr", "wild"],
        "inet" => ["name", "descr", "protocol", "url", "port"],
        _ => throw new ArgumentException("Неизвестный ACL.")
    };
    public static JsonObject Parse(string text) => Parse(text, fromServer: false);

    internal static JsonObject FromServer(JsonObject profile) =>
        Parse(new JsonObject { ["schemaVersion"] = 1, ["profile"] = profile }.ToJsonString(), fromServer: true);

    private static JsonObject Parse(string text, bool fromServer)
    {
        var bytes = Encoding.UTF8.GetBytes(text.TrimStart('\ufeff'));
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
        var stack = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject) stack.Push(new(StringComparer.Ordinal));
            else if (reader.TokenType == JsonTokenType.EndObject) stack.Pop();
            else if (reader.TokenType == JsonTokenType.PropertyName && !stack.Peek().Add(reader.GetString()!))
                throw new FormatException("В JSON повторяется свойство «" + reader.GetString() + "».");
        }
        var root = JsonNode.Parse(bytes) as JsonObject ?? throw new FormatException("Ожидается объект JSON профиля.");
        RequireFields(root, ["schemaVersion", "profile"], "JSON", ["$schema"]);
        if (root["schemaVersion"]?.GetValue<decimal>() != 1) throw new FormatException("Поддерживается schemaVersion = 1.");
        if (root.ContainsKey("$schema")) Text(root["$schema"], "$schema");
        var profile = root["profile"] as JsonObject ?? throw new FormatException("profile должен быть объектом.");
        RequireFields(profile, ["descr", .. Booleans, .. Lists, "acl"], "profile");
        profile["descr"] = Text(profile["descr"], "profile.descr");
        foreach (var field in Booleans)
            if (profile[field] is not JsonValue v || !v.TryGetValue<bool>(out _)) throw new FormatException("profile." + field + ": ожидается true или false.");
        foreach (var field in Lists)
        {
            var array = profile[field] as JsonArray ?? throw new FormatException("profile." + field + ": ожидается массив строк.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < array.Count; i++)
            {
                var value = Text(array[i], field).Trim();
                if (value.Length == 0 || value.IndexOfAny([';', '\r', '\n', '\0']) >= 0 || !keys.Add(value)) throw new FormatException(field + ": значения должны быть непустыми, уникальными и без ;, перевода строки и NUL.");
                array[i] = value;
            }
        }
        var acl = profile["acl"] as JsonObject ?? throw new FormatException("profile.acl должен быть объектом."); RequireFields(acl, Kinds, "acl");
        foreach (var kind in Kinds)
        {
            var section = acl[kind] as JsonObject ?? throw new FormatException("acl." + kind + ": ожидается объект."); RequireFields(section, ["access", "items"], "acl." + kind);
            if (Text(section["access"], "access") is not "list" and not "full") throw new FormatException("acl." + kind + ".access: допустимы list и full.");
            var items = section["items"] as JsonArray ?? throw new FormatException("acl." + kind + ".items: ожидается массив.");
            var keys = new HashSet<string>(StringComparer.Ordinal); var sorted = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
            foreach (var node in items)
            {
                var item = node as JsonObject ?? throw new FormatException("acl." + kind + ": запись должна быть объектом.");
                var path = $"profile.acl.{kind}.items[{sorted.Count}]";
                var keyField = kind == "directory" ? "alias" : "name";
                var entryName = Text(item[keyField], path + "." + keyField);
                var location = $"{Sections.Acl(kind).Title} «{entryName}» ({path})";
                if (fromServer && kind is ("addin" or "module"))
                    RequireFields(item, ["name", "descr"], location, ["hash"]);
                else RequireFields(item, Fields(kind), location);
                foreach (var field in Fields(kind))
                {
                    if (field is "allowedRead" or "allowedWrite")
                    { if (item[field] is not JsonValue b || !b.TryGetValue<bool>(out _)) throw new FormatException(field + ": ожидается true или false."); continue; }
                    if (field == "port")
                    { if (item[field] is not JsonValue n || !n.TryGetValue<decimal>(out var port) || port != decimal.Truncate(port) || port < 0 || port > 65535) throw new FormatException("port: целое 0..65535."); item[field] = (int)port; continue; }
                    if (field == "hash")
                    {
                        // A server snapshot is a backup, not a request to change permissions.
                        if (fromServer) continue;
                        var valueText = Text(item[field], location + ".hash");
                        if (!TryChecksumLength(valueText, out _))
                            throw new FormatException($"{location}.hash: для загрузки требуется канонический Base64 без пробелов или пустая строка.");
                        continue;
                    }
                    var value = Text(item[field], kind + "." + field);
                    if (string.IsNullOrWhiteSpace(value) && field is not "descr" and not "fileName" and not "id" and not "host") throw new FormatException(kind + "." + field + ": заполните строку.");
                    if (field == "id")
                    { if (value.Length == 0) item[field] = Guid.Empty.ToString(); else if (!Guid.TryParseExact(value, "D", out var id)) throw new FormatException("COM id: UUID без фигурных скобок или пустая строка."); else item[field] = id.ToString(); }
                }
                if (!keys.Add(entryName)) throw new FormatException(location + ": повторяется ключ.");
                sorted.Add(entryName, (JsonObject)item.DeepClone());
            }
            section["items"] = new JsonArray(sorted.Values.Select(v => (JsonNode)v).ToArray());
        }
        root.Remove("$schema"); return root;
    }

    private static bool TryChecksumLength(string text, out int size)
    {
        size = 0;
        var buffer = new byte[text.Length];
        return Convert.TryFromBase64String(text, buffer, out size)
            && Convert.ToBase64String(buffer, 0, size) == text;
    }

    public static string HashNotice(JsonObject document)
    {
        var details = new List<string>();
        foreach (var kind in new[] { "module", "addin" })
        {
            var items = Acl(document, kind)["items"]!.AsArray();
            for (var index = 0; index < items.Count; index++)
            {
                var item = items[index]!.AsObject();
                var text = item["hash"]?.GetValue<string>();
                string reason;
                if (text is null) reason = "сервер не вернул поле hash";
                else if (text.Length == 0) reason = "хеш не задан";
                else if (!TryChecksumLength(text, out var size)) reason = "нестандартная запись Base64";
                else if (size != 20) reason = $"{size} Б вместо 20 Б";
                else continue;
                var title = kind == "module" ? "Внешний модуль" : "Внешняя компонента";
                details.Add($"{title} «{item["name"]!.GetValue<string>()}» — {reason} (profile.acl.{kind}.items[{index}].hash)");
            }
        }
        return string.Join(Environment.NewLine, details);
    }
    private static void RequireFields(JsonObject obj, string[] required, string path, string[]? optional = null)
    {
        foreach (var name in required) if (!obj.ContainsKey(name) || obj[name] is null) throw new FormatException(path + ": отсутствует поле «" + name + "» или указано null.");
        foreach (var name in obj.Select(x => x.Key)) if (!required.Contains(name) && !(optional?.Contains(name) ?? false)) throw new FormatException(path + ": неизвестное поле «" + name + "».");
    }
    public static string Text(JsonNode? node, string path) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : throw new FormatException(path + ": ожидается строка.");
    public static JsonObject Profile(JsonObject root) => (JsonObject)root["profile"]!;
    public static JsonObject Acl(JsonObject root, string kind) => (JsonObject)Profile(root)["acl"]![kind]!;
    public static Dictionary<string, JsonObject> Index(JsonObject root, string kind) => ((JsonArray)Acl(root, kind)["items"]!).Cast<JsonObject>().ToDictionary(x => Text(x[kind == "directory" ? "alias" : "name"], "key"), x => x, StringComparer.Ordinal);
    public static string Scalar(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) ? b ? "yes" : "no" : node is JsonArray a ? string.Join(';', a.Select(x => x!.GetValue<string>())) : node is JsonValue s && s.TryGetValue<string>(out var text) ? text : node?.ToJsonString() ?? "";
    public static Dictionary<string, string> RecordFields(JsonObject item) => item.ToDictionary(x => x.Key, x => Scalar(x.Value), StringComparer.Ordinal);
    public static async Task SaveAsync(JsonObject document, string file, bool overwrite, CancellationToken token = default)
    {
        var path = Path.GetFullPath(file); var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { await File.WriteAllTextAsync(temp, document.ToJsonString(Pretty), new UTF8Encoding(false), token); File.Move(temp, path, overwrite); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
