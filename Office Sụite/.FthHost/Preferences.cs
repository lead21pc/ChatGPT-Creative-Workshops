using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

sealed class Preferences
{
    public string Theme {get;set;}="Hệ thống";
    public string Model {get;set;}="gpt-6.1-sol";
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
            if(p is {Theme:not null,Roots:not null,Recent:not null,Open:not null,Model:not null,Effort:not null,Size:>=11 and <=32}
                && p.Roots.Concat(p.Recent).Concat(p.Open).All(x=>!string.IsNullOrEmpty(x))) {
                if(p.Theme is not ("Hệ thống" or "Sáng" or "Tối")) p.Theme="Hệ thống";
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
        ThemeMode=dark?ThemeMode.Dark:ThemeMode.Light;
#pragma warning restore WPF0001
        void Set(string key,string light,string night)=>Resources[key]=(Brush)new BrushConverter().ConvertFromString(dark?night:light)!;
        Set("Base","#EDF1F5","#171C24"); Set("Card","#FFFFFF","#242B35");
        Set("Ink","#203047","#E5EAF1"); Set("Muted","#546479","#B5C6D7");
        Set("Accent","#086959","#74DBCA");Set("Code","#934728","#FFBD8A");
        Set("Plus","#D9F5E9","#144C3D");Set("Minus","#FFE1DF","#602E36");
        foreach(var d in Documents) StyleDocument(d);
        UpdateReading();
        RenderChat();
    }
    void Startup()
    {
        if(!testing) prefs=Preferences.Read(Preferences.Location);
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
        var panel=new StackPanel{Margin=new Thickness(20)};
        var dialog=new Window{Title="FTH Host  /  Thiết lập",Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=400,SizeToContent=SizeToContent.Height,Content=panel,Background=ColorOf("Card"),Foreground=ColorOf("Ink")};
#pragma warning disable WPF0001
        dialog.ThemeMode=ThemeMode;
#pragma warning restore WPF0001
        ComboBox Choice(string label,IEnumerable<string> items,string value)
        {
            panel.Children.Add(new TextBlock {Text=label,Margin=new Thickness(3,9,3,4)});
            var c=new ComboBox {ItemsSource=items,SelectedItem=value};
            panel.Children.Add(c);return c;
        }
        var theme=Choice("Giao diện",Themes,prefs.Theme);
        var size=Choice("Cỡ chữ",Enumerable.Range(11,22).Select(i=>i.ToString()),prefs.Size.ToString());
        var models=Models.Items.Cast<Model>().ToArray();
        var model=Choice("Model ưu tiên",models.Select(m=>m.Name).Append(prefs.Model).Distinct(),prefs.Model);
        var effort=Choice("Suy luận",new[]{prefs.Effort},prefs.Effort);
        void Map(){
            if(models.FirstOrDefault(m=>m.Name==(string)model.SelectedItem) is not {} m){
                effort.ItemsSource=new[]{prefs.Effort};
                effort.SelectedItem=prefs.Effort;
                return;
            }
            effort.ItemsSource=m.Efforts;effort.SelectedItem=m.Level(prefs.Effort);
        }
        Map();model.SelectionChanged+=(_,_)=>Map();
        var wrap=new CheckBox{Content="Ngắt dòng theo chiều rộng",IsChecked=prefs.Wrap,Margin=new Thickness(3,12,0,2)};
        var restore=new CheckBox{Content="Mở lại workspace và tài liệu",IsChecked=prefs.Restore,Margin=new Thickness(3)};
        panel.Children.Add(wrap);panel.Children.Add(restore);
        var ok=new Button{Content="Lưu thiết lập",Margin=new Thickness(2,16,2,2),IsDefault=true};
        ok.Click+=(_,_)=>dialog.DialogResult=true;
        panel.Children.Add(ok);
        if(dialog.ShowDialog()!=true)return;
        prefs.Theme=(string)theme.SelectedItem??Themes[0];prefs.Size=int.Parse((string)size.SelectedItem);
        prefs.Wrap=wrap.IsChecked==true;prefs.Restore=restore.IsChecked==true;
        prefs.Model=(string)model.SelectedItem;prefs.Effort=(string?)effort.SelectedItem??"";
        if(client!=null && running==null && models.FirstOrDefault(m=>m.Name==prefs.Model) is {} chosen){
            Models.SelectedItem=chosen; Efforts.SelectedItem=chosen.Level(prefs.Effort);
        }
        Try(()=>{Theme();SaveSession();});
    }
}
