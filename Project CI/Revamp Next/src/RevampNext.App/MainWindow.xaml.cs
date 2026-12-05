using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RevampNext.Core;

namespace RevampNext.App;

public partial class MainWindow : Window
{
    private readonly IssueCoordinator _coordinator;
    private AppConfig _config;
    private HydratedIssueView? _currentView;
    private string? _inspectedHistoricalResultId;
    private bool _suppressSelectionEvents;
    private int _selectionVersion;
    private ReasonerResult? _displayedResult;
    private readonly Dictionary<string, Task<CallExecutionReport>> _pending = new();
    private readonly Dictionary<string, (string? CallId, string Title, string Detail)> _errors = new();
    private sealed record EditorDraft(string Title, string Problem, string Context, List<string> Refs,
        string Correction, string Decision);
    private readonly Dictionary<string, EditorDraft> _drafts = new();

    public MainWindow(IssueCoordinator coordinator, string dataRoot)
    {
        InitializeComponent();
        _coordinator = coordinator;
        _config = _coordinator.LoadConfig();

        DataRootText.Text = $"Thư mục dữ liệu cục bộ:\n{dataRoot}";
        ApplyWorkAreaSizing();
        InitializeSections();
        InitializeHostSurface();
        AttachDraftIndicators();
        RefreshCredentialStatusUi();
        RefreshIssuesList();
        RenderInteractionState();
    }

    private sealed record IssueListItemVm(
        string IssueId,
        string Title,
        string CurrentRevisionId,
        string StatusLabel,
        string ResultStateLabel);

    private sealed record ClaimVm(
        string ClaimText,
        ClaimClassification Classification,
        string ClassificationSource,
        string BasisLabel,
        string BasisDetail);

    private sealed record DecisionVm(
        string DecisionId,
        string KindLabel,
        string TargetLabel,
        string AuthorityScope,
        string? Note);

    private sealed record RevisionVm(
        string RevisionId,
        string Reason,
        string TimestampLabel);

    private sealed record CallVm(string SummaryLine);

    private sealed record ResultListVm(string ResultId, string SummaryLine);

    private void RefreshCredentialStatusUi()
    {
        var status = _coordinator.GetCredentialStatus(_config);
        ModelSummaryText.Text = $"Model cho lần gọi tiếp: {_config.ProviderId} / {_config.ConfiguredModelId}";
        RailModelText.Text = ModelSummaryText.Text;
        CredReadableText.Text = status.IsReadableFromStore
            ? "Credential: đọc được từ Windows Credential Manager (chưa xác nhận cho lần gọi tiếp)"
            : "Credential: không đọc được từ Windows Credential Manager";
        CredReadableText.Text += status.LastCallStatus switch
        {
            CredentialLastCallStatus.Accepted => "\nLần gọi gần nhất: provider chấp nhận",
            CredentialLastCallStatus.Rejected => "\nLần gọi gần nhất: provider từ chối",
            CredentialLastCallStatus.Error => "\nLần gọi gần nhất: lỗi",
            _ => "\nChưa thử gọi provider"
        };
    }

