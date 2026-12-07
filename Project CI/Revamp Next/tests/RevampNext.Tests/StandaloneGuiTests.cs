using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RevampNext.App;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class StandaloneGuiTests
{
    private static T Control<T>(Window w, string name) where T : class => (T)w.FindName(name);
    private static object? Invoke(MainWindow w, string name, params object?[] args) => typeof(MainWindow)
        .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, args);
    private static Task Open(MainWindow w, string id) => (Task)Invoke(w, "OpenAndRenderIssueAsync", id, true)!;
    private static void Click(MainWindow w, string name) => Control<Button>(w, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        { if (child is T item) yield return item; foreach (var item2 in Descendants<T>(child)) yield return item2; }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task HistoricalR1KeepsOwnSourcesUsageTechnicalAndComparisonWhenR2LatestOrLatestFailed(bool latestFailed) => GuiHardeningTests.OnUi(async () =>
    {
        using var files = new StandaloneAttachmentTests(); var store = new IssueStore(Path.Combine(files.Root, "data"));
        var adapter = new StandaloneRequestTests.Adapter();
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), adapter);
        var issue = await coord.CreateIssueAsync("History", "Analyze", "");
        async Task<ReasonerResult> Result(string source, int tokens)
        {
            var c = AttachmentCapture.TextFile(issue.IssueId, files.Source(source));
            await coord.SaveInputAsync(issue.IssueId, issue.Title, "Analyze", "", [], [c.Record.AttachmentId], [c]);
            adapter.Outcome = HardeningTests.Success(source) with { Usage = new(tokens, 1, tokens + 1), SanitizedResponseSummary = "RESPONSE-" + source };
            return (await coord.SubmitReasonerCallAsync(issue.IssueId, new())).Result!;
        }
        var r1 = await Result("FIRST", 111); var r2 = await Result("SECOND", 222);
        if (latestFailed)
        {
            await coord.AddCorrectionAsync(issue.IssueId, "New revision");
            adapter.Outcome = new(AdapterOutcomeKind.TransportError, null, null, null, "LAST_FAILED", "FAIL", "", "");
            await coord.SubmitReasonerCallAsync(issue.IssueId, new());
        }
        var w = new MainWindow(coord, store.DataRoot);
        try
        {
            await Open(w, issue.IssueId);
            Control<ListBox>(w, "ResultsHistoryListBox").SelectedIndex = 0;
            Assert.Equal("FIRST", Control<TextBlock>(w, "UnderstandingText").Text);
            var details = Control<TextBox>(w, "TechnicalDetailsBox").Text;
            Assert.Contains(r1.CallId, details); Assert.DoesNotContain(r2.CallId, details);
            Assert.Contains("input=111", details); Assert.DoesNotContain("input=222", details);
            Assert.Contains("RESPONSE-FIRST", details); Assert.DoesNotContain("RESPONSE-SECOND", details); Assert.DoesNotContain("LAST_FAILED", details);
            var call = store.TryLoadCall(issue.IssueId, r1.CallId)!;
            Assert.Contains(call.EffectiveInput.IncludedAttachments![0].SnapshotSha256, Control<TextBlock>(w, "SourcesText").Text);
            Assert.DoesNotContain(store.TryLoadCall(issue.IssueId, r2.CallId)!.EffectiveInput.IncludedAttachments![0].SnapshotSha256, Control<TextBlock>(w, "SourcesText").Text);
            Assert.False(Control<MenuItem>(w, "AcceptConclusionButton").IsEnabled);
            File.Delete(Path.Combine(store.DataRoot, "issues", issue.IssueId, "calls", r1.CallId + ".json"));
            await Open(w, issue.IssueId); Control<ListBox>(w, "ResultsHistoryListBox").SelectedIndex = 0;
            Assert.Equal("Hiện không có dữ liệu kỹ thuật cho lần phân tích này.", Control<TextBox>(w, "TechnicalDetailsBox").Text);
            Assert.DoesNotContain(r2.CallId, Control<TextBox>(w, "TechnicalDetailsBox").Text);
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task ConsolidatedAnalysisShowsFullSemanticFieldsAndFourDestinationsAndInputActions() => GuiHardeningTests.OnUi(async () =>
    {
        using var files = new StandaloneAttachmentTests(); var store = new IssueStore(Path.Combine(files.Root, "data"));
        var adapter = new StandaloneRequestTests.Adapter();
        var full = new string('x', 1800) + "END";
        adapter.Outcome = HardeningTests.Success() with { WorkProduct = new() { CurrentUnderstanding = full, Diagnosis = full, ConclusionExplanation = full,
            CurrentConclusion = ConclusionType.PROPOSAL, LocalCorrection = full, Proposal = full, EvidenceNeededNext = full,
            MaterialClaims = [new() { ClaimText = full, BasisStatus = BasisStatus.UNAVAILABLE_FOR_CHECK }], Unknowns = [full] } };
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), adapter);
        var issue = await coord.CreateIssueAsync("UI", "Analyze", ""); await coord.SubmitReasonerCallAsync(issue.IssueId, new());
        var w = new MainWindow(coord, store.DataRoot);
        try
        {
            w.Show(); await Open(w, issue.IssueId); w.UpdateLayout();
            var nav = Control<ListBox>(w, "SectionNavigation");
            Assert.Equal(new[] { "Phân tích", "Đầu vào", "Lịch sử", "Bàn giao" }, nav.Items.OfType<ListBoxItem>().Select(i => (string)i.Content));
            foreach (var name in new[] { "UnderstandingText", "DiagnosisText", "ConclusionExplanationText", "LocalCorrectionOutputText", "ProposalOutputText", "EvidenceNeededOutputText" })
            { var control = Control<TextBlock>(w, name); Assert.Equal(full, control.Text); Assert.True(control.IsVisible); }
            Assert.Single(Control<ItemsControl>(w, "ClaimsItemsControl").Items); Assert.Single(Control<ItemsControl>(w, "UnknownsItemsControl").Items);
            Assert.False(Control<TextBox>(w, "TechnicalDetailsBox").IsVisible);
            Invoke(w, "SelectSection", "Problem");
            foreach (var name in new[] { "SubmitReasonerButton", "AttachFileButton", "FindFileButton" }) Assert.True(Control<Button>(w, name).IsVisible);
            Assert.Equal("Chạy Revamp", Control<Button>(w, "SubmitReasonerButton").Content);
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task DraftPinnedAcrossIssueSwitchRemoveAndSaveFailureThenSaveWithoutCredentials() => GuiHardeningTests.OnUi(async () =>
    {
        using var files = new StandaloneAttachmentTests(); var store = new IssueStore(Path.Combine(files.Root, "data"));
        var adapter = new StandaloneRequestTests.Adapter(); using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), adapter);
        var a = await coord.CreateIssueAsync("A", "Analyze", ""); var b = await coord.CreateIssueAsync("B", "Other", "");
        var w = new MainWindow(coord, store.DataRoot);
        try
        {
            await Open(w, a.IssueId); var candidate = AttachmentCapture.TextFile(a.IssueId, files.Source("draft"));
            Invoke(w, "AcceptCandidate", candidate);
            await Open(w, b.IssueId); Assert.Empty(Control<StackPanel>(w, "AttachmentList").Children);
            await Open(w, a.IssueId); Assert.Single(Control<StackPanel>(w, "AttachmentList").Children);
            store.BeforeWrite = _ => throw new IOException("SAVE_FAILED");
            Assert.False(await (Task<bool>)Invoke(w, "SaveRevisionAsync")!);
            Assert.Single(Control<StackPanel>(w, "AttachmentList").Children); Assert.Empty(store.LoadIssue(a.IssueId).Attachments);
            store.BeforeWrite = null; Assert.True(await (Task<bool>)Invoke(w, "SaveRevisionAsync")!);
            Assert.Single(store.LoadIssue(a.IssueId).Attachments); Assert.Empty(store.LoadIssue(b.IssueId).Attachments); Assert.Empty(adapter.Requests);
            var other = AttachmentCapture.TextFile(a.IssueId, files.Source("remove", "remove.md")); Invoke(w, "AcceptCandidate", other);
            var last = Control<StackPanel>(w, "AttachmentList").Children.OfType<StackPanel>().Last();
            Descendants<Button>(last).Single(button => (string)button.Content == "Gỡ tệp").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(File.Exists(store.AttachmentPath(a.IssueId, other.Record.AttachmentId)));
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task SanitizedPreviewApprovalIsExactCandidate() => GuiHardeningTests.OnUi(async () =>
    {
        using var files = new StandaloneAttachmentTests(); var store = new IssueStore(Path.Combine(files.Root, "data"));
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), new StandaloneRequestTests.Adapter());
        var issue = await coord.CreateIssueAsync("Sanitized", "Analyze", ""); var w = new MainWindow(coord, store.DataRoot);
        try
        {
            w.Show(); await Open(w, issue.IssueId); var candidate = AttachmentCapture.TextFile(issue.IssueId, files.Source("{\"token\":\"identifier\"}"));
            Invoke(w, "AcceptCandidate", candidate); Assert.False(await (Task<bool>)Invoke(w, "SaveRevisionAsync")!);
            Exception? failure = null;
            _ = w.Dispatcher.BeginInvoke(() =>
            {
                var dialog = w.OwnedWindows.Cast<Window>().Single();
                try
                {
                    Assert.Equal(candidate.Text, Descendants<TextBox>(dialog).Single().Text);
                    Descendants<Button>(dialog).Single(button => (string)button.Content == "Dùng bản đã che").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception ex) { failure = ex; dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            Invoke(w, "ReviewCandidate", candidate); if (failure is not null) throw failure;
            Assert.True(candidate.IsApproved); Assert.True(await (Task<bool>)Invoke(w, "SaveRevisionAsync")!);
            Assert.Equal(candidate.CopyBytes(), store.ReadAttachment(issue.IssueId, candidate.Record));
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task SaveCompletingAfterSwitchClearsOnlyOriginalIssueCommittedDraft() => GuiHardeningTests.OnUi(async () =>
    {
        using var files = new StandaloneAttachmentTests(); var store = new IssueStore(Path.Combine(files.Root, "data"));
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), new StandaloneRequestTests.Adapter());
        var a = await coord.CreateIssueAsync("A", "Analyze", ""); var b = await coord.CreateIssueAsync("B", "Other", "");
        var w = new MainWindow(coord, store.DataRoot);
        var gate = (SemaphoreSlim)typeof(IssueCoordinator).GetMethod("GetLock", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(coord, [a.IssueId])!;
        try
        {
            await Open(w, a.IssueId); Invoke(w, "AcceptCandidate", AttachmentCapture.TextFile(a.IssueId, files.Source("A")));
            await gate.WaitAsync();
            var saving = (Task<bool>)Invoke(w, "SaveRevisionAsync")!;
            await Open(w, b.IssueId); var bCandidate = AttachmentCapture.TextFile(b.IssueId, files.Source("B", "b.md")); Invoke(w, "AcceptCandidate", bCandidate);
            gate.Release(); Assert.True(await saving);
            Assert.Single(Control<StackPanel>(w, "AttachmentList").Children); Assert.Empty(store.LoadIssue(b.IssueId).Attachments);
            Assert.Equal(bCandidate, Assert.Single(((AttachmentDraft)Invoke(w, "GetSourceDraft", b.IssueId)!).Candidates));
            await Open(w, a.IssueId);
            Assert.Empty(((AttachmentDraft)Invoke(w, "GetSourceDraft", a.IssueId)!).Candidates);
            Assert.Single(store.LoadIssue(a.IssueId).Attachments);
        }
        finally { if (gate.CurrentCount == 0) gate.Release(); w.Close(); }
    });
    [Fact]
    public Task MissingLegacyBlobRendersMetadataHistoryAndCanBeRemovedWithoutChangingOldRevision() => GuiHardeningTests.OnUi(async () =>
    {
        using var files = new StandaloneAttachmentTests(); var store = new IssueStore(Path.Combine(files.Root, "data"));
        var adapter = new StandaloneRequestTests.Adapter();
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), adapter);
        var issue = await coord.CreateIssueAsync("Legacy", "Analyze", "");
        var call = (await coord.SubmitReasonerCallAsync(issue.IssueId, new())).CallRecord;
        var image = TextOnlyCleanupTests.SeedLegacyImage(store, store.LoadIssue(issue.IssueId));
        call.EffectiveInput.IncludedAttachments = [new(image.AttachmentId, image.DisplayName, image.SourceKind,
            image.MediaType, image.ByteSize, image.SourceSha256, image.SnapshotSha256, false, "Image", 2)];
        store.SaveCall(issue.IssueId, call);
        var w = new MainWindow(coord, store.DataRoot);
        try
        {
            await Open(w, issue.IssueId);
            var list = Control<StackPanel>(w, "AttachmentList"); Assert.Single(list.Children);
            Assert.Empty(Descendants<Image>(list));
            var metadata = string.Join(" ", Descendants<TextBlock>(list).Select(t => t.Text));
            Assert.Contains("old.png", metadata); Assert.Contains("image/png", metadata);
            Assert.Contains("không được hỗ trợ", metadata); Assert.DoesNotContain("Không đọc được", metadata);
            Assert.Contains(image.SnapshotSha256, Control<TextBlock>(w, "SourcesText").Text);
            Control<TextBox>(w, "ProblemBox").Text = "Edited while selected";
            Assert.True(await (Task<bool>)Invoke(w, "SaveRevisionAsync")!);
            Assert.Equal(new[] { image.AttachmentId }, store.LoadIssue(issue.IssueId).Revisions.Last().ActiveAttachmentIds);
            Click(w, "SubmitReasonerButton");
            await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Contains("chỉ nhận nguồn dạng văn bản", Control<TextBlock>(w, "ErrorDetailText").Text);
            Assert.Single(adapter.Requests); // Only the seeded historical call.
            Descendants<Button>(list).Single(b => (string)b.Content == "Gỡ tệp").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(await (Task<bool>)Invoke(w, "SaveRevisionAsync")!);
            var removed = store.LoadIssue(issue.IssueId);
            Assert.Empty(removed.Revisions.Last().ActiveAttachmentIds);
            Assert.Equal(new[] { image.AttachmentId }, removed.Revisions[0].ActiveAttachmentIds);
            Assert.Equal(new[] { image.AttachmentId }, removed.Revisions[1].ActiveAttachmentIds);
            Assert.Contains(image, removed.Attachments);
            Assert.False(File.Exists(store.AttachmentPath(issue.IssueId, image.AttachmentId)));
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task NormalTextPasteNoImageButtonAndSettingsPrimaryAdvanced() => GuiHardeningTests.OnUi(async () =>
    {
        using var files = new StandaloneAttachmentTests(); var store = new IssueStore(Path.Combine(files.Root, "data"));
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), new StandaloneRequestTests.Adapter());
        var issue = await coord.CreateIssueAsync("Clipboard", "Analyze", ""); var w = new MainWindow(coord, store.DataRoot);
        var original = Clipboard.GetDataObject();
        try
        {
            await Open(w, issue.IssueId);
            Assert.Null(w.FindName("PasteImageButton"));
            w.Show(); Invoke(w, "SelectSection", "Problem");
            var problem = Control<TextBox>(w, "ProblemBox");
            problem.Focus(); problem.SelectAll();
            Clipboard.SetText("Văn bản dán bình thường");
            System.Windows.Input.ApplicationCommands.Paste.Execute(null, problem);
            Assert.Equal("Văn bản dán bình thường", problem.Text);
            Assert.Empty(Control<StackPanel>(w, "AttachmentList").Children);
            Assert.True(await (Task<bool>)Invoke(w, "SaveRevisionAsync")!);
            Assert.Equal(problem.Text, store.LoadIssue(issue.IssueId).ProblemStatement);
            Assert.Empty(store.LoadIssue(issue.IssueId).Attachments);
            Clipboard.SetImage(System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96,
                System.Windows.Media.PixelFormats.Bgra32, null, new byte[4], 4));
            System.Windows.Input.ApplicationCommands.Paste.Execute(null, problem);
            Assert.Equal("Văn bản dán bình thường", problem.Text);
            Assert.Empty(Control<StackPanel>(w, "AttachmentList").Children);
            Assert.Empty(((AttachmentDraft)Invoke(w, "GetSourceDraft", issue.IssueId)!).Candidates);
            var settings = new SettingsWindow(coord, new(), () => { });
            var advanced = Descendants<Expander>(settings).Single(); Assert.False(advanced.IsExpanded);
            Assert.Contains(Control<TextBox>(settings, "WorkspaceRootBox"), Descendants<TextBox>(settings));
            Assert.Contains(Control<TextBox>(settings, "CredentialTargetBox"), Descendants<TextBox>(advanced));
        }
        finally { if (original is not null) Clipboard.SetDataObject(original, true); else Clipboard.Clear(); w.Close(); }
    });
}
