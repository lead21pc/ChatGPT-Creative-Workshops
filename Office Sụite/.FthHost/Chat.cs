using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

record Message(string Role,string Text);
sealed class Conversation(string title,Model? model)
{
    public string Title {get;}=title;
    public Model? Model {get;}=model;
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
    bool switching;
    int deltaCount=0;
    void ResetChats()
    {
        chat=null;Chats.Items.Clear();number=0;
        CreateChat(reveal:false);
    }
    void CreateChat(bool reveal)
    {
        if(running!=null && Models.SelectedItem==null)return;
        var model=Models.SelectedItem as Model;
        var session=new Conversation($"Chat {++number} · {model?.Name??Ui.Text("Ngoại tuyến")}",model);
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
        if(chat!=null)chat.Draft=Input.Text;
        chat=Chats.SelectedItem as Conversation;
        if(chat==null)return;
        if(chat.Model!=null && Models.Items.Contains(chat.Model)){
            switching=true;Models.SelectedItem=chat.Model;switching=false;
        }
        Input.Text=chat.Draft;Input.IsUndoEnabled=false;Input.IsUndoEnabled=true;
        RenderChat();
    }
    void RenderChat()
    {
        Messages.Children.Clear();
        if(chat==null || chat.Log.Count==0){
            Messages.Children.Add(new TextBlock{Foreground=ColorOf("Muted"),Text=client==null?Ui.Text("Kết nối Codex để bắt đầu trò chuyện."):Ui.Text("Đặt câu hỏi hoặc mô tả ý tưởng. Chỉ nội dung bạn xác nhận mới là canon."),Margin=new Thickness(10),TextWrapping=TextWrapping.Wrap});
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
        if(msg.Role=="Codex")rich.Document=Reading.Render(msg.Text,ColorOf("Ink"),ColorOf("Accent"),ColorOf("Base"),15);
        else rich.Document=new FlowDocument(new Paragraph(new Run(msg.Text))){PagePadding=new Thickness(5),FontFamily=FontFamily,FontSize=15,Foreground=ColorOf("Ink")};
        void ActionButton(string label,Action action){
            var b=new Button {Content=label,FontSize=12,Padding=new Thickness(6,2,6,2)};
            b.Click+=(_,_)=>Try(action);DockPanel.SetDock(b,Dock.Right);bar.Children.Add(b);
        }
        ActionButton(Ui.Text("Chép"),()=>Clipboard.SetText(msg.Text));
        if(msg.Role=="Codex")ActionButton(Ui.Text("Chọn → Nháp"),()=>Capture(rich.Selection.Text));
        bar.Children.Add(new TextBlock{Text=Ui.Text(msg.Role),Margin=new Thickness(5),FontWeight=FontWeights.SemiBold,Foreground=ColorOf("Accent")});
        panel.Children.Add(bar);panel.Children.Add(rich);
        Messages.Children.Add(new Border{Child=panel,CornerRadius=new CornerRadius(8),Margin=new Thickness(0,4,0,4),
            BorderBrush=ColorOf("Border"),BorderThickness=new Thickness(1),
            Background=ColorOf(msg.Role=="Lỗi"?"Minus":msg.Role=="Codex"?"Card":"Base")});
    }
    void Capture(string text)
    {
        if(string.IsNullOrWhiteSpace(text)){Status.Text=Ui.Text("Bôi phần đề xuất cần giữ trong câu trả lời.");return;}
        Proposal.Text=Draft.Text=text.TrimEnd('\r','\n');ShowRightPanel(1);Draft.Focus();
        Status.Text=Ui.Text("Đã chép sang Bản nháp Canon (chưa chấp nhận).");
    }
    void ClearInput(object s,RoutedEventArgs e)=>Input.Clear();
    void Disconnect()
    {
        client?.Dispose();client=null;
        foreach(Conversation session in Chats.Items){session.Thread=null;session.Delivery=null;session.DeliveryThread=null;session.DeliveryBinding=null;session.StateStore?.Dispose();session.StateStore=null;}
        Models.ItemsSource=Efforts.ItemsSource=null;
        Connection.Text=Ui.Text("Ngoại tuyến");Link.Content=Ui.Text("Kết nối");StopLink.IsEnabled=false;
        if(chat is {Log.Count:0}) RenderChat();
    }
    void Unlink(object s,RoutedEventArgs e){Disconnect();Status.Text=Ui.Text("Đã ngắt Codex.");}
    async Task Run(Func<Task> action)
    {
        if(running!=null) return;
        using var cts=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        running=cts;
        Busy.Visibility=Visibility.Visible;
        SessionBar.IsEnabled=Again.IsEnabled=false;
        Connection.Text=action==Connect?Ui.Text("Đang kết nối…"):Ui.Text("Đang xử lý…");
        Network.IsEnabled=RootButton.IsEnabled=NewButton.IsEnabled=SendButton.IsEnabled=ApplyButton.IsEnabled=false;
        CancelRun.IsEnabled=true;
        Status.Text=Ui.Text("Đang chờ Codex…");
        var task=action();
        _ = task.ContinueWith(t=>_ = t.Exception,TaskContinuationOptions.OnlyOnFaulted);
        try { await task.WaitAsync(cts.Token); }
        catch(Exception e)
        {
            if(cts.IsCancellationRequested && review.After==null) ClearPreview();
            if(cts.IsCancellationRequested || client is not {Alive:true} || action==Connect)
            {
                Disconnect();
                Status.Text=(cts.IsCancellationRequested?Ui.Text("Đã hủy hoặc quá 4 phút."):e.Message)+Ui.Text(" Kết nối lại để mở phiên mới.");
            }
            else Report(e);
            if(client==null)Connection.Text=Ui.Text("Kết nối lỗi");
            AddMessage("Lỗi",Status.Text);
        }
        finally {
            running=null;
            Busy.Visibility=Visibility.Collapsed;
            SessionBar.IsEnabled=true;Again.IsEnabled=review.After!=null;
            if(client!=null)Connection.Text=Ui.Text("Đã kết nối");
            Network.IsEnabled=RootButton.IsEnabled=NewButton.IsEnabled=SendButton.IsEnabled=ApplyButton.IsEnabled=true;
            CancelRun.IsEnabled=false;
        }
    }
    void Cancel(object s,RoutedEventArgs e){running?.Cancel();if(review.After==null) ClearPreview();}

    async Task Connect()
    {
        Disconnect();Connection.Text=Ui.Text("Đang kết nối…");
        var server=client=new Codex(Current.Root);
        var models=await server.Connect();
        if(server!=client)return;
        if(chat is {Model:null,Log.Count:0} && chat.Draft=="" && Input.Text=="")Chats.Items.Remove(chat);
        Models.ItemsSource=models;
        Models.SelectedItem=Model.Choose(models,prefs.Model);
        if(!testing){
            foreach(var restored in RestoreChats(Current.Root,models)) {
                if(Chats.Items.Cast<Conversation>().Any(c=>c.SemanticId==restored.SemanticId))continue;
                Chats.Items.Add(restored);
            }
        }
        Link.Content=Ui.Text("Kết nối lại");StopLink.IsEnabled=true;
        Status.Text=Ui.Format("Đã kết nối · {0} model · Chat mới.",models.Count);
    }
    async void ConnectClick(object s,RoutedEventArgs e){ShowRightPanel(0);await Run(Connect);}
    void ModelChanged(object s,RoutedEventArgs e)
    {
        if(Models.SelectedItem is not Model model)return;
        var level=model.Level(prefs.Effort);
        Efforts.ItemsSource=model.Efforts;Efforts.SelectedItem=level;
        prefs.Model=model.Name;prefs.Effort=level;
        if(switching)return;
        NewChat(s,e);
        AddMessage("Hệ thống",Ui.Text("Luồng mới · ")+model.Name);
        Status.Text=Ui.Text("Đổi model mở luồng mới. Các chat trước vẫn có trong danh sách.");
    }
    Task<string> Ask(string prompt,bool edit,Action<string>? stream=null)
    {
        if(client==null || Models.SelectedItem is not Model model || Efforts.SelectedItem is not string level)
            throw new IOException(Ui.Text("Kết nối Codex và chọn model cùng mức suy luận."));
        return client.Turn(model.Name,level,prompt,edit,edit?null:chat,stream);
    }
    async Task Chat()
    {
        var message=Input.Text;
        if(!ReferenceEquals(chat?.Model,Models.SelectedItem)){
            NewChat(this,new());
            AddMessage("Hệ thống",Ui.Text("Kết nối đã thay đổi. Đã mở luồng mới."));
        }
        var server=client;
        AddMessage("Tác giả",message);
        Input.Clear();
        var live=new TextBlock{Foreground=ColorOf("Ink"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10)};
        Messages.Children.Add(live);
        try {
            var result=await Ask(message,false);
            if(client!=server)return;
            AddMessage("Codex",result);
            Status.Text=Ui.Text("Đã nhận phản hồi FTH · nguồn đã đọc không tự cấp thẩm quyền canon.");
        }finally{Messages.Children.Remove(live);}
    }
    internal static List<Conversation> RestoreChats(string root,IReadOnlyList<Model> models,string? stateDirectory=null)
    {
        var restoredChats=new List<Conversation>();
        using var durable=new SemanticStateStore(root,stateDirectory);durable.Recover();
        foreach(var saved in durable.All("chat")) {
            var id=(string?)saved["id"];if(id==null)continue;
            var selected=models.FirstOrDefault(m=>m.Name==(string?)saved["model"]);if(selected==null)continue;
            var restored=new Conversation((string?)saved["title"]??"Chat",selected){SemanticId=id};
            if(saved["log"] is JsonArray messages)foreach(var entry in messages)restored.Log.Add(new((string)entry!["Role"]!,(string)entry["Text"]!));
            restoredChats.Add(restored);
        }
        return restoredChats;
    }
    async void ChatClick(object s,RoutedEventArgs e)
    {
        if(client==null){Status.Text=Ui.Text("Kết nối Codex trước.");return;}
        if(chat!=null && !ReferenceEquals(chat.Model,Models.SelectedItem)){
            Status.Text=Ui.Text("Đây là chat của kết nối cũ. Mở chat mới để tiếp tục.");return;
        }
        if(!string.IsNullOrWhiteSpace(Input.Text)) await Run(Chat);
    }
}
