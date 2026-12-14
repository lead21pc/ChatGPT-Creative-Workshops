using System.Windows;
using Microsoft.Win32;

public partial class Host : Window
{
    Workspace? space;
    Review review=new();
    Codex? client;
    CancellationTokenSource? running;


    [STAThread]
    public static int Main(string[] args)
    {
        var app=new Application();
        var host=new Host(args is ["--test"] or ["--smoke"] or ["--fthkey-probe"]);
        if(args is ["--test"] or ["--smoke"]) host.ContentRendered+=async (_,_)=>await host.Verify(args[0]=="--smoke");
        if(args is ["--fthkey-probe"]) host.ContentRendered+=(_,_)=>host.Try(host.StartFTHkeyProbe);
        return app.Run(host);
    }

    public Host(bool test=false)
    {
        testing=test;
        InitializeComponent();
        readingTimer.Tick+=(_,_)=>Try(UpdateReading);
        Efforts.SelectionChanged+=(_,_)=>{if(Efforts.SelectedItem is string level)prefs.Effort=level;};
        Archive.Click+=(_,_)=>FilterChanged(this,null);

        Disconnect();
        ClearPreview();
        Startup();
        Loaded+=(_,_)=>{if(space==null)FolderPath.Focus();};
        Closing+=(_,e)=>{
            e.Cancel=true;
            Try(()=>{
                if(!CloseDocuments()) return;
                running?.Cancel();
                Try(SaveSession);
                e.Cancel=false;
            });
        };
        Closed+=(_,_)=>{readingTimer.Stop();filtering?.Cancel();Disconnect();};
        var timer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
        timer.Tick+=(_,_)=>{
            if(running==null && client is {Alive:false}) {Disconnect();Status.Text="Codex đã dừng. Kết nối lại để tiếp tục.";}
        };
        timer.Start();
        Closed+=(_,_)=>timer.Stop();
    }
    void UpdateState()
    {
        UpdateLocation();
        Counts.Text=$"{Documents.Count(d=>d.Dirty)} chưa lưu   ·   Canon {(review.Canon==null?"—":"✓")}   ·   Bản sửa {(review.Pending==null?"—":"1")}";
        CanonLabel.Text=review.Canon==null?"Chưa nhận canon":"ACCEPTED CANON";
        CanonButton.Content=review.Canon==null?"Nhận canon":"Thay canon đã nhận";
        Accepted.Text=review.Canon??"";
    }
    void Try(Action action)
    {
        try { action(); }
        catch(Exception ex) { Report(ex); }
    }
    void Report(Exception ex)
    {
        Status.Text=ex.Message;
        if(ex is not StaleException || Active is not {} d) return;
        if(review.Pending?.Source==d.Saved) ClearPreview();
        d.Stale=true;Stale.Visibility=Visibility.Visible;
    }
    void SelectRoot(string path)
    {
        var next=Workspace.Select(path);
        var git=ReadGit(next);
        if(!CloseDocuments()) return;
        Disconnect();
        bool restore=prefs.Restore && string.Equals(prefs.Roots.FirstOrDefault(),next.Root,StringComparison.OrdinalIgnoreCase);
        Preferences.Remember(prefs.Roots,next.Root,5);
        space=next;
        Welcome.Visibility=Visibility.Collapsed;
        Shell.Visibility=Visibility.Visible;
        ResetChats();ResetDecisions();
        review=new();
        rootGit=GitInfo.Text=git;
        Tabs.Items.Clear();
        foreach(var box in new[]{Draft,Accepted,Input,Query,ReplaceWith,Line})
        {box.Clear();box.IsUndoEnabled=false;box.IsUndoEnabled=true;}
        Search.Visibility=Visibility.Collapsed;
        Stale.Visibility=Visibility.Collapsed;
        ClearPreview();
        LocationLabel.ToolTip=$"{next.Root}     /     Git · {next.GitLabel}";
        LocationLabel.Text=Path.GetFileName(next.Root);
        Status.Text=next.GitError??"Nhấp đúp vào tệp để mở.";
        Browse(Tree,next.Root);
        if(restore){
            foreach(var item in prefs.Open.Where(File.Exists)){
                try {OpenFile(item);}catch(Exception ex){Status.Text=ex.Message;}
            }
            if(prefs.Active is {} activePath && Documents.FirstOrDefault(d=>d.Saved.PathName.Equals(activePath,StringComparison.OrdinalIgnoreCase)) is {} activeTab)
                Tabs.SelectedItem=activeTab;
        }
        prefs.Open=[];prefs.Active=null;
        Title="FTH Host   /   "+Path.GetFileName(next.Root);
    }
    void PathKey(object s,System.Windows.Input.KeyEventArgs e)
    {
        if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;FromPath(s,e);}
    }
    void FromPath(object s,RoutedEventArgs e)=>Try(()=>SelectRoot(FolderPath.Text.Trim().Trim('"')));
    void Choose(object s,RoutedEventArgs e)=>Try(()=>{
        var dialog=new OpenFolderDialog();
        if(dialog.ShowDialog(this)==true && (space==null ||
            MessageBox.Show("Bắt đầu phiên mới và bỏ lịch sử cùng canon trong phiên?","FTH",MessageBoxButton.YesNo)==MessageBoxResult.Yes))
            SelectRoot(dialog.FolderName);
    });

}
