using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

sealed class Preferences
{
    public string Language {get;set;}="vi";
    public string Theme {get;set;}="Hệ thống";
    public string Measure {get;set;}="Chuẩn";
    public string Provider {get;set;}="";
    public string Model {get;set;}="";
    public string Effort {get;set;}="";
    public bool Restore {get;set;}=true;
    public bool Wrap {get;set;}=true;
    public int Size {get;set;}=16;
    public List<string> Roots {get;set;}=[];
    public List<string> Recent {get;set;}=[];
    public string[] Open {get;set;}=[];
    public string? Active {get;set;}
    public Rect? Bounds {get;set;}
    public bool Maximized {get;set;}=true;
    public static string Location=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FthHost","preferences.json");
    public static Preferences Read(string path)
    {
        try {
            var p=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path));
            if(p is {Theme:not null,Roots:not null,Recent:not null,Open:not null,Size:>=11 and <=32}
                && p.Roots.Concat(p.Recent).Concat(p.Open).All(x=>!string.IsNullOrEmpty(x))) {
                p.Provider??="";
                p.Model??="";
                p.Effort??="";
                if(p.Language is not ("vi" or "en")) p.Language="vi";
                if(p.Theme is not ("Hệ thống" or "Sáng" or "Tối")) p.Theme="Hệ thống";
                if(p.Measure is not ("Hẹp" or "Chuẩn" or "Rộng" or "Toàn trang")) p.Measure="Chuẩn";
                return p;
            }
        } catch(Exception) {}
        return new();
    }
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(this));
        File.Move(path+".tmp",path,true);
    }
    public static void Remember(List<string> list,string path,int limit)
    {
        list.RemoveAll(x=>x.Equals(path,StringComparison.OrdinalIgnoreCase));
        list.Insert(0,path);
        if(list.Count>limit) list.RemoveRange(limit,list.Count-limit);
    }
}
public partial class Host
{
    Preferences prefs=new();
    bool testing;
    Brush ColorOf(string key)=>(Brush)FindResource(key);
    static readonly string[] Themes=["Hệ thống","Sáng","Tối"];
    void Theme()
    {
        var dark=prefs.Theme=="Tối" || prefs.Theme=="Hệ thống" &&
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1) is 0;
#pragma warning disable WPF0001
        var mode=dark?ThemeMode.Dark:ThemeMode.Light;
        if(Application.Current is {} app) app.ThemeMode=mode;
        ThemeMode=mode;
#pragma warning restore WPF0001
        void Set(string key,string light,string night)=>Resources[key]=(Brush)new BrushConverter().ConvertFromString(dark?night:light)!;
        Set("Surface","#F2F4F7","#141921");
        Set("SurfaceRaised","#FFFFFF","#1E242E");
        Set("SurfaceSidebar","#F7F9FB","#181D26");
        Set("SurfaceHover","#E6EBF0","#27303E");
        Set("Text","#1D2939","#E6EBF2");
        Set("TextMuted","#5C6B7E","#99A8BA");
        Set("Border","#E1E6ED","#2B3340");
        Set("Accent","#0A7463","#5FD3C0");
        Set("AccentText","#FFFFFF","#0D161A");
        Set("Danger","#B83B3B","#F07575");
        Set("DiffAdd","#D9F5E9","#163F34");
        Set("DiffRemove","#FFE1DF","#4D242B");
        Set("Base","#F7F9FB","#181D26"); Set("Card","#FFFFFF","#1E242E");
        Set("Ink","#1D2939","#E6EBF2"); Set("Muted","#5C6B7E","#99A8BA");
        Set("Code","#934728","#FFBD8A");
        Set("Plus","#D9F5E9","#163F34");Set("Minus","#FFE1DF","#4D242B");
        foreach(var d in Documents) StyleDocument(d);
        UpdateReading();
        UpdateAllMeasures();
        RenderChat();
        SyncSettingsUI();
    }
    bool syncingSettings;
    void SyncSettingsUI()
    {
        if(ThemeModeList==null || MeasureList==null || FontSizeValue==null || WrapToggle==null || RestoreToggle==null)return;
        syncingSettings=true;
        try{
            foreach(ListBoxItem item in ThemeModeList.Items)
                if((string?)item.Tag==prefs.Theme){ThemeModeList.SelectedItem=item;break;}
            foreach(ListBoxItem item in MeasureList.Items)
                if((string?)item.Tag==prefs.Measure){MeasureList.SelectedItem=item;break;}
            foreach(ListBoxItem item in LanguageList.Items)
                if((string?)item.Tag==prefs.Language){LanguageList.SelectedItem=item;break;}
            FontSizeValue.Text=prefs.Size.ToString();
            FontSmaller.IsEnabled=prefs.Size>11;
            FontLarger.IsEnabled=prefs.Size<32;
            WrapToggle.IsChecked=prefs.Wrap;
            RestoreToggle.IsChecked=prefs.Restore;
        }finally{syncingSettings=false;}
    }
    void LanguageChanged(object s,SelectionChangedEventArgs e)
    {
        if(syncingSettings || LanguageList.SelectedItem is not ListBoxItem item || item.Tag is not string tag || prefs.Language==tag)return;
        Try(()=>SetLanguage(tag));
    }
    bool refreshingLanguage;
    void SetLanguage(string language)
    {
        if(language is not ("vi" or "en"))return;
        prefs.Language=language;
        Ui.Initialize(Application.Current,language);
        // Refresh computed item labels without running selection handlers that reset chat drafts.
        refreshingLanguage=true;
        try {
            Chats.Items.Refresh();
            Decisions.Items.Refresh();
            Chats.Text=chat?.Title??"";
            Decisions.Text=(Decisions.SelectedItem as Decision)?.Title??"";
            WorkspaceResults.Items.Refresh();
        } finally {refreshingLanguage=false;}
        if(Flyout.Visibility==Visibility.Visible && picker=="Lệnh")FilterChanged(this,null);
        SyncSettingsUI();
        SaveSession();
    }
    void ThemeModeChanged(object s,SelectionChangedEventArgs e)
    {
        if(syncingSettings || ThemeModeList.SelectedItem is not ListBoxItem item || item.Tag is not string tag || prefs.Theme==tag)return;
        prefs.Theme=tag;
        Try(()=>{Theme();SaveSession();});
    }
    void MeasureChanged(object s,SelectionChangedEventArgs e)
    {
        if(syncingSettings || MeasureList.SelectedItem is not ListBoxItem item || item.Tag is not string tag || prefs.Measure==tag)return;
        prefs.Measure=tag;
        Try(()=>{UpdateAllMeasures();SaveSession();});
    }
    void ApplyFontSize(int next)
    {
        next=Math.Clamp(next,11,32);
        if(prefs.Size==next){SyncSettingsUI();return;}
        prefs.Size=next;
        Try(()=>{Theme();SaveSession();});
    }
    void FontSmallerClick(object s,RoutedEventArgs e)=>ApplyFontSize(prefs.Size-1);
    void FontLargerClick(object s,RoutedEventArgs e)=>ApplyFontSize(prefs.Size+1);
    void WrapToggleChanged(object s,RoutedEventArgs e)
    {
        if(syncingSettings)return;
        prefs.Wrap=WrapToggle.IsChecked==true;
        Try(()=>{Theme();SaveSession();});
    }
    void RestoreToggleChanged(object s,RoutedEventArgs e)
    {
        if(syncingSettings)return;
        prefs.Restore=RestoreToggle.IsChecked==true;
        Try(SaveSession);
    }
    void Startup()
    {
        Theme();
        var desktop=new Rect(SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenWidth,SystemParameters.VirtualScreenHeight);
        if(prefs.Bounds is Rect r && r.Width>=MinWidth && r.Height>=MinHeight && desktop.Contains(r))
        {Left=r.Left;Top=r.Top;Width=r.Width;Height=r.Height;}
        if(prefs.Maximized) WindowState=WindowState.Maximized;
        foreach(var path in prefs.Roots.Where(Directory.Exists).Take(5))
        {
            var btn=new Button {Content=path,ToolTip=path};
            btn.Click+=(_,_)=>Try(()=>SelectRoot(path));
            RecentRoots.Children.Add(btn);
        }
        if(prefs.Restore && prefs.Roots.FirstOrDefault() is {} last && Directory.Exists(last))
            Try(()=>SelectRoot(last));
    }
    void SaveSession()
    {
        if(testing) return;
        if(space!=null) {
            prefs.Open=Documents.Select(d=>d.Saved.PathName).ToArray();
            prefs.Active=file?.PathName;
        }
        prefs.Bounds=RestoreBounds;
        if(WindowState!=WindowState.Minimized)prefs.Maximized=WindowState==WindowState.Maximized;
        prefs.Save(Preferences.Location);
    }
    void SettingsClick(object s,RoutedEventArgs e)
    {
        if(space!=null){SelectNavigatorMode("Settings",expandLeft:true);SyncSettingsUI();return;}
        var panel=new StackPanel{Margin=new Thickness(20)};
        var dialog=new Window{Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=400,SizeToContent=SizeToContent.Height,Content=panel,Background=ColorOf("Card"),Foreground=ColorOf("Ink")};
        Ui.Bind(dialog,Window.TitleProperty,()=>Ui.Text("FTH Host  /  Thiết lập"));
#pragma warning disable WPF0001
        dialog.ThemeMode=ThemeMode;
#pragma warning restore WPF0001
        ComboBox Choice(string label,IEnumerable<string> items,string value)
        {
            var heading=new TextBlock {Margin=new Thickness(3,9,3,4)};
            Ui.Bind(heading,TextBlock.TextProperty,()=>Ui.Text(label));
            panel.Children.Add(heading);
            var c=new ComboBox {SelectedValuePath="Tag"};
            foreach(var item in items){
                var option=new ComboBoxItem{Tag=item};
                Ui.Bind(option,ContentControl.ContentProperty,()=>Ui.Text(item));
                c.Items.Add(option);
            }
            c.SelectedValue=value;
            panel.Children.Add(c);return c;
        }
        var language=Choice("Ngôn ngữ / Language",["Tiếng Việt","English"],prefs.Language=="en"?"English":"Tiếng Việt");
        language.SelectionChanged+=(_,_)=>{if(language.SelectedValue is string value)Try(()=>SetLanguage(value=="English"?"en":"vi"));};
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3)};
        Ui.Bind(note,TextBlock.TextProperty,()=>Ui.Text("Áp dụng ngay khi chọn."));
        panel.Children.Add(note);
        var theme=Choice("Giao diện",Themes,prefs.Theme);
        var size=Choice("Cỡ chữ",Enumerable.Range(11,22).Select(i=>i.ToString()),prefs.Size.ToString());
        var wrap=new CheckBox{IsChecked=prefs.Wrap,Margin=new Thickness(3,12,0,2)};
        var restore=new CheckBox{IsChecked=prefs.Restore,Margin=new Thickness(3)};
        Ui.Bind(wrap,ContentControl.ContentProperty,()=>Ui.Text("Ngắt dòng theo chiều rộng"));
        Ui.Bind(restore,ContentControl.ContentProperty,()=>Ui.Text("Mở lại workspace và tài liệu"));
        panel.Children.Add(wrap);panel.Children.Add(restore);
        var ok=new Button{Margin=new Thickness(2,16,2,2),IsDefault=true};
        Ui.Bind(ok,ContentControl.ContentProperty,()=>Ui.Text("Lưu thiết lập"));
        ok.Click+=(_,_)=>dialog.DialogResult=true;
        panel.Children.Add(ok);
        if(dialog.ShowDialog()!=true)return;
        prefs.Theme=(string?)theme.SelectedValue??Themes[0];prefs.Size=int.Parse((string)size.SelectedValue);
        prefs.Wrap=wrap.IsChecked==true;prefs.Restore=restore.IsChecked==true;
        Try(()=>{Theme();SaveSession();});
    }
}