    private SettingsWindow? _settingsWindow;
    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _settingsWindow ??= new SettingsWindow(_coordinator, _config, () =>
        {
            _config = _coordinator.LoadConfig();
            RefreshCredentialStatusUi();
        });
        _settingsWindow.Owner = this;
        _settingsWindow.ShowDialog();
    }

    private void RefreshIssuesList(string? selectIssueId = null)
    {
        var issues = _coordinator.ListIssues();
        var items = issues.Select(i => new IssueListItemVm(
            i.IssueId,
            i.Title,
            i.CurrentRevisionId,
            i.Status == IssueStatus.Open ? "Đang mở" : "Đã đóng",
            i.HasCurrentResult
                ? "Có kết quả hiện hành"
                : i.HasHistoricalResult
                    ? "Chỉ có kết quả cũ"
                    : "Chưa có kết quả")).ToList();

        _suppressSelectionEvents = true;
        try
        {
            IssuesListBox.ItemsSource = items;
            var targetId = selectIssueId ?? _currentView?.Issue.IssueId;
            if (!string.IsNullOrWhiteSpace(targetId))
            {
                var match = items.FirstOrDefault(x => x.IssueId == targetId);
                IssuesListBox.SelectedItem = match;
            }
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    private async void NewIssueButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RememberDraft();
            var issue = await _coordinator.CreateIssueAsync($"Vấn đề mới ({DateTime.Now:HH:mm:ss})", "", "");
            await OpenAndRenderIssueAsync(issue.IssueId, true);
            RefreshIssuesList();
        }
        catch (Exception ex) { ShowError("Chưa tạo được vấn đề", ex.Message); }
    }

    private async void IssuesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents || IssuesListBox.SelectedItem is not IssueListItemVm selected) return;
        RememberDraft();
        try { await OpenAndRenderIssueAsync(selected.IssueId, true); }
        catch (Exception ex) { ShowError("Không mở được vấn đề", ex.Message); }
    }

    private async Task<bool> CommitFromUiAsync(Func<Task<HydratedIssueView>> save, string issueId,
        bool reloadEditors = false, Action? afterSave = null)
    {
        try
        {
            var committed = await save();
            if (_currentView?.Issue.IssueId == issueId)
            {
                _currentView = committed;
                afterSave?.Invoke();
                _inspectedHistoricalResultId = null;
                RenderCurrentView(reloadEditors);
            }
            RefreshIssuesList();
            return true;
        }
        catch (Exception ex)
        {
            SetIssueError(issueId, null, "Chưa lưu thay đổi", ex.Message);
            return false;
        }
    }

    private async void ToggleIssueStatusButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView is null) return;
        var id = _currentView.Issue.IssueId;
        var next = _currentView.Issue.Status == IssueStatus.Open ? IssueStatus.Closed : IssueStatus.Open;
        await CommitFromUiAsync(() => _coordinator.SetIssueStatusAsync(id, next), id);
    }

    private async Task<bool> SaveRevisionAsync()
    {
        if (_currentView is null) return false;
        var id = _currentView.Issue.IssueId;
        var title = IssueTitleBox.Text;
        var problem = ProblemBox.Text;
        var context = ContextBox.Text;
        var refs = GetSelectedReferenceKeysFromUi();
        var draft = GetSourceDraft(id);
        var candidates = draft.Candidates.ToList();
        var ids = GetSelectedAttachmentIds(id);
        var scope = ScopeBox.Text;
        var saved = await CommitFromUiAsync(() => _coordinator.SaveInputAsync(id, title, problem, context, refs, ids, candidates, scope), id, true);
        if (saved)
        {
            foreach (var c in candidates) draft.Remove(c.Record.AttachmentId);
            if (_attachmentSelections.TryGetValue(id, out var selected) && selected.SequenceEqual(ids)) _attachmentSelections.Remove(id);
            if (_currentView?.Issue.IssueId == id) { RenderSourceInput(); RenderDraftIndicators(); }
        }
        return saved;
    }

    private async void SaveRevisionButton_Click(object sender, RoutedEventArgs e) => await SaveRevisionAsync();

    private async void SubmitReasonerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView is null) return;
        var issueId = _currentView.Issue.IssueId;
        if (_pending.ContainsKey(issueId)) return;
        if (HasUnsavedEditorChanges(_currentView.Issue) && !await SaveRevisionAsync()) return;
        if (_currentView?.Issue.IssueId != issueId) return;
        DismissError();
        RunSourceResolution? resolution;
        try { resolution = await ResolveSourcesBeforeRunAsync(issueId); }
        catch (Exception ex) { ShowError("Chưa thể chạy", ex.Message); return; }
        if (resolution is null || _currentView?.Issue.IssueId != issueId) return;
        var task = _coordinator.SubmitReasonerCallAsync(issueId, _config, sourceResolution: resolution);
        _pending[issueId] = task;
        RenderInteractionState();
        string? callId = _coordinator.GetActiveCallId(issueId);
        try
        {
            var report = await task;
            callId = report.CallRecord.CallId;
            RefreshCredentialStatusUi();
            if (_currentView?.Issue.IssueId == issueId) await OpenAndRenderIssueAsync(issueId);
            RefreshIssuesList();
            if (report.CallRecord.Status is CallStatus.Failed or CallStatus.TimedOut or CallStatus.Cancelled)
                SetIssueError(issueId, callId, $"Lỗi gọi Revamp ({report.CallRecord.ErrorCode})",
                    report.CallRecord.ErrorMessage ?? "Không hoàn tất yêu cầu.");
            else if (report.WasStale)
                SetIssueError(issueId, callId, "Kết quả đã lưu vào lịch sử",
                    $"Kết quả {callId} thuộc {report.CallRecord.InputRevisionId}, chưa phản ánh bản đầu vào mới.");
        }
        catch (Exception ex) { SetIssueError(issueId, callId, "Lỗi ứng dụng / Revamp", ex.Message); }
        finally
        {
            if (_pending.TryGetValue(issueId, out var owner) && ReferenceEquals(owner, task)) _pending.Remove(issueId);
            RenderInteractionState();
        }
    }

    private void CancelCallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView is null) return;
        var id = _currentView.Issue.IssueId;
        var callId = _coordinator.GetActiveCallId(id);
        if (callId is not null) _coordinator.CancelActiveCall(id, callId);
        RenderInteractionState();
    }

    private async void AddCorrectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView is null) return;
        var id = _currentView.Issue.IssueId;
        var text = CorrectionInputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text)) { ShowError("Thiếu nội dung chỉnh sửa", "Hãy nhập correction trước khi ghi."); return; }
        await CommitFromUiAsync(() => _coordinator.AddCorrectionAsync(id, text), id,
            afterSave: () => { if (CorrectionInputBox.Text.Trim() == text) CorrectionInputBox.Clear(); });
    }

    private void AcceptConclusionButton_Click(object sender, RoutedEventArgs e) =>
        BeginDecision(UserDecisionKind.AcceptConclusion);
    private void RejectConclusionButton_Click(object sender, RoutedEventArgs e) =>
        BeginDecision(UserDecisionKind.RejectConclusion);
    private void ContinueInvestigationButton_Click(object sender, RoutedEventArgs e) =>
        BeginDecision(UserDecisionKind.ContinueInvestigation);

    private async Task RecordDecisionFromUiAsync(UserDecisionKind kind)
    {
        if (_currentView is null) return;
        var id = _currentView.Issue.IssueId;
        var note = DecisionNoteBox.Text;
        var target = _decisionTarget;
        if (target is null || target.IssueId != id || target.Kind != kind) return;
        var resultId = target.ResultId;
        var revisionId = target.RevisionId;
        await CommitFromUiAsync(() => _coordinator.RecordDecisionAsync(id, kind, note, resultId, revisionId), id,
            afterSave: () => { if (DecisionNoteBox.Text == note) DecisionNoteBox.Clear(); CancelDecisionSelection(); });
    }

    private void ResultsHistoryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents)
        {
            return;
        }

        if (ResultsHistoryListBox.SelectedItem is ResultListVm vm)
        {
            _inspectedHistoricalResultId = vm.ResultId;
            RenderWorkProductSection();
            SelectSection("Overview");
        }
    }

    private void BackToLatestResultButton_Click(object sender, RoutedEventArgs e)
    {
        _inspectedHistoricalResultId = null;
        _suppressSelectionEvents = true;
        ResultsHistoryListBox.SelectedItem = null;
        _suppressSelectionEvents = false;
        RenderWorkProductSection();
        SelectSection("Overview");
    }

    private void DismissErrorButton_Click(object sender, RoutedEventArgs e) => DismissError();

    private async Task OpenAndRenderIssueAsync(string issueId, bool switching = false)
    {
        var version = switching ? ++_selectionVersion : _selectionVersion;
        var view = await _coordinator.OpenIssueAsync(issueId);
        if (version != _selectionVersion || (!switching && _currentView?.Issue.IssueId != issueId)) return;
        if (switching) { RememberDraft(); RememberHostDraft(); CancelDecisionSelection(); SelectSection("Overview"); }
        _currentView = view;
        if (switching) { _inspectedHistoricalResultId = null; CorrectionInputBox.Clear(); DecisionNoteBox.Clear(); }
        RenderCurrentView(switching);
        if (switching && _drafts.TryGetValue(issueId, out var draft)) RestoreDraft(draft);
        if (switching) RestoreHostDraft(issueId);
        RenderInteractionState();
    }

    private EditorDraft CaptureDraft() => new(IssueTitleBox.Text, ProblemBox.Text, ContextBox.Text,
        GetSelectedReferenceKeysFromUi(), CorrectionInputBox.Text, DecisionNoteBox.Text);
    private void RememberDraft()
    {
        if (_currentView is not null) {
            _drafts[_currentView.Issue.IssueId] = CaptureDraft();
            _scopeDrafts[_currentView.Issue.IssueId] = ScopeBox.Text;
        }
    }
    private void RestoreDraft(EditorDraft d)
    {
        IssueTitleBox.Text = d.Title; ProblemBox.Text = d.Problem; ContextBox.Text = d.Context;
        RefHistoryCheck.IsChecked = d.Refs.Contains("history");
        RefArchitectureCheck.IsChecked = d.Refs.Contains("architecture");
        RefVerificationCheck.IsChecked = d.Refs.Contains("verification");
        RefHandoffCheck.IsChecked = d.Refs.Contains("handoff");
        CorrectionInputBox.Text = d.Correction; DecisionNoteBox.Text = d.Decision;
    }

    private void RenderCurrentView(bool reloadEditors = false)
    {
        if (_currentView is null)
        {
            NoIssuePlaceholder.Visibility = Visibility.Visible;
            IssueDocumentPanel.Visibility = Visibility.Collapsed;
            return;
        }

        NoIssuePlaceholder.Visibility = Visibility.Collapsed;
        IssueDocumentPanel.Visibility = Visibility.Visible;

        var issue = _currentView.Issue;
        var draft = reloadEditors ? null : CaptureDraft();
        IssueTitleBox.Text = issue.Title;
        RevisionBadgeText.Text = $"Bản đầu vào hiện tại: {issue.CurrentRevisionId}";

        var statusLabel = issue.Status == IssueStatus.Open ? "Đang mở" : "Đã đóng";
        IssueMetaText.Text = $"ID: {issue.IssueId}  |  Trạng thái: {statusLabel}  |  Cập nhật: {issue.LastModifiedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
        if (issue.DataWasSanitized) IssueMetaText.Text += " | Dữ liệu đã được lọc secret trước khi lưu";
        ToggleIssueStatusButton.Header = issue.Status == IssueStatus.Open ? "Đóng vấn đề" : "Mở lại vấn đề";

        ProblemBox.Text = issue.ProblemStatement;
        ContextBox.Text = issue.SuppliedContext;

        RefHistoryCheck.IsChecked = issue.SelectedReferenceKeys.Contains("history");
        RefArchitectureCheck.IsChecked = issue.SelectedReferenceKeys.Contains("architecture");
        RefVerificationCheck.IsChecked = issue.SelectedReferenceKeys.Contains("verification");
        RefHandoffCheck.IsChecked = issue.SelectedReferenceKeys.Contains("handoff");

        if (draft is not null) RestoreDraft(draft);
        RenderInteractionState();

        // Explicit Revision Mismatch warning per Contract §13.1
        if (issue.CurrentResultId is null)
        {
            RevisionMismatchBanner.Visibility = Visibility.Visible;
            if (_currentView.LatestValidResult is not null)
            {
                RevisionMismatchText.Text =
                    $"Bản đầu vào hiện tại là {issue.CurrentRevisionId} (chưa có kết quả phân tích riêng). " +
                    $"Kết quả hợp lệ gần nhất thuộc { _currentView.LatestValidResult.InputRevisionId } — CHƯA phản ánh các chỉnh sửa hoặc quyết định mới.";
            }
            else
            {
                RevisionMismatchText.Text =
                    $"Bản đầu vào hiện tại là {issue.CurrentRevisionId}. Chưa có kết quả phân tích hợp lệ nào được tạo.";
            }
        }
        else
        {
            RevisionMismatchBanner.Visibility = Visibility.Collapsed;
        }

        RenderWorkProductSection();
        RenderCorrectionsAndDecisions(issue);
        RenderHistoryAndTechnicalDetails();
        RenderHostState();
        RenderSourceInput();
    }

    private void RenderWorkProductSection()
    {
        if (_currentView is null)
        {
            return;
        }

        var issue = _currentView.Issue;
        _displayedResult = null;
        RenderCurrentStateRail();
        AcceptConclusionButton.IsEnabled = RejectConclusionButton.IsEnabled = false;
        ReasonerResult? displayed = null;
        var inspectingExplicitHistorical = false;

        if (!string.IsNullOrWhiteSpace(_inspectedHistoricalResultId))
        {
            displayed = _currentView.ResultRecords.FirstOrDefault(r => r.ResultId == _inspectedHistoricalResultId);
            inspectingExplicitHistorical = displayed is not null;
        }

        displayed ??= GetCurrentResultForActiveRevision() ?? _currentView.LatestValidResult;

        if (displayed is null)
        {
            ResultProvenanceBorder.Visibility = Visibility.Visible;
            ResultProvenanceBorder.Background = Brushes.WhiteSmoke;
            ResultRevisionStateText.Foreground = Brushes.DimGray;
            ResultRevisionStateText.Text = "Chưa có kết quả phân tích hợp lệ cho vấn đề này.";
            RenderEmptySemanticPages();
            RenderTechnicalDetails();
            RenderDecisionTarget();
            BackToLatestResultButton.Visibility = Visibility.Collapsed;
            return;
        }

        ResultProvenanceBorder.Visibility = Visibility.Visible;
        BackToLatestResultButton.Visibility = inspectingExplicitHistorical ? Visibility.Visible : Visibility.Collapsed;
        BackToLatestResultButton.Content = GetCurrentResultForActiveRevision() is not null
            ? "Quay về kết quả hiện hành" : "Quay về phân tích vấn đề";

        var isCurrentForActiveRevision = string.Equals(issue.CurrentResultId, displayed.ResultId, StringComparison.Ordinal)
            && string.Equals(displayed.InputRevisionId, issue.CurrentRevisionId, StringComparison.Ordinal);

        if (inspectingExplicitHistorical || !isCurrentForActiveRevision)
        {
            ResultRevisionStateText.Text = $"ĐANG XEM KẾT QUẢ LỊCH SỬ ({displayed.ResultId}) — thuộc bản đầu vào {displayed.InputRevisionId} (hiện tại là {issue.CurrentRevisionId})";
            ResultRevisionStateText.Foreground = Brushes.SaddleBrown;
            ResultProvenanceBorder.Background = new SolidColorBrush(Color.FromRgb(255, 250, 235));
        }
        else if (isCurrentForActiveRevision)
        {
            ResultRevisionStateText.Text = $"HIỆN HÀNH — khớp bản đầu vào {displayed.InputRevisionId} ({displayed.ResultId})";
            ResultRevisionStateText.Foreground = Brushes.DarkGreen;
            ResultProvenanceBorder.Background = new SolidColorBrush(Color.FromRgb(236, 253, 243));
        }


        var reportedModel = string.IsNullOrWhiteSpace(displayed.ProviderReportedModelId)
            ? "(provider không xác nhận riêng)"
            : displayed.ProviderReportedModelId;
        var usageLabel = displayed.Usage is null
            ? "không có usage"
            : $"in={displayed.Usage.InputTokens?.ToString() ?? "?"}, out={displayed.Usage.OutputTokens?.ToString() ?? "?"}, total={displayed.Usage.TotalTokens?.ToString() ?? "?"}";

        ResultModelProvenanceText.Text =
            $"Kết quả đang xem: {displayed.ResultId} | Call: {displayed.CallId} | Revision: {displayed.InputRevisionId}\nProvider: {displayed.ProviderId}  |  Model cấu hình: {displayed.ConfiguredModelId}  |  Model provider trả về: {reportedModel}  |  Usage: {usageLabel}";

        _displayedResult = displayed;
        AcceptConclusionButton.IsEnabled = RejectConclusionButton.IsEnabled = isCurrentForActiveRevision && !inspectingExplicitHistorical;
        AcceptConclusionButton.ToolTip = RejectConclusionButton.ToolTip = AcceptConclusionButton.IsEnabled
            ? $"Quyết định cho {displayed.InputRevisionId} / {displayed.ResultId}"
            : "Kết quả lịch sử: chấp nhận/từ chối bị vô hiệu hóa. Hãy tạo kết quả cho bản đầu vào hiện tại.";
        if (displayed.DataWasSanitized || displayed.WorkProduct.DataWasSanitized)
            ResultModelProvenanceText.Text += " | Nội dung đã được lọc secret";
        var wp = displayed.WorkProduct;
        ConclusionValueText.Text = ConclusionLabel(wp.CurrentConclusion);
        ConclusionExplanationText.Text = wp.ConclusionExplanation;
        UnderstandingText.Text = EmptyText(wp.CurrentUnderstanding);
        DiagnosisText.Text = EmptyText(wp.Diagnosis);

        if (wp.MaterialClaims.Count == 0)
        {
            EmptyClaimsText.Visibility = Visibility.Visible;
            ClaimsItemsControl.ItemsSource = null;
        }
        else
        {
            EmptyClaimsText.Visibility = Visibility.Collapsed;
            ClaimsItemsControl.ItemsSource = wp.MaterialClaims.Select(c => new ClaimVm(
                c.ClaimText,
                c.Classification,
                c.ClassificationSource,
                c.BasisStatus == BasisStatus.SUPPLIED_SOURCE ? "SUPPLIED_SOURCE — Nguồn đã cung cấp" : "UNAVAILABLE_FOR_CHECK — Không có nguồn để kiểm tra",
                string.IsNullOrWhiteSpace(c.BasisReference) ? string.Empty : $" ({c.BasisReference})"
            )).ToList();
        }

        if (wp.Unknowns.Count == 0)
        {
            EmptyUnknownsText.Visibility = Visibility.Visible;
            UnknownsItemsControl.ItemsSource = null;
        }
        else
        {
            EmptyUnknownsText.Visibility = Visibility.Collapsed;
            UnknownsItemsControl.ItemsSource = wp.Unknowns;
        }

        LocalCorrectionOutputText.Text = string.IsNullOrWhiteSpace(wp.LocalCorrection) ? "(Không có / không bắt buộc)" : wp.LocalCorrection;
        ProposalOutputText.Text = string.IsNullOrWhiteSpace(wp.Proposal) ? "Chưa có đề xuất trong kết quả đang xem. Điều này không có nghĩa là NO_DESIGN_NEEDED." : wp.Proposal;
        EvidenceNeededOutputText.Text = string.IsNullOrWhiteSpace(wp.EvidenceNeededNext) ? "(Không có / không bắt buộc)" : wp.EvidenceNeededNext;
        OverviewText.Text = "";
        RenderDecisionTarget();
        RenderTechnicalDetails();
        RenderInteractionState();
    }

    private void RenderCorrectionsAndDecisions(Issue issue)
    {
        if (issue.Corrections.Count == 0)
        {
            EmptyCorrectionsText.Visibility = Visibility.Visible;
            CorrectionsItemsControl.ItemsSource = null;
        }
        else
        {
            EmptyCorrectionsText.Visibility = Visibility.Collapsed;
            CorrectionsItemsControl.ItemsSource = issue.Corrections;
        }

        if (issue.Decisions.Count == 0)
        {
            EmptyDecisionsText.Visibility = Visibility.Visible;
            DecisionsItemsControl.ItemsSource = null;
        }
        else
        {
            EmptyDecisionsText.Visibility = Visibility.Collapsed;
            DecisionsItemsControl.ItemsSource = issue.Decisions.Select(d => new DecisionVm(
                d.DecisionId,
                d.Kind switch
                {
                    UserDecisionKind.AcceptConclusion => "Chấp nhận kết luận",
                    UserDecisionKind.RejectConclusion => "Từ chối kết luận",
                    UserDecisionKind.ContinueInvestigation => "Tiếp tục điều tra",
                    UserDecisionKind.ProvideCorrection => "Cung cấp chỉnh sửa",
                    _ => d.Kind.ToString()
                },
                d.TargetResultId is null ? d.TargetRevisionId : $"{d.TargetRevisionId} / {d.TargetResultId}",
                d.AuthorityScope,
                d.Note)).ToList();
        }
    }

    private void RenderHistoryAndTechnicalDetails()
    {
        if (_currentView is null)
        {
            return;
        }

        var issue = _currentView.Issue;
        RevisionsHistoryList.ItemsSource = issue.Revisions.Select(r => new RevisionVm(
            r.RevisionId,
            r.Reason,
            r.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"))).ToList();

        CallsHistoryList.ItemsSource = issue.Calls.Select(c => new CallVm(
            $"{c.CallId} | {c.InputRevisionId} | {c.Status} | {c.ProviderId}/{c.ProviderReportedModelId ?? c.ConfiguredModelId} | err={c.ErrorCode ?? "-"} | tokens={c.Usage?.TotalTokens?.ToString() ?? "-"}"
        )).ToList();

        _suppressSelectionEvents = true;
        try
        {
            ResultsHistoryListBox.SelectedItem = null;
            ResultsHistoryListBox.ItemsSource = issue.Results.Select(r => new ResultListVm(
                r.ResultId,
                $"{r.ResultId} | {r.InputRevisionId} | {r.CurrentConclusion} | stale={r.InputRevisionId != issue.CurrentRevisionId || r.ResultId != issue.CurrentResultId} | {r.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}"
            )).ToList();
        }
        finally
        {
            _suppressSelectionEvents = false;
        }

        RenderTechnicalDetails();
    }
    private void RenderTechnicalDetails()
    {
        if (_currentView is null) return;
        var sb = new StringBuilder();
        var latestResult = GetViewedResult();
        var latestCall = latestResult is null ? null : _currentView.CallRecords.SingleOrDefault(c => c.CallId == latestResult.CallId);
        SourcesText.Text = latestCall is null ? "Hiện không có dữ liệu kỹ thuật cho lần phân tích này."
            : "Các nguồn đã được gửi cùng request này.\n" + (latestCall.EffectiveInput.IncludedAttachments is null ? "Lần phân tích cũ chưa có danh sách tệp."
                : string.Join("\n", latestCall.EffectiveInput.IncludedAttachments.Select(a => $"{a.DisplayName} | {a.AttachmentId} | {a.SnapshotSha256}")));

        if (latestCall is null) { TechnicalDetailsBox.Text = "Hiện không có dữ liệu kỹ thuật cho lần phân tích này."; return; }
        if (latestCall is not null)
        {
            var prov = latestCall.EffectiveInput.PackageProvenance;
            sb.AppendLine($"Call đang xem: {latestCall.CallId} (Rev={latestCall.InputRevisionId}, Status={latestCall.Status}, Capture={latestCall.CaptureState})");
            sb.AppendLine($"Semantic Package: {prov.PackageVersion} @ {prov.PackageRevision}");
            sb.AppendLine($"Core Sent: {prov.CoreSent.CanonicalPath} (sha256={prov.CoreSent.Sha256}, bytes={prov.CoreSent.ByteSize})");
            sb.AppendLine($"Conditional Refs Sent ({prov.ConditionalReferencesSent.Count}): {(prov.ConditionalReferencesSent.Count == 0 ? "none" : string.Join(", ", prov.ConditionalReferencesSent.Select(r => r.Key)))}");
            sb.AppendLine($"Packaged Refs NOT Sent ({prov.PackagedReferencesNotSent.Count}): {string.Join(", ", prov.PackagedReferencesNotSent)}");
            sb.AppendLine($"Effective input: instructions={latestCall.EffectiveInput.InstructionsText.Length} chars; request body={latestCall.EffectiveInput.RequestBodyJson.Length} chars; sanitized={latestCall.EffectiveInput.DataWasSanitized}; timeout={latestCall.EffectiveInput.TimeoutSeconds}s");
            sb.AppendLine($"Request Summary (Sanitized): {latestCall.SanitizedRequestSummary}");
            var usage = latestCall.Usage;
            sb.AppendLine($"Token provider: input={usage?.InputTokens?.ToString() ?? "?"}; cached input={usage?.CachedInputTokens?.ToString() ?? "?"}; không cached (suy ra)={usage?.NonCachedInputTokens?.ToString() ?? "?"}; output={usage?.OutputTokens?.ToString() ?? "?"}; total={usage?.TotalTokens?.ToString() ?? "?"}");
            var previousCall = _currentView.CallRecords.TakeWhile(c => c.CallId != latestCall.CallId).LastOrDefault();
            var comparison = previousCall is null ? null
                : ContextAttribution.Compare(previousCall.EffectiveInput, latestCall.EffectiveInput);
            sb.AppendLine($"Đo context trước khi lưu/lọc bí mật: ký tự UTF-16, byte UTF-8, SHA-256; không phải số token từng phần. So sánh: {(comparison is null ? "chưa có số đo call trước" : previousCall!.CallId)}");
            if (latestCall.EffectiveInput.ContextSegments is null)
                sb.AppendLine("Call cũ chưa có số đo context.");
            else foreach (var segment in latestCall.EffectiveInput.ContextSegments)
                sb.AppendLine($"{segment.Key}: present={segment.Present}; chars={segment.CharacterCount}; bytes={segment.Utf8ByteCount}; sha256={segment.Sha256}; {comparison?.FirstOrDefault(c => c.Key == segment.Key)?.State ?? "—"}");
            sb.AppendLine();
        }

        if (latestResult is not null)
        {
            sb.AppendLine($"Result đang xem: {latestResult.ResultId} (Capture={latestResult.CaptureState})");
            sb.AppendLine($"Response Summary (Sanitized): {latestResult.SanitizedResponseSummary}");
        }

        TechnicalDetailsBox.Text = sb.Length == 0 ? "Hiện không có dữ liệu kỹ thuật cho lần phân tích này." : sb.ToString();
    }

    private List<string> GetSelectedReferenceKeysFromUi()
    {
        var keys = new List<string>();
        if (RefHistoryCheck.IsChecked == true) keys.Add("history");
        if (RefArchitectureCheck.IsChecked == true) keys.Add("architecture");
        if (RefVerificationCheck.IsChecked == true) keys.Add("verification");
        if (RefHandoffCheck.IsChecked == true) keys.Add("handoff");
        return keys;
    }

    private bool HasUnsavedEditorChanges(Issue issue)
    {
        var currentTitle = IssueTitleBox.Text.Trim();
        var currentRefs = GetSelectedReferenceKeysFromUi();
        return SourceInputChanged(issue) || !string.Equals(issue.Title, currentTitle, StringComparison.Ordinal)
            || !string.Equals(issue.ProblemStatement, ProblemBox.Text, StringComparison.Ordinal)
            || !string.Equals(issue.SuppliedContext, ContextBox.Text, StringComparison.Ordinal)
            || !issue.SelectedReferenceKeys.SequenceEqual(currentRefs, StringComparer.Ordinal);
    }

    private void RenderInteractionState()
    {
        RenderDraftIndicators();
        var id = _currentView?.Issue.IssueId;
        var callId = id is null ? null : _coordinator.GetActiveCallId(id);
        var pending = id is not null && (_pending.ContainsKey(id) || callId is not null);
        PendingCallBanner.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        PendingCallText.Text = pending ? $"Issue {id} | Call {callId ?? "đang chuẩn bị"} | Đang chờ Revamp" : "";
        CancelCallButton.IsEnabled = callId is not null;
        SubmitReasonerButton.IsEnabled = id is not null && !pending;
        if (_errors.TryGetValue(id ?? "config", out var error))
        {
            ErrorTitleText.Text = error.Title;
            ErrorDetailText.Text = $"Issue: {id ?? "cấu hình"} | Call: {error.CallId ?? "không áp dụng"}\n{error.Detail}";
            ErrorBanner.Visibility = Visibility.Visible;
        }
        else ErrorBanner.Visibility = Visibility.Collapsed;
    }
    private void SetIssueError(string id, string? callId, string title, string detail)
    {
        _errors[id] = (callId, title, SecretSanitizer.Sanitize(detail).SanitizedText);
        RenderInteractionState();
    }
    private void ShowError(string title, string detail) =>
        SetIssueError(_currentView?.Issue.IssueId ?? "config", null, title, detail);
    private void DismissError()
    {
        _errors.Remove(_currentView?.Issue.IssueId ?? "config");
        RenderInteractionState();
    }
}
