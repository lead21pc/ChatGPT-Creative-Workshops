using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using Microsoft.Win32;

sealed class DocumentTab:TabItem
{
    public Basis Saved {get;private set;}
    public TextEditor View {get;}=new() { ShowLineNumbers=true, FontFamily=new FontFamily("Consolas"), FontSize=16,
        WordWrap=true, Padding=new Thickness(8), IsReadOnly=false };
    public bool Dirty=>View.Text!=Saved.Text;
    public string Relative=>Path.GetRelativePath(Saved.Space.Root,Saved.PathName);
    public bool Stale;
    readonly FTHkeyController fthkey;
    public Grid Surface {get;}=new();
    public FlowDocumentScrollViewer Preview {get;}=new(){IsToolBarVisible=false,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    public TextBlock Label {get;}=new(){MaxWidth=158,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    public DocumentTab(Basis basis,Action<DocumentTab> close)
    {
        SetResourceReference(StyleProperty,typeof(TabItem));
        Saved=basis;
        View.IsReadOnly=!basis.Space.Writable(basis.PathName);
        fthkey=new FTHkeyController(View);
        Surface.ColumnDefinitions.Add(new());
        Surface.ColumnDefinitions.Add(new());
        Grid.SetColumn(Preview,1);
        Surface.Children.Add(View);Surface.Children.Add(Preview);
        Content=Surface;
        ToolTip=basis.PathName;
        var header=new StackPanel{Orientation=Orientation.Horizontal};
        var button=new Button{Content="×",Padding=new Thickness(4,0,4,0),MinHeight=18,ToolTip="Đóng · Ctrl+W"};
        button.Click+=(_,_)=>close(this);
        header.Children.Add(Label);header.Children.Add(button);Header=header;
        header.MouseDown+=(_,e)=>{if(e.ChangedButton==MouseButton.Middle) close(this);};
        View.TextArea.TextView.Options.HighlightCurrentLine=true;
        LoadBasis(basis);
    }
    public void LoadBasis(Basis basis)
    {
        fthkey.Reset();
        Saved=basis;
        if(View.Text!=basis.Text) View.Text=basis.Text;
        Caption();
    }
    public void Caption()=>Label.Text=(Dirty?"● ":"")+(View.IsReadOnly?"◇ ":"")+Path.GetFileName(Relative);
}

public partial class Host
{
    IEnumerable<DocumentTab> Documents=>Tabs.Items.Cast<DocumentTab>();
    DocumentTab? Active=>Tabs.SelectedItem as DocumentTab;
    Basis? file=>Active?.Saved;
    TextEditor Editor=>Active!.View;
    Workspace Current=>space??throw new IOException("Chọn FTH trước.");

    void RefreshTree(object s,RoutedEventArgs e)=>Try(()=>Browse(Tree,Current.Root));
    void OpenClick(object s,RoutedEventArgs e)=>Try(()=>{
        var dialog=new OpenFileDialog{InitialDirectory=Current.Root,Filter="Văn bản|*.md;*.txt;*.json|Tất cả|*.*",Multiselect=true};
        if(dialog.ShowDialog(this)==true) foreach(var path in dialog.FileNames) OpenFile(path);
    });
    void OpenFile(string path) => OpenFile(path, false);
    void FocusEditorDeferred() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => {
        if (Active != null && !Flyout.IsVisible) Active.View.Focus();
    });
    void OpenFile(string path, bool deferFocus)
    {
        path=Current.Target(path);
        var doc=Documents.FirstOrDefault(d=>d.Saved.PathName.Equals(path,StringComparison.OrdinalIgnoreCase));
        if(doc==null)
        {
            doc=new DocumentTab(Basis.Read(Current,path),d=>Try(()=>{if(CanClose(d))Tabs.Items.Remove(d);RecentNodes();}));
            StyleDocument(doc);
            doc.View.TextChanged+=(_,_)=>{
                if(review.Pending?.Source==doc.Saved) { ClearPreview(); Status.Text="Đã hủy đề xuất vì tệp đích thay đổi."; }
                doc.Caption();
                readingTimer.Stop();readingTimer.Start();
                UpdateState();
            };
            doc.View.TextArea.SelectionChanged+=(_,_)=>UpdateLocation();
            Tabs.Items.Add(doc);
        }
        Tabs.SelectedItem=doc;
        Preferences.Remember(prefs.Recent,path,16);
        RecentNodes();
        if (deferFocus) FocusEditorDeferred();
        else doc.View.Focus();
        Status.Text=doc.View.IsReadOnly?"Chỉ đọc · "+(Current.GitError??"Chỉ ghi lore NN_*_CURRENT.md tại gốc (00–89)."):"Chọn đoạn cần cập nhật rồi mở Canon.";
    }
    void TabChanged(object s,SelectionChangedEventArgs e)
    {
        if(e.Source!=Tabs) return;
        DisplayGit();
        Stale.Visibility=Active?.Stale==true?Visibility.Visible:Visibility.Collapsed;
        NoFile.Visibility=Active==null?Visibility.Visible:Visibility.Collapsed;
        UpdateReading();
        UpdateState();
    }
    void DisplayGit()
    {
        GitInfo.Text=rootGit+(file==null?"":"\n"+(file.Status==""?"Tệp sạch":file.Status));
    }
    void RefreshGit(object s,RoutedEventArgs e)=>Try(()=>{
        rootGit=ReadGit(Current);
        DisplayGit();
        if(file!=null)file.Check(file.Text);
        Status.Text=Current.GitError??"Đã cập nhật Git.";
    });
    string rootGit="";
    static string ReadGit(Workspace w)
    {
        if(w.GitError!=null)return w.GitError;
        var branch=Workspace.Git(w.Root,"branch","--show-current");
        int count=Workspace.Git(w.Root,"status","--porcelain=v1").Split('\n',StringSplitOptions.RemoveEmptyEntries).Length;
        return $"{(branch==""?"HEAD":branch)} · {Workspace.Git(w.Root,"rev-parse","--short","HEAD")} · {count} thay đổi";
    }
    void UpdateLocation()
    {
        var selected=Active!=null && Editor.SelectionLength>0;
        TargetInfo.ToolTip=TargetInfo.Text=selected?$"{Active!.Relative} · dòng {Row(Editor.SelectionStart)}–{Row(Editor.SelectionStart+Editor.SelectionLength-1)}":"Chọn đoạn trong lore đã lưu.";
        Excerpt.Text=selected?Editor.Document.GetText(Editor.SelectionStart,Math.Min(600,Editor.SelectionLength)):"";
        FileLabel.ToolTip=FileLabel.Text=Active is not {} d?"":$"{d.Relative}   ·   UTF-8{(d.Saved.Bom?" BOM":"")}   ·   {(d.View.IsReadOnly?"Chỉ đọc":"Soạn thảo")}   ·   Chọn {d.View.SelectionLength}";
    }
    void Save(DocumentTab d)
    {
        if(!d.Dirty) return;
        Tabs.SelectedItem=d;
        d.Saved.Write(d.View.Text);
        d.LoadBasis(Basis.Read(Current,d.Saved.PathName));
        d.Stale=false;Stale.Visibility=Visibility.Collapsed;rootGit=ReadGit(Current);DisplayGit();
        UpdateState();
        Status.Text="Đã lưu "+d.Relative;
    }
    void SaveClick(object s,RoutedEventArgs e)=>Try(()=>{if(Active!=null) Save(Active);});
    void SaveAll(object s,RoutedEventArgs e)=>Try(()=>{
        var old=Active;
        foreach(var d in Documents) Save(d);
        Tabs.SelectedItem=old;
    });
    void Reload(object s,RoutedEventArgs e)=>Try(()=>{
        if(Active is {} d && (!d.Dirty || MessageBox.Show(this,"Bỏ phần chưa lưu và nạp lại?","FTH",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes))
            ReloadFromDisk(d);
    });
    void ReloadFromDisk(DocumentTab d)
    {
        if(review.Pending?.Source==d.Saved) ClearPreview();
        d.LoadBasis(Basis.Read(Current,d.Saved.PathName));
        d.Stale=false;Stale.Visibility=Visibility.Collapsed;rootGit=ReadGit(Current);DisplayGit();
        UpdateState();
        Status.Text="Đã nạp lại "+d.Relative;
    }
    bool CanClose(DocumentTab d,Func<MessageBoxResult>? prompt=null)
    {
        if(review.Pending?.Source==d.Saved) { if(review.After==null){Status.Text="Hãy hủy lượt đang chạy trước khi đóng.";return false;} PanelTabs.SelectedIndex=2; Status.Text="Duyệt hoặc từ chối đề xuất trước khi đóng."; return false; }
        if(!d.Dirty) return true;
        Tabs.SelectedItem=d;
        var result=prompt?.Invoke()??MessageBox.Show(this,$"Lưu {d.Relative}?\nYes · Lưu    No · Bỏ thay đổi    Cancel · Quay lại","FTH",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
        if(result==MessageBoxResult.Yes) Save(d);
        return result==MessageBoxResult.No || !d.Dirty;
    }
    void CloseTab(object s,RoutedEventArgs e)=>Try(()=>{if(Active is {} d && CanClose(d)) Tabs.Items.Remove(d);RecentNodes();});
    void UndoClick(object s,RoutedEventArgs e){if(Active!=null && Editor.CanUndo) Editor.Undo();}
    void RedoClick(object s,RoutedEventArgs e){if(Active!=null && Editor.CanRedo) Editor.Redo();}
    void ShowFind(object s,RoutedEventArgs e){Search.Visibility=Visibility.Visible; Query.Focus();Query.SelectAll();}
    void HideFind(object s,RoutedEventArgs e){Search.Visibility=Visibility.Collapsed;Active?.View.Focus();}
    void FindKey(object s,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;FindNext(true);}}
    void FindClick(object s,RoutedEventArgs e)=>FindNext(false);
    void FindNext(bool deferFocus)
    {
        if(Active==null || Query.Text.Length==0) return;
        var text=Editor.Text;
        var i=text.IndexOf(Query.Text,Editor.SelectionStart+Editor.SelectionLength,StringComparison.OrdinalIgnoreCase);
        if(i<0) i=text.IndexOf(Query.Text,StringComparison.OrdinalIgnoreCase);
        if(i<0) {Status.Text="Không tìm thấy.";return;}
        Jump(Row(i),i,Query.Text.Length,deferFocus);
    }
    void ReplaceClick(object s,RoutedEventArgs e)=>Try(()=>{
        if(Active==null || Editor.IsReadOnly || Query.Text.Length==0) return;
        if(Editor.SelectedText.Equals(Query.Text,StringComparison.OrdinalIgnoreCase))
        {
            var start=Editor.SelectionStart;
            Editor.Document.Replace(start,Editor.SelectionLength,ReplaceWith.Text);
            Editor.Select(start+ReplaceWith.Text.Length,0);
        }
        FindClick(s,e);
    });
    void GoLine(object s,RoutedEventArgs e)=>GoToLine(false);
    void GoToLine(bool deferFocus)
    {
        if(Active==null || !int.TryParse(Line.Text,out int n) || n<1 || n>Editor.LineCount) {Status.Text="Số dòng không hợp lệ.";return;}
        Jump(n,Editor.Document.GetLineByNumber(n).Offset,0,deferFocus);
    }
    int Row(int offset)=>Editor.Document.GetLineByOffset(offset).LineNumber;
    void Jump(int n,int start,int length,bool deferFocus=false)
    {
        if(Mode.SelectedIndex==1)Mode.SelectedIndex=0;
        if(deferFocus)FocusEditorDeferred();
        else Editor.Focus();
        Editor.Select(start,length);Editor.ScrollToLine(n);
    }
    void Previous(object s,RoutedEventArgs e)
    {
        if(Active==null || Query.Text.Length==0)return;
        var t=Editor.Text;
        int p=t[..Editor.SelectionStart].LastIndexOf(Query.Text,StringComparison.OrdinalIgnoreCase);
        if(p<0)p=t.LastIndexOf(Query.Text,StringComparison.OrdinalIgnoreCase);
        if(p<0){Status.Text="Không tìm thấy.";return;}
        Jump(Row(p),p,Query.Text.Length);
    }
    void ReplaceAll(object s,RoutedEventArgs e)=>Try(()=>{
        if(Active==null || Editor.IsReadOnly || Query.Text.Length==0)return;
        var text=Editor.Text.Replace(Query.Text,ReplaceWith.Text,StringComparison.OrdinalIgnoreCase);
        if(text==Editor.Text){Status.Text="Không tìm thấy.";return;}
        Editor.Document.Replace(0,Editor.Document.TextLength,text);
    });
    void LineKey(object s,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;GoToLine(true);}}
    void Keep(object s,RoutedEventArgs e){Stale.Visibility=Visibility.Collapsed;Status.Text="Đã giữ bản soạn. Nạp lại trước khi ghi nếu căn cứ đã đổi.";}
    void Compare(object s,RoutedEventArgs e)=>Try(()=>{
        if(Active==null)return;
        if(review.Pending!=null)ClearPreview();
        Changes.ItemsSource=ChangeRow.Build(Editor.Text,Basis.Read(Current,file!.PathName).Text,1);
        DiffLabel.Text="− Bản soạn   + Trên đĩa · "+Active.Relative;
        PanelTabs.SelectedIndex=2;
    });
    readonly System.Windows.Threading.DispatcherTimer readingTimer=new(){Interval=TimeSpan.FromMilliseconds(360)};
    void StyleDocument(DocumentTab d)
    {
        var v=d.View;v.FontSize=prefs.Size;v.WordWrap=prefs.Wrap;
        v.Background=ColorOf(d.View.IsReadOnly?"Base":"Card");v.Foreground=ColorOf("Ink");
        v.LineNumbersForeground=ColorOf("Muted");
        var area=v.TextArea.TextView;
        area.CurrentLineBackground=new SolidColorBrush(Color.FromArgb(22,70,155,180));
        area.CurrentLineBorder=null;
        foreach(var t in area.LineTransformers.OfType<MarkdownColors>().ToArray())area.LineTransformers.Remove(t);
        if(d.Relative.EndsWith(".md",StringComparison.OrdinalIgnoreCase))area.LineTransformers.Add(new MarkdownColors(ColorOf("Accent"),ColorOf("Code")));
        area.Redraw();
    }
    void ChangeView(object s,SelectionChangedEventArgs e){if(IsLoaded)UpdateReading();}
    void UpdateReading()
    {
        readingTimer.Stop();
        if(Active is not {} d){Outline.ItemsSource=null;return;}
        var heads=Reading.Outline(Editor.Text);
        Outline.ItemsSource=new[]{new Heading("Mục lục · "+heads.Length,0)}.Concat(heads);
        Outline.SelectedIndex=0;
        d.Surface.ColumnDefinitions[0].Width=Mode.SelectedIndex==1?new GridLength(0):new GridLength(1,GridUnitType.Star);
        d.Surface.ColumnDefinitions[1].Width=Mode.SelectedIndex==0?new GridLength(0):new GridLength(1,GridUnitType.Star);
        d.Preview.Visibility=Mode.SelectedIndex==0?Visibility.Collapsed:Visibility.Visible;
        Editor.Visibility=Mode.SelectedIndex==1?Visibility.Collapsed:Visibility.Visible;
        if(Mode.SelectedIndex>0)d.Preview.Document=Reading.Render(Editor.Text,ColorOf("Ink"),ColorOf("Accent"),ColorOf("Base"),prefs.Size);
    }
    void JumpHeading(object s,SelectionChangedEventArgs e)
    {
        if(Active!=null && Outline.SelectedItem is Heading {Line:>0} h && h.Line<=Editor.LineCount){
            Jump(h.Line,Editor.Document.GetLineByNumber(h.Line).Offset,0);Outline.SelectedIndex=0;
        }
    }
    bool CloseDocuments()
    {
        if(review.Pending!=null){Status.Text="Hủy lượt hoặc xử lý bản sửa trước khi đóng.";PanelTabs.SelectedIndex=2;return false;}
        var dirty=Documents.Where(d=>d.Dirty).ToArray();
        if(dirty.Length<2)return dirty.Length==0 || CanClose(dirty[0]);
        var decision=MessageBox.Show(this,"Lưu tất cả? No để bỏ thay đổi.\n"+string.Join("\n",dirty.Select(d=>d.Relative)),"FTH Host",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
        if(decision==MessageBoxResult.Yes)foreach(var d in dirty)Save(d);
        return decision!=MessageBoxResult.Cancel;
    }
    void Keys(object s,KeyEventArgs e)
    {
        if(e.Key==Key.Escape) {
            if(Flyout.IsVisible){Dismiss(s,e);e.Handled=true;}
            else if(Search.IsVisible){HideFind(s,e);e.Handled=true;}
            else if(running!=null){Cancel(s,e);e.Handled=true;}
            return;
        }
        if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        if(Flyout.IsVisible || space==null)return;
        bool shift=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch(e.Key)
        {
            case Key.Tab: if(Tabs.Items.Count>0)Tabs.SelectedIndex=(Tabs.SelectedIndex+(shift?-1:1)+Tabs.Items.Count)%Tabs.Items.Count;break;
            case Key.P: if(shift)CommandsClick(s,e);else QuickClick(s,e);break;
            case Key.F when shift: GlobalClick(s,e);break;
            case Key.O: OpenClick(s,e);break;
            case Key.S: if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) SaveAll(s,e); else SaveClick(s,e);break;
            case Key.W: CloseTab(s,e);break;
            case Key.F: case Key.H: ShowFind(s,e);break;
            case Key.G: ShowFind(s,e);Line.Focus();break;
            case Key.Enter when Input.IsKeyboardFocusWithin: ChatClick(s,e);break;
            default:return;
        }
        e.Handled=true;
    }
}
