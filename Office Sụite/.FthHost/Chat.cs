using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

record Message(string Role,string Text)
{
    public const string Assistant="Assistant";
    public static bool IsAssistant(string role)=>role is Assistant or "Codex";
}

sealed class Conversation(string title,ProviderModel? model,int? number=null,string? providerId=null,string? providerName=null)
{
    public TurnEvidenceSnapshot? Evidence;
    public VerificationState Verification {get;set;}=new();
    public TurnControlState? ControlState;
    public string ControlTraceJson="Chưa có lượt · Classifier: NOT RUN";
    public Action<object>? ControlChanged;
    public Action? VerificationChanged;
    public string? ProviderId=providerId;
    public string? ProviderName=providerName;
    public string Title=>number is int n
        ?(Model==null?$"Chat {n} · {Ui.Text("Ngoại tuyến")}"
            :string.IsNullOrEmpty(ProviderName)?$"Chat {n} · {Model.Name}":$"Chat {n} · {ProviderName} / {Model.Name}")
        :title;
    public ProviderModel? Model {get;}=model;
    public string SemanticId=Guid.NewGuid().ToString("N");
    public SemanticStateStore? StateStore;
    public SemanticDelivery? Delivery;
    public string? DeliveryThread;
    public string? DeliveryBinding;
    public string? Thread;
    public string? Binding;
    public List<string> Trace {get;}=[];
    public string Draft="";
    public List<Message> Log {get;}=[];
}

public partial class Host
{
    Conversation? chat;
    int number;
    bool switching,syncingProvider,syncingModel;
    int deltaCount=0;
    internal Func<ProviderDescriptor,string,IFthProvider>? providerFactory;
    internal string? stateDirectoryOverride;

    ProviderDescriptor SelectedProvider=>Providers?.SelectedItem as ProviderDescriptor??ProviderCatalog.Find(prefs.Provider);

    void UpdateKeyButton()
    {
        if(KeyButton==null)return;
        KeyButton.Visibility=SelectedProvider.RequiresApiKey?Visibility.Visible:Visibility.Collapsed;
    }

    void UpdateReasoningUi(ProviderModel? model)
    {
        if(Efforts==null)return;
        bool show=model!=null && client!=null && client.Capabilities.ReasoningControl && model.HasReasoning;
        syncingModel=true;
        try {
            if(show) {
                var level=model!.Level(prefs.Effort);
                if(EffortSpacer!=null)EffortSpacer.Width=new GridLength(6);
                if(EffortCol!=null)EffortCol.Width=new GridLength(0.9,GridUnitType.Star);
                Efforts.Visibility=Visibility.Visible;
                Efforts.IsEnabled=true;
                Efforts.ItemsSource=model.ReasoningLevels;
                Efforts.SelectedItem=level;
                prefs.Effort=level;
            } else {
                Efforts.ItemsSource=null;
                Efforts.SelectedItem=null;
                Efforts.IsEnabled=false;
                Efforts.Visibility=Visibility.Collapsed;
                if(EffortSpacer!=null)EffortSpacer.Width=new GridLength(0);
                if(EffortCol!=null)EffortCol.Width=new GridLength(0);
            }
        } finally {syncingModel=false;}
    }

