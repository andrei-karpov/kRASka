using System.Text.RegularExpressions;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Platform;

public sealed record OptionSpec(string Name, string Syntax, string Description)
{
    public bool Required => Regex.IsMatch(Description, @"^\s*(?:\(\s*(?:обязательн(?:ый|ая|ое)|required)\s*\)|required\b)", RegexOptions.IgnoreCase);
    public bool IsFlag => Syntax.Length == 0;
    public bool Secret => Name.Contains("pwd", StringComparison.OrdinalIgnoreCase) || Name.Contains("password", StringComparison.OrdinalIgnoreCase) && !Name.Contains("auth", StringComparison.OrdinalIgnoreCase);
    public string[] Choices
    {
        get
        {
            var syntax = Syntax.Trim('<', '>');
            if (syntax is "yes/no" or "on/off" or "true/false") return syntax.Split('/');
            return syntax.Contains('|') && !syntax.Contains('[') && !syntax.Contains("name", StringComparison.OrdinalIgnoreCase)
                && !syntax.Contains("number", StringComparison.OrdinalIgnoreCase) && !syntax.Contains("seconds", StringComparison.OrdinalIgnoreCase)
                ? syntax.Split('|') : [];
        }
    }
}
public sealed class CommandSpec(string path)
{
    public string Path { get; } = path;
    public string Description { get; set; } = "";
    public Dictionary<string, OptionSpec> Options { get; } = new(StringComparer.Ordinal);
}
public sealed class PlatformCapabilities
{
    public string Version { get; set; } = "";
    public Dictionary<string, CommandSpec> Commands { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Help { get; } = new(StringComparer.Ordinal);
    public bool Supports(string command) => Commands.ContainsKey(command);
    public Dictionary<string, OptionSpec> OptionsFor(string command)
    {
        var result = new Dictionary<string, OptionSpec>(StringComparer.Ordinal); var parts = command.Split(' ');
        for (var n = 1; n <= parts.Length; n++)
            if (Commands.TryGetValue(string.Join(' ', parts.Take(n)), out var node))
                foreach (var item in node.Options) result[item.Key] = item.Value;
        return result;
    }
    public void Require(string command)
    {
        if (!Supports(command)) throw new NotSupportedException($"RAC {Version} не поддерживает «{command}». Выберите другую версию платформы.");
    }
}

public static class CapabilityProvider
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<PlatformCapabilities>>> Cache = new();
    public static async Task<PlatformCapabilities> DiscoverCachedAsync(string path, IRacTransport transport, CancellationToken token = default)
    {
        var file = new FileInfo(path); var key = Path.GetFullPath(path) + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks;
        var load = Cache.GetOrAdd(key, _ => new(() => DiscoverAsync(transport)));
        try { return await load.Value.WaitAsync(token); }
        catch when (load.IsValueCreated && load.Value.IsFaulted) { Cache.TryRemove(key, out _); throw; }
    }
    public static async Task<PlatformCapabilities> DiscoverAsync(IRacTransport transport, CancellationToken token = default)
    {
        var root = await transport.ExecuteAsync(["help"], cancellationToken: token);
        var modes = Regex.Matches(root, @"(?m)^([a-z][a-z-]+)\s{2,}").Select(m => m.Groups[1].Value).Where(v => v != "help").Distinct().ToArray();
        if (modes.Length == 0) throw new InvalidOperationException("Не удалось прочитать список команд выбранного RAC.");
        var result = new PlatformCapabilities();
        var pages = await Task.WhenAll(modes.Select(async mode => (mode, help: await transport.ExecuteAsync(["help", mode], cancellationToken: token))));
        foreach (var (mode, help) in pages) ParseHelp(result, mode, help);
        return result;
    }
    public static void ParseHelp(PlatformCapabilities result, string mode, string text)
    {
        result.Help[mode] = text; result.Commands[mode] = new(mode);
        var stack = new List<(int indent, string path)> { (-1, mode) }; bool commands = false;
        OptionSpec? pending = null; CommandSpec owner = result.Commands[mode];
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            if (line.Trim() is "Команды:" or "Commands:") { commands = true; pending = null; continue; }
            var indent = line.Length - line.TrimStart().Length;
            var option = Regex.Match(line, @"^\s*--([A-Za-z][A-Za-z0-9-]*)(?:=(.*))?\s*$");
            if (option.Success && option.Groups[1].Value is not "help" and not "version")
            {
                while (stack.Count > 1 && stack[^1].indent >= indent) stack.RemoveAt(stack.Count - 1);
                owner = result.Commands[stack[^1].path];
                pending = new(option.Groups[1].Value, option.Groups[2].Value.Trim(), ""); owner.Options[pending.Name] = pending;
                continue;
            }
            if (commands && Regex.IsMatch(line, @"^\s+[a-z][a-z-]*\s*$"))
            {
                while (stack.Count > 1 && stack[^1].indent >= indent) stack.RemoveAt(stack.Count - 1);
                var path = stack[^1].path + " " + line.Trim(); owner = new(path); result.Commands[path] = owner;
                stack.Add((indent, path)); pending = null; continue;
            }
            if (!string.IsNullOrWhiteSpace(line) && indent > 0 && !line.TrimEnd().EndsWith(':'))
            {
                if (pending is not null) { pending = pending with { Description = (pending.Description + " " + line.Trim()).Trim() }; owner.Options[pending.Name] = pending; }
                else if (commands && owner.Description.Length == 0) owner.Description = line.Trim();
            }
        }
    }
}
