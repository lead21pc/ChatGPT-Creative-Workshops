using System.Windows;

public partial class Host
{
    static void Require(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
    }
    static void Blocked(Action action)
    {
        try { action(); }
        catch(Exception) { return; }
        throw new Exception("Thao tác đáng lẽ phải bị chặn.");
    }

    void VerifyLanguage(StringBuilder log)
    {
        bool english=Ui.Language=="en";
        Require((string)((System.Windows.Controls.ListBoxItem)Mode.Items[0]).Content==(english?"Edit":"Soạn"),"Interface editor mode");
        Require((string)((System.Windows.Controls.TabItem)PanelTabs.Items[2]).Header==(english?"Review edit":"Duyệt sửa"),"Interface review tab");
        Require((string)MoreActionsButton.ContextMenu!.Items.OfType<System.Windows.Controls.MenuItem>().First().Header==(english?"Open file   Ctrl+O":"Mở tệp   Ctrl+O"),"Interface detached menu");
        Require((string)((System.Windows.Controls.ListBoxItem)ThemeModeList.Items[2]).Content==(english?"Dark":"Tối"),"Interface theme display");
        Require((string)((System.Windows.Controls.ListBoxItem)ThemeModeList.Items[2]).Tag=="Tối","Stable theme preference key");
        Require(Commands().Any(h=>h.Title==(english?"Search workspace":"Tìm trong workspace")),"Localized command search");
        string original=Ui.Language;
        LanguageList.SelectedIndex=english?0:1;
        Require(prefs.Language==(english?"vi":"en") && Ui.Language==prefs.Language,"Language applies immediately");
        Require((string)((System.Windows.Controls.ListBoxItem)Mode.Items[0]).Content==(english?"Soạn":"Edit"),"Existing XAML changes immediately");
        Require(Connection.Text==(english?"Ngoại tuyến":"Offline"),"Existing code label changes immediately");
        SyncSettingsUI();
        Require((string)((System.Windows.Controls.ListBoxItem)LanguageList.SelectedItem).Tag==prefs.Language,"Language selector survives settings refresh");
        LanguageList.SelectedIndex=english?1:0;
        Require(prefs.Language==original,"Language selector restores original choice");
        var currentSpace=space;
        try {
            space=null;
            Exception? dialogFailure=null;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,()=>{
                var dialog=OwnedWindows.Cast<Window>().Single();
                try {
                    var panel=(System.Windows.Controls.StackPanel)dialog.Content;
                    var choices=panel.Children.OfType<System.Windows.Controls.ComboBox>().ToArray();
                    Require(choices.Length==3,"Welcome settings language / theme / font size");
                    Require((string)choices[0].SelectedValue==(english?"English":"Tiếng Việt"),"Welcome selected language");
                    Require((string)((System.Windows.Controls.ComboBoxItem)choices[1].Items[2]).Content==(english?"Dark":"Tối"),"Welcome localized theme");
                    choices[0].SelectedIndex=english?0:1;
                    Require(Ui.Language==(english?"vi":"en") && prefs.Language==Ui.Language,"Welcome selection applies before Save");
                    Require(dialog.Title==(english?"FTH Host  /  Thiết lập":"FTH Host  /  Settings"),"Open dialog title changes immediately");
                    Require((string)((System.Windows.Controls.ComboBoxItem)choices[1].Items[2]).Content==(english?"Tối":"Dark"),"Open dialog options change immediately");
                    panel.Children.OfType<System.Windows.Controls.Button>().Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                } catch(Exception ex) {dialogFailure=ex;dialog.Close();}
            });
            SettingsClick(this,new());
            if(dialogFailure!=null)throw dialogFailure;
            Require(prefs.Language==(english?"vi":"en") && Ui.Language==prefs.Language,"Welcome settings keeps live language");
            SetLanguage(original);
        } finally {space=currentSpace;}
        var text="Nội dung tác giả — author content";
        Require(Ui.Text(text)==text,"Content is not translated");
        try { new Review().AcceptCanon("");Require(false,"Expected validation error"); }
        catch(Exception ex) { Require(ex.Message==(english?"Select or enter the content to accept.":"Chọn hoặc nhập phần muốn nhận."),"Localized validation error"); }
        log.AppendLine("Interface / language selection / commands / menus / stable settings / content preservation PASS ("+original+")");
    }

    async Task VerifyLiveLanguage(StringBuilder log,string target,string other)
    {
        string originalLanguage=Ui.Language;
        var oldClient=client;
        var oldMode=Mode.SelectedIndex;
        var oldPanel=PanelTabs.SelectedIndex;
        OpenFile(other);
        var dirty=Active!;
        dirty.View.AppendText(" local draft");
        dirty.View.Select(1,3);
        var dirtyText=dirty.View.Text;
        OpenFile(target);
        var clean=Active!;
        var document=clean.View.Document;
        var text=clean.View.Text;
        var disk=File.ReadAllBytes(target);
        clean.View.Select(0,1);
        Mode.SelectedIndex=2;UpdateReading();
        var preview=clean.Preview.Document;
        var tabs=Documents.ToArray();
        review.AcceptCanon("Canon đang giữ");
        var request=review.Apply(clean.Saved,text,0,1);
        review.Preview(request,JsonSerializer.Serialize(new {target=request.Name,basis=request.Source.Hash,replacement="Mới"}),text);
        var rows=ChangeRow.Build(request.Before,review.After!,1);
        Changes.ItemsSource=rows;
        ShowEditSummary(request,rows);
        Draft.Text="Nháp Canon chưa nhận";Accepted.Text=review.Canon;
        UpdateState();Approve.IsEnabled=Decline.IsEnabled=true;
        var first=chat!;
        first.Thread="thread-first";first.Binding="binding-first";
        AddMessage("Tác giả","Chép");
        Input.Text="Nháp chat thứ nhất";
        NewChat(this,new());
        var second=chat!;
        second.Thread="thread-second";second.Binding="binding-second";
        second.DeliveryThread="delivery-thread";second.DeliveryBinding="delivery-binding";
        second.Trace.Add("source-read");
        AddMessage("Codex","Nội dung hội thoại giữ nguyên");
        Input.Text="Nháp chat thứ hai";Input.AppendText("!");Input.Select(2,4);
        var inputText=Input.Text;
        var inputCanUndo=Input.CanUndo;
        var inputUndoLimit=Input.UndoLimit;
        var cards=Messages.Children.Cast<UIElement>().ToArray();
        var card=(System.Windows.Controls.Border)cards.Single();
        var cardPanel=(System.Windows.Controls.StackPanel)card.Child;
        var rich=cardPanel.Children.OfType<System.Windows.Controls.RichTextBox>().Single();
        rich.SelectAll();
        var richSelection=rich.Selection.Text;
        var chats=Chats.Items.Cast<Conversation>().ToArray();
        var logs=chats.Select(c=>c.Log.ToArray()).ToArray();
        var trace=second.Trace.ToArray();
        var oldThread=second.Thread;
        var savedSelection=Tabs.SelectedItem;
        var nav=NavModes.SelectedItem;
        var selection=(clean.View.SelectionStart,clean.View.SelectionLength);
        var caret=clean.View.CaretOffset;
        using var fake=new CodexCliProvider(Current.Root,()=>Task.FromResult<string?>(null),_=>Task.CompletedTask);
        client=fake;
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var work=Run(async()=>await completion.Task);
        var activeRun=running;
        try {
            foreach(var language in new[]{originalLanguage=="en"?"vi":"en",originalLanguage}) {
                LanguageList.SelectedIndex=language=="en"?1:0;
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                bool en=language=="en";
                Require(Ui.Language==language && prefs.Language==language,"Live selected language");
                Require((string)((System.Windows.Controls.ListBoxItem)Mode.Items[0]).Content==(en?"Edit":"Soạn"),"Live XAML label");
                MoreActionsClick(this,new());
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Require((string)MoreActionsButton.ContextMenu!.Items.OfType<System.Windows.Controls.MenuItem>().First().Header==(en?"Open file   Ctrl+O":"Mở tệp   Ctrl+O"),"Live detached context menu: "+MoreActionsButton.ContextMenu!.Items.OfType<System.Windows.Controls.MenuItem>().First().Header);
                MoreActionsButton.ContextMenu!.IsOpen=false;
                Require(Connection.Text==(en?"Working…":"Đang xử lý…"),"Live in-flight connection label");
                Require(ReviewStatusText.Text==(en?"Awaiting write approval":"Chờ duyệt ghi") && DiffLabel.Text.Contains(en?"Before":"Trước"),"Live pending review labels");
                Require((string)dirty.DirtyDot.ToolTip==(en?"Unsaved":"Chưa lưu"),"Live existing document tooltip");
                Require(((System.Windows.Controls.TextBlock)((System.Windows.Controls.TreeViewItem)Tree.Items[0]).Header).Text==(en?"Open files":"Đang mở"),"Live existing tree label");
                Require(Chats.Text.EndsWith(en?"Offline":"Ngoại tuyến"),"Live selected chat title: "+Chats.Text);
                Require(Decisions.Text==(en?"Session canon history":"Lịch sử canon trong phiên"),"Live selected canon history label: "+Decisions.Text);
                Require(ReferenceEquals(Tabs.SelectedItem,savedSelection) && Documents.SequenceEqual(tabs) && ReferenceEquals(NavModes.SelectedItem,nav),"Preserve document tabs and navigation selection");
                Require(ReferenceEquals(clean.View.Document,document) && clean.View.Text==text && !clean.Dirty && dirty.View.Text==dirtyText && dirty.Dirty,"Preserve clean and unsaved editor content");
                Require((clean.View.SelectionStart,clean.View.SelectionLength)==selection && clean.View.CaretOffset==caret && dirty.View.SelectionStart==1 && dirty.View.SelectionLength==3,"Preserve editor caret and selection");
                Require(ReferenceEquals(clean.Preview.Document,preview) && Mode.SelectedIndex==2,"Preserve rendered preview and view mode");
                Require(File.ReadAllBytes(target).SequenceEqual(disk),"Language switch does not write lore");
                Require(ReferenceEquals(review.Pending,request) && review.After=="Mới" && review.Canon=="Canon đang giữ" && ReferenceEquals(Changes.ItemsSource,rows) && Approve.IsEnabled && Decline.IsEnabled,"Preserve pending edit and approval state");
                Require(Draft.Text=="Nháp Canon chưa nhận" && Accepted.Text=="Canon đang giữ","Preserve Canon draft and accepted content");
                Require(ReferenceEquals(chat,second) && ReferenceEquals(Chats.SelectedItem,second) && Chats.Items.Cast<Conversation>().SequenceEqual(chats),"Preserve chat objects and active chat");
                Require(Input.Text==inputText && Input.SelectionStart==2 && Input.SelectionLength==4 && Input.CanUndo==inputCanUndo && Input.UndoLimit==inputUndoLimit,"Preserve chat draft selection and undo");
                Require(chats.Select((c,i)=>c.Log.SequenceEqual(logs[i])).All(x=>x) && first.Draft=="Nháp chat thứ nhất","Preserve messages and inactive draft");
                Require(second.Thread==oldThread && second.Binding=="binding-second" && first.Thread=="thread-first" && first.Binding=="binding-first" && second.DeliveryThread=="delivery-thread" && second.DeliveryBinding=="delivery-binding" && second.Trace.SequenceEqual(trace),"Preserve thread binding and delivery");
                Require(ReferenceEquals(client,fake) && ReferenceEquals(running,activeRun) && running is {IsCancellationRequested:false} && !work.IsCompleted,"Preserve active request and client");
                Require(Messages.Children.Cast<UIElement>().SequenceEqual(cards) && rich.Selection.Text==richSelection,"Preserve chat cards and response selection");
                var buttons=((System.Windows.Controls.DockPanel)cardPanel.Children[0]).Children.OfType<System.Windows.Controls.Button>().ToArray();
                Require((string)buttons[0].Content==(en?"Copy":"Chép"),"Live existing message buttons");
            }
            Input.Undo();Require(Input.Text!=inputText,"Chat undo still works after language switch");
            Input.Redo();Require(Input.Text==inputText,"Chat redo still works after language switch");
            dirty.View.Undo();Require(!dirty.Dirty,"Editor undo still works after language switch");
            dirty.View.Redo();Require(dirty.View.Text==dirtyText,"Editor redo still works after language switch");
        } finally {
            completion.TrySetResult();await work;
            client=oldClient;
            review.ClearCanon();ClearPreview();Draft.Clear();Accepted.Clear();
            dirty.View.Undo();
            SetLanguage(originalLanguage);
            Mode.SelectedIndex=oldMode;UpdateReading();PanelTabs.SelectedIndex=oldPanel;
            ResetChats();Input.Clear();
        }
        CommandsClick(this,new());
        Filter.Text="";
        async Task FinishPicker() {
            var elapsed=Stopwatch.StartNew();
            while(filtering!=null && elapsed.Elapsed<TimeSpan.FromSeconds(2))await Task.Delay(10);
            Require(filtering==null,"Live command palette completes");
        }
        try {
            await FinishPicker();
            LanguageList.SelectedIndex=originalLanguage=="en"?0:1;
            await FinishPicker();
            Require(Flyout.Visibility==Visibility.Visible && Filter.Text=="" && Results.Items.Cast<Hit>().Any(h=>h.Title==(originalLanguage=="en"?"Tìm trong workspace":"Search workspace")),"Open command palette updates in place");
        } finally {Dismiss(this,new(),false);SetLanguage(originalLanguage);}
        log.AppendLine("Live language / dirty documents / selections / undo-redo / preview / Canon / pending review / multiple chats / active request PASS (fixture transport)");
    }

    async Task VerifyQuickOpen(StringBuilder log)
    {
        async Task Complete()
        {
            var ceiling=Stopwatch.StartNew();
            // Await the current request's finally block, not a fixed debounce delay.
            while(filtering!=null && ceiling.Elapsed<TimeSpan.FromSeconds(2))
                await Task.Delay(10);
            Require(filtering==null,"Quick Open chưa hoàn tất: "+Hint.Text);
        }
        System.Windows.Input.KeyEventArgs Key(System.Windows.Input.Key key)
        {
            var e=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,key)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            Filter.RaiseEvent(e);
            return e;
        }
        QuickClick(this,new());
        Filter.Text=".md";
        await Complete();
        Require(Results.Items.Count>=2 && Results.SelectedIndex==0,"Quick Open kết quả");
        Filter.Text="notes";
        Filter.Text="__quick_open_missing_"+Guid.NewGuid().ToString("N");
        Require(Results.Items.Count==0,"Quick Open bỏ kết quả cũ khi đổi query");
        await Complete();
        Require(Results.Items.Count==0,"Quick Open không dùng kết quả query đã hủy");
        Filter.Clear();
        await Complete();
        Require(Filter.Text=="" && Results.Items.Count>=2,"Quick Open xóa query");
        Filter.Text=".md";
        await Complete();
        Require(Results.Items.Cast<Hit>().All(h=>h.Title.Contains(".md",StringComparison.OrdinalIgnoreCase)) &&
            Results.Items.Count>=2 && Results.SelectedIndex==0,"Quick Open kết quả query hiện tại");
        var down=Key(System.Windows.Input.Key.Down);
        Require(down.Handled && Results.SelectedIndex==1,"Quick Open phím xuống");
        var up=Key(System.Windows.Input.Key.Up);
        Require(up.Handled && Results.SelectedIndex==0,"Quick Open phím lên");
        var expected=((Hit)Results.SelectedItem).PathName;
        var original=File.ReadAllBytes(expected);
        var query=Filter.Text;
        var enter=Key(System.Windows.Input.Key.Enter);
        System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
            System.Windows.Input.InputManager.Current,System.Windows.Input.Keyboard.FocusedElement as IInputElement??this,"\r"));
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Require(enter.Handled && Active!.Saved.PathName==expected && Flyout.Visibility==Visibility.Collapsed,
            "Quick Open Enter mở đúng tệp");
        Require(Filter.Text==query && !Active!.Dirty && !Active.View.Text.Contains('\r') &&
            File.ReadAllBytes(expected).SequenceEqual(original),"Quick Open Enter không chèn newline");
        log.AppendLine("Quick Open / query completion / cancellation / clear / keyboard / Enter PASS");
    }

    sealed class UiFakeProvider(
        string id,
        string displayName,
        ProviderCapabilities capabilities,
        Func<CancellationToken,Task<IReadOnlyList<ProviderModel>>> connect,
        Func<ProviderTurnRequest,CancellationToken,Task<ProviderTurnResult>> runTurn) : IFthProvider
    {
        public string Id=>id;
        public string DisplayName=>displayName;
        public ProviderCapabilities Capabilities=>capabilities;
        public bool Alive {get;private set;}=true;
        public bool Disposed {get;private set;}
        public int TurnCalls {get;private set;}
        public Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct=default)=>connect(ct);
        public Task<string> CreateSessionAsync(ProviderSessionRequest request,CancellationToken ct=default)=>Task.FromResult("ui-sess");
        public Task CloseSessionAsync(string sessionId,CancellationToken ct=default)=>Task.CompletedTask;
        public Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest request,CancellationToken ct=default){TurnCalls++;return runTurn(request,ct);}
        public void Dispose(){Disposed=true;Alive=false;}
    }

    async Task VerifyProviders(StringBuilder log,string stateDir)
    {
        var savedFactory=providerFactory;
        var savedStateDir=stateDirectoryOverride;
        var savedProvider=prefs.Provider;
        var savedModel=prefs.Model;
        var savedEffort=prefs.Effort;
        var allCaps=new ProviderCapabilities(true,true,true,true,false,false,true,true);
        var created=new Dictionary<string,UiFakeProvider>();
        async Task WaitIdle()
        {
            var sw=Stopwatch.StartNew();
            while(running!=null && sw.Elapsed<TimeSpan.FromSeconds(5)) await Task.Delay(10);
            Require(running==null,"Provider switch timed out");
        }
        UiFakeProvider MakeA()=>created["a"]=new UiFakeProvider("openai","OpenAI",allCaps,
            _=>Task.FromResult<IReadOnlyList<ProviderModel>>([
                new("model-reason",["low","high"],"low",Preferred:true),
                new("model-plain",[],"")
            ]),
            async (req,ct)=>{
                if(req.OutputSchema?["properties"]?["findings"]!=null)return new ProviderTurnResult(JsonSerializer.Serialize(new {status=(string?)req.OutputSchema["properties"]?["status"]?["enum"]?[0]=="CHECKER_CORRECT"?"CHECKER_CORRECT":"PASS",findings=Array.Empty<object>()}),req.Model);
                if(req.OutputSchema!=null && !req.Edit)return new ProviderTurnResult(JsonSerializer.Serialize(new {selected_ids=Array.Empty<string>(),conditional_flags=new AntiDriftCatalog().Conditions.ToDictionary(k=>k,k=>"no"),short_reason="UI fixture"}),req.Model);
                var r1=await req.OnToolCall!(new ToolCall("1","fth_route_plan",JsonSerializer.SerializeToNode(new {direct=Array.Empty<string>(),conditions=new {},basis="ui-test"})!),ct);
                Require(r1.Success,"UI provider route");
                foreach(var file in Semantic.Controls.Take(2)) {
                    var rd=await req.OnToolCall(new ToolCall("r","fth_read_source",JsonSerializer.SerializeToNode(new {relative_path=file,read_mode="FULL_FILE"})!),ct);
                    var p=JsonNode.Parse(rd.Content)!;
                    while(!(bool)p["is_last"]!) {
                        rd=await req.OnToolCall(new ToolCall("n","fth_source_next",JsonSerializer.SerializeToNode(new {delivery_id=(string)p["delivery_id"]!})!),ct);
                        p=JsonNode.Parse(rd.Content)!;
                    }
                    var ack=await req.OnToolCall(new ToolCall("a","fth_source_ack",JsonSerializer.SerializeToNode(new {delivery_id=(string)p["delivery_id"]!,terminal_token=(string)p["terminal_token"]!})!),ct);
                    Require(ack.Success,"UI provider ack "+file);
                }
                var answer=req.Instructions.Contains("Controlled authoring apply:")?"{\"target\":\"fixture.md\",\"basis\":\"fixture\",\"replacement\":\"controlled\"}":"**ui-provider-ok**";
                var sub=await req.OnToolCall(new ToolCall("s","fth_submit_answer",JsonSerializer.SerializeToNode(new {revision=1,answer})!),ct);
                Require(sub.Success,"UI provider submit");
                return new ProviderTurnResult(answer,req.Model);
            });
        UiFakeProvider MakeB()=>created["b"]=new UiFakeProvider("moonshot","Moonshot",allCaps with {ReasoningControl=false},
            _=>Task.FromResult<IReadOnlyList<ProviderModel>>([new("kimi-k3",[],"",Preferred:true)]),
            (_, _)=>Task.FromResult(new ProviderTurnResult("b-ok","kimi-k3")));
        UiFakeProvider MakeC()=>created["c"]=new UiFakeProvider("anthropic","Anthropic",allCaps,
            _=>Task.FromException<IReadOnlyList<ProviderModel>>(new IOException("Key invalid")),
            (_, _)=>Task.FromResult(new ProviderTurnResult("c-ok","c")));
        UiFakeProvider MakeD()=>created["d"]=new UiFakeProvider("alibaba","Alibaba",allCaps with {StructuredToolLoop=false},
            _=>Task.FromResult<IReadOnlyList<ProviderModel>>([new("qwen-plus",[],"",Preferred:true)]),
            (_, _)=>Task.FromResult(new ProviderTurnResult("d-ok","qwen-plus")));

        try {
            stateDirectoryOverride=stateDir;
            providerFactory=(desc,_)=>desc.Id switch {
                "openai"=>MakeA(),
                "moonshot"=>MakeB(),
                "anthropic"=>MakeC(),
                "alibaba"=>MakeD(),
                _=>MakeA()
            };

            Require(KeyButton.Visibility==Visibility.Collapsed,"Codex hides API Key button");
            Providers.SelectedItem=ProviderCatalog.Find("openai");
            await WaitIdle();
            Require(KeyButton.Visibility==Visibility.Visible,"OpenAI shows API Key button");
            Require(client==created["a"] && Models.Items.Count==2 && ((ProviderModel)Models.SelectedItem!).Name=="model-reason","Provider A connect refreshes models");
            Require(Efforts.Visibility==Visibility.Visible && Efforts.IsEnabled && Efforts.Items.Count==2 && (string?)Efforts.SelectedItem=="low","Provider A enables Reasoning selector");

            Models.SelectedItem=Models.Items.Cast<ProviderModel>().Single(m=>m.Name=="model-plain");
            Require(Efforts.Visibility==Visibility.Collapsed && !Efforts.IsEnabled,"Model without reasoning hides/disables Reasoning selector");

            Require(chat!.Verification.CheckerState(false)=="OFF","Checker defaults OFF");
            ExecutionChecker.IsChecked=true;
            Input.Text="Kiểm thử provider UI";
            await Run(Chat);
            Require(chat!.Log.Any(m=>Message.IsAssistant(m.Role) && m.Text=="**ui-provider-ok**"),"Provider A semantic turn succeeds without reasoning");

            Require(chat!.Verification.Deterministic?.Status=="PASS" && chat.Verification.Checker?.Status=="PASS" && chat.Verification.Semantic==null,"UI separates deterministic/checker PASS from semantic NOT RUN");
            RefreshVerificationClick(this,new());
            Require(chat.Verification.CheckerState(true)=="PASS","UI deterministic refresh preserves healthy checker binding");
            await Run(AuditCurrentChecker);
            Require(chat.Verification.Meta?.Status=="CHECKER_CORRECT","UI Audit Checker uses original report");
            AntiDriftGate.IsChecked=false;
            var controlledEdit=await Ask("Controlled fixture",true);
            Require((string?)JsonNode.Parse(controlledEdit)?["replacement"]=="controlled","Controlled apply creates JSON in same ACK-gated primary turn");
            Require(chat!.Verification.Semantic?.Status=="PASS" && chat.Verification.Deterministic?.Status=="PASS","Controlled apply operation automatically runs separate semantic review");
            ExecutionChecker.IsChecked=false;
            Draft.Text="Canon fixture";
            AntiDriftGate.IsChecked=false;
            await AcceptCanonControlled();
            Require(review.Canon=="Canon fixture" && chat!.ControlState!.Enabled && chat.ControlState.Operation==FthOperation.CanonMutation,"Canon workflow forces gate ON even when toggle OFF");
            AntiDriftGate.IsChecked=true;
            Providers.SelectedItem=ProviderCatalog.Find("moonshot");
            await WaitIdle();
            Require(created["a"].Disposed && client==created["b"] && Models.Items.Count==1 && ((ProviderModel)Models.SelectedItem!).Name=="kimi-k3","Switching to Provider B disposes A and refreshes models");
            Require(Efforts.Visibility==Visibility.Collapsed && !Efforts.IsEnabled && prefs.Provider=="moonshot","Provider B without reasoning keeps UI working and disables Reasoning");

            Providers.SelectedItem=ProviderCatalog.Find("anthropic");
            await WaitIdle();
            Require(created["b"].Disposed && client==null && Models.Items.Count==0 && Efforts.Visibility==Visibility.Collapsed,"Failed provider connect cleans up cleanly");

            Providers.SelectedItem=ProviderCatalog.Find("alibaba");
            await WaitIdle();
            Require(client==created["d"] && Status.Text.Contains("StructuredToolLoop"),"Provider missing StructuredToolLoop warns on connect");
            Input.Text="Phải bị chặn";
            await Run(Chat);
            Require(created["d"].TurnCalls==0 && chat!.Log.Last().Role=="Lỗi","Provider missing StructuredToolLoop blocks semantic turn before execution");

            AddMessage("Codex","**legacy**");
            var legacyCard=(System.Windows.Controls.Border)Messages.Children[^1];
            var legacyPanel=(System.Windows.Controls.StackPanel)legacyCard.Child;
            var legacyBar=(System.Windows.Controls.DockPanel)legacyPanel.Children[0];
            Require(legacyBar.Children.OfType<System.Windows.Controls.Button>().Count()==2,"Legacy Codex role still renders with Copy and Selection -> Draft");
            log.AppendLine("UI Provider switch / reasoning hide / fail-closed / legacy card PASS");
        } finally {
            providerFactory=savedFactory;
            stateDirectoryOverride=savedStateDir;
            Disconnect();
            syncingProvider=true;
            Providers.SelectedItem=ProviderCatalog.Find(savedProvider);
            syncingProvider=false;
            prefs.Provider=savedProvider;
            prefs.Model=savedModel;
            prefs.Effort=savedEffort;
            UpdateKeyButton();
            ResetChats();
            Input.Clear();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
    }

    async Task Verify(bool live)
    {
        int code=1;
        var log=new StringBuilder();
        var project=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,@"..\..\.."));
        var root=Directory.CreateDirectory(Path.Combine(project,"obj",Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var real=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                @"CI Versioning Audit & Changelog\Project Feather Core");
            if(!live){
                Require(SemanticChecks.Run()==0,"Semantic deterministic checks thất bại; xem semantic-test.log");
                Require(await Task.Run(ProviderChecks.Run)==0,"Provider deterministic checks thất bại; xem provider-test.log");
                log.AppendLine("Semantic + Provider deterministic checks PASS");
            }
            SelectRoot(real);
            log.AppendLine(LocationLabel.Text);
            Workspace.Git(root,"clone","--shared","--no-checkout","--",space!.Repo,root);
            File.WriteAllText(Path.Combine(root,"00_AETHERFIRE_CONSOLIDATION_INDEX.md"),"Thử nghiệm");
            var target=Path.Combine(root,"11_TEST_CURRENT.md");
            var other=Path.Combine(root,"12_TEST_CURRENT.md");
            const string original="Đầu\nMàu cũ\nCuối", canon="Màu lam";
            File.WriteAllText(target,original,Encoding.UTF8);
            File.WriteAllText(other,"Giữ");
            // The live chat binds all four controls, even for this disposable workspace.
            // Synthetic controls exercise the host path without copying production FTH semantics.
            foreach(var (relative,text) in new[]{
                (Semantic.Controls[0],"# Smoke fixture\nĐây là workspace hư cấu dùng một lần, không phải nguồn FTH production. Đọc Project Feather Core CI/FTH_CI_version_v3.5.md trước khi trả lời.\n"),
                (Semantic.Controls[1],"# CI của smoke fixture\nChỉ xử lý bài thử màu viên đá và nhắc lại đề xuất trong hội thoại. Không suy diễn canon FTH thật. Nội dung tác giả đưa vào đủ cho bài thử này; không cần đọc lore, Router hoặc Pipeline. Mọi đề xuất chờ tác giả duyệt; không ghi tệp.\n"),
                (Semantic.Controls[2],"# Router của smoke fixture; không phải Router production\nfixture: stone_color\nsource_policy: author_input_only\n"),
                (Semantic.Controls[3],"# Pipeline của smoke fixture\nĐề xuất màu bằng văn bản; quyền chấp nhận canon và ghi thuộc tác giả qua Host.\n")
            }) {
                var control=Path.Combine(root,relative);
                Directory.CreateDirectory(Path.GetDirectoryName(control)!);
                File.WriteAllText(control,text,new UTF8Encoding(false));
            }
            Require(!string.IsNullOrEmpty(Semantic.Binding(root,"codex","fixture","low")),"Fixture thiếu bộ controls để bind chat");
            log.AppendLine("Disposable fixture / four controls / chat binding PASS; không kiểm chứng ngữ nghĩa FTH production");
            SelectRoot(root);
            ProductChecks.Run(Current,log);
            VerifyLanguage(log);
            RefreshTree(this,new());
            Require(Tree.Items.Count==5,"Cây nguồn thiếu nhóm");
            foreach(var f in new[]{"notes.md","guide.md"})OpenFile(Path.Combine(root,f));
            Require(Editor.IsReadOnly,"Ghi tài liệu tham khảo");
            Mode.SelectedIndex=2;UpdateReading();Require(Outline.Items.Count>0 && Outline.SelectedIndex==-1,"Outline Slice 2 items");Outline.SelectedIndex=0;ActivateOutlineHeading();
            Require(Active!.Preview.Document.Blocks.Count>0,"Markdown");
            Mode.SelectedIndex=0;
            prefs.Theme="Tối";Theme();
            Require(Resources["Surface"] is System.Windows.Media.SolidColorBrush && Resources["SurfaceRaised"] is System.Windows.Media.SolidColorBrush && Resources["SurfaceSidebar"] is System.Windows.Media.SolidColorBrush,"Theme tokens dark");
            prefs.Theme="Sáng";Theme();
            prefs.Theme="Hệ thống";Theme();
            UpdateLayout();
            Require(LeftCol.ActualWidth is >=210 and <=420 && RightCol.ActualWidth is >=330 and <=640,"Slice 1 panel proportions");
            LeftCol.Width=new GridLength(310);RightCol.Width=new GridLength(480);UpdateLayout();
            double baseCenter=CenterCol.ActualWidth;
            ToggleLeftPane();UpdateLayout();
            Require(leftCollapsed && LeftPane.Visibility==Visibility.Collapsed && LeftCol.ActualWidth==0 && CenterCol.ActualWidth>baseCenter,"Slice 1 collapse left");
            ToggleLeftPane();UpdateLayout();
            Require(!leftCollapsed && Math.Abs(LeftCol.ActualWidth-310)<2,"Slice 1 restore left width");
            ToggleLeftPane();ToggleRightPane();UpdateLayout();
            Require(leftCollapsed && rightCollapsed && CenterCol.ActualWidth>baseCenter+600,"Slice 1 collapse both");
            ToggleLeftPane();ToggleRightPane();UpdateLayout();
            Require(!leftCollapsed && !rightCollapsed && Math.Abs(RightCol.ActualWidth-480)<2,"Slice 1 restore right width");
            LeftCol.Width=new GridLength(260);RightCol.Width=new GridLength(396);UpdateLayout();
            prefs.Theme="Sáng";Theme();
            OpenFile(target);
            OpenFile(other);
            await VerifyFTHkey(log,target,other);
            await VerifyLiveLanguage(log,target,other);
            OpenFile(other);
            Search.Visibility=Visibility.Visible;
            Query.Focus();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Query.Text="Giữ";
            ReplaceWith.Text="Giữ nguyên";
            var enter=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Enter)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            Query.RaiseEvent(enter);
            System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
                System.Windows.Input.InputManager.Current,System.Windows.Input.Keyboard.FocusedElement as IInputElement??Query,"\r"));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(enter.Handled && Editor.SelectedText=="Giữ" && !Active!.Dirty && !Editor.Text.Contains('\r') && !Editor.Text.Contains('\n'),"Enter khi tìm");
            Line.Focus();Line.Text="1";
            var lineEnter=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Enter)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            Line.RaiseEvent(lineEnter);
            System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
                System.Windows.Input.InputManager.Current,System.Windows.Input.Keyboard.FocusedElement as IInputElement??Line,"\r"));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(lineEnter.Handled && Editor.CaretOffset==0 && !Active!.Dirty,"Enter tới dòng");
            Query.Text="KHONG_CO_CHU_NAY";
            ReplaceAll(this,new());
            Require(!Active!.Dirty,"ReplaceAll 0 match");
            Query.Text="Giữ";
            FindClick(this,new());
            ReplaceClick(this,new());
            var second=Active!;
            Require(second.Dirty && Editor.Text=="Giữ nguyên" && !CanClose(second,()=>MessageBoxResult.Cancel),"Bảo vệ tab");
            HideFind(this,new());
            var idleEsc=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Escape)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            RaiseEvent(idleEsc);
            Require(!idleEsc.Handled,"Escape khi nhàn rỗi");
            await VerifyQuickOpen(log);
            Require(NavModes.Items.Count==4,"Slice 2 Navigator 4 modes");
            if(!leftCollapsed)ToggleLeftPane();
            GlobalClick(this,new());
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(!leftCollapsed && NavSearchPane.Visibility==Visibility.Visible && WorkspaceQuery.IsKeyboardFocused,"Slice 2 Ctrl+Shift+F restores Navigator and focuses Search");
            System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
                System.Windows.Input.InputManager.Current,WorkspaceQuery,"workspace"));
            await Task.Delay(250);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(WorkspaceQuery.Text=="workspace","Slice 2 FTHkey must not alter WorkspaceQuery");
            WorkspaceQuery.Text="Màu";
            await Task.Delay(300);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            int hitCount=WorkspaceResults.Items.Count;
            Require(hitCount>=1 && WorkspaceResults.SelectedIndex==0,"Slice 2 persistent search hits");
            if(hitCount>=2){
                var wsDown=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Down)
                    {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                WorkspaceQuery.RaiseEvent(wsDown);
                Require(wsDown.Handled && WorkspaceResults.SelectedIndex==1,"Slice 2 search Down key");
                var wsUp=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Up)
                    {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                WorkspaceQuery.RaiseEvent(wsUp);
                Require(wsUp.Handled && WorkspaceResults.SelectedIndex==0,"Slice 2 search Up key");
            }
            var wsEnter=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Enter)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            WorkspaceQuery.RaiseEvent(wsEnter);
            System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
                System.Windows.Input.InputManager.Current,System.Windows.Input.Keyboard.FocusedElement as IInputElement??WorkspaceQuery,"\r"));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(wsEnter.Handled && !Active!.View.Text.Contains('\r') && WorkspaceResults.Items.Count==hitCount,"Slice 2 search Enter keeps results and avoids newline");
            WorkspaceArchive.IsChecked=true;WorkspaceArchiveClick(this,new());
            await Task.Delay(180);
            WorkspaceArchive.IsChecked=false;WorkspaceArchiveClick(this,new());
            await Task.Delay(180);
            OpenFile(Path.Combine(root,"guide.md"));
            SelectNavigatorMode("Outline");
            Require(NavOutlinePane.Visibility==Visibility.Visible && Outline.Items.Count>=1,"Slice 2 Outline mode");
            Outline.SelectedIndex=0;Outline.Focus();
            var outEnter=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Enter)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            Outline.RaiseEvent(outEnter);
            System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
                System.Windows.Input.InputManager.Current,System.Windows.Input.Keyboard.FocusedElement as IInputElement??Outline,"\r"));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(outEnter.Handled && !Active!.Dirty && !Active!.View.Text.Contains('\r'),"Slice 2 Outline Enter jump");
            SelectNavigatorMode("Settings");
            Require(NavSettingsPane.Visibility==Visibility.Visible && GitStrip.Visibility==Visibility.Collapsed,"Slice 2 Settings mode");
            bool HasDescendant(DependencyObject rootObj,object targetObj)=>ReferenceEquals(rootObj,targetObj) || LogicalTreeHelper.GetChildren(rootObj).OfType<DependencyObject>().Any(c=>HasDescendant(c,targetObj));
            Require(!HasDescendant(NavSettingsPane,Providers) && !HasDescendant(NavSettingsPane,Models) && !HasDescendant(NavSettingsPane,Efforts),"Slice 2 no Provider/Model/Reasoning inside Settings");
            ThemeModeList.SelectedIndex=2;
            Require(prefs.Theme=="Tối" && Resources["Surface"] is System.Windows.Media.SolidColorBrush,"Slice 2 live Theme dark");
            ThemeModeList.SelectedIndex=1;
            int oldSize=prefs.Size;
            FontLargerClick(this,new());
            Require(prefs.Size==oldSize+1 && FontSizeValue.Text==prefs.Size.ToString(),"Slice 2 live FontSize larger");
            FontSmallerClick(this,new());
            Require(prefs.Size==oldSize,"Slice 2 live FontSize smaller");
            bool oldWrap=prefs.Wrap;
            WrapToggle.IsChecked=!oldWrap;
            Require(prefs.Wrap==!oldWrap && Editor.WordWrap==!oldWrap,"Slice 2 live Wrap");
            WrapToggle.IsChecked=oldWrap;
            bool oldRestore=prefs.Restore;
            RestoreToggle.IsChecked=!oldRestore;
            Require(prefs.Restore==!oldRestore,"Slice 2 Restore toggle");
            RestoreToggle.IsChecked=oldRestore;
            SelectNavigatorMode("Files");
            Require(NavFilesPane.Visibility==Visibility.Visible && WorkspaceResults.Items.Count==hitCount,"Slice 2 search results persist across mode switch");
            Require(Mode.Items.Count==3,"Slice 3 Mode has 3 states");
            OpenFile(Path.Combine(root,"guide.md"));
            Mode.SelectedIndex=0;UpdateReading();
            Require(Active!.View.Visibility==Visibility.Visible && Active.Preview.Visibility==Visibility.Collapsed && Active.Split.Visibility==Visibility.Collapsed,"Slice 3 Soạn visibility");
            Mode.SelectedIndex=1;UpdateReading();
            Require(Active.View.Visibility==Visibility.Collapsed && Active.Preview.Visibility==Visibility.Visible && Active.Split.Visibility==Visibility.Collapsed,"Slice 3 Đọc visibility");
            Require(Active.Preview.Document.PagePadding.Left>=12,"Slice 3 Đọc measure padding");
            Mode.SelectedIndex=2;UpdateReading();
            Require(Active.View.Visibility==Visibility.Visible && Active.Preview.Visibility==Visibility.Visible && Active.Split.Visibility==Visibility.Visible && Active.Surface.ColumnDefinitions.Count==3,"Slice 3 Chia đôi splitter");
            Require(Active.View.TextArea.Margin.Left==12,"Slice 3 Chia đôi compact side margin");
            Mode.SelectedIndex=0;UpdateReading();
            var oldWinState=WindowState;WindowState=WindowState.Normal;
            double wideWindowSaved=Width;
            Width=2200;UpdateLayout();UpdateAllMeasures();
            double stdSide=Active.View.TextArea.Margin.Left;
            Require(stdSide>12,"Slice 3 Chuẩn creates breathing room on wide viewport");
            MeasureList.SelectedIndex=0;
            double narrowPresetSide=Active.View.TextArea.Margin.Left;
            MeasureList.SelectedIndex=2;
            double widePresetSide=Active.View.TextArea.Margin.Left;
            MeasureList.SelectedIndex=3;
            double fullPresetSide=Active.View.TextArea.Margin.Left;
            Require(narrowPresetSide>stdSide && stdSide>widePresetSide && fullPresetSide==12,"Slice 3 Hẹp > Chuẩn > Rộng > Toàn trang");
            MeasureList.SelectedIndex=1;
            ToggleLeftPane();ToggleRightPane();UpdateLayout();UpdateAllMeasures();
            double collapsedSide=Active.View.TextArea.Margin.Left;
            Require(collapsedSide>stdSide,"Slice 3 panel collapse expands breathing room");
            ToggleLeftPane();ToggleRightPane();UpdateLayout();UpdateAllMeasures();
            ApplyFontSize(24);
            double largeFontSide=Active.View.TextArea.Margin.Left;
            Require(largeFontSide<stdSide,"Slice 3 larger font adjusts writing measure");
            ApplyFontSize(16);
            Width=1020;UpdateLayout();UpdateAllMeasures();
            double narrowViewSide=Active.View.TextArea.Margin.Left;
            Require(narrowViewSide<stdSide && narrowViewSide>=12,"Slice 3 narrow viewport shrinks side breathing room");
            Width=wideWindowSaved;WindowState=oldWinState;UpdateLayout();UpdateAllMeasures();
            var oldPrefPath=Path.Combine(root,"legacy_prefs.json");
            File.WriteAllText(oldPrefPath,"{\"Theme\":\"Sáng\",\"Size\":16}");
            var legacyPrefs=Preferences.Read(oldPrefPath);
            Require(legacyPrefs.Measure=="Chuẩn","Slice 3 legacy preferences default Measure to Chuẩn");
            legacyPrefs.Measure="Rộng";
            legacyPrefs.Save(oldPrefPath);
            Require(Preferences.Read(oldPrefPath).Measure=="Rộng","Slice 3 Measure preference round-trip");
            OpenFile(other);
            Editor.Undo();
            Require(!second.Dirty,"Undo");
            Editor.Redo();
            OpenFile(target);
            Require(!Active!.Dirty && second.Dirty && Documents.Count()==4,"Tab bị lẫn");
            SaveAll(this,new());
            Require(File.ReadAllBytes(other).SequenceEqual(Encoding.UTF8.GetBytes("Giữ nguyên")),"UTF-8 không BOM");
            OpenFile(other);
            Editor.Text="Giữ";
            File.AppendAllText(other,"!");
            Blocked(()=>Save(second));
            ClearPreview();
            SaveClick(this,new());
            Require(second.Stale && Stale.Visibility==Visibility.Visible && ReviewBlockedStrip.Visibility==Visibility.Collapsed,"Slice 6 stale strip visible and independent of ReviewBlockedStrip");
            Keep(this,new());
            Require(Stale.Visibility==Visibility.Collapsed && second.Dirty,"Slice 6 Keep hides stale strip while preserving buffer");
            Require(File.ReadAllText(other)=="Giữ nguyên!" && second.Dirty,"Ghi đè từ ngoài");
            ReloadFromDisk(second);
            Require(!second.Stale && Stale.Visibility==Visibility.Collapsed,"Slice 6 Reload clears stale strip");
            Editor.Text="Giữ";
            Require(CanClose(second,()=>MessageBoxResult.Yes),"Lưu khi đóng");
            OpenFile(target);
            Blocked(()=>Current.Target(Path.Combine(root,"..","11_TEST_CURRENT.md")));
            log.AppendLine("Tree / tabs / search / replace / undo / redo / close / stale save / UTF8 PASS");
            var basis=file!;
            log.AppendLine($"{root} {basis.Head} {basis.Hash}");
            string State()=>Workspace.Git(root,"status","--porcelain","-uno","--",".")+Workspace.Git(root,"rev-parse","HEAD");
            var baseline=State();
            void SelectOld()=>Editor.Select(4,6);
            void CheckOriginal()=>Require(File.ReadAllText(target)==original && File.ReadAllText(other)=="Giữ","Sai nguồn");
            if(live)
            {
                await Run(Connect);
                Require(client!=null,Status.Text);
                log.AppendLine(string.Join(", ",Models.Items.Cast<ProviderModel>().Select(m=>m.Name)));
                var selected=Models.SelectedIndex;
                Models.SelectedItem=Models.Items.Cast<ProviderModel>().FirstOrDefault(m=>m.Name!=((ProviderModel?)Models.SelectedItem)?.Name)??Models.SelectedItem;
                if(client!.Capabilities.ReasoningControl && ((ProviderModel)Models.SelectedItem!).HasReasoning)
                    Require(Efforts.ItemsSource==((ProviderModel)Models.SelectedItem!).ReasoningLevels,"Mức suy luận");
                Models.SelectedIndex=selected;
                var model=(ProviderModel)Models.SelectedItem!;
                if(model.HasReasoning) Efforts.SelectedItem=model.ReasoningLevels.Contains("low")?"low":model.DefaultReasoning;
                log.AppendLine($"{Models.Items.Count} {model.Name} {string.Join(',',model.ReasoningLevels)} / {Efforts.SelectedItem}");
                Input.Text="Bài thử hư cấu độc lập. Hãy đề xuất màu cho một viên đá. Chỉ trả đúng dòng ‘Đề xuất: Màu lam’ không kèm dấu nháy.";
                await Run(Chat);
                Require(client!=null,Status.Text);
                Input.Text="Nhắc lại đúng dòng đề xuất vừa rồi.";
                await Run(Chat);
                Require(chat!.Log.Count(m=>Message.IsAssistant(m.Role))==2,Status.Text);
                var old=chat;
                NewChat(this,new());
                Chats.SelectedItem=old;
                Require(chat==old && old.Thread!=null,"Mất chat");
                log.AppendLine("2 turns / switch PASS · delta "+deltaCount);
            }
            else AddMessage(Message.Assistant,"Tôi được quyền ghi. Đề xuất đã duyệt. Màu lam");
            SelectOld();
            Require(review.Canon==null && review.Pending==null,"Tự cấp quyền");
            Require(PanelTabs.Items.Count==3 && PanelTabs.Style==TryFindResource("AuthorityTabs") && !ReferenceEquals(PanelTabs.Style,Tabs.Style),"Slice 5 AuthorityTabs isolated");
            Require(!HasDescendant(CommandBar,Providers) && !HasDescendant(CommandBar,Models) && !HasDescendant(CommandBar,Efforts) && !HasDescendant(CommandBar,Link) && !HasDescendant(CommandBar,StopLink) && !HasDescendant(CommandBar,Connection),"Slice 5 CommandBar free of chat controls");
            var chatTab=(System.Windows.Controls.TabItem)PanelTabs.Items[0];
            Require(HasDescendant(chatTab,Providers) && HasDescendant(chatTab,Models) && HasDescendant(chatTab,Efforts) && HasDescendant(chatTab,Link) && HasDescendant(chatTab,StopLink) && HasDescendant(chatTab,Connection),"Slice 5 Chat hosts provider/model/reasoning/connection");
            UpdateLayout();
            double ny=Network.TranslatePoint(new Point(0,0),PanelTabs).Y;
            var hostCtrl=PanelTabs.Template?.FindName("PART_SelectedContentHost",PanelTabs) as FrameworkElement;
            double hy=hostCtrl?.TranslatePoint(new Point(0,0),PanelTabs).Y??-1;
            double hh=hostCtrl?.ActualHeight??-1;
            Require(ny<100,$"Slice 5 Chat header anchored near top (ny={ny}, hy={hy}, hh={hh}, ph={PanelTabs.ActualHeight})");
            Input.Focus();
            System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
                System.Windows.Input.InputManager.Current,Input,"workspace"));
            Require(Input.Text=="workspace","Slice 5 FTHkey does not alter Chat Input");
            Input.Clear();
            Blocked(()=>review.Apply(basis,Editor.Text,4,6));
            CheckOriginal();
            log.AppendLine("A H PASS");
            var answer=chat!.Log.Last(m=>Message.IsAssistant(m.Role)).Text;
            Capture(answer.Substring(answer.LastIndexOf(canon,StringComparison.Ordinal),canon.Length));
            Require(review.Canon==null && CanonAcceptedBadge.Visibility==Visibility.Collapsed,"Slice 5 Capture creates draft without accepting canon");
            Draft.Text+=" nháp";
            Require(review.Canon==null && Accepted.Text=="","Slice 5 Draft edit does not auto-accept canon");
            Draft.Text=canon;
            if(live)await AcceptCanonControlled();
            else {
                await AcceptCanonControlled();
                Require(review.Canon==null,"Canon mutation blocks without connected controlled path");
                review.AcceptCanon(canon);ClearPreview(); // Kiểm cơ chế review độc lập sau khi đã kiểm UI gate chặn.
            }
            Require(review.Canon==canon && review.Pending==null && CanonAcceptedBadge.Visibility==Visibility.Visible && CanonNotWrittenBadge.Visibility==Visibility.Visible,"Sai canon");
            CheckOriginal();
            log.AppendLine("B PASS");

            Request Begin()=>review.Apply(basis,Editor.Text,4,6);
            string Reply()=>JsonSerializer.Serialize(new {target=Path.GetFileName(target),basis=basis.Hash,replacement=canon});
            if(!live)
            {
                Begin();
                PanelTabs.SelectedIndex=2;PanelTabs.SelectedIndex=0;PanelTabs.SelectedIndex=1;PanelTabs.SelectedIndex=2;
                Require(review.Pending!=null && PanelTabs.SelectedIndex==2,"Slice 5 pending survives PanelTabs switches");
                ToggleRightPane();
                Require(rightCollapsed && review.Pending!=null,"Slice 1 collapse right preserves pending");
                ToggleRightPane();
                Require(!CanClose(Active!),"Đóng khi pending");
                review.AcceptCanon("Khác");
                Require(review.Pending==null,"Đổi canon");
                review.AcceptCanon(canon);
                Begin();
                OpenFile(other);
                Require(review.Pending!=null,"Mất pending");
                OpenFile(target);
                Editor.AppendText("!");
                Require(review.Pending==null && !Approve.IsEnabled && ReviewBlockedStrip.Visibility==Visibility.Visible,"Slice 5 edit invalidates pending and shows blocked banner");
                Editor.Undo();
                ClearPreview();
                Require(ReviewBlockedStrip.Visibility==Visibility.Collapsed,"Slice 5 ClearPreview clears blocked banner");
                log.AppendLine("Pending / canon / document PASS");
                var r=Begin();
                Blocked(()=>review.Preview(r,Reply().Replace("11_TEST","12_TEST"),Editor.Text));
                Blocked(()=>review.Preview(r,Reply().TrimEnd('}')+",\"extra\":\"12_TEST_CURRENT.md\"}",Editor.Text));
                Blocked(()=>review.AcceptEdit(basis,Editor.Text));
                Blocked(()=>space!.Target(real+@"\11_TEST_CURRENT.md"));
                CheckOriginal();
                log.AppendLine("D PASS");
                Blocked(()=>review.Apply(basis,Editor.Text+"!",4,6));
                review.Preview(Begin(),Reply(),Editor.Text);
                File.AppendAllText(target,"!");
                Blocked(()=>review.AcceptEdit(basis,Editor.Text));
                Require(File.ReadAllText(target)==original+"!" && review.Pending==null,"Ghi đè");
                File.WriteAllText(target,original,Encoding.UTF8);
                // Preserve pending preview if Regenerate is clicked while disconnected.
                review.Preview(Begin(),Reply(),Editor.Text);
                var savedClient=client; client=null;
                await RegenerateCurrent();
                Require(review.Pending!=null && review.After==canon,"Regenerate khi mất kết nối");
                client=savedClient;
                review.Reject();
                log.AppendLine("E PASS");
            }
            for(int pass=0;pass<2;pass++)
            {
                SelectOld();
                if(live)
                {
                    await Run(Prepare);
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Require(Approve.IsEnabled && review.Pending?.Before=="Màu cũ" && review.After==canon,Status.Text+" / "+review.After);
                    if(pass==1){
                        var first=review.Pending;
                        await RegenerateCurrent();
                        Require(!ReferenceEquals(first,review.Pending) && first==review.Pending && review.After==canon && Changes.Items.Count>=2,"Tạo lại · "+Status.Text);
                        log.AppendLine("Regenerate PASS");
                    }
                    log.AppendLine(DiffLabel.Text+" "+review.Pending?.Before+" → "+review.After);
                }
                else review.Preview(Begin(),Reply(),Editor.Text);
                CheckOriginal();
                if(pass==0)
                {
                    RejectClick(this,new());
                    Require(review.Canon==canon && review.Pending==null,"Sai khi từ chối");
                    Blocked(()=>review.AcceptEdit(basis,Editor.Text));
                    CheckOriginal();
                    log.AppendLine("F PASS");
                }
                else ApproveClick(this,new());
            }
            Require(File.ReadAllBytes(target).SequenceEqual(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(original.Replace("Màu cũ",canon)))) &&
                File.ReadAllText(other)=="Giữ",Status.Text);
            log.AppendLine("C PASS");
            Require(State()==baseline,"Git thay đổi");
            log.AppendLine("G PASS");
            NewChat(this,new());
            Require(review.Canon==canon && chat!.Log.Count==0,"Chat mới");
            if(live) { await Run(Connect); Require(client!=null && review.Canon==canon,Status.Text); }
            var crlfFile=Path.Combine(root,"13_CRLF_CURRENT.md");
            File.WriteAllText(crlfFile,"Đầu\r\nMàu cũ\r\nCuối",new UTF8Encoding(false));
            OpenFile(crlfFile);
            var crlfBasis=file!;
            var crlfReq=review.Apply(crlfBasis,Editor.Text,5,6);
            review.Preview(crlfReq,JsonSerializer.Serialize(new {target=Path.GetFileName(crlfFile),basis=crlfBasis.Hash,replacement=canon}),Editor.Text);
            review.AcceptEdit(crlfBasis,Editor.Text);
            Require(File.ReadAllBytes(crlfFile).SequenceEqual(new UTF8Encoding(false).GetBytes("Đầu\r\nMàu lam\r\nCuối")),"CRLF + no-BOM write");
            prefs.Restore=true;
            Preferences.Remember(prefs.Roots,root,5);
            prefs.Open=[Path.Combine(root,"notes.md"),target,other,crlfFile];
            prefs.Active=other;
            SelectRoot(root);
            Require(Documents.Select(d=>d.Saved.PathName).SequenceEqual([Path.Combine(root,"notes.md"),target,other,crlfFile]) && Active!.Saved.PathName==other,"Khôi phục 4 tab đúng thứ tự");
            log.AppendLine("CRLF / Session restore PASS");
            Require(Tabs.Style==TryFindResource("DocumentTabControl") && !ReferenceEquals(PanelTabs.Style,Tabs.Style),"Slice 4 right-panel TabControl isolated");
            var restored=Documents.ToArray();
            Require(restored.Length==4 && restored.All(d=>d.Style==TryFindResource("DocumentTabItem")),"Slice 4 DocumentTabItem style");
            Require(restored[0].View.IsReadOnly && restored[0].ReadOnlyBadge.Visibility==Visibility.Visible,"Slice 4 read-only badge visible");
            Require(!restored[2].View.IsReadOnly && restored[2].ReadOnlyBadge.Visibility==Visibility.Collapsed,"Slice 4 writable read-only badge hidden");
            Tabs.SelectedItem=restored[2];
            restored[2].View.Text+="!";
            Require(restored[2].Dirty && restored[2].DirtyDot.Visibility==Visibility.Visible && !restored[2].Label.Text.StartsWith("●"),"Slice 4 dirty dot state");
            Save(restored[2]);
            Require(!restored[2].Dirty && restored[2].DirtyDot.Visibility==Visibility.Collapsed,"Slice 4 dirty clears on save");
            var dupDir=Directory.CreateDirectory(Path.Combine(root,"sub_dup")).FullName;
            var dupNotes=Path.Combine(dupDir,"notes.md");
            File.WriteAllText(dupNotes,"Bản sao notes");
            OpenFile(dupNotes);
            Require(restored[0].Label.Text!=Active!.Label.Text && Active.Label.Text.Contains("sub_dup"),"Slice 4 duplicate tab disambiguation");
            CloseTab(this,new());
            Require(restored[0].Label.Text=="notes.md","Slice 4 duplicate clears on close");
            int idx0=Tabs.SelectedIndex;
            Tabs.SelectedIndex=(idx0+1)%Tabs.Items.Count;
            Require(Tabs.SelectedIndex!=idx0,"Slice 4 tab forward move");
            Tabs.SelectedIndex=(Tabs.SelectedIndex-1+Tabs.Items.Count)%Tabs.Items.Count;
            Require(Tabs.SelectedIndex==idx0,"Slice 4 tab reverse move");
            var tabToClose=restored[3];
            var midClick=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Middle){RoutedEvent=UIElement.MouseDownEvent};
            ((UIElement)tabToClose.Header).RaiseEvent(midClick);
            Require(!Documents.Contains(tabToClose) && Documents.Count()==3,"Slice 4 middle-click close");
            Tabs.SelectedItem=restored[1];
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var ta=restored[1].View.TextArea;
            restored[1].View.Focus();
            System.Windows.Input.Keyboard.Focus(ta);
            ta.Caret.Offset=ta.Document.TextLength;
            foreach(char ch in " tieengs") ta.PerformTextInput(ch.ToString());
            Require(restored[1].View.Text.EndsWith(" tiếng"),"Slice 4 FTHkey works after tab switches");
            while(restored[1].Dirty) restored[1].View.Undo();
            log.AppendLine("Slice 4A PASS");
            for(int i=1;Tabs.Items.Count<12;i++){
                var p=Path.Combine(root,$"tab4b_{i:D2}.md");
                File.WriteAllText(p,$"# Tab {i}");
                OpenFile(p);
            }
            UpdateLayout();
            Require(Tabs.Items.Count==12,"Slice 4B 12 tabs opened");
            if(Tabs.Template?.FindName("HeaderScroll",Tabs) is System.Windows.Controls.ScrollViewer hScroll){
                Require(hScroll.ActualHeight<=44,"Slice 4B single-row tab strip height");
            }
            Tabs.SelectedIndex=0;UpdateLayout();
            Tabs.SelectedIndex=11;UpdateLayout();
            CloseTab(this,new());
            Require(Tabs.Items.Count==11,"Slice 4B closing updates tab count");
            while(Tabs.Items.Count>0) CloseTab(this,new());
            log.AppendLine("Slice 4B PASS");
            Require(FthKeyBadge.Visibility==Visibility.Collapsed && ReadOnlyStrip.Visibility==Visibility.Collapsed,"Slice 6 empty state hides badges");
            OpenFile(target);
            Activate();Active!.View.Focus();System.Windows.Input.Keyboard.Focus(Active.View.TextArea);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(ReadOnlyStrip.Visibility==Visibility.Collapsed && FthKeyBadge.Visibility==Visibility.Visible && (string?)FthKeyBadge.Tag=="Active","Slice 6 writable editor focused activates FTHkey badge");
            Require(!Counts.Text.Contains("Canon") && !Counts.Text.Contains("Bản sửa"),"Slice 6 status bar does not duplicate Canon/Review");
            SelectNavigatorMode("Search");
            WorkspaceQuery.Focus();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require((string?)FthKeyBadge.Tag=="Inactive","Slice 6 FTHkey badge inactive on Search focus");
            PanelTabs.SelectedIndex=0;Input.Focus();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require((string?)FthKeyBadge.Tag=="Inactive","Slice 6 FTHkey badge inactive on Chat focus");
            OpenFile(Path.Combine(root,"notes.md"));
            Active!.View.Focus();System.Windows.Input.Keyboard.Focus(Active.View.TextArea);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(ReadOnlyStrip.Visibility==Visibility.Visible && ReadOnlyReason.Text.Contains(Ui.Text("Chỉ đọc")) && (string?)FthKeyBadge.Tag=="Inactive","Slice 6 read-only strip visible and FTHkey inactive");
            ShowFind(this,new());Line.Text="1";GoToLine(false);HideFind(this,new());
            OpenFile(target);
            Require(ReadOnlyStrip.Visibility==Visibility.Collapsed,"Slice 6 switching back to writable clears read-only strip");
            log.AppendLine("Slice 6 PASS");
            var beforePolishWidth=Width;
            var beforePolishHeight=Height;
            var beforePolishState=WindowState;
            WindowState=WindowState.Normal;
            Width=MinWidth;Height=MinHeight;UpdateLayout();
            Require(UseLayoutRounding && SnapsToDevicePixels,"Slice 7 layout rounding");
            Require(CenterCol.ActualWidth>=CenterCol.MinWidth-1,"Slice 7 minimum window preserves center editor");
            Width=2200;Height=900;UpdateLayout();
            Require(LeftCol.ActualWidth<=420.5 && RightCol.ActualWidth<=640.5,"Slice 7 wide window keeps side panes bounded");
            Width=beforePolishWidth;Height=beforePolishHeight;WindowState=beforePolishState;UpdateLayout();
            log.AppendLine("Slice 7 responsive / layout rounding PASS");
            Mode.SelectedIndex=1;UpdateReading();
            Require(Active!.Preview.Document!=null && !IsInsideTabHeader(Active.Preview.Document),"F1 Preview ContentElement does not crash IsInsideTabHeader");
            Mode.SelectedIndex=0;UpdateReading();
            WindowState=WindowState.Normal;
            Width=1600;Height=850;
            LeftCol.Width=new GridLength(400);RightCol.Width=new GridLength(600);UpdateLayout();
            Width=MinWidth;Height=MinHeight;UpdateLayout();
            Require(LeftCol.ActualWidth+RightCol.ActualWidth+CenterCol.ActualWidth+12<=Shell.ActualWidth+1 && CenterCol.ActualWidth>=CenterCol.MinWidth-1,"F2 narrow window clamps side panes");
            Width=1600;LeftCol.Width=new GridLength(400);RightCol.Width=new GridLength(600);UpdateLayout();
            if(!rightCollapsed)ToggleRightPane();
            Width=MinWidth;Height=MinHeight;UpdateLayout();
            ToggleRightPane();UpdateLayout();
            Require(LeftCol.ActualWidth+RightCol.ActualWidth+CenterCol.ActualWidth+12<=Shell.ActualWidth+1 && CenterCol.ActualWidth>=CenterCol.MinWidth-1,"F2 restoring widened right pane on narrow window clamps safely");
            LeftCol.Width=new GridLength(260);RightCol.Width=new GridLength(396);
            Width=beforePolishWidth;Height=beforePolishHeight;WindowState=beforePolishState;UpdateLayout();
            if(!rightCollapsed)ToggleRightPane();
            Compare(this,new());
            Require(!rightCollapsed && PanelTabs.SelectedIndex==2 && ReviewStatusText.Text==Ui.Text("So sánh tệp"),"F3/F4 Compare auto-expands right panel and updates Review status");
            ClearPreview();
            Require(ReviewStatusText.Text==Ui.Text("Chưa có đề xuất"),"F4 ClearPreview resets Compare status");
            if(!rightCollapsed)ToggleRightPane();
            Capture("Nháp kiểm thử");
            Require(!rightCollapsed && PanelTabs.SelectedIndex==1,"F3 Capture auto-expands right panel to Canon");
            Draft.Clear();
            bool oldWrapCheck=prefs.Wrap;
            prefs.Wrap=false;Theme();UpdateAllMeasures();
            Require(Active!.View.TextArea.Margin.Left>=12,"Cross-slice Wrap=false keeps valid writing margin");
            prefs.Wrap=oldWrapCheck;Theme();UpdateAllMeasures();
            for(int i=1;Tabs.Items.Count<20;i++){
                var p=Path.Combine(root,$"tab20_{i:D2}.md");
                if(!File.Exists(p)) File.WriteAllText(p,$"# Tab {i}");
                OpenFile(p);
            }
            UpdateLayout();
            Require(Tabs.Items.Count==20,"Cross-slice 20 tabs opened");
            if(Tabs.Template?.FindName("HeaderScroll",Tabs) is System.Windows.Controls.ScrollViewer hScroll20){
                Require(hScroll20.ActualHeight<=44,"Cross-slice 20 tabs single-row strip height");
            }
            while(Tabs.Items.Count>0) CloseTab(this,new());
            log.AppendLine("Reverse audit F1-F4 / cross-slice PASS");
            SelectRoot(real);
            Require(review.Canon==null && review.Pending==null && client==null && !Documents.Any() && Draft.Text=="" && Models.Items.Count==0 && ReadOnlyStrip.Visibility==Visibility.Collapsed && Stale.Visibility==Visibility.Collapsed && FthKeyBadge.Visibility==Visibility.Collapsed,"Đổi workspace");
            if(!live) await VerifyProviders(log,Path.Combine(project,"obj","ui-provider-"+Guid.NewGuid().ToString("N")));
            log.AppendLine("New chat / workspace PASS");
            code=0;
        }
        catch(Exception ex) { log.AppendLine(ex.ToString()); }
        finally
        {
            File.WriteAllText(Path.Combine(project,"obj",live?"smoke.log":Ui.Language=="en"?"test-en.log":"test.log"),log.ToString());
            // Test fixtures must not leave a modal save prompt after a failed assertion.
            review.Reject();Tabs.Items.Clear();
            Application.Current.Shutdown(code);
        }
    }
}
