using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

public partial class Host : Window
{
    Workspace? space;
    Review review=new();
    bool comparingDiff;
    IFthProvider? client;
    CancellationTokenSource? running;


    [STAThread]
    public static int Main(string[] args)
    {
        if(args is ["--m3-test"]) return M3Checks.Run();
        if(args is ["--m25-test"]) return VerificationChecks.Run();
        if(args is ["--m2-test"]) return AntiDriftChecks.Run();
        if(args is ["--semantic-live"]) return SemanticChecks.Live().GetAwaiter().GetResult();
        if(args is ["--semantic-test"]) return SemanticChecks.Run();
        if(args is ["--broker-test"]) return BrokerChecks.Run();
        if(args is ["--provider-test"]) return ProviderChecks.Run();
        if(args.Length>=1 && args[0]=="--provider-live") return ProviderChecks.Live(args.Skip(1).ToArray()).GetAwaiter().GetResult();
        var app=new Application();
        var host=new Host(args is ["--test"] or ["--test-en"] or ["--smoke"] or ["--fthkey-probe"],args is ["--test-en"]?"en":"vi");
        if(args is ["--test"] or ["--test-en"] or ["--smoke"]) host.ContentRendered+=async (_,_)=>await host.Verify(args[0]=="--smoke");
        if(args is ["--fthkey-probe"]) host.ContentRendered+=(_,_)=>host.Try(host.StartFTHkeyProbe);
        return app.Run(host);
    }

