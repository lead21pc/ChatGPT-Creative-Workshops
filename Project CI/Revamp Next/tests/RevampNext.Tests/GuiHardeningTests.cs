using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RevampNext.App;
using RevampNext.Core;
using Xunit;
using Xunit.Abstractions;

namespace RevampNext.Tests;

public sealed class GuiHardeningTests(ITestOutputHelper output)
{
    [Fact]
    public Task TokenAttribution_TechnicalShowsMeasuredUsageComparisonAndLegacyGap() => OnUi(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "revamp-t1-gui-" + Guid.NewGuid().ToString("N"));
        var store = new IssueStore(root);
        var adapter = new Adapter();
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
        var issue = await coord.CreateIssueAsync("T1", "Vấn đề", "Nguồn");
        for (var i = 0; i < 2; i++)
        {
            var call = coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
            await Until(() => adapter.Calls.Count == i + 1);
            adapter.Calls[i].SetResult(HardeningTests.Success() with { Usage = new ProviderUsage(100, 20, 120, 80) });
            await call;
        }
        var w = new MainWindow(coord, root);
        try
        {
            await Open(w, issue.IssueId);
            var text = Control<TextBox>(w, "TechnicalDetailsBox").Text;
            Assert.Contains("cached input=80", text);
            Assert.Contains("không cached (suy ra)=20", text);
            var coreLine = text.Split('\n').Single(l => l.StartsWith("semantic_core:"));
            Assert.Contains("SAME", coreLine);
            Assert.Contains("ADDED", text.Split('\n').Single(l => l.StartsWith("previous_semantic_result:")));
            var last = (await coord.OpenIssueAsync(issue.IssueId)).CallRecords.Last();
            last.EffectiveInput.ContextSegments = null;
            store.SaveCall(issue.IssueId, last);
            await Open(w, issue.IssueId);
            Assert.Contains("Call cũ chưa có số đo context.", Control<TextBox>(w, "TechnicalDetailsBox").Text);
        }
        finally { w.Close(); }
    });

    [Fact]
    public Task SettingsDialog_SaveFailureRetainsEdits_AndReopeningAndFocusWork() => OnUi(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "revamp-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IssueStore(root);
            using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), new Adapter());
            var w = new MainWindow(coord, root);
            w.Show();
            var callbacks = 0;
            var dialog = new SettingsWindow(coord, new AppConfig(), () => callbacks++) { Owner = w };
            Exception? failure = null;
            void Visit(Action action)
            {
                w.Dispatcher.BeginInvoke(() =>
                {
                    try { action(); }
                    catch (Exception ex) { failure = ex; }
                    finally { ((Button)dialog.FindName("CloseSettingsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
                });
                dialog.ShowDialog();
                if (failure is not null) throw failure;
            }
            Visit(() =>
            {
                var model = (TextBox)dialog.FindName("ModelIdBox");
                Assert.True(model.Focus());
                model.Text = "new-model";
                ((TextBox)dialog.FindName("TimeoutBox")).Text = "123";
                ((TextBox)dialog.FindName("MaxOutputBox")).Text = "456";
                ((TextBox)dialog.FindName("MaxContextBox")).Text = "7890";
                ((Button)dialog.FindName("SaveConfigButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(1, callbacks);
                Assert.Equal("new-model", store.LoadConfig().ConfiguredModelId);
                Assert.Equal(123, store.LoadConfig().TimeoutSeconds);
                Assert.Equal(456, store.LoadConfig().MaxOutputTokens);
                Assert.Equal(7890, store.LoadConfig().MaxContextChars);
                store.BeforeWrite = _ => throw new IOException("SETTINGS_WRITE_FAILURE");
                model.Text = "recoverable-edit";
                ((Button)dialog.FindName("SaveConfigButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("new-model", store.LoadConfig().ConfiguredModelId);
                Assert.Equal(1, callbacks);
                Assert.Equal("recoverable-edit", model.Text);
            });
            Assert.False(dialog.IsVisible);
            Visit(() => Assert.Equal("recoverable-edit", ((TextBox)dialog.FindName("ModelIdBox")).Text));
            w.Close();
            await Task.CompletedTask;
        }
        finally { Directory.Delete(root, true); }
    });

    [Fact]
    public Task LayoutAndFocus_WorkAtTargetSizes_AndCancelAndDismissKeepIssueOwnership() => OnUi(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "revamp-layout-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IssueStore(root);
            var adapter = new Adapter();
            using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
            var a = await coord.CreateIssueAsync("A", "Saved", "");
            var b = await coord.CreateIssueAsync("B", "Other", "");
            var w = new MainWindow(coord, root);
            Assert.True(w.MinWidth <= SystemParameters.WorkArea.Width);
            Assert.True(w.MinHeight <= SystemParameters.WorkArea.Height);
            Assert.True(w.Width <= SystemParameters.WorkArea.Width);
            Assert.True(w.Height <= SystemParameters.WorkArea.Height);
            w.Show();
            output.WriteLine($"Work area DIP: {SystemParameters.WorkArea}; DPI scale: {System.Windows.Media.VisualTreeHelper.GetDpi(w).DpiScaleX}");
            await Open(w, a.IssueId);
            foreach (var size in new[] { (1600d, 900d), (1920d, 1080d), (900d, 600d) })
            {
                w.Width = size.Item1; w.Height = size.Item2;
                await w.Dispatcher.InvokeAsync(() => w.UpdateLayout(), DispatcherPriority.ApplicationIdle);
                output.WriteLine($"Window {w.ActualWidth} x {w.ActualHeight}; center width: {Control<ScrollViewer>(w, "PageScrollViewer").ActualWidth}");
                Assert.True(Control<ScrollViewer>(w, "PageScrollViewer").ActualWidth > 300);
                Select(w, "Problem");
                w.UpdateLayout();
                Assert.True(Control<Button>(w, "SubmitReasonerButton").ActualWidth > 60);
                Assert.True(Control<TextBlock>(w, "CurrentConclusionText").ActualWidth > 100);
                Select(w, "Problem");
                foreach (var name in new[] { "IssueTitleBox", "ProblemBox", "ContextBox" })
                    Assert.True(Control<TextBox>(w, name).Focus());
                Assert.True(Control<Button>(w, "SubmitReasonerButton").Focus());
            }
            Click(w, "SubmitReasonerButton");
            await Until(() => adapter.Calls.Count == 1);
            await Open(w, b.IssueId);
            Click(w, "SubmitReasonerButton");
            await Until(() => adapter.Calls.Count == 2);
            Click(w, "CancelCallButton");
            adapter.Calls[1].SetResult(HardeningTests.Success());
            await Until(() => Control<Button>(w, "SubmitReasonerButton").IsEnabled);
            Assert.Equal(CallStatus.Cancelled, store.LoadIssue(b.IssueId).Calls.Single().Status);
            Assert.True(coord.HasActiveCall(a.IssueId));
            typeof(MainWindow).GetMethod("DismissErrorButton_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(w, [w, new RoutedEventArgs()]);
            Assert.Equal(Visibility.Collapsed, Control<Border>(w, "ErrorBanner").Visibility);
            Control<TextBox>(w, "ProblemBox").Text = "B must survive";
            adapter.Calls[0].SetResult(new AdapterCallOutcome(AdapterOutcomeKind.TransportError, null, null, null, "LONG_ERROR", new string('X', 20000), "", ""));
            await Until(() => !coord.HasActiveCall(a.IssueId));
            await Task.Yield();
            Assert.Equal(b.IssueId, ((HydratedIssueView)Field(w, "_currentView")!).Issue.IssueId);
            Assert.Equal("B must survive", Control<TextBox>(w, "ProblemBox").Text);
            Assert.Equal(Visibility.Collapsed, Control<Border>(w, "ErrorBanner").Visibility);
            await Open(w, a.IssueId);
            w.UpdateLayout();
            Assert.Equal(Visibility.Visible, Control<Border>(w, "ErrorBanner").Visibility);
            Assert.True(Control<Border>(w, "ErrorBanner").ActualHeight < 340);
            Assert.True(Control<TextBlock>(w, "CurrentConclusionText").ActualWidth > 100);
            w.Close();
        }
        finally { Directory.Delete(root, true); }
    });

    [Fact]
    public Task SectionsAndIssueSwitches_PreserveAllDrafts_WithoutSemanticMutation() => OnUi(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "revamp-pages-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IssueStore(root);
            using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), new Adapter());
            var a = await coord.CreateIssueAsync("A", "Saved", "");
            var b = await coord.CreateIssueAsync("B", "Other", "");
            var w = new MainWindow(coord, root);
            await Open(w, a.IssueId);
            var names = new[] { "IssueTitleBox", "ProblemBox", "ContextBox", "CorrectionInputBox", "DecisionNoteBox" };
            foreach (var name in names) Control<TextBox>(w, name).Text = "Draft " + name;
            foreach (var name in new[] { "RefHistoryCheck", "RefArchitectureCheck", "RefVerificationCheck", "RefHandoffCheck" })
                Control<CheckBox>(w, name).IsChecked = true;
            var before = File.ReadAllText(Path.Combine(root, "issues", a.IssueId, "issue.json"));
            var nav = Control<ListBox>(w, "SectionNavigation");
            var sections = nav.Items.OfType<ListBoxItem>().Where(i => i.Tag is string).ToArray();
            Assert.Equal(4, sections.Length);
            Assert.Contains(sections, s => (string)s.Tag == "Host");
            foreach (var item in sections)
            {
                nav.SelectedItem = item;
                var pages = Control<StackPanel>(w, "IssueDocumentPanel").Children.OfType<FrameworkElement>();
                Assert.Single(pages, p => p.Visibility == Visibility.Visible);
                Assert.Equal((string)item.Tag + "Page", pages.Single(p => p.Visibility == Visibility.Visible).Name);
                foreach (var name in names) Assert.Equal("Draft " + name, Control<TextBox>(w, name).Text);
                Assert.Null(Field(w, "_displayedResult"));
            }
            Assert.Contains("Chưa có", Control<TextBlock>(w, "ProposalOutputText").Text);
            Assert.Equal(before, File.ReadAllText(Path.Combine(root, "issues", a.IssueId, "issue.json")));
            Assert.Contains("đầu vào", Control<TextBlock>(w, "InputDraftText").Text.ToLowerInvariant());
            Assert.Contains("không tự", Control<TextBlock>(w, "InteractionDraftText").Text);
            await Open(w, b.IssueId);
            await Open(w, a.IssueId);
            foreach (var name in names) Assert.Equal("Draft " + name, Control<TextBox>(w, name).Text);
            foreach (var name in new[] { "RefHistoryCheck", "RefArchitectureCheck", "RefVerificationCheck", "RefHandoffCheck" })
                Assert.True(Control<CheckBox>(w, name).IsChecked);
            Assert.Equal("Overview", Field(w, "_selectedSection"));
            w.Close();
        }
        finally { Directory.Delete(root, true); }
    });

    [Fact]
    public Task CurrentRailAndHistoricalCenter_AreIndependent_AndDecisionNeverRetargets() => OnUi(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "revamp-identity-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IssueStore(root);
            var adapter = new Adapter();
            using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
            var a = await coord.CreateIssueAsync("A", "Saved", "");
            async Task<ReasonerResult> Result(string text)
            {
                var task = coord.SubmitReasonerCallAsync(a.IssueId, new AppConfig());
                await Until(() => adapter.Calls.Count > 0 && !adapter.Calls.Last().Task.IsCompleted);
                adapter.Calls.Last().SetResult(HardeningTests.Success(text));
                return (await task).Result!;
            }
            var first = await Result("OLD UNDERSTANDING");
            var w = new MainWindow(coord, root);
            await Open(w, a.IssueId);
            Click(w, "AcceptConclusionButton");
            Assert.Contains(first.ResultId, Control<TextBlock>(w, "PinnedDecisionText").Text);
            Assert.Contains(UserDecision.SemanticOnlyAuthorityScope, Control<TextBlock>(w, "PinnedDecisionText").Text);
            var second = await Result("NEW UNDERSTANDING");
            await Open(w, a.IssueId, false);
            Assert.Contains(first.ResultId, Control<TextBlock>(w, "PinnedDecisionText").Text);
            Assert.False(Control<Button>(w, "ConfirmDecisionButton").IsEnabled);
            Click(w, "ConfirmDecisionButton");
            await Task.Yield();
            Assert.Empty(store.LoadIssue(a.IssueId).Decisions);
            var history = Control<ListBox>(w, "ResultsHistoryListBox");
            history.SelectedIndex = 0;
            Assert.Contains(first.ResultId, Control<TextBlock>(w, "ResultRevisionStateText").Text);
            Assert.Contains("OLD UNDERSTANDING", Control<TextBlock>(w, "UnderstandingText").Text);
            var revisionBeforeNavigation = store.LoadIssue(a.IssueId).CurrentRevisionId;
            foreach (var item in Control<ListBox>(w, "SectionNavigation").Items.OfType<ListBoxItem>().Where(i => i.Tag is string))
            {
                Select(w, (string)item.Tag);
                Assert.Equal(first.ResultId, ((ReasonerResult)Field(w, "_displayedResult")!).ResultId);
                Assert.Equal(second.ResultId, ((HydratedIssueView)Field(w, "_currentView")!).CurrentResult!.ResultId);
                Assert.Equal(revisionBeforeNavigation, store.LoadIssue(a.IssueId).CurrentRevisionId);
            }
            Assert.Contains("Có kết quả hiện hành", Control<TextBlock>(w, "CurrentResultStateText").Text);
            Assert.False(Control<MenuItem>(w, "AcceptConclusionButton").IsEnabled);
            Click(w, "BackToLatestResultButton");
            Click(w, "AcceptConclusionButton");
            Click(w, "ConfirmDecisionButton");
            await Until(() => store.LoadIssue(a.IssueId).Decisions.Count == 1);
            Assert.Equal(second.ResultId, store.LoadIssue(a.IssueId).Decisions.Single().TargetResultId);
            Assert.Equal(second.InputRevisionId, store.LoadIssue(a.IssueId).Decisions.Single().TargetRevisionId);
            await Open(w, a.IssueId, false);
            Assert.Contains("Chưa có kết luận", Control<TextBlock>(w, "CurrentConclusionText").Text);
            history.SelectedIndex = 0;
            Assert.Contains("ĐANG XEM KẾT QUẢ LỊCH SỬ", Control<TextBlock>(w, "ResultRevisionStateText").Text);
            Assert.Contains("Chưa có kết luận", Control<TextBlock>(w, "CurrentConclusionText").Text);
            Assert.Equal("", Control<TextBlock>(w, "CurrentUnknownsText").Text);
            Assert.Equal("Quay về phân tích vấn đề", Control<Button>(w, "BackToLatestResultButton").Content);
            w.Close();
        }
        finally { Directory.Delete(root, true); }
    });

    [Fact]
    public Task DirtyRun_ManualRevision_InteractionDrafts_AndCorrectionWhilePending() => OnUi(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "revamp-run-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IssueStore(root);
            var adapter = new Adapter();
            using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
            var a = await coord.CreateIssueAsync("A", "Saved", "");
            var w = new MainWindow(coord, root);
            await Open(w, a.IssueId);
            Control<TextBox>(w, "ProblemBox").Text = "Manual";
            Click(w, "SaveRevisionButton");
            await Until(() => store.LoadIssue(a.IssueId).CurrentRevisionId == "R2");
            Assert.Empty(adapter.Calls);
            Control<TextBox>(w, "IssueTitleBox").Text = "New title";
            Control<TextBox>(w, "ProblemBox").Text = "Run input";
            Control<TextBox>(w, "ContextBox").Text = "Run context";
            Control<CheckBox>(w, "RefHistoryCheck").IsChecked = true;
            Control<TextBox>(w, "CorrectionInputBox").Text = "Not submitted by Run";
            Control<TextBox>(w, "DecisionNoteBox").Text = "Decision draft";
            store.BeforeWrite = _ => throw new IOException("NO_SAVE");
            Click(w, "SubmitReasonerButton");
            await Until(() => Control<Border>(w, "ErrorBanner").Visibility == Visibility.Visible);
            Assert.Empty(adapter.Calls);
            store.BeforeWrite = null;
            Click(w, "SubmitReasonerButton");
            await Until(() => adapter.Calls.Count == 1);
            var issue = store.LoadIssue(a.IssueId);
            Assert.Equal("R3", issue.CurrentRevisionId);
            Assert.Equal("New title", issue.Title);
            Assert.Equal("Run input", issue.ProblemStatement);
            Assert.Equal("Run context", issue.SuppliedContext);
            Assert.Contains("history", issue.SelectedReferenceKeys);
            Assert.Empty(issue.Corrections);
            Assert.Empty(issue.Decisions);
            Assert.Equal("Decision draft", Control<TextBox>(w, "DecisionNoteBox").Text);
            Select(w, "Corrections");
            Assert.True(Control<Button>(w, "AddCorrectionButton").IsEnabled);
            Click(w, "AddCorrectionButton");
            await Until(() => store.LoadIssue(a.IssueId).Corrections.Count == 1);
            Assert.Equal("R4", store.LoadIssue(a.IssueId).CurrentRevisionId);
            adapter.Calls[0].SetResult(HardeningTests.Success());
            await Until(() => Control<Button>(w, "SubmitReasonerButton").IsEnabled);
            Assert.Contains("Chưa có kết luận", Control<TextBlock>(w, "CurrentConclusionText").Text);
            Assert.Equal("Decision draft", Control<TextBox>(w, "DecisionNoteBox").Text);
            Assert.Equal("", Control<TextBox>(w, "CorrectionInputBox").Text);
            w.Close();
        }
        finally { Directory.Delete(root, true); }
    });
    private sealed class Adapter : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) =>
            ("https://fixture.invalid/", OpenAiResponsesAdapter.BuildRequestBody(request, auditCapture: true));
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
    private static void Click(MainWindow w, string name)
    {
        var control = Control<FrameworkElement>(w, name);
        if (control is MenuItem menu) menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        else ((Button)control).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static void Select(MainWindow w, string key) => typeof(MainWindow)
        .GetMethod("SelectSection", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(w, [key]);
    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }
    internal static Task OnUi(Func<Task> action)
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
            Assert.True(Control<MenuItem>(w, "AcceptConclusionButton").IsEnabled);
            await coord.AddCorrectionAsync(a.IssueId, "R2 correction");
            var secondCall = coord.SubmitReasonerCallAsync(a.IssueId, new AppConfig());
            await Until(() => adapter.Calls.Count == 2);
            adapter.Calls[1].SetResult(HardeningTests.Success("R2 result"));
            await secondCall;
            await Open(w, a.IssueId);
            Assert.True(Control<MenuItem>(w, "AcceptConclusionButton").IsEnabled);
            var history = Control<ListBox>(w, "ResultsHistoryListBox");
            Assert.Contains("stale=True", history.Items[0].ToString());
            Assert.Contains("stale=False", history.Items[1].ToString());
            history.SelectedIndex = 0;
            Assert.False(Control<MenuItem>(w, "AcceptConclusionButton").IsEnabled);
            Assert.False(Control<MenuItem>(w, "RejectConclusionButton").IsEnabled);
            await Assert.ThrowsAsync<InvalidOperationException>(() => coord.RecordDecisionAsync(a.IssueId,
                UserDecisionKind.AcceptConclusion, targetResultId: r1.ResultId, targetRevisionId: "R1"));
            Click(w, "BackToLatestResultButton");
            Assert.True(Control<MenuItem>(w, "AcceptConclusionButton").IsEnabled);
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
            Click(w, "ConfirmDecisionButton");
            await Task.Yield();
            Assert.Equal("Unsaved decision", Control<TextBox>(w, "DecisionNoteBox").Text);
            Assert.Empty(store.LoadIssue(a.IssueId).Decisions);
            var settings = new SettingsWindow(coord, (AppConfig)Field(w, "_config")!, () => { });
            ((TextBox)settings.FindName("ModelIdBox")).Text = "unsaved-model";
            ((Button)settings.FindName("SaveConfigButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("unsaved-model", ((TextBox)settings.FindName("ModelIdBox")).Text);
            Assert.Equal("gpt-6.1-sol", ((AppConfig)Field(w, "_config")!).ConfiguredModelId);
            Assert.Equal("gpt-6.1-sol", store.LoadConfig().ConfiguredModelId);
            w.Close();
        }
        finally { Directory.Delete(root, true); }
    });
}
