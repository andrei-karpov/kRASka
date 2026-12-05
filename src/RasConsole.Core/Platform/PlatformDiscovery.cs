using System.Diagnostics;

namespace RasConsole.Core.Platform;

public sealed record PlatformInstallation(string Version, string RacPath, string RasPath)
{
    public override string ToString() => "1С " + Version;
}
public static class PlatformDiscovery
{
    public static string? MissingComponent(string rac)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(rac))!;
        if (!File.Exists(rac)) return "Не найден rac.exe.";
        if (!Directory.EnumerateFiles(directory, "core*.dll").Any()) return "Рядом с rac.exe не найдены библиотеки ядра 1С (core83.dll/core85.dll). Выберите полный каталог платформы.";
        return null;
    }
    public static IReadOnlyList<PlatformInstallation> Find()
    {
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), AppContext.BaseDirectory };
        var result = new List<PlatformInstallation>();
        foreach (var root in roots.Distinct())
            foreach (var name in new[] { "1cv8", "1cv85", "platforms" })
            {
                var folder = Path.Combine(root, name); if (!Directory.Exists(folder)) continue;
                foreach (var dir in Directory.EnumerateDirectories(folder))
                {
                    var bin = Directory.Exists(Path.Combine(dir, "bin")) ? Path.Combine(dir, "bin") : dir;
                    var rac = Path.Combine(bin, "rac.exe"); if (!File.Exists(rac)) continue;
                    result.Add(new(FileVersionInfo.GetVersionInfo(rac).FileVersion ?? Path.GetFileName(dir), rac, Path.Combine(bin, "ras.exe")));
                }
            }
        return result.DistinctBy(x => x.RacPath, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => System.Version.TryParse(x.Version, out var v) ? v : new Version()).ToArray();
    }
}
