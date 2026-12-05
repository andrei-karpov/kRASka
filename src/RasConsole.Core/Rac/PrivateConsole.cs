using System.Runtime.InteropServices;

namespace RasConsole.Core.Rac;

internal static class PrivateConsole
{
    private static readonly object Gate = new();
    private static bool initialized;
    public static void EnsureUtf8()
    {
        if (!OperatingSystem.IsWindows()) return;
        lock (Gate)
        {
            if (initialized) return;
            // RAC берёт кодировку из консоли. Создаём собственную скрытую консоль;
            // кодировка чужого терминала и системные настройки не меняются.
            var input = GetStdHandle(-10); var output = GetStdHandle(-11); var error = GetStdHandle(-12);
            FreeConsole();
            if (!AllocConsole()) throw new InvalidOperationException("Не удалось подготовить локальный канал RAC.");
            ShowWindow(GetConsoleWindow(), 0);
            SetConsoleCP(65001); SetConsoleOutputCP(65001);
            SetStdHandle(-10, input); SetStdHandle(-11, output); SetStdHandle(-12, error);
            initialized = true;
        }
    }
    [DllImport("kernel32.dll")] private static extern bool AllocConsole();
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll")] private static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll")] private static extern bool SetConsoleCP(uint codepage);
    [DllImport("kernel32.dll")] private static extern bool SetConsoleOutputCP(uint codepage);
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int id);
    [DllImport("kernel32.dll")] private static extern bool SetStdHandle(int id, IntPtr handle);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
}
