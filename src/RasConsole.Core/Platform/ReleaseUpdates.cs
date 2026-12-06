using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RasConsole.Core.Platform;

public sealed record ReleaseUpdate(string Version, string Page, string? Download, string? FileName);
public static class ReleaseUpdates
{
    private static HttpClient Client() { var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) }; client.DefaultRequestHeaders.UserAgent.ParseAdd("kRASka/1.10"); return client; }
    public static ReleaseUpdate? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json); var root = doc.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) return null;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version) || version <= current) return null;
        var page = root.GetProperty("html_url").GetString() ?? "";
        if (!Uri.TryCreate(page, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "github.com") throw new FormatException("Некорректный адрес выпуска GitHub.");
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? ""; var url = asset.GetProperty("browser_download_url").GetString();
            if ((name.StartsWith("kRASka-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("RasConsole-", StringComparison.OrdinalIgnoreCase)) && name.EndsWith(OperatingSystem.IsLinux() ? "linux-x64-net8-no-dotnet.tar.gz" : "win-x64-net8-no-dotnet.zip", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(url, UriKind.Absolute, out var download) && download.Scheme == "https" && download.Host == "github.com" && Path.GetFileName(name) == name)
                return new(tag, page, url, name);
        }
        return new(tag, page, null, null);
    }
    public static async Task<ReleaseUpdate?> CheckAsync(string repository, Version current, CancellationToken token = default)
    {
        if (!Regex.IsMatch(repository, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")) throw new ArgumentException("Укажите GitHub-репозиторий в формате владелец/репозиторий.");
        using var client = Client(); return Parse(await client.GetStringAsync("https://api.github.com/repos/" + repository + "/releases/latest", token), current);
    }
    public static async Task DownloadAsync(ReleaseUpdate update, string path, CancellationToken token = default)
    {
        if (update.Download is null || !Uri.TryCreate(update.Download, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "github.com") throw new ArgumentException("В выпуске нет подходящего архива .NET8 x64.");
        var temp = path + ".download";
        try { using var client = Client(); using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token); response.EnsureSuccessStatusCode(); await using (var file = File.Create(temp)) await response.Content.CopyToAsync(file, token); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
