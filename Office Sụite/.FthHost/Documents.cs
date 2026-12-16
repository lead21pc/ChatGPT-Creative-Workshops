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
        WordWrap=true, Padding=new Thickness(0), IsReadOnly=false };
    public bool Dirty=>View.Text!=Saved.Text;
    public string Relative=>Path.GetRelativePath(Saved.Space.Root,Saved.PathName);
    public bool Stale;
    readonly FTHkeyController fthkey;
    public Grid Surface {get;}=new();
    public GridSplitter Split {get;}=new(){Width=6,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,Visibility=Visibility.Collapsed};
    public GridLength SplitLeftWidth {get;set;}=new(1,GridUnitType.Star);
    public GridLength SplitRightWidth {get;set;}=new(1,GridUnitType.Star);
    public FlowDocumentScrollViewer Preview {get;}=new(){IsToolBarVisible=false,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    public System.Windows.Shapes.Ellipse DirtyDot {get;}=new(){Width=6,Height=6,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
    public TextBlock ReadOnlyBadge {get;}=new(){Text="\uE72E",FontSize=10.5,Margin=new Thickness(0,0,5,0),VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
    public TextBlock Label {get;}=new(){MaxWidth=146,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    public Button CloseButton {get;}=new(){Content="×"};
    public DocumentTab(Basis basis,Action<DocumentTab> close)
    {
        SetResourceReference(StyleProperty,"DocumentTabItem");
        DirtyDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"Accent");
        ReadOnlyBadge.SetResourceReference(TextBlock.FontFamilyProperty,"IconFont");
        ReadOnlyBadge.SetResourceReference(TextBlock.ForegroundProperty,"TextMuted");
        CloseButton.SetResourceReference(StyleProperty,"DocumentTabClose");
        Ui.Bind(DirtyDot,ToolTipProperty,()=>Ui.Text("Chưa lưu"));
        Ui.Bind(ReadOnlyBadge,ToolTipProperty,()=>Ui.Text("Chỉ đọc"));
        Ui.Bind(CloseButton,ToolTipProperty,()=>Ui.Text("Đóng · Ctrl+W"));
        Saved=basis;
        View.IsReadOnly=!basis.Space.Writable(basis.PathName);
        fthkey=new FTHkeyController(View);
        Surface.ColumnDefinitions.Add(new());
        Surface.ColumnDefinitions.Add(new(){Width=new GridLength(0)});
        Surface.ColumnDefinitions.Add(new());
        if(Application.Current?.TryFindResource("PaneSplitter") is Style splitterStyle) Split.Style=splitterStyle;
        Grid.SetColumn(View,0);
        Grid.SetColumn(Split,1);
        Grid.SetColumn(Preview,2);
        Surface.Children.Add(View);Surface.Children.Add(Split);Surface.Children.Add(Preview);
        Content=Surface;
        ToolTip=basis.PathName;
        var header=new DockPanel{Background=Brushes.Transparent,VerticalAlignment=VerticalAlignment.Center};
        CloseButton.Click+=(_,_)=>close(this);
        DockPanel.SetDock(CloseButton,Dock.Right);
        DockPanel.SetDock(DirtyDot,Dock.Left);
        DockPanel.SetDock(ReadOnlyBadge,Dock.Left);
        header.Children.Add(CloseButton);
        header.Children.Add(DirtyDot);
        header.Children.Add(ReadOnlyBadge);
        header.Children.Add(Label);
        Header=header;
        header.MouseDown+=(_,e)=>{if(e.ChangedButton==MouseButton.Middle){e.Handled=true;close(this);}};
        View.TextArea.TextView.Options.HighlightCurrentLine=true;
        LoadBasis(basis);
    }
    public void LoadBasis(Basis basis)
    {
        fthkey.Reset();
        Saved=basis;
        if(View.Text!=basis.Text) View.Text=basis.Text;
        Caption(string.IsNullOrEmpty(Label.Text)?null:Label.Text);
    }
    public void Caption(string? displayTitle=null)
    {
        DirtyDot.Visibility=Dirty?Visibility.Visible:Visibility.Collapsed;
        ReadOnlyBadge.Visibility=View.IsReadOnly?Visibility.Visible:Visibility.Collapsed;
        Label.Text=displayTitle??Path.GetFileName(Relative);
    }
}

public partial class Host
{
    IEnumerable<DocumentTab> Documents=>Tabs.Items.Cast<DocumentTab>();
    DocumentTab? Active=>Tabs.SelectedItem as DocumentTab;
    Basis? file=>Active?.Saved;
    TextEditor Editor=>Active!.View;
    Workspace Current=>space??throw new IOException(Ui.Text("Chọn FTH trước."));

    void RefreshTree(object s,RoutedEventArgs e)=>Try(()=>Browse(Tree,Current.Root));
    void OpenClick(object s,RoutedEventArgs e)=>Try(()=>{
        var dialog=new OpenFileDialog{InitialDirectory=Current.Root,Filter=Ui.Language=="en"?"Text|*.md;*.txt;*.json|All files|*.*":"Văn bản|*.md;*.txt;*.json|Tất cả|*.*",Multiselect=true};
        if(dialog.ShowDialog(this)==true) foreach(var path in dialog.FileNames) OpenFile(path);
    });
    void OpenFile(string path) => OpenFile(path, false);
    void FocusEditorDeferred() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => {
        if (Active != null && !Flyout.IsVisible) Active.View.Focus();
    });
    void RefreshTabCaptions()
    {
        var docs=Documents.ToArray();
        var dupes=docs.GroupBy(d=>Path.GetFileName(d.Relative),StringComparer.OrdinalIgnoreCase)
            .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var d in docs){
            var name=Path.GetFileName(d.Relative);
            if(dupes.Contains(name)){
                var parent=Path.GetFileName(Path.GetDirectoryName(d.Relative)??"");
                d.Caption(string.IsNullOrEmpty(parent)?name:$"{name} · {parent}");
            }
            else d.Caption(name);
        }
    }
    void OpenFile(string path, bool deferFocus)
    {
        path=Current.Target(path);
        var doc=Documents.FirstOrDefault(d=>d.Saved.PathName.Equals(path,StringComparison.OrdinalIgnoreCase));
        if(doc==null)
        {
            doc=new DocumentTab(Basis.Read(Current,path),d=>Try(()=>{if(CanClose(d)){Tabs.Items.Remove(d);RefreshTabCaptions();}RecentNodes();}));
            doc.Surface.SizeChanged+=(_,_)=>UpdateMeasure(doc);
            doc.Split.DragCompleted+=(_,_)=>{
                if(Mode.SelectedIndex==2){
                    doc.SplitLeftWidth=doc.Surface.ColumnDefinitions[0].Width;
                    doc.SplitRightWidth=doc.Surface.ColumnDefinitions[2].Width;
                }
            };
            StyleDocument(doc);
            doc.View.TextChanged+=(_,_)=>{
                if(review.Pending?.Source==doc.Saved) { ClearPreview(); SetReviewBlocked(()=>Ui.Text("Không thể ghi · tệp đích đã thay đổi. Hãy tạo lại bản sửa trên căn cứ mới.")); Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã hủy đề xuất vì tệp đích thay đổi.")); }
                doc.Caption(doc.Label.Text);
                readingTimer.Stop();readingTimer.Start();
                UpdateState();
            };
            doc.View.TextArea.SelectionChanged+=(_,_)=>UpdateLocation();
            doc.View.TextArea.GotKeyboardFocus+=(_,_)=>UpdateFthKeyIndicator();
            doc.View.TextArea.LostKeyboardFocus+=(_,_)=>UpdateFthKeyIndicator();
            Tabs.Items.Add(doc);
            RefreshTabCaptions();
        }
        Tabs.SelectedItem=doc;
        Preferences.Remember(prefs.Recent,path,16);
        RecentNodes();
        if (deferFocus) FocusEditorDeferred();
        else doc.View.Focus();
        UpdateDocumentStates();
        Ui.Bind(Status,TextBlock.TextProperty,()=>doc.View.IsReadOnly?Ui.Format("Đã mở (chỉ đọc) · {0}",doc.Relative):Ui.Text("Chọn đoạn cần cập nhật rồi mở Canon."));
    }
    bool IsFthKeyActive()=>Active is {} d && !d.View.IsReadOnly && d.View.TextArea.IsKeyboardFocused;
    void UpdateFthKeyIndicator()
    {
        if(FthKeyBadge==null || FthKeyText==null) return;
        if(Active==null){
            FthKeyBadge.Visibility=Visibility.Collapsed;
            FthKeyBadge.Tag="Hidden";
            return;
        }
        bool active=IsFthKeyActive();
        FthKeyBadge.Visibility=Visibility.Visible;
        FthKeyBadge.Opacity=active?1.0:0.58;
        FthKeyBadge.Tag=active?"Active":"Inactive";
        FthKeyBadge.SetResourceReference(Border.BackgroundProperty,active?"DiffAdd":"Surface");
        FthKeyBadge.SetResourceReference(Border.BorderBrushProperty,active?"Accent":"Border");
        FthKeyText.SetResourceReference(TextBlock.ForegroundProperty,active?"Accent":"TextMuted");
    }
    void UpdateReadOnlyStrip()
    {
        if(ReadOnlyStrip==null || ReadOnlyReason==null) return;
        if(Active is not {} d || !d.View.IsReadOnly){
            ReadOnlyStrip.Visibility=Visibility.Collapsed;
            ReadOnlyStrip.ToolTip=null;
            return;
        }
        ReadOnlyStrip.Visibility=Visibility.Visible;
        if(space?.GitError!=null){
            Ui.Bind(ReadOnlyReason,TextBlock.TextProperty,()=>Ui.Text("Chỉ đọc · Git hiện không khả dụng cho workspace này"));
            ReadOnlyStrip.ToolTip=space.GitError;
        }
        else{
            Ui.Bind(ReadOnlyReason,TextBlock.TextProperty,()=>Ui.Text("Chỉ đọc · chỉ cho phép ghi lore NN_*_CURRENT.md tại gốc (00–89)"));
            ReadOnlyStrip.ToolTip=null;
        }
    }
    void UpdateDocumentStates()
    {
        UpdateReadOnlyStrip();
        UpdateFthKeyIndicator();
    }
    static bool IsInsideTabHeader(DependencyObject? source)
    {
        while(source!=null){
            if(source is FrameworkElement fe && fe.Name=="HeaderStrip") return true;
            if(source is DocumentTab) return true;
            if(source is FrameworkElement p && p.Name=="PART_SelectedContentHost") return false;
            source=source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }
    void TabHeaderWheel(object s,MouseWheelEventArgs e)
    {
        if(e.OriginalSource is DependencyObject src && IsInsideTabHeader(src)
           && Tabs.Template?.FindName("HeaderScroll",Tabs) is ScrollViewer sv && sv.ScrollableWidth>0){
            sv.ScrollToHorizontalOffset(Math.Clamp(sv.HorizontalOffset-e.Delta,0,sv.ScrollableWidth));
            e.Handled=true;
        }
    }
    void TabChanged(object s,SelectionChangedEventArgs e)
    {
        if(e.Source!=Tabs) return;
        DisplayGit();
        Stale.Visibility=Active?.Stale==true?Visibility.Visible:Visibility.Collapsed;
        NoFile.Visibility=Active==null?Visibility.Visible:Visibility.Collapsed;
        UpdateReading();
        UpdateState();
        if(Active!=null){
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,()=>{
                Active?.BringIntoView();
                if(Active!=null && Mode.SelectedIndex!=1 && Keyboard.FocusedElement is TabItem) Active.View.Focus();
                UpdateFthKeyIndicator();
            });
        }
    }
    void DisplayGit()
    {
        Ui.Bind(GitInfo,TextBlock.TextProperty,()=>rootGit()+(file==null?"":"\n"+(file.Status==""?Ui.Text("Tệp sạch"):file.Status)));
    }
    void RefreshGit(object s,RoutedEventArgs e)=>Try(()=>{
        rootGit=ReadGit(Current);
        DisplayGit();
        if(file!=null)file.Check(file.Text);
        Ui.Bind(Status,TextBlock.TextProperty,()=>Current.GitError??Ui.Text("Đã cập nhật Git."));
    });
    Func<string> rootGit=()=>"";
    static Func<string> ReadGit(Workspace w)
    {
        if(w.GitError!=null)return ()=>w.GitError;
        var branch=Workspace.Git(w.Root,"branch","--show-current");
        int count=Workspace.Git(w.Root,"status","--porcelain=v1").Split('\n',StringSplitOptions.RemoveEmptyEntries).Length;
        var header=$"{(branch==""?"HEAD":branch)} · {Workspace.Git(w.Root,"rev-parse","--short","HEAD")} · ";
        return ()=>header+Ui.Format("{0} thay đổi",count);
    }
    void UpdateLocation()
    {
        var selected=Active!=null && Editor.SelectionLength>0;
        Ui.Bind(TargetInfo,TextBlock.TextProperty,()=>selected?Ui.Format("{0} · dòng {1}–{2}",Active!.Relative,Row(Editor.SelectionStart),Row(Editor.SelectionStart+Editor.SelectionLength-1)):Ui.Text("Chọn đoạn trong lore đã lưu."));
        Excerpt.Text=selected?Editor.Document.GetText(Editor.SelectionStart,Math.Min(600,Editor.SelectionLength)):"";
        Ui.Bind(FileLabel,TextBlock.TextProperty,()=>Active is not {} d?"":Ui.Format("{0}   ·   UTF-8{1}   ·   {2}   ·   Chọn {3}",d.Relative,d.Saved.Bom?" BOM":"",Ui.Text(d.View.IsReadOnly?"Chỉ đọc":"Soạn thảo"),d.View.SelectionLength));
    }
    void Save(DocumentTab d)
    {
        if(!d.Dirty) return;
        Tabs.SelectedItem=d;
        d.Saved.Write(d.View.Text);
        d.LoadBasis(Basis.Read(Current,d.Saved.PathName));
        d.Stale=false;Stale.Visibility=Visibility.Collapsed;rootGit=ReadGit(Current);DisplayGit();
        UpdateState();
        Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã lưu ")+d.Relative);
    }
    void SaveClick(object s,RoutedEventArgs e)=>Try(()=>{if(Active!=null) Save(Active);});
    void SaveAll(object s,RoutedEventArgs e)=>Try(()=>{
        var old=Active;
        foreach(var d in Documents) Save(d);
        Tabs.SelectedItem=old;
    });
    void Reload(object s,RoutedEventArgs e)=>Try(()=>{
        if(Active is {} d && (!d.Dirty || MessageBox.Show(this,Ui.Text("Bỏ phần chưa lưu và nạp lại?"),"FTH",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes))
            ReloadFromDisk(d);
    });
    void ReloadFromDisk(DocumentTab d)
    {
        if(review.Pending?.Source==d.Saved) ClearPreview();
        d.LoadBasis(Basis.Read(Current,d.Saved.PathName));
        d.Stale=false;Stale.Visibility=Visibility.Collapsed;rootGit=ReadGit(Current);DisplayGit();
        UpdateState();
        Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã nạp lại ")+d.Relative);
    }
    bool CanClose(DocumentTab d,Func<MessageBoxResult>? prompt=null)
    {
        if(review.Pending?.Source==d.Saved) { if(review.After==null){Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Hãy hủy lượt đang chạy trước khi đóng."));return false;} ShowRightPanel(2); Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Duyệt hoặc từ chối đề xuất trước khi đóng.")); return false; }
        if(!d.Dirty) return true;
        Tabs.SelectedItem=d;
        var result=prompt?.Invoke()??MessageBox.Show(this,Ui.Format("Lưu {0}?\nYes · Lưu    No · Bỏ thay đổi    Cancel · Quay lại",d.Relative),"FTH",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
        if(result==MessageBoxResult.Yes) Save(d);
        return result==MessageBoxResult.No || !d.Dirty;
    }
    void CloseTab(object s,RoutedEventArgs e)=>Try(()=>{if(Active is {} d && CanClose(d)){Tabs.Items.Remove(d);RefreshTabCaptions();}RecentNodes();});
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
        if(i<0) {Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Không tìm thấy."));return;}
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
        if(Active==null || !int.TryParse(Line.Text,out int n) || n<1 || n>Editor.LineCount) {Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Số dòng không hợp lệ."));return;}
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
        if(p<0){Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Không tìm thấy."));return;}
        Jump(Row(p),p,Query.Text.Length);
    }
    void ReplaceAll(object s,RoutedEventArgs e)=>Try(()=>{
        if(Active==null || Editor.IsReadOnly || Query.Text.Length==0)return;
        var text=Editor.Text.Replace(Query.Text,ReplaceWith.Text,StringComparison.OrdinalIgnoreCase);
        if(text==Editor.Text){Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Không tìm thấy."));return;}
        Editor.Document.Replace(0,Editor.Document.TextLength,text);
    });
    void LineKey(object s,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;GoToLine(true);}}
    void Keep(object s,RoutedEventArgs e){Stale.Visibility=Visibility.Collapsed;Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã giữ bản soạn. Nạp lại trước khi ghi nếu căn cứ đã đổi."));}
    void Compare(object s,RoutedEventArgs e)=>Try(()=>{
        if(Active==null)return;
        if(review.Pending!=null)ClearPreview();
        comparingDiff=true;
        Changes.ItemsSource=ChangeRow.Build(Editor.Text,Basis.Read(Current,file!.PathName).Text,1);
        var relative=Active.Relative;
        Ui.Bind(DiffLabel,TextBlock.TextProperty,()=>Ui.Text("− Bản soạn   + Trên đĩa · ")+relative);
        ShowRightPanel(2);
        UpdateState();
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
    static double TargetMeasureWidth(string measure,int fontSize)=>measure switch {
        "Hẹp"=>Math.Clamp(fontSize*40.0,540.0,740.0),
        "Rộng"=>Math.Clamp(fontSize*60.0,820.0,1140.0),
        "Toàn trang"=>double.PositiveInfinity,
        _=>Math.Clamp(fontSize*49.0,680.0,920.0)
    };
    double ComputeSideMargin(double viewportWidth,bool hasGutter)
    {
        if(viewportWidth<=0 || prefs.Measure=="Toàn trang") return 12.0;
        double target=TargetMeasureWidth(prefs.Measure,prefs.Size)+(hasGutter?60.0:24.0);
        return Math.Max(12.0,Math.Floor((viewportWidth-target)/2.0));
    }
    void UpdateAllMeasures()
    {
        foreach(var d in Documents) UpdateMeasure(d);
    }
    void UpdateMeasure(DocumentTab d)
    {
        double width=d.Surface.ActualWidth;
        if(width<=0) width=Tabs.ActualWidth;
        if(width<=0) width=CenterCol.ActualWidth;
        int mode=Mode.SelectedIndex;
        if(mode==2){
            var splitMargin=new Thickness(12,10,12,10);
            if(d.View.TextArea.Margin!=splitMargin) d.View.TextArea.Margin=splitMargin;
            if(d.Preview.Document!=null){
                var splitPad=new Thickness(16,14,16,18);
                if(d.Preview.Document.PagePadding!=splitPad) d.Preview.Document.PagePadding=splitPad;
            }
            return;
        }
        double editSide=ComputeSideMargin(width,hasGutter:true);
        var editMargin=new Thickness(editSide,12,editSide,12);
        if(d.View.TextArea.Margin!=editMargin) d.View.TextArea.Margin=editMargin;
        if(d.Preview.Document!=null){
            double readSide=ComputeSideMargin(width,hasGutter:false);
            var readPad=new Thickness(readSide,24,readSide,28);
            if(d.Preview.Document.PagePadding!=readPad) d.Preview.Document.PagePadding=readPad;
        }
    }
    void ChangeView(object s,SelectionChangedEventArgs e){if(IsLoaded)UpdateReading();}
    void UpdateReading()
    {
        readingTimer.Stop();
        if(Active is not {} d){
            Outline.ItemsSource=null;
            Ui.Bind(OutlineHeader,TextBlock.TextProperty,()=>Ui.Text("Mục lục"));
            Ui.Bind(OutlineEmpty,TextBlock.TextProperty,()=>Ui.Text("Mở tài liệu để xem mục lục."));
            OutlineEmpty.Visibility=Visibility.Visible;
            return;
        }
        var heads=Reading.Outline(Editor.Text);
        Ui.Bind(OutlineHeader,TextBlock.TextProperty,()=>Ui.Format("Mục lục · {0}",heads.Length));
        Outline.ItemsSource=heads;
        Outline.SelectedIndex=-1;
        Ui.Bind(OutlineEmpty,TextBlock.TextProperty,()=>Ui.Text("Tài liệu chưa có tiêu đề."));
        OutlineEmpty.Visibility=heads.Length==0?Visibility.Visible:Visibility.Collapsed;
        int mode=Mode.SelectedIndex;
        if(mode==0){
            d.Surface.ColumnDefinitions[0].Width=new GridLength(1,GridUnitType.Star);
            d.Surface.ColumnDefinitions[1].Width=new GridLength(0);
            d.Surface.ColumnDefinitions[2].Width=new GridLength(0);
            d.Split.Visibility=Visibility.Collapsed;
            d.Preview.Visibility=Visibility.Collapsed;
            d.View.Visibility=Visibility.Visible;
        }
        else if(mode==1){
            d.Surface.ColumnDefinitions[0].Width=new GridLength(0);
            d.Surface.ColumnDefinitions[1].Width=new GridLength(0);
            d.Surface.ColumnDefinitions[2].Width=new GridLength(1,GridUnitType.Star);
            d.Split.Visibility=Visibility.Collapsed;
            d.Preview.Visibility=Visibility.Visible;
            d.View.Visibility=Visibility.Collapsed;
        }
        else{
            d.Surface.ColumnDefinitions[0].Width=d.SplitLeftWidth;
            d.Surface.ColumnDefinitions[1].Width=new GridLength(6);
            d.Surface.ColumnDefinitions[2].Width=d.SplitRightWidth;
            d.Split.Visibility=Visibility.Visible;
            d.Preview.Visibility=Visibility.Visible;
            d.View.Visibility=Visibility.Visible;
        }
        if(mode>0)d.Preview.Document=Reading.Render(Editor.Text,ColorOf("Ink"),ColorOf("Accent"),ColorOf("Base"),prefs.Size);
        UpdateMeasure(d);
    }
    void OutlineClick(object s,MouseButtonEventArgs e){
        if(e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(Outline,o) is ListBoxItem item){
            Outline.SelectedItem=item.Content;
            ActivateOutlineHeading(deferFocus:false);
        }
    }
    void OutlineKey(object s,KeyEventArgs e){
        if(e.Key==Key.Escape){e.Handled=true;Active?.View.Focus();return;}
        if(e.Key==Key.Enter){e.Handled=true;ActivateOutlineHeading(deferFocus:true);}
    }
    void ActivateOutlineHeading(bool deferFocus=false)
    {
        if(Active!=null && Outline.SelectedItem is Heading {Line:>0} h && h.Line<=Editor.LineCount)
            Jump(h.Line,Editor.Document.GetLineByNumber(h.Line).Offset,0,deferFocus);
    }
    bool CloseDocuments()
    {
        if(review.Pending!=null){Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Hủy lượt hoặc xử lý bản sửa trước khi đóng."));ShowRightPanel(2);return false;}
        var dirty=Documents.Where(d=>d.Dirty).ToArray();
        if(dirty.Length<2)return dirty.Length==0 || CanClose(dirty[0]);
        var decision=MessageBox.Show(this,Ui.Text("Lưu tất cả? No để bỏ thay đổi.\n")+string.Join("\n",dirty.Select(d=>d.Relative)),"FTH Host",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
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
            case Key.B: if(shift)ToggleRightPane();else ToggleLeftPane();break;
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
