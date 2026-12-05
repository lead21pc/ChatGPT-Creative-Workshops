using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RevampNext.App;
using RevampNext.Core;
using Xunit;
using Xunit.Abstractions;

namespace RevampNext.Tests;

public sealed class HostGuiTests(ITestOutputHelper output)
{
    private static T C<T>(MainWindow w, string name) where T : class => (T)w.FindName(name);
    private static object? Field(MainWindow w, string name) => typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w);
    private static object? Call(MainWindow w, string method, params object[] args) => typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(w, args);
    private static Task Open(MainWindow w, string id) => (Task)Call(w, "OpenAndRenderIssueAsync", id, true)!;
    private static Task Prepare(MainWindow w, HostPacketType type) => (Task)Call(w, "PrepareHostFromUiAsync", type)!;
    private static void Fill(MainWindow w, HostPacketRecord p)
    {
        foreach (var name in new[] { "SourceResultId", "Target", "Scope", "Baseline", "Plan", "BasisAndUnknowns", "AcceptanceCriteria", "VerificationRequirements", "Constraints", "ReturnRequirements", "AuditResponseId", "ChallengeDisposition", "AllowedOperations", "ForbiddenOperations", "SourceEditPermission", "TestPermission", "StagePermission", "CommitPermission", "PushPermission", "DeployPermission" })
            C<TextBox>(w, "Host" + name + "Box").Text = (string?)typeof(HostPacketRecord).GetProperty(name)!.GetValue(p) ?? "";
    }
    private static Task Ui(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () => { try { await action(); done.SetResult(); } catch (Exception ex) { done.SetException(ex); } finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); } });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); return done.Task;
    }
    [Theory]
    [InlineData("false", "Host không báo drift material trong phạm vi đã kiểm")]
    [InlineData("true", "Host báo drift material")]
    [InlineData("unknown", "Host chưa xác định được drift/baseline")]
    public Task DriftDisplay_PreservesThreeDistinctMeanings(string drift, string label) => Ui(async () => {
        using var f = new HostBoundaryTests();
        var (issue, draft) = await f.Implementation();
        var packet = (await f.Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true)).Issue.HostPackets.Last();
        await f.Coordinator.ImportHostResponseAsync(issue.IssueId, HostBoundaryTests.Response(packet, "HR-DISPLAY", "BLOCKED").Replace("MaterialDrift: false", "MaterialDrift: " + drift));
        var w = new MainWindow(f.Coordinator, f.Root);
        try {
            await Open(w, issue.IssueId);
            C<ComboBox>(w, "HostResponsesList").SelectedIndex = 1;
            var text = C<TextBlock>(w, "HostStatusText").Text;
            Assert.Contains(label, text);
            if (drift == "unknown") {
                Assert.Contains("dừng thực thi và rà soát", text);
                Assert.DoesNotContain("Host không báo drift", text);
                Assert.DoesNotContain("Host báo drift material", text);
            }
        } finally { w.Close(); }
    });
    [Fact]
    public Task FileExportSuccessAndFailure_PreservePacketAndOnlyReportActualSuccess() => Ui(async () => {
        using var f = new HostBoundaryTests();
        var (issue, audit) = await f.Audit();
        var w = new MainWindow(f.Coordinator, f.Root);
        try {
            await Open(w, issue.IssueId);
            var prior = C<TextBlock>(w, "HostStatusText").Text;
            await Assert.ThrowsAnyAsync<IOException>(() => (Task)Call(w, "SaveHostPacketFileAsync", issue.IssueId, audit.PacketId, Path.Combine(f.Root, "missing", "packet.md"))!);
            Assert.Equal(prior, C<TextBlock>(w, "HostStatusText").Text);
            Assert.Equal(audit, f.Store.LoadIssue(issue.IssueId).HostPackets.Single());
            var path = Path.Combine(f.Root, "packet.md");
            await (Task)Call(w, "SaveHostPacketFileAsync", issue.IssueId, audit.PacketId, path)!;
            Assert.Equal(await f.Coordinator.ExportHostPacketAsync(issue.IssueId, audit.PacketId), File.ReadAllText(path));
            Assert.Contains("Chưa xác nhận Host đã nhận", C<TextBlock>(w, "HostStatusText").Text);
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task AuthorityConfirmation_IsPinnedAcrossIssueSwitches_AndFailureRetainsDraft() => Ui(async () => {
        using var f = new HostBoundaryTests();
        var (a, draft) = await f.Implementation();
        var b = await f.Coordinator.CreateIssueAsync("B", "Khác", "");
        var w = new MainWindow(f.Coordinator, f.Root);
        try {
            await Open(w, a.IssueId); Fill(w, draft); await Prepare(w, HostPacketType.IMPLEMENTATION);
            Call(w, "BeginHostAuthorityConfirmation");
            Assert.Equal(Visibility.Visible, C<Button>(w, "ConfirmHostAuthorityButton").Visibility);
            Assert.Contains(draft.Plan, C<TextBox>(w, "HostPacketPreview").Text);
            C<TextBox>(w, "HostEvidenceBox").Text = "Bản nháp bằng chứng A";
            await Open(w, b.IssueId);
            await (Task)Call(w, "SaveHostFromUiAsync", true)!;
            Assert.Empty(f.Store.LoadIssue(b.IssueId).HostPackets);
            Assert.Single(f.Store.LoadIssue(a.IssueId).HostPackets); // only its audit
            Assert.Equal(Visibility.Collapsed, C<Button>(w, "ConfirmHostAuthorityButton").Visibility);
            await Open(w, a.IssueId);
            Assert.Equal(draft.Plan, C<TextBox>(w, "HostPlanBox").Text);
            Assert.Equal("Bản nháp bằng chứng A", C<TextBox>(w, "HostEvidenceBox").Text);
            Call(w, "BeginHostAuthorityConfirmation");
            f.Store.BeforeWrite = _ => throw new IOException("GUI_HOST_WRITE_FAILURE");
            await (Task)Call(w, "SaveHostFromUiAsync", true)!;
            Assert.Single(f.Store.LoadIssue(a.IssueId).HostPackets);
            Assert.Contains("GUI_HOST_WRITE_FAILURE", C<TextBlock>(w, "ErrorDetailText").Text);
            Assert.Equal(draft.Plan, C<TextBox>(w, "HostPlanBox").Text);
            Assert.Equal(Visibility.Visible, C<Button>(w, "ConfirmHostAuthorityButton").Visibility);
            f.Store.BeforeWrite = null;
            await (Task)Call(w, "SaveHostFromUiAsync", true)!;
            Assert.NotNull(f.Store.LoadIssue(a.IssueId).HostPackets.Last().AuthorizedAtUtc);
            Assert.Contains("Đã lưu snapshot quyền riêng", C<TextBlock>(w, "HostStatusText").Text);
            Assert.Empty(f.Store.LoadIssue(b.IssueId).HostPackets);
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task ImportForA_CompletingWhileBSelected_DoesNotRetargetUiOrEvidenceDraft() => Ui(async () => {
        using var f = new HostBoundaryTests();
        var (a, audit) = await f.Audit();
        var b = await f.Coordinator.CreateIssueAsync("B", "Other", "B context");
        var w = new MainWindow(f.Coordinator, f.Root);
        try {
            await Open(w, b.IssueId);
            await (Task)Call(w, "ImportHostTextForIssueAsync", a.IssueId, HostBoundaryTests.Response(audit))!;
            Assert.Single(f.Store.LoadIssue(a.IssueId).HostResponses); Assert.Empty(f.Store.LoadIssue(b.IssueId).HostResponses);
            Assert.Equal(b.IssueId, ((HydratedIssueView)Field(w, "_currentView")!).Issue.IssueId);
            Assert.Empty(C<ComboBox>(w, "HostResponsesList").Items);
            await Open(w, a.IssueId);
            C<ComboBox>(w, "HostResponsesList").SelectedIndex = 0;
            C<TextBox>(w, "HostEvidenceBox").Text = "Một bằng chứng được chọn";
            var before = f.Store.LoadIssue(a.IssueId).CurrentRevisionId;
            await (Task)Call(w, "PrepareHostContextFromUiAsync")!;
            Assert.Equal(before, f.Store.LoadIssue(a.IssueId).CurrentRevisionId);
            Assert.Contains("Một bằng chứng được chọn", C<TextBox>(w, "ContextBox").Text);
            Assert.Contains("chưa tạo bản đầu vào", C<TextBlock>(w, "InputDraftText").Text);
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task HostPage_AtTargetSizes_RendersDraftAuthorityAndReportedEvidenceWithoutClipping() => Ui(async () => {
        using var f = new HostBoundaryTests();
        var (issue, draft) = await f.Implementation();
        var w = new MainWindow(f.Coordinator, f.Root);
        try {
            w.Show(); await Open(w, issue.IssueId); Call(w, "SelectSection", "Host"); Fill(w, draft);
            await Prepare(w, HostPacketType.IMPLEMENTATION); Call(w, "BeginHostAuthorityConfirmation");
            foreach (var size in new[] { (1600d, 900d), (1920d, 1080d) }) {
                w.Width = size.Item1; w.Height = size.Item2;
                await w.Dispatcher.InvokeAsync(w.UpdateLayout, DispatcherPriority.ApplicationIdle);
                var confirm = C<Button>(w, "ConfirmHostAuthorityButton"); confirm.BringIntoView();
                await w.Dispatcher.InvokeAsync(w.UpdateLayout, DispatcherPriority.ApplicationIdle);
                Assert.True(confirm.IsVisible); Assert.True(confirm.ActualWidth > 100);
                Assert.True(C<TextBox>(w, "HostPacketPreview").ActualWidth > 300);
                Assert.True(C<ScrollViewer>(w, "PageScrollViewer").ScrollableHeight > 0);
                output.WriteLine($"Host page: {w.ActualWidth}x{w.ActualHeight}; preview={C<TextBox>(w, "HostPacketPreview").ActualWidth}; confirm={confirm.ActualWidth}; scroll reachable");
            }
            // Form edits revoke the pending confirmation, without mutating persisted authority.
            C<TextBox>(w, "HostScopeBox").Text += " changed";
            Assert.Equal(Visibility.Collapsed, C<Button>(w, "ConfirmHostAuthorityButton").Visibility);
            await (Task)Call(w, "SaveHostFromUiAsync", true)!;
            Assert.Single(f.Store.LoadIssue(issue.IssueId).HostPackets);
        }
        finally { w.Close(); }
    });
}
