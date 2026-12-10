using System.Data;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class CounterUiChecks
{
    internal static async Task Run(string root,Action<bool,string> check)
    {
        var output=Path.Combine(root,"artifacts","counter-ui");Directory.CreateDirectory(output);
        var main=new MainWindow(Path.Combine(output,"state",Guid.NewGuid().ToString("N"))){ShowInTaskbar=false,Left=-20000,Top=0};main.Show();
        async Task Idle(){await main.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);for(var n=0;n<150&&(bool)typeof(MainWindow).GetField("refreshing",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(main)!;n++)await Task.Delay(20);}
        var fixture=new ConsoleFixture();main.InstallWorkspace(fixture.Service(root),fixture.Clusters);await Idle();
        var server=((TreeViewItem)main.Navigation.Items[0]).Items.OfType<TreeViewItem>().First();var cluster=((TreeViewItem)server.Items[0]).Items.OfType<TreeViewItem>().First();cluster.IsExpanded=true;
        var folder=cluster.Items.OfType<TreeViewItem>().Single(n=>ConsolePresentation.HeaderText(n)=="Счётчики потребления");folder.IsExpanded=true;folder.IsSelected=true;await Idle();
        check(folder.Items.Count==2&&folder.Items.OfType<TreeViewItem>().All(n=>ConsoleFixture.Counters.Any(c=>c.DisplayName==ConsolePresentation.HeaderText(n))),"counter definitions appear as named tree nodes");
        var counter=folder.Items.OfType<TreeViewItem>().First();main.Records.SelectedIndex=0;main.Records.UpdateLayout();
        var row=(DataGridRow)main.Records.ItemContainerGenerator.ContainerFromIndex(0);
        typeof(MainWindow).GetMethod("Records_DoubleClick",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(main,[main.Records,new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Control.MouseDoubleClickEvent,Source=row}]);await Idle();
        check(ReferenceEquals(main.Navigation.SelectedItem,counter),"double clicking a counter in the list opens its consumers");
        var table=(DataView)main.Records.ItemsSource;
        check(table.Count==2&&table.Table!.Columns.Contains("object")&&!table.Table.Columns.Contains("collection-time")&&fixture.LastCounter==ConsoleFixture.Counters[0]["name"],"selecting a counter shows consumers instead of definition fields");
        check(table.Table!.Columns["duration"]!.DataType==typeof(decimal),"consumer metrics sort as numbers");
        check(main.Records.Columns.Single(c=>c.SortMemberPath=="object").Width.IsStar,"consumer column uses available width");
        check(main.Records.Columns.Single(c=>c.SortMemberPath=="object").Header?.ToString()=="Потребитель","consumer header retains its visible text");
        table.Sort="[duration] DESC";main.Records.SelectedIndex=0;var selected=((DataRowView)main.Records.SelectedItem)["object"].ToString();var reads=fixture.CounterValueReads;
        main.RefreshButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Idle();
        check(fixture.CounterValueReads>reads&&((DataRowView)main.Records.SelectedItem)["object"].ToString()==selected&&((DataView)main.Records.ItemsSource).Sort=="[duration] DESC","counter refresh rereads values and preserves consumer selection and sort");
        check(main.Records.Columns.Single(c=>c.SortMemberPath=="object").Width.IsStar,"refresh preserves flexible consumer width");
        typeof(MainWindow).GetMethod("Records_ContextMenu",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(main,[main.Records,null]);
        var copySelected=main.Records.ContextMenu.Items.OfType<MenuItem>().Where(m=>m.Header?.ToString() is "Копировать потребителя" or "Копировать строку JSON").ToArray();
        check(copySelected.Length==2&&copySelected.All(m=>m.IsEnabled),"a selected consumer retains both copy commands");
        main.EditButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(150);
        var editor=main.Dialogs.Children.OfType<EditorDialog>().Single();
        check(((TextBox)editor.Form.FieldInput("name")).Text==ConsoleFixture.Counters[0]["name"],"properties target the counter while a consumer is selected");editor.Close();await Idle();
        foreach(var theme in new[]{"Light","Dark"})foreach(var width in new[]{1440,1000,820}){App.SetTheme(theme);Program.Render(main,Path.Combine(output,$"consumers-{theme}-{width}.png"),width,width==820?540:720);await Idle();}
        folder.Items.OfType<TreeViewItem>().Last().IsSelected=true;await Idle();
        check(((DataView)main.Records.ItemsSource).Count==0&&main.EditButton.IsEnabled&&fixture.LastCounter==ConsoleFixture.Counters[1]["name"],"empty counters retain properties and never show another counter's consumers");
        typeof(MainWindow).GetMethod("Records_ContextMenu",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(main,[main.Records,null]);
        var copyEmpty=main.Records.ContextMenu.Items.OfType<MenuItem>().Where(m=>m.Header?.ToString() is "Копировать потребителя" or "Копировать строку JSON").ToArray();
        check(copyEmpty.Length==2&&copyEmpty.All(m=>!m.IsEnabled),"empty counter never offers to copy its definition as a consumer");
        folder.IsSelected=true;await Idle();
        check(((DataView)main.Records.ItemsSource).Count==2&&folder.Items.Count==2,"returning to the counter folder restores definitions without duplicate nodes");
        main.Close();App.SetTheme("Dark");
    }
}
