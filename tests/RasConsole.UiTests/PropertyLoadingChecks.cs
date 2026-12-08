using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RasConsole.Core.Models;
using RasConsole.Core.Operations;
using RasConsole.Core.Rac;
using RasConsole.Desktop;
using RasConsole.Desktop.Views;

internal static class PropertyLoadingChecks
{
    internal static async Task Run(MainWindow main,string root,string output,Action<bool,string> check)
    {
        var fixture=new ConsoleFixture();var probe=new Probe(fixture);var service=new AdministrationService(probe,fixture.Service(root).Capabilities,new());
        var record=new RacRecord { ["name"]="Типовой профиль" };var dialog=new FormDialog(main,"Чтение параметров"){Width=720,Height=420};bool applied=false;
        Task<bool> Open(FormDialog card) => (Task<bool>)typeof(MainWindow).GetMethod("ShowObjectProperties",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(main,[card,service,Sections.Profiles,new AdminContext(Cluster:ConsoleFixture.ClusterId),record,(Action<RacRecord>)(_=>applied=true)])!;
        probe.Fail=true;var opening=Open(dialog);await Task.Delay(70);check(main.Dialogs.Depth==1&&dialog.IsLoading&&!dialog.Submit.IsEnabled&&!applied,"properties open immediately while asynchronous read is pending");App.SetTheme("Light");Program.Render(main,Path.Combine(output,"loading-Light.png"),1000,620);await Task.Delay(350);
        var retry=dialog.Actions.Children.OfType<Button>().Single(b=>b.Content?.ToString()=="Повторить чтение");check(retry.IsVisible&&dialog.Error.Text.Length>0&&!dialog.Submit.IsEnabled,"read failure keeps card and offers retry");Program.Render(main,Path.Combine(output,"read-error-Light.png"),1000,620);probe.Fail=false;retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(400);check(applied&&dialog.Submit.IsEnabled&&!dialog.IsLoading,"retry loads properties before enabling writes");dialog.Close();await opening;
        probe.Delay=800;var cancelled=new FormDialog(main,"Отмена чтения");var pending=Open(cancelled);await Task.Delay(50);cancelled.Close();await pending;check(probe.Cancelled,"closing properties cancels pending read");
        probe.Delay=30;main.InstallWorkspace(service,fixture.Clusters,serverId:"tree-check");await Task.Delay(60);
        var server=((TreeViewItem)main.Navigation.Items[0]).Items.OfType<TreeViewItem>().Single(n=>n.Uid=="tree-check");var cluster=(TreeViewItem)((TreeViewItem)server.Items[0]).Items[0];cluster.IsExpanded=true;
        var bases=cluster.Items.OfType<TreeViewItem>().Single(n=>ConsolePresentation.HeaderText(n)==Sections.Infobases.Title);bases.IsExpanded=true;await Task.Delay(100);var database=(TreeViewItem)bases.Items[0];var other=(TreeViewItem)bases.Items[1];
        InfobaseStatus State(TreeViewItem item)=>(InfobaseStatus)item.Tag.GetType().GetProperty("Restrictions")!.GetValue(item.Tag)!;
        check(probe.InfobaseReads==0&&State(database).SessionsDenied is null,"expanding base list reserves unknown flags without reading every database");database.IsSelected=true;await Task.Delay(150);check(probe.InfobaseReads==1&&State(database).ScheduledJobsDenied is null,"selecting a database reads restrictions without properties and preserves unknown on denied access");
        var vault=(CredentialVault)typeof(MainWindow).GetField("credentialVault",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;await vault.SaveBaseAsync("tree-check",ConsoleFixture.ClusterId,"21111111-2222-3333-4444-555555555555","BaseAdmin","test-password",false);
        other.IsSelected=true;await Task.Delay(100);database.IsSelected=true;await Task.Delay(400);Console.WriteLine($"TREE reads={probe.InfobaseReads} jobs={State(database).ScheduledJobsDenied} sessions={State(database).SessionsDenied} status={main.Status.Text}");check(State(database).ScheduledJobsDenied==true&&State(database).SessionsDenied==false&&State(other).SessionsDenied is null,"tree indicators use per-base credentials and do not leak states to another database");
        foreach(var theme in new[]{"Light","Dark"}) {App.SetTheme(theme);Program.Render(main,Path.Combine(output,"tree-known-"+theme+".png"),1440,900);State(database).Unavailable();Program.Render(main,Path.Combine(output,"tree-unknown-"+theme+".png"),1000,620);State(database).Load(new RacRecord{["scheduled-jobs-deny"]="on",["sessions-deny"]="off"});}
    }
    private sealed class Probe(IRacTransport inner):IRacTransport
    {
        public bool Fail,Cancelled;public int Delay=250,InfobaseReads;
        public async Task<string> ExecuteAsync(IReadOnlyList<string> command,IReadOnlyDictionary<string,string>? options=null,CancellationToken cancellationToken=default)
        {
            try{await Task.Delay(Delay,cancellationToken);}catch(OperationCanceledException){Cancelled=true;throw;}
            if(Fail)throw new IOException("Сервер недоступен. Повторите чтение.");
            if(string.Join(' ',command)=="infobase info") {InfobaseReads++;if(options?.GetValueOrDefault("infobase-pwd")!="test-password")throw new RacException("Ошибка авторизации базы");return string.Join("\n", new Dictionary<string,string> { ["infobase"]=options["infobase"], ["name"]="Информационная база",["scheduled-jobs-deny"]="on",["sessions-deny"]="off" }.Select(p=>p.Key.PadRight(42)+" : "+p.Value))+"\n";}
            return await inner.ExecuteAsync(command,options,cancellationToken);
        }
    }
}
