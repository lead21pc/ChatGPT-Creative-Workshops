using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RevampNext.Core;

namespace RevampNext.App;

public partial class MainWindow
{
    private readonly Dictionary<string, TextBox> _hostFields = new();
    private readonly Dictionary<string, (Dictionary<string, string> Fields, HostPacketRecord? Prepared, string Evidence)> _hostDrafts = new();
    private HostPacketRecord? _hostPrepared;
    private HostPacketRecord? _hostConfirmation;
    private bool _restoringHost;
    private int _hostEditVersion;
    private readonly ComboBox _hostPackets = new() { DisplayMemberPath = "PacketId", MinWidth = 200 };
    private readonly ComboBox _hostResponses = new() { DisplayMemberPath = "ResponseId", MinWidth = 200 };
    private readonly TextBox _hostPreview = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 160, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox _hostResponseText = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox _hostEvidence = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 65, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _hostStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly Button _hostConfirm = new() { Content = "Xác nhận plan và cấp quyền cho đúng phạm vi này", Visibility = Visibility.Collapsed };

    private T HostName<T>(T control, string name) where T : FrameworkElement
    {
        control.Name = name; RegisterName(name, control); return control;
    }
    private void InitializeHostSurface()
    {
        HostName(_hostPreview, "HostPacketPreview"); HostName(_hostResponseText, "HostResponseText");
        HostName(_hostEvidence, "HostEvidenceBox"); HostName(_hostPackets, "HostPacketsList");
        HostName(_hostResponses, "HostResponsesList"); HostName(_hostStatus, "HostStatusText");
        HostName(_hostConfirm, "ConfirmHostAuthorityButton");
        HostPage.Children.Add(new TextBlock { Text = "Trao đổi với Host bên ngoài", FontSize = 24, FontWeight = FontWeights.SemiBold });
        HostPage.Children.Add(new TextBlock { Text = "Ứng dụng chỉ lưu/xuất/nhập tệp Markdown. Host tự kiểm target và quyền thực tế. Chấp nhận kết luận không cấp quyền thực thi.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 12) });
        var editor = new StackPanel();
        void Field(Panel parent, string key, string label, string initial = "", bool multiline = true)
        {
            parent.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 3) });
            var box = HostName(new TextBox { Text = initial, AcceptsReturn = multiline, TextWrapping = TextWrapping.Wrap,
                MinHeight = multiline ? 55 : 30, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, "Host" + key + "Box");
            _hostFields[key] = box; parent.Children.Add(box);
            box.TextChanged += (_, _) => {
                if (_restoringHost) return;
                _hostEditVersion++;
                _hostPrepared = _hostConfirmation = null; _hostConfirm.Visibility = Visibility.Collapsed;
                _hostStatus.Text = "Bản nháp đã đổi — chưa được cấp quyền. Hãy chuẩn bị và xem lại snapshot.";
            };
        }
        var useResult = new Button { Content = "Dùng nội dung kết quả đang xem làm điểm bắt đầu" };
        useResult.Click += (_, _) => {
            if (_displayedResult is not { } result) return;
            _hostFields["SourceResultId"].Text = result.ResultId;
            _hostFields["Plan"].Text = result.WorkProduct.Proposal ?? result.WorkProduct.LocalCorrection ?? result.WorkProduct.ConclusionExplanation;
        };
        editor.Children.Add(useResult);
        Field(editor, "SourceResultId", "Result nguồn (audit có thể để trống; triển khai cần đúng result đã được chấp nhận)", multiline: false);
        Field(editor, "Target", "Target / vị trí"); Field(editor, "Scope", "Phạm vi inspect hoặc thực thi");
        Field(editor, "Baseline", "Baseline đã lưu/khai báo (audit có thể chưa biết; Host phải kiểm lại)");
        Field(editor, "Plan", "Nội dung audit / toàn bộ final plan đã chốt");
        Field(editor, "BasisAndUnknowns", "Căn cứ / giả định / điểm chưa rõ được chọn cho Host");
        Field(editor, "AcceptanceCriteria", "Tiêu chí / câu hỏi nghiệm thu");
        Field(editor, "VerificationRequirements", "Yêu cầu kiểm chứng");
        Field(editor, "Constraints", "Ràng buộc / điều kiện dừng và challenge");
        Field(editor, "ReturnRequirements", "Bằng chứng cần trả, phần chưa kiểm và artifact tham chiếu");
        var authority = new StackPanel();
        Field(authority, "AuditResponseId", "Audit ResponseId đã dùng", multiline: false);
        Field(authority, "ChallengeDisposition", "Cách Revamp/người dùng đã xử lý challenge; phần thay đổi đã được audit đủ");
        Field(authority, "AllowedOperations", "Thao tác được phép trong plan và phạm vi");
        Field(authority, "ForbiddenOperations", "Thao tác bị cấm / ngoài phạm vi");
        foreach (var (key, label) in new[] { ("SourceEditPermission", "Quyền sửa nguồn"), ("TestPermission", "Quyền chạy kiểm tra"),
            ("StagePermission", "Quyền stage"), ("CommitPermission", "Quyền commit"), ("PushPermission", "Quyền push: đích/ref/phạm vi"), ("DeployPermission", "Quyền deploy: đích/phạm vi") })
            Field(authority, key, label + " — ghi phạm vi cụ thể nếu cấp", "NOT AUTHORIZED", false);
        editor.Children.Add(new Expander { Header = "Chỉ dùng cho triển khai: audit, phạm vi quyền", Content = authority });
        HostPage.Children.Add(new Expander { Header = "Soạn bản nháp (chưa có quyền thực thi)", Content = editor, IsExpanded = true });
        var actions = new WrapPanel();
        void Button(string name, string label, RoutedEventHandler handler)
        {
            var button = HostName(new Button { Content = label }, name); button.Click += handler; actions.Children.Add(button);
        }
        Button("PrepareHostAuditButton", "Chuẩn bị gói kiểm tra", async (_, _) => await PrepareHostFromUiAsync(HostPacketType.AUDIT));
        Button("PrepareHostImplementationButton", "Chuẩn bị gói triển khai", async (_, _) => await PrepareHostFromUiAsync(HostPacketType.IMPLEMENTATION));
        Button("SaveHostDraftButton", "Lưu gói kiểm tra / bản nháp triển khai", async (_, _) => await SaveHostFromUiAsync(false));
        Button("ReviewHostAuthorityButton", "Xem lại snapshot trước khi cấp quyền", (_, _) => BeginHostAuthorityConfirmation());
        HostPage.Children.Add(actions); HostPage.Children.Add(_hostStatus); HostPage.Children.Add(_hostPreview);
        _hostConfirm.Click += async (_, _) => await SaveHostFromUiAsync(true);
        HostPage.Children.Add(_hostConfirm);
        HostPage.Children.Add(new TextBlock { Text = "Packet đã lưu — chọn để đọc hoặc xuất", Margin = new Thickness(0, 15, 0, 5) });
        HostPage.Children.Add(_hostPackets);
        _hostPackets.SelectionChanged += (_, _) => {
            _hostConfirmation = null; _hostConfirm.Visibility = Visibility.Collapsed;
            if (_hostPackets.SelectedItem is HostPacketRecord p) {
                _hostPreview.Text = HostPacketFormat.Render(p); ShowHostPacketState(p);
            }
        };
        var files = new WrapPanel();
        var export = HostName(new Button { Content = "Lưu packet đã chọn ra Markdown" }, "ExportHostPacketButton");
        export.Click += async (_, _) => await ExportHostFromUiAsync(); files.Children.Add(export);
        var import = HostName(new Button { Content = "Nhập phản hồi từ tệp Markdown" }, "ImportHostResponseButton");
        import.Click += async (_, _) => await ImportHostFromUiAsync(); files.Children.Add(import); HostPage.Children.Add(files);
        HostPage.Children.Add(new TextBlock { Text = "Phản hồi Host — báo cáo bên ngoài, chưa phải nghiệm thu Revamp", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 5) });
        HostPage.Children.Add(_hostResponses); HostPage.Children.Add(_hostResponseText);
        _hostResponses.SelectionChanged += (_, _) => {
            _hostConfirmation = null; _hostConfirm.Visibility = Visibility.Collapsed;
            if (_hostResponses.SelectedItem is HostResponseRecord r) {
                _hostResponseText.Text = r.Markdown;
                var packet = _currentView?.Issue.HostPackets.FirstOrDefault(p => p.PacketId == r.PacketId);
                var relation = packet is null || _currentView is null ? "chưa xác định" : HostRelationshipLabel(IssueCoordinator.HostPacketRelationship(_currentView.Issue, packet));
                _hostStatus.Text = $"HOST-REPORTED RESULT: {r.Status}; PacketId={r.PacketId}; {relation}; {HostDriftLabel(r.MaterialDrift)}; deviation={r.Deviation}; {(r.DataWasSanitized ? "đã lọc bí mật" : "artifact đã lưu")}. Tham chiếu tệp chưa được app kiểm; tệp thiếu/không truy cập được là evidence chưa có, không phải đã xác minh.";
            }
        };
        var useAudit = new Button { Content = "Dùng ResponseId đang chọn làm nguồn audit của bản nháp" };
        useAudit.Click += (_, _) => { if (_hostResponses.SelectedItem is HostResponseRecord r) _hostFields["AuditResponseId"].Text = r.ResponseId; };
        HostPage.Children.Add(useAudit);
        HostPage.Children.Add(new TextBlock { Text = "Chọn đoạn trong phản hồi rồi bấm lấy đoạn, hoặc viết nội dung bằng chứng cần cung cấp:", TextWrapping = TextWrapping.Wrap });
        var select = new Button { Content = "Lấy đoạn phản hồi đang bôi chọn" };
        select.Click += (_, _) => _hostEvidence.Text = _hostResponseText.SelectedText;
        HostPage.Children.Add(select); HostPage.Children.Add(_hostEvidence);
        var context = HostName(new Button { Content = "Chuẩn bị bản nháp ngữ cảnh từ bằng chứng" }, "PrepareHostContextButton");
        context.Click += async (_, _) => await PrepareHostContextFromUiAsync(); HostPage.Children.Add(context);
    }

    private HostPacketRecord HostFieldsSnapshot(HostPacketType type)
    {
        string F(string key) => _hostFields[key].Text.Trim();
        return new HostPacketRecord {
            PacketType = type, SourceResultId = string.IsNullOrWhiteSpace(F("SourceResultId")) ? null : F("SourceResultId"),
            Target = F("Target"), Scope = F("Scope"), Baseline = F("Baseline"), Plan = F("Plan"),
            BasisAndUnknowns = F("BasisAndUnknowns"), AcceptanceCriteria = F("AcceptanceCriteria"),
            VerificationRequirements = F("VerificationRequirements"), Constraints = F("Constraints"), ReturnRequirements = F("ReturnRequirements"),
            AuditResponseId = type == HostPacketType.IMPLEMENTATION ? F("AuditResponseId") : null,
            ChallengeDisposition = type == HostPacketType.IMPLEMENTATION ? F("ChallengeDisposition") : "",
            AllowedOperations = type == HostPacketType.IMPLEMENTATION ? F("AllowedOperations") : "",
            ForbiddenOperations = type == HostPacketType.IMPLEMENTATION ? F("ForbiddenOperations") : "",
            SourceEditPermission = type == HostPacketType.IMPLEMENTATION ? F("SourceEditPermission") : "NOT AUTHORIZED",
            TestPermission = type == HostPacketType.IMPLEMENTATION ? F("TestPermission") : "NOT AUTHORIZED",
            StagePermission = type == HostPacketType.IMPLEMENTATION ? F("StagePermission") : "NOT AUTHORIZED",
            CommitPermission = type == HostPacketType.IMPLEMENTATION ? F("CommitPermission") : "NOT AUTHORIZED",
            PushPermission = type == HostPacketType.IMPLEMENTATION ? F("PushPermission") : "NOT AUTHORIZED",
            DeployPermission = type == HostPacketType.IMPLEMENTATION ? F("DeployPermission") : "NOT AUTHORIZED" };
    }
    private async Task PrepareHostFromUiAsync(HostPacketType type)
    {
        if (_currentView is null) return;
        var id = _currentView.Issue.IssueId;
        var editVersion = _hostEditVersion;
        var selectionVersion = _selectionVersion;
        try {
            if (HasUnsavedEditorChanges(_currentView.Issue)) throw new InvalidOperationException("Hãy lưu/kiểm lại đầu vào semantic trước khi chuẩn bị packet.");
            var prepared = await _coordinator.PrepareHostPacketAsync(id, HostFieldsSnapshot(type));
            if (_currentView?.Issue.IssueId != id || editVersion != _hostEditVersion || selectionVersion != _selectionVersion) return;
            _hostPrepared = prepared; _hostConfirmation = null; _hostConfirm.Visibility = Visibility.Collapsed;
            _hostPreview.Text = HostPacketFormat.Render(prepared);
            _hostStatus.Text = "Bản nháp đã chuẩn bị — NOT AUTHORIZED. " + (prepared.DataWasSanitized ? "Nội dung đã lọc bí mật; hãy xem lại toàn bộ snapshot trước khi xác nhận." : "Chưa xuất hoặc gửi cho Host.");
        }
        catch (Exception ex) { SetIssueError(id, null, "Chưa chuẩn bị được packet", ex.Message); }
    }
    private void BeginHostAuthorityConfirmation()
    {
        if (_hostPrepared is not { PacketType: HostPacketType.IMPLEMENTATION } p || p.IssueId != _currentView?.Issue.IssueId) return;
        _hostConfirmation = p; _hostPreview.Text = HostPacketFormat.Render(p);
        _hostConfirm.Visibility = Visibility.Visible;
        _hostStatus.Text = "Xác nhận riêng: chốt final plan đang hiển thị và cấp quyền áp dụng đúng target/baseline/scope/thao tác đã ghi. Các quyền NOT AUTHORIZED vẫn không được cấp. App không chạy Host. Hãy đọc snapshot trước khi bấm xác nhận.";
    }
    private async Task SaveHostFromUiAsync(bool authorize)
    {
        var p = authorize ? _hostConfirmation : _hostPrepared;
        if (p is null || p.IssueId != _currentView?.Issue.IssueId) return;
        if (HasUnsavedEditorChanges(_currentView.Issue)) { ShowError("Đầu vào chưa lưu", "Hãy rà soát đầu vào và chuẩn bị lại packet."); return; }
        var id = p.IssueId;
        var saved = await CommitFromUiAsync(() => _coordinator.SaveHostPacketAsync(id, p, authorize), id);
        if (saved && _currentView?.Issue.IssueId == id) {
            _hostConfirmation = null; _hostConfirm.Visibility = Visibility.Collapsed;
            _hostPackets.SelectedItem = _currentView.Issue.HostPackets.Last();
            _hostStatus.Text = authorize ? "Đã lưu snapshot quyền riêng. Chưa xuất, chưa gửi và chưa thực thi Host." : "Đã lưu packet; bản nháp triển khai vẫn chưa được cấp quyền.";
        }
    }
    private async Task ExportHostFromUiAsync()
    {
        if (_currentView is null || _hostPackets.SelectedItem is not HostPacketRecord p) return;
        var id = _currentView.Issue.IssueId;
        try {
            await _coordinator.ExportHostPacketAsync(id, p.PacketId);
            if (_currentView?.Issue.IssueId != id) return;
            var dialog = new SaveFileDialog { Filter = "Markdown (*.md)|*.md", FileName = p.PacketId + ".md" };
            if (dialog.ShowDialog(this) != true) return;
            await SaveHostPacketFileAsync(id, p.PacketId, dialog.FileName);
        }
        catch (Exception ex) { SetIssueError(id, null, "Chưa xuất được packet", ex.Message); }
    }
    private async Task SaveHostPacketFileAsync(string id, string packetId, string path)
    {
        var markdown = await _coordinator.ExportHostPacketAsync(id, packetId);
        await File.WriteAllTextAsync(path, markdown, new System.Text.UTF8Encoding(false));
        if (_currentView?.Issue.IssueId == id) _hostStatus.Text = "Đã lưu tệp cục bộ: " + path + ". Chưa xác nhận Host đã nhận hoặc đang chạy.";
    }
    private async Task ImportHostFromUiAsync()
    {
        if (_currentView is null) return;
        var id = _currentView.Issue.IssueId;
        var dialog = new OpenFileDialog { Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt" };
        if (dialog.ShowDialog(this) != true) return;
        try {
            var text = await File.ReadAllTextAsync(dialog.FileName);
            if (_currentView?.Issue.IssueId == id) _hostResponseText.Text = SecretSanitizer.Sanitize(text).SanitizedText;
            await ImportHostTextForIssueAsync(id, text);
        }
        catch (Exception ex) { SetIssueError(id, null, "Chưa nhập được phản hồi Host", ex.Message); }
    }
    private async Task ImportHostTextForIssueAsync(string id, string text)
    {
        await CommitFromUiAsync(() => _coordinator.ImportHostResponseAsync(id, text), id);
    }
    private async Task PrepareHostContextFromUiAsync()
    {
        if (_currentView is null || _hostResponses.SelectedItem is not HostResponseRecord response) return;
        var id = _currentView.Issue.IssueId;
        try {
            if (HasUnsavedEditorChanges(_currentView.Issue)) throw new InvalidOperationException("Đầu vào có bản nháp; hãy lưu hoặc xử lý trước để không ghi đè.");
            var context = await _coordinator.PrepareHostEvidenceContextAsync(id, response.ResponseId, _hostEvidence.Text);
            if (_currentView?.Issue.IssueId != id) return;
            ContextBox.Text = context; SelectSection("Problem");
            _hostStatus.Text = "Chỉ chuẩn bị bản nháp; chưa lưu revision hoặc gửi Reasoner. Hãy đọc lại ngữ cảnh rồi lưu.";
        }
        catch (Exception ex) { SetIssueError(id, null, "Chưa chuẩn bị được ngữ cảnh", ex.Message); }
    }
    private void RememberHostDraft()
    {
        if (_currentView is not null) _hostDrafts[_currentView.Issue.IssueId] = (_hostFields.ToDictionary(p => p.Key, p => p.Value.Text), _hostPrepared, _hostEvidence.Text);
    }
    private void RestoreHostDraft(string id)
    {
        _restoringHost = true;
        try {
            _hostConfirmation = null; _hostConfirm.Visibility = Visibility.Collapsed;
            _hostEditVersion++;
            _hostPrepared = _hostDrafts.TryGetValue(id, out var draft) ? draft.Prepared : null;
            foreach (var pair in _hostFields) pair.Value.Text = draft.Fields?.GetValueOrDefault(pair.Key) ?? (pair.Key.EndsWith("Permission") ? "NOT AUTHORIZED" : "");
            _hostEvidence.Text = draft.Evidence ?? ""; _hostResponseText.Clear(); _hostPreview.Text = _hostPrepared is null ? "" : HostPacketFormat.Render(_hostPrepared);
            _hostStatus.Text = _hostPrepared is null ? "Chưa chuẩn bị packet; chưa có quyền thực thi." : "Bản nháp đã phục hồi; cần bước xác nhận riêng để cấp quyền.";
        }
        finally { _restoringHost = false; }
    }
    private void ShowHostPacketState(HostPacketRecord p)
    {
        if (_currentView is null) return;
        var relationship = IssueCoordinator.HostPacketRelationship(_currentView.Issue, p);
        _hostStatus.Text = $"{p.PacketId}: {(p.AuthorizedAtUtc is null ? "không có quyền thực thi" : "có snapshot quyền riêng")}; {HostRelationshipLabel(relationship)}. Baseline là dữ liệu đã lưu/khai báo; Host phải kiểm target hiện tại.";
    }
    private static string HostRelationshipLabel(string relationship) => relationship switch {
        "CURRENT_SOURCE" => "khớp nguồn semantic đã lưu",
        "DRIFT_REPORTED" => "Host báo drift material — dừng nhánh thực thi",
        "BASELINE_UNVERIFIED" => "chưa xác định drift/baseline — dừng thực thi và rà soát",
        "DEVIATION_REPORTED" => "Host báo sai lệch — cần rà soát trước thực thi",
        _ => "packet/phản hồi lịch sử — cần rà soát lại nguồn" };
    private static string HostDriftLabel(HostMaterialDriftState drift) => drift switch {
        HostMaterialDriftState.FALSE => "Host không báo drift material trong phạm vi đã kiểm",
        HostMaterialDriftState.TRUE => "Host báo drift material",
        _ => "Host chưa xác định được drift/baseline" };
    private void RenderHostState()
    {
        if (_currentView is null) return;
        var packetId = (_hostPackets.SelectedItem as HostPacketRecord)?.PacketId;
        var responseId = (_hostResponses.SelectedItem as HostResponseRecord)?.ResponseId;
        _hostPackets.ItemsSource = _currentView.Issue.HostPackets;
        _hostResponses.ItemsSource = _currentView.Issue.HostResponses;
        _hostPackets.SelectedItem = _currentView.Issue.HostPackets.FirstOrDefault(p => p.PacketId == packetId);
        _hostResponses.SelectedItem = _currentView.Issue.HostResponses.FirstOrDefault(r => r.ResponseId == responseId);
        HostRailText.Text = $"Host: {_currentView.Issue.HostPackets.Count} packet; {_currentView.Issue.HostResponses.Count} phản hồi. Báo cáo Host chưa phải nghiệm thu Revamp.";
    }
}
