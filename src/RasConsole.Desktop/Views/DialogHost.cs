using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace RasConsole.Desktop.Views;

public sealed class DialogHost : Grid
{
    private sealed record Entry(FormDialog Dialog, IInputElement? PreviousFocus, TaskCompletionSource<bool> Completion);
    private readonly List<Entry> stack = [];
    private readonly FrameworkElement workspace;
    public bool HasDialogs => stack.Count > 0;
    public bool HasBusyDialog => stack.Any(e => e.Dialog.IsBusy);
    public int Depth => stack.Count;

    public DialogHost(FrameworkElement workspace)
    {
        this.workspace = workspace;
        Background = new SolidColorBrush(Color.FromArgb(155, 8, 6, 4));
        Visibility = Visibility.Collapsed;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || stack.Count == 0) return;
            e.Handled = true;
            stack[^1].Dialog.Close();
        };
        MouseDown += (_, e) =>
        {
            if (e.OriginalSource == this && stack.Count > 0) stack[^1].Dialog.Close();
        };
        SizeChanged += (_, _) => ResizeCards();
    }

    public Task<bool> ShowAsync(FormDialog dialog)
    {
        if (stack.Any(e => e.Dialog == dialog)) throw new InvalidOperationException("Карточка уже открыта.");
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = Keyboard.FocusedElement;
        if (stack.Count > 0) stack[^1].Dialog.IsEnabled = false;
        stack.Add(new(dialog, previous, completion));
        Children.Add(dialog);
        Visibility = Visibility.Visible;
        workspace.IsEnabled = false;
        ResizeCards();
        Dispatcher.BeginInvoke(() =>
        {
            if (stack.Count > 0 && stack[^1].Dialog == dialog)
                dialog.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        });
        return completion.Task;
    }

    internal void Complete(FormDialog dialog, bool result)
    {
        if (stack.Count == 0 || stack[^1].Dialog != dialog) return;
        var entry = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        Children.Remove(dialog);
        if (stack.Count > 0) stack[^1].Dialog.IsEnabled = true;
        else
        {
            Visibility = Visibility.Collapsed;
            workspace.IsEnabled = true;
        }
        if (entry.PreviousFocus is UIElement { IsEnabled: true, IsVisible: true } previous) previous.Focus();
        entry.Completion.TrySetResult(result);
    }

    public void CloseAll()
    {
        while (stack.Count > 0)
        {
            var count = stack.Count;
            stack[^1].Dialog.Close();
            if (stack.Count == count) break;
        }
    }

    private void ResizeCards()
    {
        foreach (var e in stack)
        {
            e.Dialog.MaxWidth = Math.Max(100, ActualWidth - 48);
            e.Dialog.MaxHeight = Math.Max(100, ActualHeight - 48);
        }
    }
}

public class FormDialog : ContentControl
{
    public MainWindow Owner { get; }
    public StackPanel Body { get; } = new() { Margin = new(24, 20, 24, 20) };
    public TextBlock Error { get; } = Ui.Text("");
    public Button Submit { get; }
    public Button CancelButton { get; }
    public StackPanel Actions { get; } = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    public bool IsBusy { get; set; }
    internal ScrollViewer BodyScroll { get; }
    public event EventHandler<CancelEventArgs>? Closing;

    public FormDialog(MainWindow owner, string title, string accept = "Сохранить", bool compact = false)
    {
        Owner = owner;
        Width = 760; Height = 700;
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center;
        Focusable = true;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.Cycle);
        var card = new Border
        {
            BorderThickness = new(1),
            CornerRadius = new(14),
            Effect = new DropShadowEffect { BlurRadius = 32, ShadowDepth = 8, Opacity = 0.3 }
        };
        card.SetResourceReference(Border.BackgroundProperty, "Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        var root = new DockPanel();
        var header = new Border { Padding = compact ? new(16, 10, 12, 10) : new(24, 17, 16, 17), BorderThickness = new(0, 0, 0, 1) };
        header.SetResourceReference(Border.BorderBrushProperty, "Line");
        var head = new DockPanel();
        var close = new CommandButton { Content = "Закрыть (Esc)", Icon = "close" }; close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right); head.Children.Add(close);
        var text = Ui.Text(title, 17); text.FontWeight = FontWeights.SemiBold; text.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(text);
        header.Child = head; DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        var footer = new Border { Padding = compact ? new(16, 12, 16, 12) : new(24, 14, 17, 18), BorderThickness = new(0, 1, 0, 0), CornerRadius = new(0, 0, 14, 14) };
        footer.SetResourceReference(Border.BackgroundProperty, "Surface2"); footer.SetResourceReference(Border.BorderBrushProperty, "Line");
        var foot = new StackPanel();
        Error.SetResourceReference(TextBlock.ForegroundProperty, "Danger"); Error.Margin = new(0, 0, 0, 10);
        if (compact) Error.Visibility = Visibility.Collapsed;
        foot.Children.Add(new ScrollViewer { Content = Error, MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Submit = Ui.Button(accept, (_, _) => { }, true);
        CancelButton = Ui.Button("Отмена", (_, _) => Close());
        Actions.Children.Add(CancelButton); Actions.Children.Add(Submit); foot.Children.Add(Actions);
        footer.Child = foot; DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        BodyScroll = new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        root.Children.Add(BodyScroll);
        card.Child = root; Content = card;
    }

    public Task<bool> ShowAsync() => Owner.Dialogs.ShowAsync(this);
    public void Close(bool result = false)
    {
        if (IsBusy) return;
        var e = new CancelEventArgs(); Closing?.Invoke(this, e);
        if (!e.Cancel) Owner.Dialogs.Complete(this, result);
    }
}
