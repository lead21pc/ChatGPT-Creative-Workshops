using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

static class FTHkeyChecks
{
    public static void Composer(StringBuilder log)
    {
        (string keys, string expected)[] cases = [
            ("aa","â"),("ee","ê"),("oo","ô"),("dd","đ"),("aw","ă"),("ow","ơ"),("uw","ư"),
            ("hoas","hóa"),("thuyr","thủy"),("quyeenf","quyền"),("nguowif","người"),("tieengs","tiếng"),("dduowcj","được"),
            ("dduocwj","được"),("quow","quơ"),("giuowngf","giường"),("cuwus","cứu"),("neeus","nếu"),
            ("huees","huế"),("huese","huế"),("ueer","uể"),("uere","uể"),
            ("w","w"),("sfrxj","sfrxj"),("bw","bw"),("asf","à"),("asr","ả"),("asx","ã"),("asj","ạ"),
            ("aaw","ă"),("awa","â"),("ass","as"),("aaa","aa"),("aww","aw"),("ooo","oo"),("eee","ee"),("ddd","dd"),
            ("aff","af"),("arr","ar"),("axx","ax"),("ajj","aj"),("oww","ow"),("uww","uw"),("raww","raw"),
            ("workspace","workspace"),("Windows","Windows"),("Codex","Codex"),("PascalCase","PascalCase"),
            ("camelCase","camelCase"),("SYSTEM","SYSTEM"),("CONTEXT","CONTEXT"),("Users","Users"),
            ("Sheeplark","Sheeplark"),("Desktop","Desktop"),("review","review"),("README","README"),
            ("GitHub","GitHub"),("WPF","WPF"),("JSON","JSON"),("add","add"),("power","power"),
            ("owner","owner"),("main","main"),("point","point"),("export","export"),("paste","paste"),
            ("restore","restore"),("refresh","refresh"),("verify","verify"),("version","version"),
            ("hosan","hoán"),("gias","giá"),("gis","gí"),("quas","quá"),("khuyur","khuỷu"),("tieesng","tiếng")
        ];
        foreach (var (keys, expected) in cases) {
            Check(keys,expected);
            Check(keys.ToUpperInvariant(),expected.ToUpperInvariant());
        }
        void Check(string keys,string expected) {
            var state=new SimpleTelexComposer.Result("","",false);
            foreach(char c in keys) state=SimpleTelexComposer.Append(state.Text,state.Raw,c,state.Literal);
            if(state.Text!=expected)throw new Exception($"Telex {keys}: {state.Text} != {expected}");
        }
        log.AppendLine($"FTHkey composer {cases.Length*2} PASS");
    }
}

public partial class Host
{
    // Explicit test entry point only: no logging in ordinary application sessions.
    void StartFTHkeyProbe()
    {
        string root=Path.Combine(AppContext.BaseDirectory,@"..\..\..\obj\FTHkey-probe");
        root=Path.GetFullPath(root);Directory.CreateDirectory(root);
        string trace=Path.Combine(root,"input.log");
        File.WriteAllText(trace,"FTHkey · external Vietnamese OFF required · AvalonEdit 6.3.1.120 · IME disabled\n");
        // Standalone fixture: no override of Host's Git-dependent writable policy.
        var view=new ICSharpCode.AvalonEdit.TextEditor {FontSize=20,ShowLineNumbers=true,WordWrap=true};
        var controller=new FTHkeyController(view);
        var window=new Window {Title="FTHkey · Probe",Width=1100,Height=700,Content=view};
        window.Closed+=(_,_)=>Close();
        Hide();window.Show();view.Focus();
        var area=view.TextArea;int changes=0;
        void Write(string kind,string input)=>File.AppendAllText(trace,JsonSerializer.Serialize(new {
            kind,input,changes,text=view.Text,caret=view.CaretOffset,focused=area.IsKeyboardFocused
        })+"\n");
        area.AddHandler(Keyboard.PreviewKeyDownEvent,new KeyEventHandler((_,e)=>Write("PreviewKeyDown",e.Key.ToString())),true);
        area.AddHandler(Keyboard.KeyDownEvent,new KeyEventHandler((_,e)=>Write("KeyDown",e.Key.ToString())),true);
        area.AddHandler(TextCompositionManager.PreviewTextInputEvent,new TextCompositionEventHandler((_,e)=>Write("PreviewTextInput",e.Text)),true);
        area.TextEntering+=(_,e)=>Write("TextEntering",e.Text);
        area.TextEntered+=(_,e)=>Write("TextEntered",e.Text);
        view.Document.Changed+=(_,e)=>{changes++;Write("Document.Changed",$"{e.Offset}/{e.RemovalLength}/{e.InsertedText.Text}");};
        area.AddHandler(Keyboard.KeyUpEvent,new KeyEventHandler((_,e)=>Write("KeyUp",e.Key.ToString())),true);
    }

