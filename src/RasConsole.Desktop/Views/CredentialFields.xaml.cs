using System.Windows;
using System.Windows.Controls;

namespace RasConsole.Desktop.Views;

public sealed record CredentialValues(string User = "", string Password = "", string Key = "");
public sealed class CredentialInputException(string message, Control field) : ArgumentException(message)
{
    public Control Field { get; } = field;
}

public partial class CredentialFields : UserControl
{
    public static readonly DependencyProperty PurposeProperty = DependencyProperty.Register(nameof(Purpose), typeof(string), typeof(CredentialFields), new PropertyMetadata("Администратор"));
    public string Purpose { get => (string)GetValue(PurposeProperty); set => SetValue(PurposeProperty, value); }
    private bool syncing;
    private bool revealed;
    public event EventHandler? Changed;
    public CredentialFields() { InitializeComponent(); UpdateMode(); }

    public void Configure(string user, string password, string key = "", bool showPasswordByDefault = false, bool allowKey = true)
    {
        UserName.Text = user; Secret.Password = password; KeyPath.Text = key;
        KeyMode.Visibility = allowKey ? Visibility.Visible : Visibility.Collapsed;
        Mode.SelectedIndex = allowKey && key.Length > 0 ? 2 : user.Length > 0 || password.Length > 0 || showPasswordByDefault ? 1 : 0;
        UpdateMode();
    }
    public CredentialValues Read(bool validate = true)
    {
        if (Mode.SelectedIndex == 0) return new();
        if (validate && Mode.SelectedIndex == 2 && !File.Exists(KeyPath.Text.Trim()))
        { throw new CredentialInputException(Purpose + ": выберите существующий файл приватного ключа.", KeyPath); }
        if (validate && string.IsNullOrWhiteSpace(UserName.Text) && (Secret.Password.Length > 0 && Mode.SelectedIndex == 1 || Mode.SelectedIndex == 2))
        { throw new CredentialInputException(Purpose + ": укажите имя администратора.", UserName); }
        return Mode.SelectedIndex == 2 ? new(UserName.Text, Key: KeyPath.Text.Trim()) : new(UserName.Text, Secret.Password);
    }
    public string Summary => Mode.SelectedIndex == 0 ? "не используются" : (UserName.Text.Length == 0 ? "без имени" : UserName.Text) + (Mode.SelectedIndex == 2 ? " · ключ" : " · пароль");
    private void Mode_Changed(object sender, SelectionChangedEventArgs e) { UpdateMode(); Changed?.Invoke(this, EventArgs.Empty); }
    private void UpdateMode()
    {
        if (CredentialInputs is null) return;
        revealed = false;
        var password = Mode.SelectedIndex == 1;
        CredentialInputs.Visibility = Mode.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
        Secret.Visibility = Reveal.Visibility = password ? Visibility.Visible : Visibility.Collapsed;
        KeyPath.Visibility = BrowseKey.Visibility = Mode.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        VisibleSecret.Visibility = Visibility.Collapsed; Reveal.Icon = "eye"; Reveal.Content = "Показать пароль";
        SecretLabel.Content = password ? "Пароль" : "Файл приватного ключа";
        SecretLabel.Target = password ? Secret : KeyPath;
        System.Windows.Automation.AutomationProperties.SetName(Mode, Purpose + ": способ входа");
    }
    private void Secret_Changed(object sender, RoutedEventArgs e)
    {
        if (syncing || VisibleSecret is null) return;
        syncing = true; VisibleSecret.Text = Secret.Password; syncing = false; Changed?.Invoke(this, EventArgs.Empty);
    }
    private void VisibleSecret_Changed(object sender, TextChangedEventArgs e)
    {
        if (syncing || Secret is null) return;
        syncing = true; Secret.Password = VisibleSecret.Text; syncing = false; Changed?.Invoke(this, EventArgs.Empty);
    }
    private void Value_Changed(object sender, TextChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);
    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        revealed = !revealed; Secret.Visibility = revealed ? Visibility.Collapsed : Visibility.Visible; VisibleSecret.Visibility = revealed ? Visibility.Visible : Visibility.Collapsed;
        Reveal.Icon = revealed ? "eye-off" : "eye"; Reveal.Content = revealed ? "Скрыть пароль" : "Показать пароль";
        SecretLabel.Target = revealed ? VisibleSecret : Secret;
        if (revealed) { VisibleSecret.Focus(); VisibleSecret.CaretIndex = VisibleSecret.Text.Length; } else Secret.Focus();
    }
    private void BrowseKey_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow owner && owner.FileDialogs.Pick(owner, new(false, "", KeyPath.Text, Title: "Выбрать приватный ключ")) is { } path) KeyPath.Text = path;
    }
}
