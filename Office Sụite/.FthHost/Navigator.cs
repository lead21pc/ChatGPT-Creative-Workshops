using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

record Hit(string Name,string PathName="",int Line=0,string Match="",Action? Command=null,string RelativePath="",string Excerpt="")
{
    public string Title=>Command==null?Name:Ui.Text(Name);
    public string Location=>Ui.Format("{0}  ·  dòng {1}",RelativePath,Line);
}
static class Sources
{
    public static bool Visible(FileSystemInfo f,bool archive=false)=>!f.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
        !new[]{".git","bin","obj","__pycache__"}.Contains(f.Name,StringComparer.OrdinalIgnoreCase) &&
        (archive || !f.Name.Equals("Source_Archive",StringComparison.OrdinalIgnoreCase));
    public static IEnumerable<string> Files(string folder,bool archive,CancellationToken token)
    {
        foreach(var f in new DirectoryInfo(folder).EnumerateFileSystemInfos()){
            token.ThrowIfCancellationRequested();
            if(!Visible(f,archive))continue;
            if(f is DirectoryInfo) {foreach(var name in Files(f.FullName,archive,token))yield return name;}
            else yield return f.FullName;
        }
    }
    public static Hit[] Quick(string root,IEnumerable<string> files,string q)=>files
        .Select(f=>new Hit(Path.GetRelativePath(root,f),f)).Where(h=>h.Title.Contains(q,StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(h=>Path.GetFileName(h.Title).StartsWith(q,StringComparison.OrdinalIgnoreCase)).ThenBy(h=>h.Title.Length).Take(150).ToArray();
    public static IEnumerable<Hit> Search(Workspace w,string q,bool archive,CancellationToken token)
    {
        foreach(var file in Files(w.Root,archive,token)){
            if(Path.GetExtension(file).ToLowerInvariant() is not (".md" or ".txt" or ".json" or ".yaml" or ".yml" or ".toml" or ".csv"))continue;
            int n=0;
            foreach(var line in File.ReadLines(w.Target(file))){
                token.ThrowIfCancellationRequested();n++;
                int pos=line.IndexOf(q,StringComparison.OrdinalIgnoreCase);
                if(pos<0)continue;
                int start=Math.Max(0,pos-36);
                var rel=Path.GetRelativePath(w.Root,file);
                var excerpt=line.Substring(start,Math.Min(132,line.Length-start)).Trim();
                yield return new($"{rel}  ·  {n}    {excerpt}",file,n,q,RelativePath:rel,Excerpt:excerpt);
            }
        }
    }
}
public partial class Host
{
    TreeViewItem opened=new(),recent=new();
    TreeViewItem Group(ItemsControl parent,string title,bool expand=false)
    {
        var label=new TextBlock{TextTrimming=TextTrimming.CharacterEllipsis};
        Ui.Bind(label,TextBlock.TextProperty,()=>Ui.Text(title));
        var node=new TreeViewItem{Header=label,IsExpanded=expand,FontWeight=FontWeights.SemiBold};
        parent.Items.Add(node);return node;
    }
    void Node(ItemsControl parent,string path)
    {
        var label=new TextBlock{Text=Path.GetFileName(path),TextTrimming=TextTrimming.CharacterEllipsis};
        var node=new TreeViewItem{Header=label,ToolTip=Path.GetRelativePath(Current.Root,path),Tag=path,FontWeight=FontWeights.Normal};
        if(Directory.Exists(path)){
            node.Items.Add("…");
            node.Expanded+=(_,e)=>{if(e.OriginalSource==node)Try(()=>Browse(node,Current.Target(path)));};
        } else {
            if(Current.Writable(path))node.SetResourceReference(ForegroundProperty,"Accent");
            node.MouseDoubleClick+=(_,e)=>{e.Handled=true;Try(()=>OpenFile(path));};
            node.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Try(()=>OpenFile(path,true));}};
        }
        parent.Items.Add(node);
    }
    void RecentNodes()
    {
        if(space==null)return;
        opened.Items.Clear();recent.Items.Clear();
        foreach(var d in Documents) Node(opened,d.Saved.PathName);
        foreach(var path in prefs.Recent.Where(File.Exists)){
            try{Node(recent,Current.Target(path));}catch(IOException){}
        }
    }
    void Browse(ItemsControl parent,string folder)
    {
        parent.Items.Clear();
        var files=new DirectoryInfo(folder).EnumerateFileSystemInfos().Where(f=>Sources.Visible(f))
            .OrderBy(f=>f is DirectoryInfo?0:1).ThenBy(f=>f.Name).ToArray();
        if(parent==Tree){
            opened=Group(Tree,"Đang mở",true);
            var lore=Group(Tree,"Lore",true);
            var controls=Group(Tree,"Điều khiển");
            recent=Group(Tree,"Gần đây");
            RecentNodes();
            foreach(var g in files.Where(f=>f is FileInfo && f.Name.Length>3 && char.IsDigit(f.Name[0]) && char.IsDigit(f.Name[1]) && f.Name[2]=='_')
                .GroupBy(f=>f.Name[0])){
                var section=Group(lore,g.Key switch{'0'=>"00   Chung",'1'=>"10   AetherFire",'2'=>"20   Hoa Nguyệt",'3'=>"30   RF",'4'=>"40   Matriarch’s Lament",'9'=>"90   Hồ sơ",_=>g.Key+"0"});
                foreach(var f in g) Node(section,f.FullName);
            }
            foreach(var f in files.Where(f=>new[]{" CI","Router","Pipeline","Anti-Drift","RP Module"}.Any(k=>f.Name.Contains(k,StringComparison.OrdinalIgnoreCase))))Node(controls,f.FullName);
            parent=Group(Tree,"Workspace");
        }
        foreach(var f in files)Node(parent,f.FullName);
    }
    string picker="";
    CancellationTokenSource? filtering;
    CancellationTokenSource? workspaceSearching;
    void SelectNavigatorMode(string tag,bool expandLeft=true)
    {
        if(expandLeft && leftCollapsed)ToggleLeftPane();
        foreach(ListBoxItem item in NavModes.Items)
            if((string?)item.Tag==tag){NavModes.SelectedItem=item;break;}
    }
    void NavModeChanged(object s,SelectionChangedEventArgs e)
    {
        if(NavFilesPane==null || NavSearchPane==null || NavOutlinePane==null || NavSettingsPane==null)return;
        var tag=(NavModes.SelectedItem as ListBoxItem)?.Tag as string ?? "Files";
        NavFilesPane.Visibility=tag=="Files"?Visibility.Visible:Visibility.Collapsed;
        NavSearchPane.Visibility=tag=="Search"?Visibility.Visible:Visibility.Collapsed;
        NavOutlinePane.Visibility=tag=="Outline"?Visibility.Visible:Visibility.Collapsed;
        NavSettingsPane.Visibility=tag=="Settings"?Visibility.Visible:Visibility.Collapsed;
        GitStrip.Visibility=tag=="Settings"?Visibility.Collapsed:Visibility.Visible;
        if(tag=="Settings")SyncSettingsUI();
    }
    void QuickClick(object s,RoutedEventArgs e)=>ShowPicker("Tìm tệp");
    void GlobalClick(object s,RoutedEventArgs e)
    {
        if(space==null)return;
        SelectNavigatorMode("Search",expandLeft:true);
        WorkspaceQuery.Focus();
        WorkspaceQuery.SelectAll();
    }
    void ResetWorkspaceSearch()
    {
        var old=workspaceSearching;
        workspaceSearching=null;
        try{old?.Cancel();}catch(ObjectDisposedException){}
        WorkspaceQuery.Text="";
        WorkspaceArchive.IsChecked=false;
        WorkspaceResults.ItemsSource=null;
        Ui.Bind(WorkspaceSearchStatus,TextBlock.TextProperty,()=>Ui.Text("Tìm trong tệp trên đĩa"));
    }
    void WorkspaceQueryChanged(object s,TextChangedEventArgs e)=>RunWorkspaceSearch(debounce:true);
    void WorkspaceArchiveClick(object s,RoutedEventArgs e)=>RunWorkspaceSearch(debounce:false);
    async void RunWorkspaceSearch(bool debounce)
    {
        if(space==null)return;
        var prev=workspaceSearching;
        workspaceSearching=null;
        try{prev?.Cancel();}catch(ObjectDisposedException){}
        var q=WorkspaceQuery.Text;var w=Current;bool archive=WorkspaceArchive.IsChecked==true;
        if(string.IsNullOrEmpty(q)){
            WorkspaceResults.ItemsSource=null;
            Ui.Bind(WorkspaceSearchStatus,TextBlock.TextProperty,()=>Ui.Text("Tìm trong tệp trên đĩa"));
            return;
        }
        using var cts=new CancellationTokenSource();
        workspaceSearching=cts;
        var token=cts.Token;
        Ui.Bind(WorkspaceSearchStatus,TextBlock.TextProperty,()=>Ui.Text("Đang tìm trên đĩa…"));
        try{
            if(debounce)await Task.Delay(130,token);
            var hits=await Task.Run(()=>Sources.Search(w,q,archive,token).Take(500).ToArray(),token);
            token.ThrowIfCancellationRequested();
            WorkspaceResults.ItemsSource=hits;
            WorkspaceResults.SelectedIndex=hits.Length>0?0:-1;
            Ui.Bind(WorkspaceSearchStatus,TextBlock.TextProperty,()=>hits.Length==0?Ui.Text("Không tìm thấy kết quả trên đĩa."):Ui.Format("{0} kết quả trên đĩa · ↑ ↓ chọn · Enter mở",hits.Length));
        }catch(OperationCanceledException){}catch(Exception ex){if(!token.IsCancellationRequested)WorkspaceSearchStatus.Text=ex.Message;}
        finally{if(workspaceSearching==cts)workspaceSearching=null;}
    }
    void WorkspaceSearchKey(object s,KeyEventArgs e)
    {
        if(e.Key==Key.Escape){e.Handled=true;Active?.View.Focus();return;}
        if(e.Key==Key.Enter){e.Handled=true;OpenWorkspaceHit(true);return;}
        if(s==WorkspaceQuery && WorkspaceResults.Items.Count>0 && (e.Key==Key.Up||e.Key==Key.Down)){
            WorkspaceResults.SelectedIndex=Math.Clamp(WorkspaceResults.SelectedIndex+(e.Key==Key.Up?-1:1),0,WorkspaceResults.Items.Count-1);
            WorkspaceResults.ScrollIntoView(WorkspaceResults.SelectedItem);
            e.Handled=true;
        }
    }
    void WorkspaceResultClick(object s,MouseButtonEventArgs e){
        if(e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(WorkspaceResults,o) is ListBoxItem item){
            WorkspaceResults.SelectedItem=item.Content;
            OpenWorkspaceHit(false);
        }
    }
    void OpenWorkspaceHit(bool deferFocus)=>Try(()=>{
        if(WorkspaceResults.SelectedItem is not Hit hit)return;
        OpenHit(hit,deferFocus);
    });
    void CommandsClick(object s,RoutedEventArgs e)=>ShowPicker("Lệnh");
    void ShowPicker(string kind)
    {
        if(space==null)return;
        picker=kind;Ui.Bind(PickerTitle,TextBlock.TextProperty,()=>Ui.Text(kind));
        Flyout.Visibility=Visibility.Visible;
        Filter.Clear();Filter.Focus();FilterChanged(this,null);
    }
    void Outside(object s,MouseButtonEventArgs e){if(e.OriginalSource==Flyout)Dismiss(s,e);}
    void Dismiss(object s,RoutedEventArgs e)=>Dismiss(s,e,true);
    void Dismiss(object s,RoutedEventArgs e,bool focusEditor){var prev=filtering;filtering=null;try{prev?.Cancel();}catch(ObjectDisposedException){}Flyout.Visibility=Visibility.Collapsed;if(focusEditor)Active?.View.Focus();}
    Hit[] Commands()=>[
        new("Mở tệp   Ctrl+O",Command:()=>OpenClick(this,new())),new("Lưu   Ctrl+S",Command:()=>SaveClick(this,new())),
        new("Lưu hết",Command:()=>SaveAll(this,new())),new("Tìm / thay",Command:()=>ShowFind(this,new())),
        new("Tìm trong workspace",Command:()=>GlobalClick(this,new())),new("Chat mới",Command:()=>{if(running==null)NewChat(this,new());}),
        new("Kết nối provider",Command:()=>ConnectClick(this,new())),new("Đổi giao diện",Command:()=>{prefs.Theme=Themes[(Array.IndexOf(Themes,prefs.Theme)+1)%3];Theme();SaveSession();}),
        new("Tới dòng",Command:()=>{ShowFind(this,new());Line.Focus();}),new("Nạp lại tài liệu",Command:()=>Reload(this,new()))];
    async void FilterChanged(object s,TextChangedEventArgs? e)
    {
        if(Flyout.Visibility!=Visibility.Visible)return;
        var prev=filtering;
        filtering=null;
        try{prev?.Cancel();}catch(ObjectDisposedException){}
        using var cts=new CancellationTokenSource();
        filtering=cts;
        var token=cts.Token;
        var q=Filter.Text;var kind=picker;var w=Current;
        Results.ItemsSource=null;Ui.Bind(Hint,TextBlock.TextProperty,()=>Ui.Text("Đang tìm…"));
        try{
            await Task.Delay(130,token);
            var hits=kind=="Lệnh"?Commands().Where(h=>h.Title.Contains(q,StringComparison.OrdinalIgnoreCase)).ToArray():
                await Task.Run(()=>Sources.Quick(w.Root,Sources.Files(w.Root,false,token),q),token);
            token.ThrowIfCancellationRequested();
            Results.ItemsSource=hits;Results.SelectedIndex=0;
            Ui.Bind(Hint,TextBlock.TextProperty,()=>hits.Length==0?Ui.Text("Không tìm thấy."):Ui.Format("Hiển thị {0}   ·   ↑ ↓ chọn   ·   Enter mở   ·   Esc đóng",hits.Length));
        }catch(OperationCanceledException){}catch(Exception ex){if(!token.IsCancellationRequested)Hint.Text=ex.Message;}
        finally{if(filtering==cts)filtering=null;}
    }
    void PickerKey(object s,KeyEventArgs e)
    {
        if(e.Key==Key.Enter){e.Handled=true;Pick(true);}
        if(s==Filter && Results.Items.Count>0 && (e.Key==Key.Up||e.Key==Key.Down)){
            Results.SelectedIndex=Math.Clamp(Results.SelectedIndex+(e.Key==Key.Up?-1:1),0,Results.Items.Count-1);
            Results.ScrollIntoView(Results.SelectedItem);e.Handled=true;
        }
    }
    void PickClick(object s,MouseButtonEventArgs e){
        if(e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(Results,o) is ListBoxItem item){
            Results.SelectedItem=item.Content;Pick(false);
        }
    }
    void Pick(bool deferFocus=false)=>Try(()=>{
        if(Results.SelectedItem is not Hit hit)return;
        Dismiss(this,new(),false);
        OpenHit(hit,deferFocus);
    });
    void OpenHit(Hit hit,bool deferFocus)
    {
        if(hit.Command!=null){hit.Command();return;}
        OpenFile(hit.PathName,deferFocus);
        if(hit.Line==0)return;
        int offset=-1;
        if(hit.Line<=Editor.LineCount){
            var line=Editor.Document.GetLineByNumber(hit.Line);
            offset=Editor.Text.IndexOf(hit.Match,line.Offset,line.Length,StringComparison.OrdinalIgnoreCase);
        }
        if(offset<0){Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Nội dung đang mở khác kết quả tìm trên đĩa."));return;}
        Jump(hit.Line,offset,hit.Match.Length,deferFocus);
    }
}
