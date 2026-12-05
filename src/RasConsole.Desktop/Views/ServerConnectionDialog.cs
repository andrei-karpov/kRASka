using System.Windows;
using System.Windows.Controls;

namespace RasConsole.Desktop.Views;

public sealed class ServerConnectionDialog : FormDialog
{
    private readonly ConnectionPanel panel;
    private readonly Panel originalActions;
    private readonly FrameworkElement[] controls;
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
        var note = Ui.Text("Пароли не сохраняются", 12, true); note.VerticalAlignment = VerticalAlignment.Center; note.Margin = new(0, 0, 16, 0); Actions.Children.Insert(0, note);
        CancelButton.ToolTip = "Закрыть окно. Выполняющееся подключение продолжится.";
    }
    internal void ReleasePanel()
    {
        panel.CancelPendingDeletion();
        Body.Children.Remove(panel);
        foreach (var control in controls) { Actions.Children.Remove(control); originalActions.Children.Add(control); }
        panel.SetEditorMode(false);
    }
}
