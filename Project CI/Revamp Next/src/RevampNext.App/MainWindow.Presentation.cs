using System.Windows;
using System.Windows.Controls;
using RevampNext.Core;

namespace RevampNext.App;

public partial class MainWindow
{
    private readonly Dictionary<string, FrameworkElement> _sections = new();
    private string _selectedSection = "Overview";
    private sealed record DecisionTarget(string IssueId, string RevisionId, string? ResultId, UserDecisionKind Kind);
    private DecisionTarget? _decisionTarget;

    private void InitializeSections()
    {
        foreach (var page in IssueDocumentPanel.Children.OfType<FrameworkElement>())
            _sections.Add(page.Name[..^4], page);
        OverviewText.Visibility = Visibility.Collapsed;
        foreach (var key in new[] { "Conclusion", "Diagnosis", "Understanding", "Unknowns", "LocalCorrection", "Proposal", "EvidenceNeeded", "Claims", "Decisions" })
        {
            var section = _sections[key]; IssueDocumentPanel.Children.Remove(section);
            OverviewPage.Children.Add(section); section.Visibility = Visibility.Visible; _sections.Remove(key);
        }
        var technical = _sections["Technical"]; IssueDocumentPanel.Children.Remove(technical);
        technical.Visibility = Visibility.Visible;
        OverviewPage.Children.Add(new Expander { Header = "Chi tiết kỹ thuật", Content = technical, Margin = new Thickness(0, 18, 0, 0) });
        _sections.Remove("Technical");
        var corrections = _sections["Corrections"]; IssueDocumentPanel.Children.Remove(corrections);
        ProblemPage.Children.Add(corrections); corrections.Visibility = Visibility.Visible; _sections.Remove("Corrections");
        MoveControl(ConclusionExplanationText, DiagnosisPage);
        OverviewPage.Children.Insert(OverviewPage.Children.IndexOf(LocalCorrectionPage),
            new TextBlock { Text = "Bước tiếp theo", FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 12) });
        InitializeSourceInput();
        SelectSection("Overview");
    }

    private void SelectSection(string key)
    {
        if (!_sections.ContainsKey(key)) key = "Overview";
        _selectedSection = key;
        foreach (var section in _sections) section.Value.Visibility = section.Key == key ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in SectionNavigation.Items.OfType<ListBoxItem>())
            if (item.Tag as string == key) { SectionNavigation.SelectedItem = item; break; }
        IssueDocumentPanel.MaxWidth = key is "Technical" or "History" ? double.PositiveInfinity : 850;
        PageScrollViewer.ScrollToTop();
    }

    private void SectionNavigation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionNavigation.SelectedItem is ListBoxItem { Tag: string key } && key != _selectedSection) SelectSection(key);
    }
    private void NavigateButton_Click(object sender, RoutedEventArgs e) => SelectSection((string)((Button)sender).Tag);

    private ReasonerResult? GetCurrentResultForActiveRevision()
    {
        var view = _currentView;
        return view?.CurrentResult is { } result && result.ResultId == view.Issue.CurrentResultId
            && result.InputRevisionId == view.Issue.CurrentRevisionId ? result : null;
    }
    private ReasonerResult? GetViewedResult() => _displayedResult;

    private void RenderCurrentStateRail()
    {
        if (_currentView is null) return;
        var issue = _currentView.Issue;
        var result = GetCurrentResultForActiveRevision();
        RailTitleText.Text = issue.Title;
        CurrentResultStateText.Text = result is null ? "Bản đầu vào hiện tại chưa có kết quả khớp." : "Có kết quả hiện hành khớp bản đầu vào.";
        CurrentConclusionText.Text = result is null ? "Chưa có kết luận cho bản đầu vào hiện tại" : $"Kết luận hiện hành: {ConclusionLabel(result.WorkProduct.CurrentConclusion)}";
        CurrentUnknownsText.Text = result is null ? "" : $"Điểm chưa rõ hiện hành: {result.WorkProduct.Unknowns.Count}";
        HistoricalRailText.Text = _inspectedHistoricalResultId is not null || (result is null && _currentView.LatestValidResult is not null)
            ? "Phần giữa đang xem kết quả lịch sử; thanh này vẫn là trạng thái hiện tại." : "";
        HistoricalRailText.Visibility = string.IsNullOrEmpty(HistoricalRailText.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AttachDraftIndicators()
    {
        foreach (var box in new[] { IssueTitleBox, ProblemBox, ContextBox, CorrectionInputBox, DecisionNoteBox })
            box.TextChanged += (_, _) => RenderDraftIndicators();
        foreach (var check in new[] { RefHistoryCheck, RefArchitectureCheck, RefVerificationCheck, RefHandoffCheck })
        {
            check.Checked += (_, _) => RenderDraftIndicators();
            check.Unchecked += (_, _) => RenderDraftIndicators();
        }
    }
    private void RenderDraftIndicators()
    {
        var dirty = _currentView is not null && HasUnsavedEditorChanges(_currentView.Issue);
        InputDraftText.Text = dirty ? "Đầu vào có thay đổi chưa tạo bản đầu vào. Chạy Revamp sẽ lưu đầu vào trước." : "";
        InputDraftText.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        SaveRevisionButton.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        InteractionDraftText.Text = !string.IsNullOrEmpty(CorrectionInputBox.Text) || !string.IsNullOrEmpty(DecisionNoteBox.Text)
            ? "Có chỉnh sửa / ghi chú quyết định chưa ghi. Chạy Revamp không tự ghi hoặc gửi các bản nháp này." : "";
        InteractionDraftText.Visibility = string.IsNullOrEmpty(InteractionDraftText.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string ConclusionLabel(ConclusionType type) => type switch {
        ConclusionType.NO_DESIGN_NEEDED => "Không cần thiết kế mới", ConclusionType.LOCAL_CORRECTION => "Nên sửa cục bộ",
        ConclusionType.UNKNOWN => "Chưa đủ căn cứ", ConclusionType.PROPOSAL => "Có phương án đề xuất", _ => type.ToString() };
    private static string EmptyText(string? text) => string.IsNullOrWhiteSpace(text) ? "Chưa có nội dung trong kết quả đang xem." : text;
    private static string Preview(string text) => text.Length > 450 ? text[..450] + "…" : EmptyText(text);
    private static string Presence(string? text) => string.IsNullOrWhiteSpace(text) ? "Chưa có" : "Có";
    private void RenderEmptySemanticPages()
    {
        foreach (var text in new[] { OverviewText, UnderstandingText, DiagnosisText, ConclusionValueText,
            ConclusionExplanationText, LocalCorrectionOutputText, ProposalOutputText, EvidenceNeededOutputText })
            text.Text = "Chưa có kết quả phân tích hợp lệ cho vấn đề này.";
        ClaimsItemsControl.ItemsSource = UnknownsItemsControl.ItemsSource = null;
        EmptyClaimsText.Visibility = EmptyUnknownsText.Visibility = Visibility.Visible;
        ResultModelProvenanceText.Text = "Chưa có dữ liệu nguồn của lần phân tích.";
    }

    private void RenderDecisionTarget()
    {
        var result = GetViewedResult();
        DecisionTargetText.Text = $"Mục tiêu khi chọn quyết định: revision {result?.InputRevisionId ?? _currentView?.Issue.CurrentRevisionId}\nKết quả: {result?.ResultId ?? "chưa có"}\n{UserDecision.SemanticOnlyAuthorityScope}";
        // A pending selection remains pinned even if the displayed result changes.
        RefreshDecisionEligibility();
    }
    private void BeginDecision(UserDecisionKind kind)
    {
        if (_currentView is null) return;
        var result = GetViewedResult();
        if (kind is UserDecisionKind.AcceptConclusion or UserDecisionKind.RejectConclusion
            && (result is null || result.ResultId != GetCurrentResultForActiveRevision()?.ResultId || _inspectedHistoricalResultId is not null)) return;
        _decisionTarget = new(_currentView.Issue.IssueId, result?.InputRevisionId ?? _currentView.Issue.CurrentRevisionId, result?.ResultId, kind);
        var label = kind switch { UserDecisionKind.AcceptConclusion => "Chấp nhận kết luận", UserDecisionKind.RejectConclusion => "Từ chối kết luận", _ => "Tiếp tục điều tra" };
        PinnedDecisionText.Text = $"{label}\nRevision đích: {_decisionTarget.RevisionId}\nKết quả đích: {_decisionTarget.ResultId ?? "chưa có"}\n{UserDecision.SemanticOnlyAuthorityScope}";
        DecisionConfirmationPanel.Visibility = Visibility.Visible;
        RefreshDecisionEligibility();
    }
    private bool CanConfirmDecision() => _decisionTarget is { } target && target.IssueId == _currentView?.Issue.IssueId
        && (target.Kind == UserDecisionKind.ContinueInvestigation
            || (_inspectedHistoricalResultId is null && target.ResultId == GetCurrentResultForActiveRevision()?.ResultId
                && target.ResultId == GetViewedResult()?.ResultId && target.RevisionId == _currentView.Issue.CurrentRevisionId));
    private void RefreshDecisionEligibility()
    {
        ConfirmDecisionButton.IsEnabled = CanConfirmDecision();
        DecisionTargetStatusText.Text = _decisionTarget is not null && !CanConfirmDecision()
            ? "Mục tiêu đã chọn không còn là kết quả hiện hành đang xem. Hãy hủy chọn rồi chọn lại quyết định cho mục tiêu phù hợp." : "";
    }
    private async void ConfirmDecisionButton_Click(object sender, RoutedEventArgs e)
    {
        if (CanConfirmDecision() && _decisionTarget is { } target) await RecordDecisionFromUiAsync(target.Kind);
    }
    private void CancelDecisionButton_Click(object sender, RoutedEventArgs e) => CancelDecisionSelection();
    private void CancelDecisionSelection()
    {
        _decisionTarget = null;
        DecisionConfirmationPanel.Visibility = Visibility.Collapsed;
        RefreshDecisionEligibility();
    }

    private void ApplyWorkAreaSizing()
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Min(1600, area.Width);
        Height = Math.Min(900, area.Height);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;
        MinWidth = Math.Min(900, area.Width);
        MinHeight = Math.Min(600, area.Height);
        SizeChanged += (_, _) =>
        {
            var width = Math.Max(0, ActualWidth - 32);
            LeftColumn.Width = new GridLength(Math.Min(280, width * .23));
            RightColumn.Width = new GridLength(Math.Min(370, width * .29));
        };
    }
}
