using System.Windows;
using System.Windows.Controls;

namespace RasConsole.Desktop.Views;

public sealed class ServerConnectionDialog : FormDialog
{
    private readonly ConnectionPanel panel;
    private readonly Panel originalActions;
    private readonly FrameworkElement[] controls;
    private readonly Panel passwordOptionParent;
    internal ServerConnectionDialog(MainWindow owner, string title, ConnectionPanel panel) : base(owner, title, "Закрыть", compact: true)
    {
        this.panel = panel; Width = 940; Height = 580;
        originalActions = (Panel)panel.Submit.Parent; controls = [panel.SaveProfile, panel.CancelConnect, panel.Submit];
        panel.SetExpanded(true); panel.SetEditorMode(true);
        Body.Margin = new(8, 8, 8, 8); Body.Children.Add(panel);
        Actions.Children.Clear(); CancelButton.Content = "Закрыть"; Actions.Children.Add(CancelButton);
        foreach (var control in controls) { originalActions.Children.Remove(control); Actions.Children.Add(control); }
        var spinner = new BusyRing { Width = 18, Height = 18, Margin = new(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        spinner.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = panel.HeaderSpinner }); Actions.Children.Insert(0, spinner);
        passwordOptionParent = (Panel)panel.SavePasswords.Parent; passwordOptionParent.Children.Remove(panel.SavePasswords); Actions.Children.Insert(0, panel.SavePasswords);
        CancelButton.ToolTip = "Закрыть окно. Выполняющееся подключение продолжится.";
    }
    internal void ReleasePanel()
    {
        panel.CancelPendingDeletion();
        Body.Children.Remove(panel);
        foreach (var control in controls) { Actions.Children.Remove(control); originalActions.Children.Add(control); }
        Actions.Children.Remove(panel.SavePasswords); passwordOptionParent.Children.Add(panel.SavePasswords);
        panel.SetEditorMode(false);
    }
}
