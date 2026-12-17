using System.Windows;
using System.Windows.Controls;

record Decision(string Name,string Text)
{
    public string Title=>Text.Length==0?Ui.Text(Name):Name;
}
public partial class Host
{
    void ResetDecisions()
    {
        Decisions.Items.Clear();
        Decisions.Items.Add(new Decision("Lịch sử canon trong phiên",""));
        Decisions.SelectedIndex=0;
        Ui.Bind(Proposal,TextBlock.TextProperty,()=>Ui.Text("Chọn trong phản hồi trợ lý hoặc nhập nháp bên dưới."));
    }
    void ReadDecision(object s,RoutedEventArgs e)
    {
        if(refreshingLanguage)return;
        if(Decisions.SelectedIndex<1 || Decisions.SelectedItem is not Decision d)return;
        ShowText(d.Title,d.Text);
        Decisions.SelectedIndex=0;
    }
    void ShowText(string title,string text)
    {
        var dialog=new Window{Owner=this,Title=title,Width=560,Height=430,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new System.Windows.Controls.TextBox{Text=text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto}};
#pragma warning disable WPF0001
        dialog.ThemeMode=ThemeMode;
#pragma warning restore WPF0001
        dialog.Show();
    }
    void BackCanon(object s,RoutedEventArgs e)=>PanelTabs.SelectedIndex=1;
    async void CanonClick(object s,RoutedEventArgs e)=>await AcceptCanonControlled();
    async Task AcceptCanonControlled()
    {
        var draft=Draft.Text;
        await Run(async ct=>{
            await Ask(draft,false,ct,operation:FthOperation.CanonMutation,canonAuthorized:true);
            if(Draft.Text!=draft)throw new IOException("Bản nháp đã đổi trong khi kiểm tra.");
            review.AcceptCanon(draft,true);
            Decisions.Items.Add(new Decision($"Canon #{Decisions.Items.Count} · {DateTime.Now:HH:mm}",draft));
            ClearPreview();
            Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã nhận canon trong phiên. Chưa ghi tệp."));
        });
    }
    void ClearCanon(object s,RoutedEventArgs e)
    {
        review.ClearCanon(); ClearPreview();
        Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã xóa canon và hủy bản sửa chờ duyệt."));
    }
    void SetReviewBlocked(Func<string>? reason)
    {
        bool blocked=reason!=null;
        ReviewBlockedStrip.Visibility=blocked?Visibility.Visible:Visibility.Collapsed;
        Ui.Bind(ReviewBlockedText,TextBlock.TextProperty,()=>reason?.Invoke()??"");
        UpdateState();
    }
    void ClearPreview()
    {
        comparingDiff=false;
        review.Reject();
        Changes.ItemsSource=null;Again.IsEnabled=false;
        Approve.IsEnabled=Decline.IsEnabled=false;
        Ui.Bind(DiffLabel,TextBlock.TextProperty,()=>Ui.Text("Chưa có đề xuất. Chọn đoạn trong lore rồi mở Canon."));
        SetReviewBlocked(null);
        comparingDiff=false;
    }
    async void Regenerate(object s,RoutedEventArgs e)=>await RegenerateCurrent();
    async Task RegenerateCurrent()
    {
        if(review.Pending is not {} request || running!=null)return;
        if(client==null){Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Kết nối provider trước."));return;}
        await Run(async ct=>{
            var tab=Documents.Single(d=>d.Saved==request.Source);
            Tabs.SelectedItem=tab;
            Editor.Select(request.Start,request.Count);
            ClearPreview();
            await Prepare(ct);
        });
    }
    void ShowEditSummary(Request r,ChangeRow[] rows,bool written=false)
    {
        int first=Row(r.Start),last=Row(r.Start+r.Count-1);
        Ui.Bind(DiffLabel,TextBlock.TextProperty,()=>Ui.Format("{0} · dòng {1}–{2} · UTF-16 [{3}, {4})\n− Trước {5}   + Sau {6}",r.Name,first,last,r.Start,r.Start+r.Count,rows.Count(x=>x.Sign=="-"),rows.Count(x=>x.Sign=="+"))+(written?Ui.Text(" · Đã ghi"):""));
    }
    async Task Prepare(CancellationToken ct=default)
    {
        var d=Active!;
        if(client==null) throw new IOException(Ui.Text("Kết nối provider trước."));
        var r=review.Apply(d.Saved,Editor.Text,Editor.SelectionStart,Editor.SelectionLength);
        comparingDiff=false;
        UpdateState();
        try {
            var json=await Ask(r.Prompt,true,ct);
            if(!ReferenceEquals(review.Pending,r) || running?.IsCancellationRequested==true) return;
            Tabs.SelectedItem=d;
            review.Preview(r,json,d.View.Text);
            var rows=ChangeRow.Build(r.Before,review.After!,Row(r.Start));
            Changes.ItemsSource=rows;
            ShowEditSummary(r,rows);
            ShowRightPanel(2);
            if(rows.FirstOrDefault(x=>x.Sign!=" ") is {} first)Changes.ScrollIntoView(first);
            SetReviewBlocked(null);
            Approve.IsEnabled=Decline.IsEnabled=true;
            Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Kiểm tra vùng thay thế trước khi ghi."));
        }
        catch {
            if(ReferenceEquals(review.Pending,r)) ClearPreview();
            throw;
        }
    }
    async void ApplyClick(object s,RoutedEventArgs e)
    {
        if(Active==null || Active.Dirty || Editor.IsReadOnly || review.Canon==null || Editor.SelectionLength==0 || review.Pending!=null)
        { Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Cần canon, lore đã lưu, vùng chọn và không có bản sửa chờ duyệt."));return; }
        await Run(Prepare);
    }
    void RejectClick(object s,RoutedEventArgs e)
    {
        ClearPreview();
        Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã từ chối bản sửa. Canon vẫn giữ nguyên."));
    }
    void ApproveClick(object s,RoutedEventArgs e)=>Try(()=>{
        var r=review.Pending??throw new IOException(Ui.Text("Không có đề xuất."));
        if(review.After==null)throw new IOException(Ui.Text("Chưa có bản xem trước."));
        var d=Documents.Single(x=>x.Saved==r.Source);
        Tabs.SelectedItem=d;
        var replacement=review.After!;
        int length=replacement.Length;
        try { review.AcceptEdit(d.Saved,d.View.Text,true); }
        catch(Exception ex) { ClearPreview(); SetReviewBlocked(()=>Ui.Text("Không thể ghi · ")+ex.Message); throw; }
        SetReviewBlocked(null);
        comparingDiff=false;
        Approve.IsEnabled=Decline.IsEnabled=false;
        Again.IsEnabled=false;
        ShowEditSummary(r,ChangeRow.Build(r.Before,replacement,Row(r.Start)),written:true);
        ReloadFromDisk(d);
        Editor.Select(r.Start,length);
        Editor.ScrollToLine(Editor.Document.GetLineByOffset(r.Start).LineNumber);
        Ui.Bind(Status,TextBlock.TextProperty,()=>Ui.Text("Đã ghi bản sửa đã duyệt."));
    });
}
