using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RevampNext.App;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class GuiHardeningTests
{
    private sealed class Adapter : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public List<TaskCompletionSource<AdapterCallOutcome>> Calls { get; } = [];
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken ct)
        {
            var call = new TaskCompletionSource<AdapterCallOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            Calls.Add(call);
            return call.Task;
        }
    }
    private static T Control<T>(MainWindow w, string name) where T : class => (T)w.FindName(name);
    private static object? Field(MainWindow w, string name) => typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(w);
    private static Task Open(MainWindow w, string id, bool switching = true) => (Task)typeof(MainWindow)
        .GetMethod("OpenAndRenderIssueAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(w, [id, switching])!;
    private static void Click(MainWindow w, string name) => Control<Button>(w, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }
    private static Task OnUi(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await action(); done.SetResult(); }
                catch (Exception ex) { done.SetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    [Fact]
    public Task PendingSwitching_CrossIssueErrorIsolation_AndResultCompletionPreserveDraft() => OnUi(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "revamp-gui-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IssueStore(root);
            var adapter = new Adapter();
            using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
            var a = await coord.CreateIssueAsync("A", "A saved", "");
            var b = await coord.CreateIssueAsync("B", "B saved", "");
            var w = new MainWindow(coord, root);
            await Open(w, a.IssueId);
            Click(w, "SubmitReasonerButton");
            await Until(() => adapter.Calls.Count == 1);
            var aCallId = coord.GetActiveCallId(a.IssueId)!;
            await Open(w, b.IssueId);
            Assert.Equal(Visibility.Collapsed, Control<Border>(w, "PendingCallBanner").Visibility);
            await Open(w, a.IssueId);
            Assert.Contains(aCallId, Control<TextBlock>(w, "PendingCallText").Text);
            Control<TextBox>(w, "ProblemBox").Text = "A unsaved draft";
            Control<TextBox>(w, "ContextBox").Text = "A unsaved context";
            adapter.Calls[0].SetResult(HardeningTests.Success());
            await Until(() => Control<Button>(w, "SubmitReasonerButton").IsEnabled);
            Assert.Equal("A unsaved draft", Control<TextBox>(w, "ProblemBox").Text);
            Assert.Equal("A unsaved context", Control<TextBox>(w, "ContextBox").Text);
            Assert.Equal("A saved", store.LoadIssue(a.IssueId).ProblemStatement);
            await Open(w, b.IssueId);
            Click(w, "SubmitReasonerButton");
            await Until(() => adapter.Calls.Count == 2);
            await Open(w, a.IssueId);
            // The backend produces a second A call while B remains pending.
            Click(w, "SubmitReasonerButton");
            await Until(() => adapter.Calls.Count == 3);
            await Open(w, b.IssueId);
            var bCall = coord.GetActiveCallId(b.IssueId)!;
            adapter.Calls[2].SetResult(new AdapterCallOutcome(AdapterOutcomeKind.TransportError,
                null, null, null, "A_ERROR", "Lỗi riêng của A", "", ""));
            await Until(() => !coord.HasActiveCall(a.IssueId));
            await Task.Yield();
            Assert.Contains(bCall, Control<TextBlock>(w, "PendingCallText").Text);
            Assert.Equal(Visibility.Collapsed, Control<Border>(w, "ErrorBanner").Visibility);
            Assert.Equal(b.IssueId, ((HydratedIssueView)Field(w, "_currentView")!).Issue.IssueId);
            adapter.Calls[1].SetResult(HardeningTests.Success());
            await Until(() => Control<Button>(w, "SubmitReasonerButton").IsEnabled);
            await Open(w, a.IssueId);
            Assert.Contains("Lỗi riêng của A", Control<TextBlock>(w, "ErrorDetailText").Text);
            Assert.Contains("Call:", Control<TextBlock>(w, "ErrorDetailText").Text);
            w.Close();
        }
        finally { Directory.Delete(root, true); }
    });

    [Fact]
    public Task HistoricalDecisionIsDisabled_AndWriteFailuresRetainInputsAndCommittedState() => OnUi(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "revamp-gui-save-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IssueStore(root);
            var adapter = new Adapter();
            using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
            var a = await coord.CreateIssueAsync("A", "Original", "");
            var call = coord.SubmitReasonerCallAsync(a.IssueId, new AppConfig());
            await Until(() => adapter.Calls.Count == 1);
            adapter.Calls[0].SetResult(HardeningTests.Success());
            var r1 = (await call).Result!;
            var w = new MainWindow(coord, root);
            await Open(w, a.IssueId);
            Assert.True(Control<Button>(w, "AcceptConclusionButton").IsEnabled);
            await coord.AddCorrectionAsync(a.IssueId, "R2 correction");
            var secondCall = coord.SubmitReasonerCallAsync(a.IssueId, new AppConfig());
            await Until(() => adapter.Calls.Count == 2);
            adapter.Calls[1].SetResult(HardeningTests.Success("R2 result"));
            await secondCall;
            await Open(w, a.IssueId);
            Assert.True(Control<Button>(w, "AcceptConclusionButton").IsEnabled);
            var history = Control<ListBox>(w, "ResultsHistoryListBox");
            Assert.Contains("stale=True", history.Items[0].ToString());
            Assert.Contains("stale=False", history.Items[1].ToString());
            history.SelectedIndex = 0;
            Assert.False(Control<Button>(w, "AcceptConclusionButton").IsEnabled);
            Assert.False(Control<Button>(w, "RejectConclusionButton").IsEnabled);
            await Assert.ThrowsAsync<InvalidOperationException>(() => coord.RecordDecisionAsync(a.IssueId,
                UserDecisionKind.AcceptConclusion, targetResultId: r1.ResultId, targetRevisionId: "R1"));
            Click(w, "BackToLatestResultButton");
            Assert.True(Control<Button>(w, "AcceptConclusionButton").IsEnabled);
            store.BeforeWrite = _ => throw new IOException("INJECTED_WRITE_FAILURE");
            Control<TextBox>(w, "ProblemBox").Text = "Draft survives";
            Click(w, "SaveRevisionButton");
            await Until(() => Control<Border>(w, "ErrorBanner").Visibility == Visibility.Visible);
            Assert.Equal("Draft survives", Control<TextBox>(w, "ProblemBox").Text);
            Assert.Equal("R2", store.LoadIssue(a.IssueId).CurrentRevisionId);
            Control<TextBox>(w, "CorrectionInputBox").Text = "Unsaved correction";
            Click(w, "AddCorrectionButton");
            await Task.Yield();
            Assert.Equal("Unsaved correction", Control<TextBox>(w, "CorrectionInputBox").Text);
            Assert.Single(store.LoadIssue(a.IssueId).Corrections);
            Control<TextBox>(w, "DecisionNoteBox").Text = "Unsaved decision";
            Click(w, "AcceptConclusionButton");
            await Task.Yield();
            Assert.Equal("Unsaved decision", Control<TextBox>(w, "DecisionNoteBox").Text);
            Assert.Empty(store.LoadIssue(a.IssueId).Decisions);
            Control<TextBox>(w, "ModelIdBox").Text = "unsaved-model";
            Click(w, "SaveConfigButton");
            Assert.Equal("unsaved-model", Control<TextBox>(w, "ModelIdBox").Text);
            Assert.Equal("gpt-6.1-sol", ((AppConfig)Field(w, "_config")!).ConfiguredModelId);
            Assert.Equal("gpt-6.1-sol", store.LoadConfig().ConfiguredModelId);
            w.Close();
        }
        finally { Directory.Delete(root, true); }
    });
}
