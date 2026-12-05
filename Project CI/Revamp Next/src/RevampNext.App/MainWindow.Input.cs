using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RevampNext.Core;

namespace RevampNext.App;

public partial class MainWindow
{
    private readonly Dictionary<string, AttachmentDraft> _sourceDrafts = new();
    private readonly Dictionary<string, List<string>> _attachmentSelections = new();
    private readonly StackPanel AttachmentList = new();
    private readonly TextBox ScopeBox = new();
    private readonly TextBlock SourcesText = new() { TextWrapping = TextWrapping.Wrap };
    private AttachmentDraft GetSourceDraft(string id)
    {
        if (!_sourceDrafts.TryGetValue(id, out var draft)) _sourceDrafts[id] = draft = new(id);
        return draft;
    }
    private List<string> GetSelectedAttachmentIds(string id)
    {
        if (!_attachmentSelections.TryGetValue(id, out var ids))
        {
            if (_currentView?.Issue.IssueId != id) throw new InvalidOperationException("Vấn đề đã đổi.");
            _attachmentSelections[id] = ids = IssueCoordinator.ActiveAttachments(_currentView.Issue).Select(a => a.AttachmentId).ToList();
        }
        return ids.ToList();
    }
    private bool SourceInputChanged(Issue issue) => !GetSelectedAttachmentIds(issue.IssueId)
        .SequenceEqual(IssueCoordinator.ActiveAttachments(issue).Select(a => a.AttachmentId)) || ScopeBox.Text != (issue.ActiveScopePath ?? "");
    private static void MoveControl(FrameworkElement element, Panel target)
    {
        if (element.Parent is Panel parent) parent.Children.Remove(element);
        target.Children.Add(element);
    }
    private void InitializeSourceInput()
    {
        RegisterName("ScopeBox", ScopeBox); RegisterName("AttachmentList", AttachmentList); RegisterName("SourcesText", SourcesText);
        ProblemPage.Children.Add(new TextBlock { Text = "Phạm vi tìm kiếm (tương đối trong thư mục làm việc, tùy chọn)", TextWrapping = TextWrapping.Wrap });
        ProblemPage.Children.Add(ScopeBox);
        ScopeBox.LostFocus += (_, _) => { if (_currentView is not null) _scopeDrafts[_currentView.Issue.IssueId] = ScopeBox.Text; };
        var actions = new WrapPanel(); ProblemPage.Children.Add(actions);
        Add("Đính kèm tệp", "AttachFileButton", (_, _) => PickFiles(), actions);
        Add("Dán ảnh", "PasteImageButton", (_, _) => PasteImage(), actions);
        Add("Tìm tệp", "FindFileButton", async (_, _) => await FindFilesAsync(), actions);
        ProblemPage.Children.Add(new TextBlock { Text = "Ảnh được gửi nguyên trạng. Revamp không tự che thông tin bí mật trong ảnh.", TextWrapping = TextWrapping.Wrap });
        ProblemPage.Children.Add(AttachmentList);
        var saveRun = new WrapPanel(); ProblemPage.Children.Add(saveRun);
        MoveControl(SaveRevisionButton, saveRun); MoveControl(SubmitReasonerButton, saveRun);
        OverviewPage.Children.Insert(1, new TextBlock { Text = "Nguồn của lần phân tích", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 4) });
        OverviewPage.Children.Insert(2, SourcesText);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && Clipboard.ContainsImage())
            { e.Handled = true; PasteImage(); }
        };
    }
    private readonly Dictionary<string, string> _scopeDrafts = new();
    private void Add(string label, string name, RoutedEventHandler handler, Panel parent)
    {
        var button = new Button { Content = label, Name = name }; button.Click += handler;
        if (!string.IsNullOrEmpty(name)) RegisterName(name, button); parent.Children.Add(button);
    }
    private CandidateSnapshot CaptureFile(string id, string path)
    {
        if (!SourceResolver.Supported(path)) throw new InvalidDataException("Loại tệp chưa được hỗ trợ; hãy chọn văn bản UTF-8 hoặc ảnh PNG/JPEG.");
        if (new[] { ".png", ".jpg", ".jpeg" }.Contains(Path.GetExtension(path).ToLowerInvariant()))
            return AttachmentCapture.Image(id, Path.GetFileName(path), path, AttachmentCapture.ReadBounded(path, new AttachmentLimits().MaxImageBytes), "");
        return AttachmentCapture.TextFile(id, path);
    }
    private void AcceptCandidate(CandidateSnapshot candidate)
    {
        var id = candidate.IssueId;
        GetSourceDraft(id).Add(candidate);
        if (!_attachmentSelections.TryGetValue(id, out var ids))
            _attachmentSelections[id] = ids = GetSelectedAttachmentIds(id);
        ids.Add(candidate.Record.AttachmentId);
        if (_currentView?.Issue.IssueId == id) { RenderSourceInput(); RenderDraftIndicators(); }
    }
    private void PickFiles()
    {
        if (_currentView is null) return;
        var id = _currentView.Issue.IssueId;
        try
        {
            var picker = new OpenFileDialog { Multiselect = true, InitialDirectory = SourceResolver.Root(_config.WorkspaceRoot, ScopeBox.Text),
                Filter = "Tệp văn bản và ảnh|*.md;*.txt;*.cs;*.xaml;*.json;*.xml;*.yaml;*.yml;*.csv;*.py;*.js;*.ts;*.html;*.css;*.ps1;*.csproj;*.png;*.jpg;*.jpeg" };
            if (picker.ShowDialog(this) == true)
                foreach (var path in picker.FileNames) AcceptCandidate(CaptureFile(id, path));
        }
        catch (Exception ex) { ShowError("Chưa đính kèm được tệp", ex.Message); }
    }
    private sealed class BoundedImageStream(long cap) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        { if (Position + count > cap) throw new InvalidDataException("Ảnh vượt giới hạn dung lượng."); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer)
        { if (Position + buffer.Length > cap) throw new InvalidDataException("Ảnh vượt giới hạn dung lượng."); base.Write(buffer); }
        public override void SetLength(long value)
        { if (value > cap) throw new InvalidDataException("Ảnh vượt giới hạn dung lượng."); base.SetLength(value); }
    }
    private void PasteImage()
    {
        if (_currentView is null) return;
        var id = _currentView.Issue.IssueId;
        try
        {
            var bitmap = Clipboard.GetImage() ?? throw new InvalidDataException("Clipboard chưa có ảnh.");
            if ((long)bitmap.PixelWidth * bitmap.PixelHeight > new AttachmentLimits().MaxImagePixelCount)
                throw new InvalidDataException("Ảnh vượt giới hạn số điểm ảnh.");
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var bytes = new BoundedImageStream(new AttachmentLimits().MaxImageBytes); encoder.Save(bytes);
            AcceptCandidate(AttachmentCapture.Image(id, "Ảnh clipboard.png", null, bytes.ToArray(), "image/png"));
        }
        catch (Exception ex) { ShowError("Chưa dán được ảnh", ex.Message); }
    }
    private void RenderSourceInput()
    {
        AttachmentList.Children.Clear();
        if (_currentView is null) return;
        var issue = _currentView.Issue; var id = issue.IssueId;
        ScopeBox.Text = _scopeDrafts.GetValueOrDefault(id, issue.ActiveScopePath ?? "");
        var ids = GetSelectedAttachmentIds(id);
        foreach (var attachmentId in ids)
        {
            var candidate = GetSourceDraft(id).Candidates.SingleOrDefault(c => c.Record.AttachmentId == attachmentId);
            var record = candidate?.Record ?? issue.Attachments.Single(a => a.AttachmentId == attachmentId);
            var row = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
            row.Children.Add(new TextBlock { Text = $"{record.DisplayName} ({record.ByteSize:N0} byte)" + (candidate is null ? " — đã lưu" : " — bản nháp"), TextWrapping = TextWrapping.Wrap });
            if (record.MediaType.StartsWith("image/"))
            {
                try
                {
                    using var stream = new MemoryStream(candidate?.CopyBytes() ?? _coordinator.LoadAttachmentSnapshot(id, attachmentId));
                    var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 180; image.StreamSource = stream; image.EndInit(); image.Freeze();
                    row.Children.Add(new Image { Source = image, MaxHeight = 120, HorizontalAlignment = HorizontalAlignment.Left });
                }
                catch (Exception ex) { row.Children.Add(new TextBlock { Text = "Không đọc được ảnh đã lưu: " + SecretSanitizer.Sanitize(ex.Message).SanitizedText, TextWrapping = TextWrapping.Wrap }); }
            }
            var buttons = new WrapPanel(); row.Children.Add(buttons);
            if (candidate is not null && record.DataWasSanitized)
            {
                row.Children.Add(new TextBlock { Text = candidate.IsApproved ? "Đã xác nhận bản đã che."
                    : "Nội dung đã được thay đổi bởi bộ che thông tin nhạy cảm. Bản này chính xác là nội dung Revamp sẽ nhận. Việc che có thể làm thay đổi cú pháp hoặc ý nghĩa.", TextWrapping = TextWrapping.Wrap });
                Add("Xem bản sẽ gửi", "", (_, _) => ReviewCandidate(candidate), buttons);
            }
            Add("Gỡ tệp", "", (_, _) =>
            {
                _attachmentSelections[id].Remove(attachmentId); GetSourceDraft(id).Remove(attachmentId);
                if (_currentView?.Issue.IssueId == id) { RenderSourceInput(); RenderDraftIndicators(); }
            }, buttons);
            AttachmentList.Children.Add(row);
        }
    }
    private void ReviewCandidate(CandidateSnapshot candidate)
    {
        var panel = new DockPanel { Margin = new Thickness(12) };
        var dialog = new Window { Owner = this, Title = "Xem bản sẽ gửi", Width = 800, Height = 650, Content = panel, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var approve = new Button { Content = "Dùng bản đã che" }; DockPanel.SetDock(approve, Dock.Bottom); panel.Children.Add(approve);
        panel.Children.Add(new TextBox { Text = candidate.Text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        approve.Click += (_, _) => { candidate.ApproveSanitized(candidate.Record.SnapshotSha256); dialog.DialogResult = true; };
        dialog.ShowDialog(); if (_currentView?.Issue.IssueId == candidate.IssueId) RenderSourceInput();
    }
    private string? Choose(string title, string message, IEnumerable<string> choices)
    {
        string? selected = null;
        var panel = new StackPanel { Margin = new Thickness(16) };
        var dialog = new Window { Owner = this, Title = title, Width = 650, Height = 450, Content = new ScrollViewer { Content = panel }, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        foreach (var choice in choices) Add(choice, "", (_, _) => { selected = choice; dialog.DialogResult = true; }, panel);
        dialog.ShowDialog(); return selected;
    }
    private async Task FindFilesAsync()
    {
        if (_currentView is null) return; var id = _currentView.Issue.IssueId;
        try
        {
            var panel = new StackPanel { Margin = new Thickness(16) };
            var query = new TextBox(); var all = new CheckBox { Content = "Tìm toàn bộ thư mục làm việc" };
            var dialog = new Window { Owner = this, Title = "Tìm tệp", Width = 600, Height = 220, Content = panel };
            panel.Children.Add(new TextBlock { Text = "Tên tệp cần tìm" }); panel.Children.Add(query); panel.Children.Add(all);
            Add("Tìm", "", (_, _) => dialog.DialogResult = true, panel);
            if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(query.Text)) return;
            var root = SourceResolver.Root(_config.WorkspaceRoot, all.IsChecked == true ? null : ScopeBox.Text);
            var term = query.Text;
            var matches = await Task.Run(() => SourceResolver.Search(root, term));
            if (_currentView?.Issue.IssueId != id) return;
            var path = Choose("Kết quả tìm tệp", matches.Count == 0 ? "Không tìm thấy tệp trong phạm vi đã chọn." : "Chọn đúng tệp để đính kèm.", matches);
            if (path is not null) AcceptCandidate(CaptureFile(id, path));
        }
        catch (Exception ex) { ShowError("Chưa tìm được tệp", ex.Message); }
    }
    private async Task<RunSourceResolution?> ResolveSourcesBeforeRunAsync(string id)
    {
        var issue = (await _coordinator.OpenIssueAsync(id)).Issue;
        var keep = new List<string>(); var skipped = new List<string>();
        foreach (var source in _coordinator.CheckSources(issue))
        {
            var record = issue.Attachments.Single(a => a.AttachmentId == source.AttachmentId);
            var update = source.State == "CHANGED" ? "Cập nhật bản mới" : "Gỡ khỏi đầu vào mới";
            var action = Choose("Nguồn đã thay đổi", source.DisplayName + (source.State == "CHANGED" ? " đã đổi trên đĩa." : " đã mất hoặc không đọc được."), ["Giữ bản đã lưu", update]);
            if (action is null) return null;
            if (action == "Giữ bản đã lưu") keep.Add(source.AttachmentId);
            else
            {
                if (source.State == "CHANGED") AcceptCandidate(CaptureFile(id, record.OriginalPath!));
                var ids = GetSelectedAttachmentIds(id); ids.Remove(source.AttachmentId); _attachmentSelections[id] = ids;
                RenderSourceInput(); RenderDraftIndicators(); return null;
            }
        }
        foreach (var mention in IssueCoordinator.CheckMentions(issue, _config))
        {
            var choices = mention.Matches.Count == 1 ? new List<string> { "Đính kèm" } : mention.Matches.ToList();
            choices.Add("Chọn tệp khác"); choices.Add("Vẫn chạy không kèm tệp");
            var action = Choose("Tệp được nhắc chưa nằm trong đầu vào", mention.Mention + (mention.Matches.Count == 0 ? " — không tìm thấy trong phạm vi đã chọn." : " — cần chọn nguồn."), choices);
            if (action is null) return null;
            if (action == "Vẫn chạy không kèm tệp") skipped.Add(mention.Mention);
            else
            {
                if (action == "Chọn tệp khác") PickFiles();
                else AcceptCandidate(CaptureFile(id, action == "Đính kèm" ? mention.Matches[0] : action));
                return null; // User reviews/saves the candidate before another Run.
            }
        }
        return new(issue.CurrentRevisionId, keep, skipped);
    }
}