    async Task VerifyFTHkey(StringBuilder log,string target,string other)
    {
        FTHkeyChecks.Composer(log);
        OpenFile(target);
        var tab=Active!;
        async Task Focus() {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Activate();tab.View.Focus();Keyboard.Focus(tab.View.TextArea);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Require(tab.View.TextArea.IsKeyboardFocused,"FTHkey focus");
        }
        void Type(string text) {foreach(char c in text)tab.View.TextArea.PerformTextInput(c.ToString());}
        await Focus();
        tab.View.Text="";Type("tieengs");
        Require(tab.View.Text=="tiếng" && tab.View.CaretOffset==5,"FTHkey input/caret");
        tab.View.Undo();Require(tab.View.Text=="tiêng","FTHkey undo");
        tab.View.Redo();Require(tab.View.Text=="tiếng","FTHkey redo");
        tab.View.Text="";
        Type("FTH workspace ddang chayj treen Windows.\nCodex dungf gpt-6.1-sol.\nraww input vaf review vaanx phair giuwx nguyeen.\nREADME.md FTH_SYSTEM_CONTEXT.md snake_case PascalCase camelCase GitHub WPF JSON C# .NET C:\\Users\\Sheeplark\\Desktop");
        Require(tab.View.Text.Replace("\r\n","\n")=="FTH workspace đang chạy trên Windows.\nCodex dùng gpt-6.1-sol.\nraw input và review vẫn phải giữ nguyên.\nREADME.md FTH_SYSTEM_CONTEXT.md snake_case PascalCase camelCase GitHub WPF JSON C# .NET C:\\Users\\Sheeplark\\Desktop",
            "FTHkey mixed prose: "+tab.View.Text);
        tab.View.Text="";Type("aa");Require(tab.View.Text=="â","FTHkey aa");
        tab.View.Undo();Require(tab.View.Text=="a","FTHkey aa undo");
        tab.View.Redo();Require(tab.View.Text=="â","FTHkey aa redo");
        tab.View.Text="xy";tab.View.CaretOffset=0;tab.View.TextArea.OverstrikeMode=true;
        Type("aa");Require(tab.View.Text=="aa","FTHkey overstrike native");
        tab.View.TextArea.OverstrikeMode=false;
        tab.View.Text="";Type("a");
        tab.View.TextArea.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this)!,0,Key.Back){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Type("s");Require(tab.View.Text=="as","FTHkey backspace reset");
        tab.View.Text="";Type("a");tab.View.CaretOffset=0;tab.View.CaretOffset=1;Type("s");
        Require(tab.View.Text=="as","FTHkey navigation reset");
        tab.View.Text="";Type("a");tab.View.Select(0,1);Type("s");
        Require(tab.View.Text=="s","FTHkey selection");
        tab.View.Select(0,1);Type("aa");Require(tab.View.Text=="â","FTHkey selection composition");
        tab.View.Text="";Type("a");
        OpenFile(other);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        OpenFile(target);await Focus();Type("s");
        Require(tab.View.Text=="as","FTHkey tab reset");
        tab.View.Text="a";tab.View.CaretOffset=1;await Focus();Type("s");Require(tab.View.Text=="as","FTHkey external change reset");
        ReloadFromDisk(tab);await Focus();tab.View.CaretOffset=tab.View.Document.TextLength;Type("s");
        Require(tab.View.Text==tab.Saved.Text+"s","FTHkey reload reset");
        tab.View.Text="";Type("a");Search.Visibility=Visibility.Visible;Query.Focus();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Query.Text="";
        TextCompositionManager.StartComposition(new TextComposition(InputManager.Current,Query,"aa"));
        Require(Query.Text=="aa","FTHkey search isolation");
        Input.Focus();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);Input.Text="";
        TextCompositionManager.StartComposition(new TextComposition(InputManager.Current,Input,"aa"));
        Require(Input.Text=="aa","FTHkey chat isolation");
        await Focus();Type("s");Require(tab.View.Text=="as","FTHkey focus reset");
        foreach(string text in new[]{"người dùng / workspace / GPT-6.1 Sol","aa ow tieengs workspace"}) {
            tab.View.Text="";
            // Exercise native paste without permanently replacing the user's clipboard.
            var old=Clipboard.GetDataObject();
            try {Clipboard.SetText(text);ApplicationCommands.Paste.Execute(null,tab.View.TextArea);}
            finally {if(old!=null)Clipboard.SetDataObject(old,true);else Clipboard.Clear();}
            Require(tab.View.Text==text,"FTHkey paste");Type("s");
            Require(tab.View.Text==text+"s","FTHkey paste reset");
        }
        tab.View.IsReadOnly=true;string before=tab.View.Text;Type("aa");
        Require(tab.View.Text==before,"FTHkey read-only");tab.View.IsReadOnly=false;
        ReloadFromDisk(tab);await Focus();
        review.AcceptCanon("Thử",true);review.Apply(tab.Saved,tab.View.Text,0,1);
        tab.View.CaretOffset=tab.View.Document.TextLength;Type("aa");
        Require(review.Pending==null && review.Canon=="Thử","FTHkey Review invalidation");
        review.ClearCanon();ReloadFromDisk(tab);Query.Clear();Input.Clear();Search.Visibility=Visibility.Collapsed;
        log.AppendLine("FTHkey WPF integration / focus / selection / navigation / tab / reload / paste / undo / read-only / Review PASS");
    }
}
