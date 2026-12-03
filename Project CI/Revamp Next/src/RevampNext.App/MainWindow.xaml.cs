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

        _config.ConfiguredModelId = model;
        _config.CredentialTargetName = target;
        _coordinator.SaveConfig(_config);
        RefreshCredentialStatusUi();
    }

    private void RecheckCredButton_Click(object sender, RoutedEventArgs e)
    {
        _config.CredentialTargetName = CredentialTargetBox.Text.Trim();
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
        DismissError();
        var issue = await _coordinator.CreateIssueAsync(
            title: $"Issue mới ({DateTime.Now:HH:mm:ss})",
            problemStatement: string.Empty,
            suppliedContext: string.Empty);

        _inspectedHistoricalResultId = null;
        await OpenAndRenderIssueAsync(issue.IssueId);
        RefreshIssuesList(issue.IssueId);
    }

    private async void IssuesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionEvents)
        {
            return;
        }

        if (IssuesListBox.SelectedItem is IssueListItemVm selected)
        {
            DismissError();
            _inspectedHistoricalResultId = null;
            await OpenAndRenderIssueAsync(selected.IssueId);
        }
    }

    private async void ToggleIssueStatusButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView is null)
        {
            return;
        }

        var next = _currentView.Issue.Status == IssueStatus.Open ? IssueStatus.Closed : IssueStatus.Open;
        _currentView = await _coordinator.SetIssueStatusAsync(_currentView.Issue.IssueId, next);
        RenderCurrentView();
        RefreshIssuesList(_currentView.Issue.IssueId);
    }

    private async void SaveRevisionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView is null)
        {
            return;
        }

        DismissError();
        _inspectedHistoricalResultId = null;
        _currentView = await _coordinator.UpdateProblemAndContextAsync(
            _currentView.Issue.IssueId,
            IssueTitleBox.Text,
            ProblemBox.Text,
            ContextBox.Text,
            GetSelectedReferenceKeysFromUi());

        RenderCurrentView();
        RefreshIssuesList(_currentView.Issue.IssueId);
    }

    private async void SubmitReasonerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView is null)
        {
            return;
        }

        DismissError();
        _inspectedHistoricalResultId = null;

        // Commit any unsaved problem/context/reference edits into a new revision before invoking Reasoner,
        // so the call is strictly bound to the visible input state.
        if (HasUnsavedEditorChanges(_currentView.Issue))
        {
            _currentView = await _coordinator.UpdateProblemAndContextAsync(
                _currentView.Issue.IssueId,
                IssueTitleBox.Text,
                ProblemBox.Text,
                ContextBox.Text,
                GetSelectedReferenceKeysFromUi());
            RenderCurrentView();
            RefreshIssuesList(_currentView.Issue.IssueId);
        }

        var issueId = _currentView.Issue.IssueId;
        var activeRevisionId = _currentView.Issue.CurrentRevisionId;

        PendingCallBanner.Visibility = Visibility.Visible;
        PendingCallText.Text = $"Đang gọi Reasoner ({_config.ProviderId} / {_config.ConfiguredModelId}) cho revision {activeRevisionId}... Giao diện vẫn thao tác được bình thường.";
        SubmitReasonerButton.IsEnabled = false;

        try
        {
            var report = await _coordinator.SubmitReasonerCallAsync(issueId, _config);

            RefreshCredentialStatusUi();

            if (_currentView?.Issue.IssueId == issueId)
            {
                await OpenAndRenderIssueAsync(issueId);
            }

            RefreshIssuesList(issueId);

            if (report.CallRecord.Status is CallStatus.Failed or CallStatus.TimedOut or CallStatus.Cancelled)
            {
                ShowError(
                    $"Lỗi gọi Reasoner ({report.CallRecord.ErrorCode ?? report.CallRecord.Status.ToString()})",
                    report.CallRecord.ErrorMessage ?? "Không hoàn tất được yêu cầu.");
            }
            else if (report.WasStale)
            {
                ShowError(
                    "Kết quả thuộc revision cũ (không tự động đặt làm hiện hành)",
                    $"Kết quả từ {report.CallRecord.CallId} thuộc revision {report.CallRecord.InputRevisionId}, trong khi issue đã chuyển sang revision mới hơn. Kết quả đã được lưu vào lịch sử.");
            }
        }
        catch (ContextTooLargeException ex)
        {
            ShowError("Ngữ cảnh vượt giới hạn an toàn (CONTEXT_TOO_LARGE)", ex.Message);
        }
        catch (SemanticPackageException ex)
        {
            ShowError("Lỗi gói Semantic Package", ex.Message);
        }
        catch (ActiveCallExistsException ex)
        {
            ShowError("Đang có yêu cầu hoạt động", ex.Message);
        }
        catch (Exception ex)
        {
            var (sanitized, _) = SecretSanitizer.Sanitize(ex.Message);
            ShowError("Lỗi ứng dụng", sanitized);
        }
        finally
        {
            PendingCallBanner.Visibility = Visibility.Collapsed;
            SubmitReasonerButton.IsEnabled = _currentView is not null && !_coordinator.HasActiveCall(_currentView.Issue.IssueId);
        }
    }

    private void CancelCallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView is null)
        {
            return;
        }

        _coordinator.CancelActiveCall(_currentView.Issue.IssueId);
        PendingCallText.Text = "Đang hủy yêu cầu Reasoner... (kết quả đến muộn sẽ không được đặt làm hiện hành)";
    }

    private async void AddCorrectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentView is null)
        {
            return;
        }

        var text = CorrectionInputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowError("Thiếu nội dung chỉnh sửa", "Hãy nhập nội dung correction trước khi ghi.");
            return;
        }

        DismissError();
        _inspectedHistoricalResultId = null;
        _currentView = await _coordinator.AddCorrectionAsync(_currentView.Issue.IssueId, text);
        CorrectionInputBox.Text = string.Empty;
        RenderCurrentView();
        RefreshIssuesList(_currentView.Issue.IssueId);
    }

    private async void AcceptConclusionButton_Click(object sender, RoutedEventArgs e) =>
        await RecordDecisionFromUiAsync(UserDecisionKind.AcceptConclusion);

    private async void RejectConclusionButton_Click(object sender, RoutedEventArgs e) =>
        await RecordDecisionFromUiAsync(UserDecisionKind.RejectConclusion);

    private async void ContinueInvestigationButton_Click(object sender, RoutedEventArgs e) =>
        await RecordDecisionFromUiAsync(UserDecisionKind.ContinueInvestigation);

    private async Task RecordDecisionFromUiAsync(UserDecisionKind kind)
    {
        if (_currentView is null)
        {
            return;
        }

        DismissError();
        _inspectedHistoricalResultId = null;
        _currentView = await _coordinator.RecordDecisionAsync(_currentView.Issue.IssueId, kind, DecisionNoteBox.Text);
        DecisionNoteBox.Text = string.Empty;
        RenderCurrentView();
        RefreshIssuesList(_currentView.Issue.IssueId);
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

    private async Task OpenAndRenderIssueAsync(string issueId)
    {
        _currentView = await _coordinator.OpenIssueAsync(issueId);
        RenderCurrentView();
    }

    private void RenderCurrentView()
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
        IssueTitleBox.Text = issue.Title;
        RevisionBadgeText.Text = $"Revision hiện tại: {issue.CurrentRevisionId}";

        var statusLabel = issue.Status == IssueStatus.Open ? "Đang mở" : "Đã đóng";
        IssueMetaText.Text = $"ID: {issue.IssueId}  |  Trạng thái: {statusLabel}  |  Cập nhật: {issue.LastModifiedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
        ToggleIssueStatusButton.Content = issue.Status == IssueStatus.Open ? "Đóng Issue" : "Mở lại Issue";

        ProblemBox.Text = issue.ProblemStatement;
        ContextBox.Text = issue.SuppliedContext;

        RefHistoryCheck.IsChecked = issue.SelectedReferenceKeys.Contains("history");
        RefArchitectureCheck.IsChecked = issue.SelectedReferenceKeys.Contains("architecture");
        RefVerificationCheck.IsChecked = issue.SelectedReferenceKeys.Contains("verification");
        RefHandoffCheck.IsChecked = issue.SelectedReferenceKeys.Contains("handoff");

        SubmitReasonerButton.IsEnabled = !_coordinator.HasActiveCall(issue.IssueId);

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
                $"{r.ResultId} | {r.InputRevisionId} | {r.CurrentConclusion} | stale={r.IsStaleForCurrentRevision} | {r.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}"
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

    private void ShowError(string title, string detail)
    {
        ErrorTitleText.Text = title;
        ErrorDetailText.Text = detail;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void DismissError()
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
    }
}
