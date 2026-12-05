using System.Windows;
using Microsoft.Win32;

namespace RasConsole.Desktop.Views;

internal sealed record FileDialogRequest(bool Save, string Extension, string SuggestedPath = "", bool MustBeNew = false, string Title = "");

internal interface IFileDialogs
{
    string? Pick(Window owner, FileDialogRequest request);
}

internal sealed class WindowsFileDialogs : IFileDialogs
{
    public string? Pick(Window owner, FileDialogRequest request)
    {
        owner.Dispatcher.VerifyAccess();
        var dialog = Create(request);
        dialog.FileOk += (_, e) =>
        {
            var error = SelectionError(request, dialog.FileName);
            if (error is null) return;
            e.Cancel = true;
            // FileOk runs in the active native file dialog. WPF uses its HWND as
            // owner here; using MainWindow would re-enable it behind that dialog.
            MessageBox.Show(error, "Выберите другой файл", MessageBoxButton.OK, MessageBoxImage.Information);
        };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }

    internal static FileDialog Create(FileDialogRequest request)
    {
        FileDialog dialog = request.Save
            ? new SaveFileDialog { OverwritePrompt = !request.MustBeNew }
            : new OpenFileDialog { Multiselect = false, CheckFileExists = true };
        dialog.Title = request.Title.Length > 0 ? request.Title : request.Save ? "Сохранить файл" : "Открыть файл";
        dialog.Filter = request.Extension switch
        {
            ".json" => "Данные JSON (*.json)|*.json",
            ".exe" => "Программы (*.exe)|*.exe",
            ".csv" => "Таблица CSV (*.csv)|*.csv",
            ".xlsx" => "Книга Excel (*.xlsx)|*.xlsx",
            ".jsonl" => "Записи JSONL (*.jsonl)|*.jsonl",
            ".zip" => "Архив ZIP (*.zip)|*.zip",
            _ => "Все файлы (*.*)|*.*"
        };
        dialog.DefaultExt = request.Extension;
        dialog.AddExtension = request.Extension.Length > 0;
        dialog.CheckPathExists = true;
        dialog.ValidateNames = true;
        if (!string.IsNullOrWhiteSpace(request.SuggestedPath))
        {
            try
            {
                var path = Path.GetFullPath(request.SuggestedPath);
                var directory = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
                if (directory is not null && Directory.Exists(directory)) dialog.InitialDirectory = directory;
                if (!Directory.Exists(path)) dialog.FileName = Path.GetFileName(path);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { }
        }
        return dialog;
    }

    internal static string? SelectionError(FileDialogRequest request, string path)
    {
        if (request.Extension.Length > 0 && !Path.GetExtension(path).Equals(request.Extension, StringComparison.OrdinalIgnoreCase))
            return "Выберите файл " + request.Extension + ".";
        if (request.Save && request.MustBeNew && File.Exists(path))
            return "Этот файл уже существует. Выберите новое имя для резервной копии.";
        return null;
    }
}
