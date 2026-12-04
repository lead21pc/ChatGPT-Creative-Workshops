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
        LoadConfigIntoUi();
        RefreshCredentialStatusUi();
        RefreshIssuesList();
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

    private void LoadConfigIntoUi()
    {
        ProviderIdText.Text = _config.ProviderId;
        ModelIdBox.Text = _config.ConfiguredModelId;
        CredentialTargetBox.Text = _config.CredentialTargetName;
        EffectiveConfigText.Text = $"Chờ: {_config.TimeoutSeconds}s | Giới hạn output: {_config.MaxOutputTokens} token | Ngữ cảnh: {_config.MaxContextChars} ký tự";
    }

    private void RefreshCredentialStatusUi()
    {
        var status = _coordinator.GetCredentialStatus(_config);
        CredConfiguredText.Text = status.IsReferenceConfigured
            ? $"Target đã cấu hình: Có ({status.TargetName})"
            : "Target đã cấu hình: Chưa";
        CredConfiguredText.Foreground = status.IsReferenceConfigured ? Brushes.DarkGreen : Brushes.DarkRed;

        CredReadableText.Text = status.IsReadableFromStore
            ? "Đọc từ Windows Credential Manager: Có"
            : "Đọc từ Windows Credential Manager: Chưa tìm thấy";
        CredReadableText.Foreground = status.IsReadableFromStore ? Brushes.DarkGreen : Brushes.DarkOrange;

        CredLastCallText.Text = status.LastCallStatus switch
        {
            CredentialLastCallStatus.Accepted => "Lần gọi gần nhất: Provider chấp nhận",
            CredentialLastCallStatus.Rejected => "Lần gọi gần nhất: Provider từ chối (401/403)",
            CredentialLastCallStatus.Error => $"Lần gọi gần nhất: Lỗi ({status.LastCallDetail})",
            _ => "Lần gọi gần nhất: Chưa thử"
        };
    }

    private void SaveConfigButton_Click(object sender, RoutedEventArgs e)
    {
        var model = ModelIdBox.Text.Trim();
        var target = CredentialTargetBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(target))
        {
            ShowError("Cấu hình không hợp lệ", "Model ID và Credential Target không được để trống.");
            return;
        }

        try
        {
            var candidate = new AppConfig
            {
                ProviderId = _config.ProviderId, ConfiguredModelId = model, CredentialTargetName = target,
                MaxContextChars = _config.MaxContextChars, MaxOutputTokens = _config.MaxOutputTokens,
                TimeoutSeconds = _config.TimeoutSeconds
            };
            _coordinator.SaveConfig(candidate);
            _config = _coordinator.LoadConfig();
            LoadConfigIntoUi();
            RefreshCredentialStatusUi();
        }
        catch (Exception ex) { ShowError("Chưa lưu cấu hình", ex.Message); }
    }

    private void RecheckCredButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshCredentialStatusUi();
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
            var issue = await _coordinator.CreateIssueAsync($"Issue mới ({DateTime.Now:HH:mm:ss})", "", "");
            await OpenAndRenderIssueAsync(issue.IssueId, true);
            RefreshIssuesList();
        }
        catch (Exception ex) { ShowError("Chưa tạo được issue", ex.Message); }
    }

    private async void IssuesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents || IssuesListBox.SelectedItem is not IssueListItemVm selected) return;
        RememberDraft();
        try { await OpenAndRenderIssueAsync(selected.IssueId, true); }
        catch (Exception ex) { ShowError("Không mở được issue", ex.Message); }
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
        return await CommitFromUiAsync(() => _coordinator.UpdateProblemAndContextAsync(id, title, problem, context, refs), id, true);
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
        var task = _coordinator.SubmitReasonerCallAsync(issueId, _config);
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
                SetIssueError(issueId, callId, $"Lỗi gọi Reasoner ({report.CallRecord.ErrorCode})",
                    report.CallRecord.ErrorMessage ?? "Không hoàn tất yêu cầu.");
            else if (report.WasStale)
                SetIssueError(issueId, callId, "Kết quả đã lưu vào lịch sử",
                    $"Kết quả {callId} thuộc {report.CallRecord.InputRevisionId}, chưa phản ánh revision mới.");
        }
        catch (Exception ex) { SetIssueError(issueId, callId, "Lỗi ứng dụng / Reasoner", ex.Message); }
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

    private async void AcceptConclusionButton_Click(object sender, RoutedEventArgs e) =>
        await RecordDecisionFromUiAsync(UserDecisionKind.AcceptConclusion);
    private async void RejectConclusionButton_Click(object sender, RoutedEventArgs e) =>
        await RecordDecisionFromUiAsync(UserDecisionKind.RejectConclusion);
    private async void ContinueInvestigationButton_Click(object sender, RoutedEventArgs e) =>
        await RecordDecisionFromUiAsync(UserDecisionKind.ContinueInvestigation);

    private async Task RecordDecisionFromUiAsync(UserDecisionKind kind)
    {
        if (_currentView is null) return;
        var id = _currentView.Issue.IssueId;
        var note = DecisionNoteBox.Text;
        var resultId = _displayedResult?.ResultId;
        var revisionId = _displayedResult?.InputRevisionId ?? _currentView.Issue.CurrentRevisionId;
        await CommitFromUiAsync(() => _coordinator.RecordDecisionAsync(id, kind, note, resultId, revisionId), id,
            afterSave: () => { if (DecisionNoteBox.Text == note) DecisionNoteBox.Clear(); });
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
        }
    }

    private void BackToLatestResultButton_Click(object sender, RoutedEventArgs e)
    {
        _inspectedHistoricalResultId = null;
        _suppressSelectionEvents = true;
        ResultsHistoryListBox.SelectedItem = null;
        _suppressSelectionEvents = false;
        RenderWorkProductSection();
    }

    private void DismissErrorButton_Click(object sender, RoutedEventArgs e) => DismissError();

    private async Task OpenAndRenderIssueAsync(string issueId, bool switching = false)
    {
        var version = switching ? ++_selectionVersion : _selectionVersion;
        var view = await _coordinator.OpenIssueAsync(issueId);
        if (version != _selectionVersion || (!switching && _currentView?.Issue.IssueId != issueId)) return;
        _currentView = view;
        if (switching) { _inspectedHistoricalResultId = null; CorrectionInputBox.Clear(); DecisionNoteBox.Clear(); }
        RenderCurrentView(switching);
        if (switching && _drafts.TryGetValue(issueId, out var draft)) RestoreDraft(draft);
    }

    private EditorDraft CaptureDraft() => new(IssueTitleBox.Text, ProblemBox.Text, ContextBox.Text,
        GetSelectedReferenceKeysFromUi(), CorrectionInputBox.Text, DecisionNoteBox.Text);
    private void RememberDraft()
    {
        if (_currentView is not null) _drafts[_currentView.Issue.IssueId] = CaptureDraft();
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
        RevisionBadgeText.Text = $"Revision hiện tại: {issue.CurrentRevisionId}";

        var statusLabel = issue.Status == IssueStatus.Open ? "Đang mở" : "Đã đóng";
        IssueMetaText.Text = $"ID: {issue.IssueId}  |  Trạng thái: {statusLabel}  |  Cập nhật: {issue.LastModifiedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
        if (issue.DataWasSanitized) IssueMetaText.Text += " | Dữ liệu đã được lọc secret trước khi lưu";
        ToggleIssueStatusButton.Content = issue.Status == IssueStatus.Open ? "Đóng Issue" : "Mở lại Issue";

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
                    $"Revision hiện tại là {issue.CurrentRevisionId} (chưa có kết quả Reasoner riêng). " +
                    $"Kết quả hợp lệ gần nhất bên dưới thuộc { _currentView.LatestValidResult.InputRevisionId } — CHƯA phản ánh các chỉnh sửa hoặc quyết định mới.";
            }
            else
            {
                RevisionMismatchText.Text =
                    $"Revision hiện tại là {issue.CurrentRevisionId}. Chưa có kết quả Reasoner hợp lệ nào được tạo.";
            }
        }
        else
        {
            RevisionMismatchBanner.Visibility = Visibility.Collapsed;
        }

        RenderWorkProductSection();
        RenderCorrectionsAndDecisions(issue);
        RenderHistoryAndTechnicalDetails();
    }

    private void RenderWorkProductSection()
    {
        if (_currentView is null)
        {
            return;
        }

        var issue = _currentView.Issue;
        _displayedResult = null;
        AcceptConclusionButton.IsEnabled = RejectConclusionButton.IsEnabled = false;
        ReasonerResult? displayed = null;
        var inspectingExplicitHistorical = false;

        if (!string.IsNullOrWhiteSpace(_inspectedHistoricalResultId))
        {
            displayed = _currentView.ResultRecords.FirstOrDefault(r => r.ResultId == _inspectedHistoricalResultId);
            inspectingExplicitHistorical = displayed is not null;
        }

        displayed ??= _currentView.CurrentResult ?? _currentView.LatestValidResult;

        if (displayed is null)
        {
            NoResultText.Visibility = Visibility.Visible;
            WorkProductPanel.Visibility = Visibility.Collapsed;
            BackToLatestResultButton.Visibility = Visibility.Collapsed;
            return;
        }

        NoResultText.Visibility = Visibility.Collapsed;
        WorkProductPanel.Visibility = Visibility.Visible;
        BackToLatestResultButton.Visibility = inspectingExplicitHistorical ? Visibility.Visible : Visibility.Collapsed;

        var isCurrentForActiveRevision = string.Equals(issue.CurrentResultId, displayed.ResultId, StringComparison.Ordinal)
            && string.Equals(displayed.InputRevisionId, issue.CurrentRevisionId, StringComparison.Ordinal);

        if (inspectingExplicitHistorical)
        {
            ResultRevisionStateText.Text = $"ĐANG XEM KẾT QUẢ LỊCH SỬ ({displayed.ResultId}) — thuộc Revision {displayed.InputRevisionId} (hiện tại là {issue.CurrentRevisionId})";
            ResultRevisionStateText.Foreground = Brushes.SaddleBrown;
            ResultProvenanceBorder.Background = new SolidColorBrush(Color.FromRgb(255, 250, 235));
        }
        else if (isCurrentForActiveRevision)
        {
            ResultRevisionStateText.Text = $"HIỆN HÀNH — khớp Revision {displayed.InputRevisionId} ({displayed.ResultId})";
            ResultRevisionStateText.Foreground = Brushes.DarkGreen;
            ResultProvenanceBorder.Background = new SolidColorBrush(Color.FromRgb(236, 253, 243));
        }
        else
        {
            ResultRevisionStateText.Text = $"LỊCH SỬ MỚI NHẤT (KHÔNG PHẢI HIỆN HÀNH) — thuộc {displayed.InputRevisionId}, chưa phản ánh {issue.CurrentRevisionId}";
            ResultRevisionStateText.Foreground = new SolidColorBrush(Color.FromRgb(147, 55, 13));
            ResultProvenanceBorder.Background = new SolidColorBrush(Color.FromRgb(255, 250, 235));
        }

        var reportedModel = string.IsNullOrWhiteSpace(displayed.ProviderReportedModelId)
            ? "(provider không xác nhận riêng)"
            : displayed.ProviderReportedModelId;
        var usageLabel = displayed.Usage is null
            ? "không có usage"
            : $"in={displayed.Usage.InputTokens?.ToString() ?? "?"}, out={displayed.Usage.OutputTokens?.ToString() ?? "?"}, total={displayed.Usage.TotalTokens?.ToString() ?? "?"}";

        ResultModelProvenanceText.Text =
            $"Provider: {displayed.ProviderId}  |  Model cấu hình: {displayed.ConfiguredModelId}  |  Model provider trả về: {reportedModel}  |  Usage: {usageLabel}";

        _displayedResult = displayed;
        AcceptConclusionButton.IsEnabled = RejectConclusionButton.IsEnabled = isCurrentForActiveRevision;
        AcceptConclusionButton.ToolTip = RejectConclusionButton.ToolTip = isCurrentForActiveRevision
            ? $"Quyết định cho {displayed.InputRevisionId} / {displayed.ResultId}"
            : "Kết quả lịch sử: chấp nhận/từ chối bị vô hiệu hóa. Hãy tạo kết quả cho revision hiện tại.";
        if (displayed.DataWasSanitized || displayed.WorkProduct.DataWasSanitized)
            ResultModelProvenanceText.Text += " | Nội dung đã được lọc secret";
        var wp = displayed.WorkProduct;
        ConclusionValueText.Text = wp.CurrentConclusion.ToString();
        ConclusionExplanationText.Text = wp.ConclusionExplanation;
        UnderstandingText.Text = wp.CurrentUnderstanding;
        DiagnosisText.Text = wp.Diagnosis;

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
                c.BasisStatus == BasisStatus.SUPPLIED_SOURCE ? "Nguồn đã cung cấp" : "Không có nguồn để kiểm tra",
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
        ProposalOutputText.Text = string.IsNullOrWhiteSpace(wp.Proposal) ? "(Không có / không bắt buộc)" : wp.Proposal;
        EvidenceNeededOutputText.Text = string.IsNullOrWhiteSpace(wp.EvidenceNeededNext) ? "(Không có / không bắt buộc)" : wp.EvidenceNeededNext;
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
            ResultsHistoryListBox.ItemsSource = issue.Results.Select(r => new ResultListVm(
                r.ResultId,
                $"{r.ResultId} | {r.InputRevisionId} | {r.CurrentConclusion} | stale={r.InputRevisionId != issue.CurrentRevisionId || r.ResultId != issue.CurrentResultId} | {r.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}"
            )).ToList();
        }
        finally
        {
            _suppressSelectionEvents = false;
        }

        var sb = new StringBuilder();
        var latestCall = _currentView.CallRecords.LastOrDefault();
        var latestResult = _currentView.ResultRecords.LastOrDefault();

        if (latestCall is not null)
        {
            var prov = latestCall.EffectiveInput.PackageProvenance;
            sb.AppendLine($"Latest Call: {latestCall.CallId} (Rev={latestCall.InputRevisionId}, Status={latestCall.Status}, Capture={latestCall.CaptureState})");
            sb.AppendLine($"Semantic Package: {prov.PackageVersion} @ {prov.PackageRevision}");
            sb.AppendLine($"Core Sent: {prov.CoreSent.CanonicalPath} (sha256={prov.CoreSent.Sha256}, bytes={prov.CoreSent.ByteSize})");
            sb.AppendLine($"Conditional Refs Sent ({prov.ConditionalReferencesSent.Count}): {(prov.ConditionalReferencesSent.Count == 0 ? "none" : string.Join(", ", prov.ConditionalReferencesSent.Select(r => r.Key)))}");
            sb.AppendLine($"Packaged Refs NOT Sent ({prov.PackagedReferencesNotSent.Count}): {string.Join(", ", prov.PackagedReferencesNotSent)}");
            sb.AppendLine($"Effective input: instructions={latestCall.EffectiveInput.InstructionsText.Length} chars; request body={latestCall.EffectiveInput.RequestBodyJson.Length} chars; sanitized={latestCall.EffectiveInput.DataWasSanitized}; timeout={latestCall.EffectiveInput.TimeoutSeconds}s");
            sb.AppendLine($"Request Summary (Sanitized): {latestCall.SanitizedRequestSummary}");
            sb.AppendLine();
        }

        if (latestResult is not null)
        {
            sb.AppendLine($"Latest Result: {latestResult.ResultId} (Capture={latestResult.CaptureState})");
            sb.AppendLine($"Response Summary (Sanitized): {latestResult.SanitizedResponseSummary}");
        }

        TechnicalDetailsBox.Text = sb.Length == 0 ? "(Chưa có dữ liệu gọi Reasoner)" : sb.ToString();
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
        return !string.Equals(issue.Title, currentTitle, StringComparison.Ordinal)
            || !string.Equals(issue.ProblemStatement, ProblemBox.Text, StringComparison.Ordinal)
            || !string.Equals(issue.SuppliedContext, ContextBox.Text, StringComparison.Ordinal)
            || !issue.SelectedReferenceKeys.SequenceEqual(currentRefs, StringComparer.Ordinal);
    }

    private void RenderInteractionState()
    {
        var id = _currentView?.Issue.IssueId;
        var callId = id is null ? null : _coordinator.GetActiveCallId(id);
        var pending = id is not null && (_pending.ContainsKey(id) || callId is not null);
        PendingCallBanner.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        PendingCallText.Text = pending ? $"Issue {id} | Call {callId ?? "đang chuẩn bị"} | Đang chờ Reasoner" : "";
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
