using System.Text.RegularExpressions;
using RasConsole.Core.Models;
using RasConsole.Core.Rac;

namespace RasConsole.Core.Operations;

public static class CommandTools
{
    public static bool Secret(string name) => name.Contains("pwd", StringComparison.OrdinalIgnoreCase) || name.Contains("password", StringComparison.OrdinalIgnoreCase) || name.Contains("secret", StringComparison.OrdinalIgnoreCase) || name.Contains("token", StringComparison.OrdinalIgnoreCase);
    public static bool Read(IReadOnlyList<string> args) => args.Count > 0 && (args[0] == "help" || args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).LastOrDefault() is "list" or "info" or "version" or "values" or "get-service-data-dirs-for-transfer");
    public static string Expand(string text, IReadOnlyDictionary<string, string> variables) => Regex.Replace(text, @"\$\{([A-Za-z_][A-Za-z0-9_]*)\}", m => variables.TryGetValue(m.Groups[1].Value, out var value) ? value : throw new ArgumentException("Не задана переменная ${" + m.Groups[1].Value + "}."));
    public static string Mask(string text, ConnectionSettings settings, IReadOnlyDictionary<string, string>? options = null)
    {
        foreach (var value in new[] { settings.AgentPassword, settings.ClusterPassword, settings.InfobasePassword }.Concat(options?.Where(p => Secret(p.Key)).Select(p => p.Value) ?? []).Where(v => v.Length > 0).OrderByDescending(v => v.Length)) text = text.Replace(value, "••••", StringComparison.Ordinal);
        return Regex.Replace(text, @"(--[\w-]*(?:pwd|password|secret|token)[\w-]*=)(?:\""[^\""\r\n]*\""|'[^'\r\n]*'|[^\s]+)", "$1••••", RegexOptions.IgnoreCase);
    }
    public static string Preview(ConnectionSettings settings, IReadOnlyList<string> command, IReadOnlyDictionary<string, string>? fields = null)
    {
        static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
        var args = command.Concat(fields?.Select(p => "--" + p.Key + (p.Value == RacTransport.Flag ? "" : "=" + (Secret(p.Key) ? "••••" : p.Value))) ?? []);
        if (command.Count == 0 || command[0] != "help") args = args.Append(settings.UseWindowsAuthentication ? settings.AgentEndpoint : settings.Endpoint);
        return Mask((settings.UseWindowsAuthentication ? "COM " : "& " + Quote(settings.RacPath) + " ") + string.Join(' ', args.Select(Quote)), settings, fields);
    }
}
