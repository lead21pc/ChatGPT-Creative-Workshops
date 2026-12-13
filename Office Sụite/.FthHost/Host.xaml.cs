using System.Windows;
using Microsoft.Win32;

public partial class Host : Window
{
    Workspace? space;
    Basis? file;
    Review review=new();
    Codex? client;
    CancellationTokenSource? running;
    bool Dirty => file!=null && Editor.Text!=file.Text;

    [STAThread]
    public static int Main(string[] args)
    {
        var app=new Application();
        var host=new Host();
        if(args is ["--test"] or ["--smoke"]) host.ContentRendered+=async (_,_)=>await host.Verify(args[0]=="--smoke");
        return app.Run(host);
    }

    public Host()
    {
        InitializeComponent();
        Editor.TextChanged+=(_,_)=>{
            if(review.Pending!=null) { ClearPreview(); Status.Text="Đã hủy bản sửa vì nội dung thay đổi."; }
        };
        Closing+=(_,e)=>{
            if(Dirty && MessageBox.Show("Đóng và bỏ phần chưa lưu?","FTH",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)
                e.Cancel=true;
            else running?.Cancel();
        };
        Closed+=(_,_)=>Disconnect();
    }
    void Try(Action action)
    {
        try { action(); }
        catch(Exception ex) { Status.Text=ex.Message; }
    }
    void Disconnect()
    {
        client?.Dispose();
        client=null;
        Models.ItemsSource=Efforts.ItemsSource=null;
    }
    async Task Run(Func<Task> action)
    {
        using var cts=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        running=cts;
        Body.IsEnabled=false;
        CancelRun.IsEnabled=true;
        Status.Text="Đang chờ Codex…";
        try { await action().WaitAsync(cts.Token); }
        catch(Exception e)
        {
            Disconnect();
            ClearPreview();
            Status.Text=(cts.IsCancellationRequested?"Đã hủy hoặc quá thời gian.":e.Message)+" Kết nối lại để mở phiên Codex mới.";
        }
        finally { running=null; Body.IsEnabled=true; CancelRun.IsEnabled=false; }
    }
    void Cancel(object s,RoutedEventArgs e)=>running?.Cancel();
    void Clean()
    {
        if(Dirty) throw new IOException("Hãy lưu hoặc hoàn tác phần chưa lưu trước.");
    }
    void SelectRoot(string path)
    {
        Clean();
        var next=Workspace.Select(path);
        Disconnect();
        space=next;
        review=new();
        file=null;
        Editor.IsEnabled=false;
        foreach(var box in new[]{Editor,History,Draft,Accepted,Input,Query}) { box.Clear(); box.IsUndoEnabled=false; box.IsUndoEnabled=true; }
        FileLabel.Text="";
        ClearPreview();
        LocationLabel.ToolTip=LocationLabel.Text=$"{next.Root}\nGit · {next.Repo}";
        Status.Text=LocationLabel.Text;
    }
    void Choose(object s,RoutedEventArgs e)=>Try(()=>{
        var dialog=new OpenFolderDialog();
        if(dialog.ShowDialog(this)==true && (space==null ||
            MessageBox.Show("Bắt đầu phiên mới và bỏ lịch sử cùng canon trong phiên?","FTH",MessageBoxButton.YesNo)==MessageBoxResult.Yes))
            SelectRoot(dialog.FolderName);
    });

    async Task Connect()
    {
        Disconnect();
        client=new Codex(space?.Root??throw new Exception("Chọn FTH trước."));
        var models=await client.Connect();
        Models.ItemsSource=models;
        Models.SelectedItem=models.FirstOrDefault(m=>m.Preferred)??models[0];
        History.AppendText("— Phiên Codex mới —\n");
        Status.Text=$"Đã kết nối · {models.Count} model.";
    }
    async void ConnectClick(object s,RoutedEventArgs e)=>await Run(Connect);
    void ModelChanged(object s,RoutedEventArgs e)
    {
        if(Models.SelectedItem is Model model)
        {
            Efforts.ItemsSource=model.Efforts;
            Efforts.SelectedItem=model.Efforts.Contains(model.Default)?model.Default:model.Efforts[0];
        }
    }
    Task<string> Ask(string prompt,bool edit)
    {
        if(client==null || Models.SelectedItem is not Model model || Efforts.SelectedItem is not string effort)
            throw new Exception("Kết nối và chọn model cùng mức suy luận.");
        return client.Turn(model.Name,effort,prompt,edit);
    }
    async Task Chat()
    {
        var input=Input.Text;
        History.AppendText($"\nTác giả · {input}\n");
        var result=await Ask(input,false);
        History.AppendText($"\nCodex · {result}\n");
        History.ScrollToEnd();
        Input.Clear();
        Status.Text="Đã nhận phản hồi.";
    }
    async void ChatClick(object s,RoutedEventArgs e)
    {
        if(!string.IsNullOrWhiteSpace(Input.Text)) await Run(Chat);
    }
    void CopySelection(object s,RoutedEventArgs e)=>Draft.Text=History.SelectedText;
    void CanonClick(object s,RoutedEventArgs e)=>Try(()=>{
        review.AcceptCanon(Draft.Text);
        ClearPreview();
        Accepted.Text=review.Canon;
        Status.Text="Đã nhận canon trong phiên. Chưa ghi tệp.";
    });

    void OpenFile(string path)
    {
        Clean();
        LoadFile(Basis.Read(space!,path));
    }
    void LoadFile(Basis basis)
    {
        ClearPreview();
        file=basis;
        Editor.Text=file.Text;
        Editor.IsUndoEnabled=false; Editor.IsUndoEnabled=true;
        Editor.IsEnabled=true;
        FileLabel.Text=Path.GetFileName(file.PathName);
        FileLabel.ToolTip=file.PathName;
        Status.Text="Bôi đoạn cần thay trước khi áp dụng.";
    }
    void OpenClick(object s,RoutedEventArgs e)=>Try(()=>{
        if(space==null) throw new Exception("Chọn FTH trước.");
        var dialog=new OpenFileDialog{InitialDirectory=space.Root,Filter="Lore|*_CURRENT.md"};
        if(dialog.ShowDialog(this)==true) OpenFile(dialog.FileName);
    });
    void SaveClick(object s,RoutedEventArgs e)=>Try(()=>{
        if(!Dirty) return;
        file!.Write(Editor.Text);
        file=Basis.Read(space!,file.PathName);
        Status.Text="Đã lưu.";
    });
    void UndoClick(object s,RoutedEventArgs e)=>Editor.Undo();
    void RedoClick(object s,RoutedEventArgs e)=>Editor.Redo();
    void FindClick(object s,RoutedEventArgs e)
    {
        var text=Editor.Text;
        var i=text.IndexOf(Query.Text,Editor.SelectionStart+Editor.SelectionLength,StringComparison.OrdinalIgnoreCase);
        if(i<0) i=text.IndexOf(Query.Text,StringComparison.OrdinalIgnoreCase);
        if(i<0) {Status.Text="Không tìm thấy.";return;}
        Editor.Focus();
        Editor.Select(i,Query.Text.Length);
        Editor.ScrollToLine(Editor.GetLineIndexFromCharacterIndex(i));
    }

    void ClearPreview()
    {
        review.Reject();
        Before.Clear(); After.Clear();
        Approve.IsEnabled=Decline.IsEnabled=false;
        DiffLabel.Text="Bôi đoạn trong tệp đích để xác định phạm vi.";
    }
    async Task Prepare()
    {
        var r=review.Apply(file!,Editor.Text,Editor.SelectionStart,Editor.SelectionLength);
        var json=await Ask(r.Prompt,true);
        review.Preview(r,json,Editor.Text);
        Before.Text=r.Before;
        After.Text=review.After;
        DiffLabel.Text=$"{r.Name} · vị trí {r.Start}, dài {r.Count} (UTF-16) · Trước → Sau";
        Approve.IsEnabled=Decline.IsEnabled=true;
        Status.Text=$"Chờ duyệt · {file!.Branch} {file.Head[..8]} · {file.Status}";
    }
    async void ApplyClick(object s,RoutedEventArgs e)
    {
        if(file==null || Dirty || review.Canon==null || Editor.SelectionLength==0 || review.Pending!=null)
        { Status.Text="Cần canon, tệp đã lưu, vùng chọn và không có bản sửa chờ duyệt.";return; }
        await Run(Prepare);
    }
    void RejectClick(object s,RoutedEventArgs e)
    {
        ClearPreview();
        Status.Text="Đã từ chối bản sửa. Canon vẫn giữ nguyên.";
    }
    void ApproveClick(object s,RoutedEventArgs e)=>Try(()=>{
        try { review.AcceptEdit(file!,Editor.Text); }
        finally { ClearPreview(); }
        LoadFile(Basis.Read(space!,file!.PathName));
        Status.Text="Đã ghi bản sửa đã duyệt.";
    });
}