    public Host(bool test=false,string testLanguage="vi")
    {
        testing=test;
        if(!testing)prefs=Preferences.Read(Preferences.Location);
        else prefs.Language=testLanguage;
        Ui.Initialize(Application.Current,prefs.Language);
        InitializeComponent();
        foreach(var (value,label) in new[]{(FthOperation.Discussion,"Thảo luận"),(FthOperation.VerifiedCurrentLore,"Tra cứu hiện hành có kiểm chứng"),(FthOperation.FormalAudit,"Kiểm toán chính thức"),(FthOperation.SeedExtraction,"Rút hạt nhân chức năng"),(FthOperation.PrimitiveDecomposition,"Tách thành phần chức năng"),(FthOperation.CandidateComparison,"So sánh phương án"),(FthOperation.Localization,"Áp vào phạm vi hiện hành"),(FthOperation.ImplementationProposal,"Đề xuất triển khai"),(FthOperation.Simulation,"Mô phỏng")})
            OperationPicker.Items.Add(new ComboBoxItem{Content=label,Tag=value});
        OperationPicker.SelectedIndex=0;
        readingTimer.Tick+=(_,_)=>Try(UpdateReading);
        syncingProvider=true;
        Providers.ItemsSource=ProviderCatalog.All;
        Providers.SelectedItem=ProviderCatalog.Find(prefs.Provider);
        syncingProvider=false;
        UpdateKeyButton();
        Efforts.SelectionChanged+=(_,_)=>{if(!syncingModel && Efforts.SelectedItem is string level)prefs.Effort=level;};
        Tabs.PreviewMouseWheel+=TabHeaderWheel;
        Tabs.SizeChanged+=(_,_)=>{if(Active!=null)Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,()=>Active?.BringIntoView());};
        Shell.SizeChanged+=(_,_)=>ClampSidePanes();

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
        Closed+=(_,_)=>{readingTimer.Stop();try{filtering?.Cancel();}catch(ObjectDisposedException){}filtering=null;try{workspaceSearching?.Cancel();}catch(ObjectDisposedException){}workspaceSearching=null;Disconnect();};
        var timer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
        timer.Tick+=(_,_)=>{
            if(running==null && client is {Alive:false}) {Disconnect();Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Nhà cung cấp đã dừng. Kết nối lại để tiếp tục."));}
        };
        timer.Start();
        Closed+=(_,_)=>timer.Stop();
    }
    void UpdateState()
    {
        UpdateLocation();
        UpdateDocumentStates();
        int dirtyCount=Documents.Count(d=>d.Dirty);
        Ui.Bind(Counts,TextBlock.TextProperty,()=>dirtyCount==0?"":Ui.Format("{0} chưa lưu",dirtyCount));
        bool hasCanon=review.Canon!=null;
        Ui.Bind(CanonLabel,TextBlock.TextProperty,()=>hasCanon?Ui.Text("CANON ĐÃ CHẤP NHẬN"):Ui.Text("CHƯA CHẤP NHẬN CANON"));
        Ui.Bind(CanonButton,System.Windows.Controls.ContentControl.ContentProperty,()=>hasCanon?Ui.Text("Thay thế Canon"):Ui.Text("Chấp nhận Canon"));
        CanonAcceptedBadge.Visibility=hasCanon?Visibility.Visible:Visibility.Collapsed;
        CanonNotWrittenBadge.Visibility=hasCanon?Visibility.Visible:Visibility.Collapsed;
        Accepted.Text=review.Canon??"";
        Ui.Bind(ReviewStatusText,TextBlock.TextProperty,()=>review.Pending!=null && review.After!=null?Ui.Text("Chờ duyệt ghi"):
            review.Pending!=null?Ui.Text("Đang tạo đề xuất…"):
            ReviewBlockedStrip.Visibility==Visibility.Visible?Ui.Text("Đã chặn ghi"):
            comparingDiff?Ui.Text("So sánh tệp"):Ui.Text("Chưa có đề xuất"));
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
        if(review.Pending?.Source==d.Saved) { ClearPreview(); SetReviewBlocked(()=>Ui.Text("Không thể ghi · tệp trên đĩa đã thay đổi.")); }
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
        rootGit=git;DisplayGit();
        Tabs.Items.Clear();
        foreach(var box in new[]{Draft,Accepted,Input,Query,ReplaceWith,Line})
        {box.Clear();box.IsUndoEnabled=false;box.IsUndoEnabled=true;}
        Search.Visibility=Visibility.Collapsed;
        ReadOnlyStrip.Visibility=Visibility.Collapsed;
        Stale.Visibility=Visibility.Collapsed;
        comparingDiff=false;
        ResetWorkspaceSearch();
        SyncSettingsUI();
        ClearPreview();
        UpdateDocumentStates();
        LocationLabel.ToolTip=$"{next.Root}     /     Git · {next.GitLabel}";
        LocationLabel.Text=Path.GetFileName(next.Root);
        Ui.Bind(Status,TextBlock.TextProperty,()=>next.GitError??Ui.Text("Nhấp đúp vào tệp để mở."));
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
            MessageBox.Show(Ui.Text("Bắt đầu phiên mới và bỏ lịch sử cùng canon trong phiên?"),"FTH",MessageBoxButton.YesNo)==MessageBoxResult.Yes))
            SelectRoot(dialog.FolderName);
    });

    double leftSavedWidth=260, rightSavedWidth=396;
    bool leftCollapsed, rightCollapsed;
    void ShowRightPanel(int? tabIndex=null)
    {
        if(rightCollapsed) ToggleRightPane();
        if(tabIndex is int i) PanelTabs.SelectedIndex=i;
    }
    void ClampSidePanes()
    {
        double total=Shell.ActualWidth;
        if(total<=0) return;
        double splitters=(leftCollapsed?0:6)+(rightCollapsed?0:6);
        double budget=total-splitters-CenterCol.MinWidth;
        if(budget<=0) return;
        if(!leftCollapsed && !rightCollapsed) {
            double lw=LeftCol.Width.IsAbsolute?LeftCol.Width.Value:LeftCol.ActualWidth;
            double rw=RightCol.Width.IsAbsolute?RightCol.Width.Value:RightCol.ActualWidth;
            if(lw<=0) lw=260;
            if(rw<=0) rw=396;
            double excess=lw+rw-budget;
            if(excess>0) {
                double shrinkR=Math.Min(excess,Math.Max(0,rw-RightCol.MinWidth));
                rw-=shrinkR;
                excess-=shrinkR;
                double shrinkL=Math.Min(excess,Math.Max(0,lw-LeftCol.MinWidth));
                lw-=shrinkL;
                RightCol.Width=new GridLength(Math.Clamp(rw,RightCol.MinWidth,RightCol.MaxWidth));
                LeftCol.Width=new GridLength(Math.Clamp(lw,LeftCol.MinWidth,LeftCol.MaxWidth));
            }
        } else if(!leftCollapsed) {
            double lw=LeftCol.Width.IsAbsolute?LeftCol.Width.Value:LeftCol.ActualWidth;
            if(lw>budget) LeftCol.Width=new GridLength(Math.Clamp(budget,LeftCol.MinWidth,LeftCol.MaxWidth));
        } else if(!rightCollapsed) {
            double rw=RightCol.Width.IsAbsolute?RightCol.Width.Value:RightCol.ActualWidth;
            if(rw>budget) RightCol.Width=new GridLength(Math.Clamp(budget,RightCol.MinWidth,RightCol.MaxWidth));
        }
    }
    void ToggleLeftClick(object s,RoutedEventArgs e)=>ToggleLeftPane();
    void ToggleRightClick(object s,RoutedEventArgs e)=>ToggleRightPane();
    void ToggleLeftPane()
    {
        if(!leftCollapsed) {
            if(LeftCol.ActualWidth>=210) leftSavedWidth=LeftCol.ActualWidth;
            leftCollapsed=true;
            LeftPane.Visibility=Visibility.Collapsed;
            LeftSplitter.Visibility=Visibility.Collapsed;
            LeftCol.MinWidth=0;LeftCol.Width=new GridLength(0);LeftSplitterCol.Width=new GridLength(0);
        } else {
            leftCollapsed=false;
            LeftPane.Visibility=Visibility.Visible;
            LeftSplitter.Visibility=Visibility.Visible;
            LeftSplitterCol.Width=new GridLength(6);
            LeftCol.MinWidth=210;LeftCol.Width=new GridLength(Math.Clamp(leftSavedWidth,210,420));
            ClampSidePanes();
        }
        ToggleLeftButton.Opacity=leftCollapsed?0.55:1.0;
    }
    void ToggleRightPane()
    {
        if(!rightCollapsed) {
            if(RightCol.ActualWidth>=330) rightSavedWidth=RightCol.ActualWidth;
            rightCollapsed=true;
            RightPane.Visibility=Visibility.Collapsed;
            RightSplitter.Visibility=Visibility.Collapsed;
            RightCol.MinWidth=0;RightCol.Width=new GridLength(0);RightSplitterCol.Width=new GridLength(0);
        } else {
            rightCollapsed=false;
            RightPane.Visibility=Visibility.Visible;
            RightSplitter.Visibility=Visibility.Visible;
            RightSplitterCol.Width=new GridLength(6);
            RightCol.MinWidth=330;RightCol.Width=new GridLength(Math.Clamp(rightSavedWidth,330,640));
            ClampSidePanes();
        }
        ToggleRightButton.Opacity=rightCollapsed?0.55:1.0;
    }
    void MoreActionsClick(object s,RoutedEventArgs e)
    {
        if(MoreActionsButton.ContextMenu is not {} menu) return;
        menu.PlacementTarget=MoreActionsButton;
        menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen=true;
    }
    void GoLineMenuClick(object s,RoutedEventArgs e){ShowFind(s,e);Line.Focus();}

}
