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
        if (!File.Exists(rac)) return "Не найден файл rac.";
        var windows = Path.GetExtension(rac).Equals(".exe", StringComparison.OrdinalIgnoreCase);
        if (!(windows ? Directory.EnumerateFiles(directory, "core*.dll") : Directory.EnumerateFiles(directory, "*core*.so*")).Any()) return "Рядом с rac не найдены библиотеки ядра 1С. Выберите полный каталог платформы.";
        return null;
    }
    public static IReadOnlyList<PlatformInstallation> Find()
    {
        var roots = OperatingSystem.IsWindows()
            ? new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), AppContext.BaseDirectory }
            : new[] { "/opt", AppContext.BaseDirectory };
        var result = new List<PlatformInstallation>();
        foreach (var root in roots.Distinct())
            foreach (var name in new[] { "1cv8", "1cv85", "platforms" })
            {
                var folder = Path.Combine(root, name); if (!Directory.Exists(folder)) continue;
                var directories = Directory.EnumerateDirectories(folder).SelectMany(d => Path.GetFileName(d) is "x86_64" or "amd64" ? Directory.EnumerateDirectories(d) : new[] { d });
                foreach (var dir in directories)
                {
                    var bin = Directory.Exists(Path.Combine(dir, "bin")) ? Path.Combine(dir, "bin") : dir;
                    var rac = Path.Combine(bin, OperatingSystem.IsWindows() ? "rac.exe" : "rac"); if (!File.Exists(rac)) continue;
                    var version = OperatingSystem.IsWindows() ? FileVersionInfo.GetVersionInfo(rac).FileVersion : null;
                    result.Add(new(version ?? Path.GetFileName(dir), rac, Path.Combine(bin, OperatingSystem.IsWindows() ? "ras.exe" : "ras")));
                }
            }
        return result.DistinctBy(x => x.RacPath, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => System.Version.TryParse(x.Version, out var v) ? v : new Version()).ToArray();
    }
}
