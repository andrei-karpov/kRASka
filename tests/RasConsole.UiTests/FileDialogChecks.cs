using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal sealed class TestFileDialogs(Func<FileDialogRequest, string?> choose) : IFileDialogs
{
    public List<FileDialogRequest> Requests { get; } = [];
    public string? Pick(Window owner, FileDialogRequest request) { Requests.Add(request); return choose(request); }
}

internal static class FileDialogChecks
{
    internal static async Task RunAsync(MainWindow main, string root, Action<bool, string> check)
    {
        var folder = Path.Combine(root, "artifacts", "ui", "picker"); Directory.CreateDirectory(folder);
        var existing = Path.Combine(folder, "existing.json"); await File.WriteAllTextAsync(existing, "{}");
        var backup = new FileDialogRequest(true, ".json", existing, true);
        check(WindowsFileDialogs.SelectionError(backup, existing)?.Contains("уже существует", StringComparison.Ordinal) == true && WindowsFileDialogs.SelectionError(backup, existing + ".new.json") is null, "native backup selection rejects an existing file");
        check(WindowsFileDialogs.Create(backup) is SaveFileDialog { OverwritePrompt: false, AddExtension: true } save && save.DefaultExt.TrimStart('.') == "json" && save.InitialDirectory == folder && save.FileName == "existing.json", "native save dialog preserves JSON extension and suggested location");
        check(WindowsFileDialogs.Create(new(false, ".json")) is OpenFileDialog { CheckFileExists: true, Multiselect: false } open && open.Filter.Contains("*.json", StringComparison.Ordinal), "native import dialog requires an existing JSON file");
        check(WindowsFileDialogs.Create(new(true, ".json")) is SaveFileDialog { OverwritePrompt: true } && WindowsFileDialogs.SelectionError(new(true, ".json"), existing + ".txt") is not null, "normal export confirms replacement and rejects another extension");
        var depth = main.Dialogs.Depth; var original = main.FileDialogs; var dialogs = new TestFileDialogs(_ => null); main.FileDialogs = dialogs;
        try
        {
            var panel = main.ConnectionPane; var oldRac = panel.RacPath.Text; var oldRas = panel.RasPath.Text;
            panel.RasTab.IsSelected = true; main.UpdateLayout();
            panel.BrowseRac.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); panel.BrowseRas.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(dialogs.Requests.Count == 2 && dialogs.Requests.All(r => !r.Save && r.Extension == ".exe") && panel.RacPath.Text == oldRac && panel.RasPath.Text == oldRas, "cancelled native executable selection preserves connection paths");
            panel.ClusterTab.IsSelected = true; main.UpdateLayout(); panel.ClusterCredentials.BrowseKey.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(dialogs.Requests.Last().Extension.Length == 0 && WindowsFileDialogs.Create(dialogs.Requests.Last()).Filter == "Все файлы (*.*)|*.*", "private key selection accepts files with any extension");
            check(main.Dialogs.Depth == depth && await File.ReadAllTextAsync(existing) == "{}", "file selection does not create embedded filesystem UI or write files");
        }
        finally { main.FileDialogs = original; }
    }
}

