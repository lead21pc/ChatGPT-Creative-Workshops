using System.Windows;

record Decision(string Title,string Text);
public partial class Host
{
    void ResetDecisions()
    {
        Decisions.Items.Clear();
        Decisions.Items.Add(new Decision(Ui.Text("Lịch sử canon trong phiên"),""));
        Decisions.SelectedIndex=0;
        Proposal.Text=Ui.Text("Chọn trong phản hồi Codex hoặc nhập nháp bên dưới.");
    }
    void ReadDecision(object s,RoutedEventArgs e)
    {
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
    void CanonClick(object s,RoutedEventArgs e)=>Try(()=>{
        review.AcceptCanon(Draft.Text);
        Decisions.Items.Add(new Decision($"Canon #{Decisions.Items.Count} · {DateTime.Now:HH:mm}",Draft.Text));
        ClearPreview();
        Status.Text=Ui.Text("Đã nhận canon trong phiên. Chưa ghi tệp.");
    });
    void ClearCanon(object s,RoutedEventArgs e)
    {
        review.ClearCanon(); ClearPreview();
        Status.Text=Ui.Text("Đã xóa canon và hủy bản sửa chờ duyệt.");
    }
    void SetReviewBlocked(string? reason)
    {
        bool blocked=!string.IsNullOrWhiteSpace(reason);
        ReviewBlockedStrip.Visibility=blocked?Visibility.Visible:Visibility.Collapsed;
        ReviewBlockedText.Text=reason??"";
        UpdateState();
    }
    void ClearPreview()
    {
        comparingDiff=false;
        review.Reject();
        Changes.ItemsSource=null;Again.IsEnabled=false;
        Approve.IsEnabled=Decline.IsEnabled=false;
        DiffLabel.Text=Ui.Text("Chưa có đề xuất. Chọn đoạn trong lore rồi mở Canon.");
        SetReviewBlocked(null);
        comparingDiff=false;
    }
    async void Regenerate(object s,RoutedEventArgs e)=>await RegenerateCurrent();
    async Task RegenerateCurrent()
    {
        if(review.Pending is not {} request || running!=null)return;
        if(client==null){Status.Text=Ui.Text("Kết nối Codex trước.");return;}
        await Run(async ()=>{
            var tab=Documents.Single(d=>d.Saved==request.Source);
            Tabs.SelectedItem=tab;
            Editor.Select(request.Start,request.Count);
            ClearPreview();
            await Prepare();
        });
    }
    async Task Prepare()
    {
        var d=Active!;
        if(client==null) throw new IOException(Ui.Text("Kết nối Codex trước."));
        var r=review.Apply(d.Saved,Editor.Text,Editor.SelectionStart,Editor.SelectionLength);
        comparingDiff=false;
        UpdateState();
        try {
            var json=await Ask(r.Prompt,true);
            if(!ReferenceEquals(review.Pending,r) || running?.IsCancellationRequested==true) return;
            Tabs.SelectedItem=d;
            review.Preview(r,json,d.View.Text);
            var rows=ChangeRow.Build(r.Before,review.After!,Row(r.Start));
            Changes.ItemsSource=rows;
            DiffLabel.Text=Ui.Format("{0} · dòng {1}–{2} · UTF-16 [{3}, {4})\n− Trước {5}   + Sau {6}",r.Name,Row(r.Start),Row(r.Start+r.Count-1),r.Start,r.Start+r.Count,rows.Count(x=>x.Sign=="-"),rows.Count(x=>x.Sign=="+"));
            ShowRightPanel(2);
            if(rows.FirstOrDefault(x=>x.Sign!=" ") is {} first)Changes.ScrollIntoView(first);
            SetReviewBlocked(null);
            Approve.IsEnabled=Decline.IsEnabled=true;
            Status.Text=Ui.Text("Kiểm tra vùng thay thế trước khi ghi.");
        }
        catch {
            if(ReferenceEquals(review.Pending,r)) ClearPreview();
            throw;
        }
    }
    async void ApplyClick(object s,RoutedEventArgs e)
    {
        if(Active==null || Active.Dirty || Editor.IsReadOnly || review.Canon==null || Editor.SelectionLength==0 || review.Pending!=null)
        { Status.Text=Ui.Text("Cần canon, lore đã lưu, vùng chọn và không có bản sửa chờ duyệt.");return; }
        await Run(Prepare);
    }
    void RejectClick(object s,RoutedEventArgs e)
    {
        ClearPreview();
        Status.Text=Ui.Text("Đã từ chối bản sửa. Canon vẫn giữ nguyên.");
    }
    void ApproveClick(object s,RoutedEventArgs e)=>Try(()=>{
        var r=review.Pending??throw new IOException(Ui.Text("Không có đề xuất."));
        if(review.After==null)throw new IOException(Ui.Text("Chưa có bản xem trước."));
        var d=Documents.Single(x=>x.Saved==r.Source);
        Tabs.SelectedItem=d;
        int length=review.After!.Length;
        try { review.AcceptEdit(d.Saved,d.View.Text); }
        catch(Exception ex) { ClearPreview(); SetReviewBlocked(Ui.Text("Không thể ghi · ")+ex.Message); throw; }
        SetReviewBlocked(null);
        comparingDiff=false;
        Approve.IsEnabled=Decline.IsEnabled=false;
        Again.IsEnabled=false;
        DiffLabel.Text+=Ui.Text(" · Đã ghi");
        ReloadFromDisk(d);
        Editor.Select(r.Start,length);
        Editor.ScrollToLine(Editor.Document.GetLineByOffset(r.Start).LineNumber);
        Status.Text=Ui.Text("Đã ghi bản sửa đã duyệt.");
    });
}