    void ResetChats()
    {
        chat=null;Chats.Items.Clear();number=0;
        CreateChat(reveal:false);
    }
    void CreateChat(bool reveal)
    {
        if(running!=null && Models.SelectedItem==null)return;
        var model=Models.SelectedItem as ProviderModel;
        var session=new Conversation("",model,++number,client?.Id,client?.DisplayName);
        Chats.Items.Add(session);Chats.SelectedItem=session;
        if(reveal) ShowRightPanel(0);
        else PanelTabs.SelectedIndex=0;
    }
    void NewChat(object s,RoutedEventArgs e)=>CreateChat(reveal:true);
    void CloseChat(object s,RoutedEventArgs e)
    {
        if(chat==null)return;
        chat.StateStore?.Dispose();chat.StateStore=null;chat.Delivery=null;
        Chats.Items.Remove(chat);
        if(Chats.Items.Count==0)NewChat(s,e);
        else Chats.SelectedIndex=Chats.Items.Count-1;
    }
    void SwitchChat(object s,SelectionChangedEventArgs e)
    {
        if(refreshingLanguage)return;
        if(chat!=null)chat.Draft=Input.Text;
        chat=Chats.SelectedItem as Conversation;
        if(chat==null)return;
        if(client!=null && chat.ProviderId==client.Id && chat.Model!=null && Models.Items.Contains(chat.Model)){
            switching=true;Models.SelectedItem=chat.Model;UpdateReasoningUi(chat.Model);switching=false;
        }
        Input.Text=chat.Draft;Input.IsUndoEnabled=false;Input.IsUndoEnabled=true;
        ControlTrace.Text=chat.ControlTraceJson;
        VerificationTrace.Text=chat.Verification.Display(ExecutionChecker.IsChecked==true);
        RenderChat();
    }
    void RenderChat()
    {
        Messages.Children.Clear();
        if(chat==null || chat.Log.Count==0){
            var empty=new TextBlock{Foreground=ColorOf("Muted"),Margin=new Thickness(10),TextWrapping=TextWrapping.Wrap};
            Ui.Bind(empty,TextBlock.TextProperty,()=>client==null?Ui.Text("Kết nối provider để bắt đầu trò chuyện."):Ui.Text("Đặt câu hỏi hoặc mô tả ý tưởng. Chỉ nội dung bạn xác nhận mới là canon."));
            Messages.Children.Add(empty);
            return;
        }
        foreach(var m in chat.Log)Card(m);
        ScrollChat.ScrollToEnd();
    }
    void AddMessage(string role,string text)
    {
        if(chat==null)return;
        if(chat.Log.Count==0)Messages.Children.Clear();
        var m=new Message(role,text);
        chat.Log.Add(m);Card(m);ScrollChat.ScrollToEnd();
    }
    void Card(Message msg)
    {
        var panel=new StackPanel{Margin=new Thickness(6)};
        var bar=new DockPanel();
        var rich=new RichTextBox{IsReadOnly=true,BorderThickness=new Thickness(0),Padding=new Thickness(0),Background=Brushes.Transparent,
            IsInactiveSelectionHighlightEnabled=true,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        if(Message.IsAssistant(msg.Role))rich.Document=Reading.Render(msg.Text,ColorOf("Ink"),ColorOf("Accent"),ColorOf("Base"),15);
        else rich.Document=new FlowDocument(new Paragraph(new Run(msg.Text))){PagePadding=new Thickness(5),FontFamily=FontFamily,FontSize=15,Foreground=ColorOf("Ink")};
        void ActionButton(string label,Action action){
            var b=new Button {FontSize=12,Padding=new Thickness(6,2,6,2)};
            Ui.Bind(b,ContentControl.ContentProperty,()=>Ui.Text(label));
            b.Click+=(_,_)=>Try(action);DockPanel.SetDock(b,Dock.Right);bar.Children.Add(b);
        }
        ActionButton("Chép",()=>Clipboard.SetText(msg.Text));
        if(Message.IsAssistant(msg.Role))ActionButton("Chọn → Nháp",()=>Capture(rich.Selection.Text));
        var role=new TextBlock{Margin=new Thickness(5),FontWeight=FontWeights.SemiBold,Foreground=ColorOf("Accent")};
        var roleLabel=msg.Role==Message.Assistant?"Trợ lý":msg.Role;
        Ui.Bind(role,TextBlock.TextProperty,()=>Ui.Text(roleLabel));
        bar.Children.Add(role);
        panel.Children.Add(bar);panel.Children.Add(rich);
        Messages.Children.Add(new Border{Child=panel,CornerRadius=new CornerRadius(8),Margin=new Thickness(0,4,0,4),
            BorderBrush=ColorOf("Border"),BorderThickness=new Thickness(1),
            Background=ColorOf(msg.Role=="Lỗi"?"Minus":Message.IsAssistant(msg.Role)?"Card":"Base")});
    }
    void Capture(string text)
    {
        if(string.IsNullOrWhiteSpace(text)){Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Bôi phần đề xuất cần giữ trong câu trả lời."));return;}
        Proposal.Text=Draft.Text=text.TrimEnd('\r','\n');ShowRightPanel(1);Draft.Focus();
        Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã chép sang Bản nháp Canon (chưa chấp nhận)."));
    }
    void ClearInput(object s,RoutedEventArgs e)=>Input.Clear();
    void Disconnect()
    {
        client?.Dispose();client=null;
        foreach(Conversation session in Chats.Items){session.Thread=null;session.Delivery=null;session.DeliveryThread=null;session.DeliveryBinding=null;session.StateStore?.Dispose();session.StateStore=null;}
        Models.ItemsSource=null;
        UpdateReasoningUi(null);
        Ui.Bind(Connection,TextBlock.TextProperty,()=>Ui.Text("Ngoại tuyến"));Ui.Bind(Link,ContentControl.ContentProperty,()=>Ui.Text("Kết nối"));StopLink.IsEnabled=false;
        if(chat is {Log.Count:0}) RenderChat();
    }
    void Unlink(object s,RoutedEventArgs e){Disconnect();Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã ngắt kết nối."));}

    void KeyClick(object s,RoutedEventArgs e)=>Try(()=>{
        var desc=SelectedProvider;
        if(!desc.RequiresApiKey) return;
        var panel=new StackPanel{Margin=new Thickness(18)};
        var dialog=new Window{
            Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=420,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            Content=panel,Background=ColorOf("Card"),Foreground=ColorOf("Ink")
        };
        Ui.Bind(dialog,Window.TitleProperty,()=>Ui.Format("API key · {0}",desc.DisplayName));
#pragma warning disable WPF0001
        dialog.ThemeMode=ThemeMode;
#pragma warning restore WPF0001
        var info=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8),Foreground=ColorOf("Muted")};
        bool stored=ProviderCredentials.HasStored(desc.Id);
        Ui.Bind(info,TextBlock.TextProperty,()=>stored
            ?Ui.Format("Đã lưu key trong Windows Credential Manager (hoặc biến {0}). Nhập key mới để ghi đè.",desc.ApiKeyEnvVar??"")
            :Ui.Format("Lưu API key vào Windows Credential Manager cho {0} (fallback biến môi trường {1}).",desc.DisplayName,desc.ApiKeyEnvVar??""));
        var box=new PasswordBox{Padding=new Thickness(7,5,7,5),Margin=new Thickness(0,0,0,12)};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var del=new Button{Margin=new Thickness(0,0,8,0),Padding=new Thickness(10,4,10,4),IsEnabled=stored};
        var cancel=new Button{Margin=new Thickness(0,0,8,0),Padding=new Thickness(10,4,10,4),IsCancel=true};
        var save=new Button{Padding=new Thickness(12,4,12,4),IsDefault=true};
        Ui.Bind(del,ContentControl.ContentProperty,()=>Ui.Text("Xóa"));
        Ui.Bind(cancel,ContentControl.ContentProperty,()=>Ui.Text("Hủy"));
        Ui.Bind(save,ContentControl.ContentProperty,()=>Ui.Text("Lưu"));
        del.Click+=(_,_)=>{ProviderCredentials.Delete(desc.Id);dialog.DialogResult=true;Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Format("Đã xóa API key của {0}.",desc.DisplayName));};
        save.Click+=(_,_)=>{
            var val=box.Password.Trim();
            if(string.IsNullOrWhiteSpace(val)){MessageBox.Show(dialog,Ui.Text("API key không được rỗng."),desc.DisplayName);return;}
            ProviderCredentials.Write(desc.Id,val);
            dialog.DialogResult=true;
            Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Format("Đã lưu API key cho {0}.",desc.DisplayName));
        };
        buttons.Children.Add(del);buttons.Children.Add(cancel);buttons.Children.Add(save);
        panel.Children.Add(info);panel.Children.Add(box);panel.Children.Add(buttons);
        box.Focus();
        dialog.ShowDialog();
    });

    Task Run(Func<Task> action)=>Run(_=>action(),false);
    async Task Run(Func<CancellationToken,Task> action,bool isConnect=false)
    {
        if(running!=null) return;
        using var cts=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        running=cts;
        Busy.Visibility=Visibility.Visible;
        SessionBar.IsEnabled=Again.IsEnabled=false;
        OperationPicker.IsEnabled=HistoryAccess.IsEnabled=AntiDriftGate.IsEnabled=ControlPins.IsEnabled=ExecutionChecker.IsEnabled=SemanticReview.IsEnabled=false;
        Ui.Bind(Connection,TextBlock.TextProperty,()=>isConnect?Ui.Text("Đang kết nối…"):Ui.Text("Đang xử lý…"));
        Network.IsEnabled=RootButton.IsEnabled=NewButton.IsEnabled=SendButton.IsEnabled=ApplyButton.IsEnabled=false;
        CancelRun.IsEnabled=true;
        Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đang chờ phản hồi…"));
        var task=action(cts.Token);
        _ = task.ContinueWith(t=>_ = t.Exception,TaskContinuationOptions.OnlyOnFaulted);
        try { await task.WaitAsync(cts.Token); }
        catch(Exception e)
        {
            if(cts.IsCancellationRequested) {
                if(review.After==null) ClearPreview();
                if(chat!=null){chat.Thread=null;chat.Delivery=null;chat.DeliveryThread=null;chat.DeliveryBinding=null;}
            }
            if(cts.IsCancellationRequested && isConnect || isConnect || client is not {Alive:true})
            {
                Disconnect();
                Ui.Bind(Status,TextBlock.TextProperty,()=>(cts.IsCancellationRequested?Ui.Text("Đã hủy hoặc quá 4 phút."):e.Message)+Ui.Text(" Kết nối lại để mở phiên mới."));
            }
            else if(cts.IsCancellationRequested)
            {
                Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã hủy hoặc quá 4 phút."));
            }
            else Report(e);
            if(client==null)Ui.Bind(Connection,TextBlock.TextProperty,()=>Ui.Text("Kết nối lỗi"));
            AddMessage("Lỗi",Status.Text);
        }
        finally {
            running=null;
            Busy.Visibility=Visibility.Collapsed;
            SessionBar.IsEnabled=true;Again.IsEnabled=review.After!=null;
            OperationPicker.IsEnabled=HistoryAccess.IsEnabled=AntiDriftGate.IsEnabled=ControlPins.IsEnabled=ExecutionChecker.IsEnabled=SemanticReview.IsEnabled=true;
            if(client!=null)Ui.Bind(Connection,TextBlock.TextProperty,()=>Ui.Text("Đã kết nối"));
            Network.IsEnabled=RootButton.IsEnabled=NewButton.IsEnabled=SendButton.IsEnabled=ApplyButton.IsEnabled=true;
            CancelRun.IsEnabled=false;
        }
    }
    void Cancel(object s,RoutedEventArgs e){running?.Cancel();if(review.After==null) ClearPreview();}

    async Task Connect(CancellationToken ct=default)
    {
        Disconnect();Ui.Bind(Connection,TextBlock.TextProperty,()=>Ui.Text("Đang kết nối…"));
        var desc=SelectedProvider;
        prefs.Provider=desc.Id;
        UpdateKeyButton();
        var server=client=(providerFactory??ProviderCatalog.Create)(desc,Current.Root);
        var models=await server.ConnectAsync(ct);
        if(server!=client)return;
        if(models.Count==0)throw new IOException(Ui.Text("Nhà cung cấp không trả về model nào."));
        if(chat is {Model:null,Log.Count:0} && chat.Draft=="" && Input.Text=="")Chats.Items.Remove(chat);
        Models.ItemsSource=models;
        var chosen=ProviderModel.Choose(models,prefs.Model);
        Models.SelectedItem=chosen;
        UpdateReasoningUi(chosen);
        if(!testing){
            foreach(var restored in RestoreChats(Current.Root,server.Id,models)) {
                if(Chats.Items.Cast<Conversation>().Any(c=>c.SemanticId==restored.SemanticId))continue;
                Chats.Items.Add(restored);
            }
        }
        Ui.Bind(Link,ContentControl.ContentProperty,()=>Ui.Text("Kết nối lại"));StopLink.IsEnabled=true;
        var missing=server.Capabilities.MissingForSemantic();
        if(missing.Length>0) {
            var reason=string.Join(", ",missing);
            Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Format("Chế độ ngữ nghĩa FTH bị chặn: thiếu {0}.",reason));
        } else {
            Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Format("Đã kết nối · {0} · {1} model · Chat mới.",server.DisplayName,models.Count));
        }
    }

    internal async Task SwitchProviderAsync(ProviderDescriptor next)
    {
        prefs.Provider=next.Id;
        UpdateKeyButton();
        if(space==null || running!=null) return;
        Disconnect();
        await Run(Connect,isConnect:true);
    }

    async void ProviderChanged(object s,SelectionChangedEventArgs e)
    {
        if(syncingProvider || Providers.SelectedItem is not ProviderDescriptor next) return;
        await SwitchProviderAsync(next);
    }

    async void ConnectClick(object s,RoutedEventArgs e){ShowRightPanel(0);await Run(Connect,isConnect:true);}

    void ModelChanged(object s,RoutedEventArgs e)
    {
        if(Models.SelectedItem is not ProviderModel model)return;
        UpdateReasoningUi(model);
        prefs.Model=model.Name;
        if(switching)return;
        NewChat(s,e);
        AddMessage("Hệ thống",Ui.Text("Luồng mới · ")+model.Name);
        Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đổi model mở luồng mới. Các chat trước vẫn có trong danh sách."));
    }

    async Task<string> Ask(string prompt,bool edit,CancellationToken ct=default,Action<string>? stream=null,IReadOnlyList<ProviderMessage>? history=null,FthOperation operation=FthOperation.Discussion,bool canonAuthorized=false)
    {
        if(client==null || Models.SelectedItem is not ProviderModel model)
            throw new IOException(Ui.Text("Kết nối provider và chọn model."));
        string level="";
        if(client.Capabilities.ReasoningControl && model.HasReasoning) {
            if(Efforts.SelectedItem is not string selectedLevel)
                throw new IOException(Ui.Text("Chọn mức suy luận."));
            level=selectedLevel;
        }
        if(chat!=null) {
            var owner=chat;
            owner.VerificationChanged=()=>Dispatcher.Invoke(()=>{if(ReferenceEquals(chat,owner))VerificationTrace.Text=owner.Verification.Display(ExecutionChecker.IsChecked==true);});
            owner.ControlChanged=state=>Dispatcher.Invoke(()=>{
                VerificationTrace.Text=owner.Verification.Display(ExecutionChecker.IsChecked==true);
                owner.ControlTraceJson=JsonSerializer.Serialize(state,new JsonSerializerOptions{WriteIndented=true});
                if(ReferenceEquals(chat,owner))ControlTrace.Text=owner.ControlTraceJson;
            });
        }
        if(edit) {
            var preflight=new Conversation("Controlled authoring apply",model,providerId:client.Id){ControlChanged=chat?.ControlChanged,VerificationChanged=chat?.VerificationChanged};
            if(chat!=null)chat.Verification=preflight.Verification;
            try {return await Semantic.RunTurnAsync(client,Current.Root,model,level,prompt,false,preflight,ct,stateDirectory:stateDirectoryOverride,
                controlOptions:new(true,FthOperation.ControlledAuthoringApply,ControlPins.Text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries),HistoryAccess.IsChecked==true,false),verificationOptions:new(ExecutionChecker.IsChecked==true,SemanticReview.IsChecked==true));}
            finally {if(chat!=null)chat.Evidence=preflight.Evidence;preflight.StateStore?.Dispose();}
        }
        return await Semantic.RunTurnAsync(client,Current.Root,model,level,prompt,edit,edit?null:chat,ct,stream,stateDirectory:stateDirectoryOverride,history:history,controlOptions:new(AntiDriftGate.IsChecked==true,operation,ControlPins.Text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries),HistoryAccess.IsChecked==true,canonAuthorized),verificationOptions:new(ExecutionChecker.IsChecked==true,SemanticReview.IsChecked==true));
    }

    async Task Chat(CancellationToken ct=default)
    {
        var message=Input.Text;
        if(client==null) throw new IOException(Ui.Text("Kết nối provider trước."));
        if(chat?.ProviderId!=client.Id || !ReferenceEquals(chat?.Model,Models.SelectedItem)){
            NewChat(this,new());
            AddMessage("Hệ thống",Ui.Text("Kết nối đã thay đổi. Đã mở luồng mới."));
        }
        var history=chat!.Log
            .Where(m=>m.Role=="Tác giả" || Message.IsAssistant(m.Role))
            .Select(m=>new ProviderMessage(m.Role=="Tác giả"?"user":"assistant",m.Text))
            .ToArray();
        var server=client;
        AddMessage("Tác giả",message);
        Input.Clear();
        var live=new TextBlock{Foreground=ColorOf("Ink"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10)};
        Messages.Children.Add(live);
        try {
            var selectedOperation=OperationPicker.SelectedItem is ComboBoxItem {Tag:FthOperation chosen}?chosen:FthOperation.Discussion;
            var result=await Ask(message,false,ct,history:history,operation:selectedOperation);
            if(client!=server)return;
            AddMessage(Message.Assistant,result);
            Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã nhận phản hồi FTH · nguồn đã đọc không tự cấp thẩm quyền canon."));
        }finally{Messages.Children.Remove(live);}
    }

    internal static List<Conversation> RestoreChats(string root,string providerId,IReadOnlyList<ProviderModel> models,string? stateDirectory=null)
    {
        var restoredChats=new List<Conversation>();
        using var durable=new SemanticStateStore(root,stateDirectory);durable.Recover();
        foreach(var saved in durable.All("chat")) {
            var id=(string?)saved["id"];if(id==null)continue;
            var savedProvider=(string?)saved["provider"]??"codex";
            if(!string.Equals(savedProvider,providerId,StringComparison.Ordinal))continue;
            var selected=models.FirstOrDefault(m=>m.Name==(string?)saved["model"]);if(selected==null)continue;
            var restored=new Conversation((string?)saved["title"]??"Chat",selected,providerId:savedProvider){SemanticId=id};
            if(saved["log"] is JsonArray messages)foreach(var entry in messages)restored.Log.Add(new((string)entry!["Role"]!,(string)entry["Text"]!));
            restoredChats.Add(restored);
        }
        return restoredChats;
    }

    async void ChatClick(object s,RoutedEventArgs e)
    {
        if(client==null){Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Kết nối provider trước."));return;}
        if(chat!=null && (chat.ProviderId!=client.Id || !ReferenceEquals(chat.Model,Models.SelectedItem))){
            Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đây là chat của kết nối cũ. Mở chat mới để tiếp tục."));return;
        }
        if(!string.IsNullOrWhiteSpace(Input.Text)) await Run(Chat);
    }
}
