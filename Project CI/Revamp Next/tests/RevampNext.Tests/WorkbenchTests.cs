using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using RevampNext.App;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class WorkbenchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "revamp-m4-" + Guid.NewGuid().ToString("N"));
    private readonly string _target;
    private readonly string _script;
    private static AppConfig Config => new() { MaxContextChars = 300_000 };
    private static AdapterCallOutcome Success(FormationOutput output) => new(AdapterOutcomeKind.Success, null, null, null, null, null, "", "", output);
    private sealed class Adapter(Func<ReasonerInvocationRequest, CancellationToken, Task<AdapterCallOutcome>> reply) : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) => ("fixture", "{}");
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken) => reply(request, cancellationToken);
    }
    private sealed class Inspection(string script) : IInspectionCliClient
    {
        public string Identity => "M4 synthetic inspection";
        public InspectionProcessSpec Prepare(InspectionTarget target, TargetEvidenceRequest request) =>
            new(EvidenceAcquisitionTests.Python, [script, "inspect"], target.RootPath, "", "TEST_ONLY");
        public InspectionFindings Parse(string stdout) => InspectionContract.ParseFindings(stdout);
    }
    private sealed class Execution(string script) : IExecutionCliClient
    {
        public string Identity => "M4 synthetic execution";
        public InspectionProcessSpec Prepare(ExecutionBinding binding, string handoff) =>
            new(EvidenceAcquisitionTests.Python, [script, "execute"], binding.Target.RootPath, handoff, "TEST_ONLY");
        public CliExecutionReport Parse(string stdout) => ExecutionContract.ParseReport(stdout);
    }
    public WorkbenchTests()
    {
        _target = Path.Combine(_root, "target"); Directory.CreateDirectory(Path.Combine(_target, "src"));
        File.WriteAllText(Path.Combine(_target, "src", "task.txt"), "before");
        _script = Path.Combine(_root, "client.py");
        File.WriteAllText(_script, """
            import json,sys,pathlib,time
            p=pathlib.Path('src/task.txt')
            if sys.argv[1]=='inspect':
                print(json.dumps(dict(observed_evidence=p.read_text(),source_anchors=['src/task.txt:1'],unknowns=[],reported_conflicts=[],limitations=['synthetic'])))
            else:
                sys.stdin.read();p.write_text('after');time.sleep(0.15)
                print('synthetic stderr',file=sys.stderr)
                print(json.dumps(dict(task_outcome='partial',summary='Changed fixture; verification failed',changed_paths=['src/task.txt'],checks=[dict(requirement='Check task text',kind='test',status='failed',evidence='synthetic failed check')],not_verified=['manual review'],deviations=[],blockers=['synthetic blocker'],target_state='after')))
            """);
    }
    private static T Control<T>(WorkbenchWindow w, string name) where T : class => (T)w.FindName(name);
    private static Task RefreshList(WorkbenchWindow w) => (Task)typeof(WorkbenchWindow).GetMethod("RefreshListAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, null)!;
    private static async Task Until(Func<bool> condition)
    { using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12)); while (!condition()) await Task.Delay(15, cts.Token); }
    private void Configure(WorkbenchSession session, string id)
    {
        var p = session.Preferences(id); p.TargetPath = _target; p.ScopePaths = "src";
        p.DependencyPaths = "src/task.txt"; p.AllowInspection = true; session.SavePreferences(id);
    }
    private WorkbenchSession Session(IReasonerAdapter adapter) => new(_root, _ => new(new(_root), new(), adapter, new Inspection(_script), new Execution(_script)));
    private static FormationOutput Response(string text) => new(text, "Phương án / unknowns / evidence có nguồn: " + text, FormationAction.RESPOND);
    private static SemanticHandoff Handoff(JsonNode payload)
    {
        var user = payload["turns"]!.AsArray().Last(t => t!["role"]!.GetValue<string>() == "user")!;
        return new("Sửa fixture", "local", "src/task.txt", "before → after", "CLI inspection có nguồn", "Chưa kiểm độc lập",
            "src", "Không Git/deploy", "local edit/test", "Check task text", "Report checks và giới hạn", user["sequence"]!.GetValue<long>(), user["text"]!.GetValue<string>());
    }
    [Fact]
    public Task Gui_ChatEvidenceCorrectionHandoffExecutionAndResultReturn_NoIssueForm() => GuiHardeningTests.OnUi(async () =>
    {
        var adapter = new Adapter((request, _) =>
        {
            var payload = JsonNode.Parse(request.UserPayload)!;
            var turns = payload["turns"]!.AsArray(); var last = turns.Last()!;
            var role = last["role"]!.GetValue<string>(); var text = last["text"]!.GetValue<string>();
            var output = role == "execution" ? Response("Đã nhận kết quả CLI: partial; verification failed.")
                : role == "evidence" ? Response("Đã có evidence; đề xuất thay before bằng after.")
                : text == "chốt handoff" ? new("Handoff đã tạo.", "Đã chốt", FormationAction.PREPARE_HANDOFF, Handoff: Handoff(payload))
                : text == "chốt và chạy" ? new("Thực thi có quyền.", "Chạy local", FormationAction.REQUEST_EXECUTION, Handoff: Handoff(payload))
                : text == "correction" ? Response("Đã sửa hiểu biết theo correction.")
                : new("Cần đọc target.", "Đang thu thập evidence", FormationAction.REQUEST_TARGET_EVIDENCE,
                    EvidenceRequest: new("Đọc task", "local", "src/task.txt", "source", "READ_ONLY"));
            return Task.FromResult(Success(output));
        });
        var session = Session(adapter); var stream = await session.CreateAsync("raw prompt"); Configure(session, stream.WorkstreamId);
        using var legacy = new IssueCoordinator(new(_root), new(), new HardeningTests.Cred(), adapter);
        var w = new WorkbenchWindow(session, legacy, _root);
        try
        {
            w.Show(); await RefreshList(w);
            Control<ComboBox>(w, "Workstreams").SelectedValue = stream.WorkstreamId;
            await Until(() => Control<TextBox>(w, "TargetBox").Text == _target);
            await session.SendAsync(stream.WorkstreamId, null, Config, false); await w.RefreshCurrentAsync();
            Assert.Contains("Đã có evidence", Control<TextBox>(w, "Transcript").Text);
            Assert.Contains("Completed", Control<TextBox>(w, "EvidenceProjection").Text);
            Control<TextBox>(w, "Composer").Text = "correction"; await w.SendAsync();
            Assert.Contains("Đã sửa hiểu biết", Control<TextBox>(w, "Transcript").Text);
            Control<TextBox>(w, "Composer").Text = "chốt handoff"; await w.SendAsync();
            Assert.Contains("APP", Control<TextBox>(w, "HandoffProjection").Text);
            Assert.Equal("before", File.ReadAllText(Path.Combine(_target, "src", "task.txt")));
            Control<TextBox>(w, "Composer").Text = "chốt và chạy";
            Control<CheckBox>(w, "ExecutionPermission").IsChecked = true; await w.SendAsync();
            Assert.Equal("after", File.ReadAllText(Path.Combine(_target, "src", "task.txt")));
            Assert.Contains("Process: Completed", Control<TextBox>(w, "ExecutionProjection").Text);
            Assert.Contains("Task: Partial", Control<TextBox>(w, "ExecutionProjection").Text);
            Assert.Contains("Verification: Failed", Control<TextBox>(w, "ExecutionProjection").Text);
            Assert.Contains("Đã nhận kết quả CLI", Control<TextBox>(w, "Transcript").Text);
            var before = JsonSerializer.Serialize(await session.OpenAsync(stream.WorkstreamId), JsonDefaults.Options);
            Control<Expander>(w, "LogDrawer").IsExpanded = true; await w.RefreshCurrentAsync();
            Assert.Contains("synthetic stderr", Control<TextBox>(w, "RawLogs").Text);
            Control<ListBox>(w, "HistoryList").SelectedIndex = 0;
            Assert.NotEmpty(Control<TextBox>(w, "HistoricalProjection").Text);
            Control<Expander>(w, "LogDrawer").IsExpanded = false;
            Assert.Equal(before, JsonSerializer.Serialize(await session.OpenAsync(stream.WorkstreamId), JsonDefaults.Options));
            var reopened = Session(adapter); var recovered = await reopened.OpenAsync(stream.WorkstreamId);
            Assert.Equal(2, recovered.Executions.Count); Assert.Equal(ExecutionProcessState.Completed, recovered.Executions.Last().ProcessState);
            Assert.Equal(_target, reopened.Preferences(stream.WorkstreamId).TargetPath);
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task Gui_NewRawPromptAndDraftIsolation_WhileOtherResponseCompletes() => GuiHardeningTests.OnUi(async () =>
    {
        var pending = new TaskCompletionSource<AdapterCallOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new Adapter((_, _) => pending.Task); var session = Session(adapter);
        using var legacy = new IssueCoordinator(new(_root), new(), new HardeningTests.Cred(), adapter);
        var w = new WorkbenchWindow(session, legacy, _root);
        try
        {
            w.Show(); Control<TextBox>(w, "Composer").Text = "first raw prompt";
            var task = w.SendAsync(); await Until(() => session.ListIds().Any());
            var first = session.ListIds().Single(); await Until(() => session.IsBusy(first));
            Control<TextBox>(w, "Composer").Text = "first draft";
            Control<Button>(w, "NewButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var second = await session.CreateAsync("second prompt"); session.Preferences(second.WorkstreamId).Draft = "second draft";
            await RefreshList(w); Control<ComboBox>(w, "Workstreams").SelectedValue = second.WorkstreamId;
            await Until(() => Control<TextBox>(w, "Composer").Text == "second draft");
            pending.SetResult(Success(Response("first reply"))); await task;
            Assert.DoesNotContain("first reply", Control<TextBox>(w, "Transcript").Text);
            Assert.Equal("second draft", Control<TextBox>(w, "Composer").Text);
            Control<ComboBox>(w, "Workstreams").SelectedValue = first;
            await Until(() => Control<TextBox>(w, "Transcript").Text.Contains("first reply"));
            Assert.Equal("first draft", Control<TextBox>(w, "Composer").Text);
            Assert.Single((await session.OpenAsync(first)).Turns, t => t.Role == "user");
        }
        finally { pending.TrySetResult(Success(Response("cleanup"))); w.Close(); }
    });
    [Fact]
    public async Task CancellationIsConfirmedByCore_AndReopenDoesNotReplay()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new Adapter(async (_, token) => { entered.SetResult(); await Task.Delay(Timeout.Infinite, token); return Success(Response("unreachable")); });
        var session = Session(adapter); var stream = await session.CreateAsync("cancel me");
        var task = session.SendAsync(stream.WorkstreamId, null, Config, false); await entered.Task;
        session.Cancel(stream.WorkstreamId); await task;
        Assert.Equal(CallStatus.Cancelled, (await session.OpenAsync(stream.WorkstreamId)).Calls.Single().Status);
        Assert.Equal(CallStatus.Cancelled, (await Session(adapter).OpenAsync(stream.WorkstreamId)).Calls.Single().Status);
    }
    [Fact]
    public Task Gui_SwitchDuringInitialPersistence_DoesNotStealSelectionOrTarget() => GuiHardeningTests.OnUi(async () =>
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var block = false;
        var adapter = new Adapter((_, _) => Task.FromResult(Success(Response("first answer"))));
        var session = new WorkbenchSession(_root, _ =>
        {
            var store = new ConversationStore(_root);
            store.BeforeWrite = _ => { if (block) { block = false; entered.SetResult(); Assert.True(release.Wait(TimeSpan.FromSeconds(12))); } };
            return new(store, new(), adapter);
        });
        var second = await session.CreateAsync("existing workstream"); session.Preferences(second.WorkstreamId).Draft = "existing draft";
        using var legacy = new IssueCoordinator(new(_root), new(), new HardeningTests.Cred(), adapter);
        var w = new WorkbenchWindow(session, legacy, _root);
        try
        {
            w.Show(); await RefreshList(w);
            Control<TextBox>(w, "Composer").Text = "new workstream raw";
            Control<TextBox>(w, "TargetBox").Text = _target;
            block = true; var sending = w.SendAsync(); await entered.Task;
            Control<ComboBox>(w, "Workstreams").SelectedValue = second.WorkstreamId;
            Assert.Equal("existing draft", Control<TextBox>(w, "Composer").Text);
            release.Set(); await sending;
            await Until(() => Control<TextBox>(w, "Transcript").Text.Contains("existing workstream"));
            Assert.DoesNotContain("first answer", Control<TextBox>(w, "Transcript").Text);
            Assert.Equal("existing draft", Control<TextBox>(w, "Composer").Text);
            var first = session.ListIds().Single(id => id != second.WorkstreamId);
            Assert.Equal(_target, session.Preferences(first).TargetPath);
            Assert.Empty(session.Preferences(second.WorkstreamId).TargetPath);
        }
        finally { release.Set(); w.Close(); }
    });
    [Fact]
    public async Task QuickFixChange_IsNotAuthority_AndCoreBlocksPreparedBaselineDrift()
    {
        var adapter = new Adapter((request, _) => Task.FromResult(Success(new("Handoff", "Chốt", FormationAction.REQUEST_EXECUTION,
            Handoff: Handoff(JsonNode.Parse(request.UserPayload)!)))));
        var coordinator = new ConversationCoordinator(new(_root), new(), adapter, executionClient: new Execution(_script));
        var stream = await coordinator.CreateAsync("chốt và chạy"); var user = stream.Turns.Single();
        var binding = new ExecutionBinding(new("local", _target, true), ["src"], ["src/task.txt"], ExecutionAuthority.Bind(user,
            ExecutionPermission.Inspect | ExecutionPermission.Edit | ExecutionPermission.Test));
        var formation = await coordinator.RespondAsync(stream.WorkstreamId, Config, executionBinding: binding);
        var prepared = await coordinator.PrepareExecutionAsync(stream.WorkstreamId, formation.Call.CallId);
        // A direct shell change, outside every Revamp invocation.
        using var shell = Process.Start(new ProcessStartInfo(EvidenceAcquisitionTests.Python)
        { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "-c", "from pathlib import Path; Path('src/task.txt').write_text('quick-fix')" }, WorkingDirectory = _target });
        await shell!.WaitForExitAsync(); Assert.Equal(0, shell.ExitCode);
        var result = await coordinator.ExecutePreparedAsync(stream.WorkstreamId, prepared.RunId, Config);
        Assert.Contains("EXECUTION_BASELINE_DRIFT", result.Run!.StopReason);
        Assert.Equal(ExecutionTaskOutcome.Blocked, result.Run.TaskOutcome);
        Assert.Equal(ExecutionVerification.NotRun, result.Run.Verification);
        Assert.Equal("quick-fix", File.ReadAllText(Path.Combine(_target, "src", "task.txt")));
    }
    [Fact]
    public Task Gui_TerminalFailureDoesNotBreakChat() => GuiHardeningTests.OnUi(async () =>
    {
        var adapter = new Adapter((_, _) => Task.FromResult(Success(Response("chat still works"))));
        var session = Session(adapter); var stream = await session.CreateAsync("hello");
        using var legacy = new IssueCoordinator(new(_root), new(), new HardeningTests.Cred(), adapter);
        var w = new WorkbenchWindow(session, legacy, _root);
        try
        {
            w.Show(); await RefreshList(w); Control<ComboBox>(w, "Workstreams").SelectedValue = stream.WorkstreamId;
            await w.RefreshCurrentAsync();
            Control<Button>(w, "TerminalButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Contains("Terminal không hoạt động", Control<TextBlock>(w, "OperationStatus").Text);
            Control<TextBox>(w, "Composer").Text = "continue"; await w.SendAsync();
            Assert.Contains("chat still works", Control<TextBox>(w, "Transcript").Text);
            Assert.Empty((await session.OpenAsync(stream.WorkstreamId)).Executions);
        }
        finally { w.Close(); }
    });
    [Fact]
    public Task Gui_CompactWindowWithConfigurationAndLogs_RemainsScrollable() => GuiHardeningTests.OnUi(async () =>
    {
        var adapter = new Adapter((_, _) => Task.FromResult(Success(Response("ok"))));
        using var legacy = new IssueCoordinator(new(_root), new(), new HardeningTests.Cred(), adapter);
        var w = new WorkbenchWindow(Session(adapter), legacy, _root) { Width = 850, Height = 600 };
        try
        {
            w.Show(); Control<Expander>(w, "ConfigurationDisclosure").IsExpanded = true;
            Control<Expander>(w, "LogDrawer").IsExpanded = true;
            w.UpdateLayout(); await Task.Yield(); w.UpdateLayout();
            var scroller = Control<ScrollViewer>(w, "WorkbenchScroller");
            Assert.True(scroller.ScrollableHeight > 0);
            var layout = (System.Windows.Controls.Grid)scroller.Content;
            Assert.True(Control<TextBox>(w, "Transcript").ActualHeight > 80,
                $"transcript={Control<TextBox>(w, "Transcript").ActualHeight}; layout={layout.ActualHeight}; min={layout.MinHeight}; rows={string.Join(",", layout.RowDefinitions.Select(r => r.ActualHeight))}");
            scroller.ScrollToBottom(); w.UpdateLayout();
            var send = Control<Button>(w, "SendButton");
            var bottom = send.TranslatePoint(new Point(0, send.ActualHeight), scroller);
            Assert.InRange(bottom.Y, 0, scroller.ActualHeight);
            var visualRoot = Environment.GetEnvironmentVariable("REVAMP_M4_VISUAL_ROOT");
            if (!string.IsNullOrWhiteSpace(visualRoot))
            {
                Directory.CreateDirectory(visualRoot);
                Capture(w, Path.Combine(visualRoot, "compact.png"));
                w.Width = 1400; w.Height = 900; Control<Expander>(w, "ConfigurationDisclosure").IsExpanded = false;
                scroller.ScrollToTop(); w.UpdateLayout(); Capture(w, Path.Combine(visualRoot, "wide.png"));
            }
        }
        finally { w.Close(); }
    });
    [Theory]
    [InlineData(AdapterOutcomeKind.TimedOut, CallStatus.TimedOut)]
    [InlineData(AdapterOutcomeKind.Cancelled, CallStatus.Cancelled)]
    [InlineData(AdapterOutcomeKind.TransportError, CallStatus.Failed)]
    [InlineData(AdapterOutcomeKind.InvalidResponse, CallStatus.Failed)]
    public Task Gui_BackendFailureRetainsSpecificStatusAndError(AdapterOutcomeKind kind, CallStatus status) => GuiHardeningTests.OnUi(async () =>
    {
        var adapter = new Adapter((_, _) => Task.FromResult(new AdapterCallOutcome(kind, null, null, null,
            "SPECIFIC_" + kind, "Chi tiết lỗi có nguồn", "", "")));
        var session = Session(adapter);
        using var legacy = new IssueCoordinator(new(_root), new(), new HardeningTests.Cred(), adapter);
        var w = new WorkbenchWindow(session, legacy, _root);
        try
        {
            w.Show(); Control<TextBox>(w, "Composer").Text = "raw prompt"; await w.SendAsync();
            Assert.Contains(status.ToString(), Control<TextBox>(w, "CurrentProjection").Text);
            Assert.Contains("SPECIFIC_" + kind, Control<TextBlock>(w, "OperationStatus").Text);
            Control<ListBox>(w, "HistoryList").SelectedIndex = 0;
            Assert.Contains("Chi tiết lỗi có nguồn", Control<TextBox>(w, "HistoricalProjection").Text);
            Assert.True(Control<Button>(w, "SendButton").IsEnabled);
        }
        finally { w.Close(); }
    });
    private static void Capture(Window w, string path)
    {
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(w); var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var output = File.Create(path); encoder.Save(output);
    }
    [Fact]
    public async Task NativeTerminal_HasRealConsoleHandles_AndQuickFixDoesNotTouchCore()
    {
        var adapter = new Adapter((request, _) =>
        {
            var payload = JsonNode.Parse(request.UserPayload)!;
            var last = payload["turns"]!.AsArray().Last()!;
            if (last["role"]!.GetValue<string>() == "evidence") return Task.FromResult(Success(Response("Đã đọc lại target sau quick-fix.")));
            Assert.Contains("app:external-terminal-notice", request.UserPayload);
            return Task.FromResult(Success(new("Cần đọc lại target.", "Freshness chưa được xác nhận", FormationAction.REQUEST_TARGET_EVIDENCE,
                EvidenceRequest: new("Nội dung hiện tại sau terminal", "local", "src/task.txt", "source", "READ_ONLY"))));
        });
        var session = Session(adapter); var stream = await session.CreateAsync("keep authority unchanged");
        var before = JsonSerializer.Serialize(await session.OpenAsync(stream.WorkstreamId), JsonDefaults.Options);
        var script = Path.Combine(_target, "terminal-smoke.py");
        File.WriteAllText(script, "import sys,json,pathlib\npathlib.Path('terminal-result.json').write_text(json.dumps(dict(stdin=sys.stdin.isatty(),stdout=sys.stdout.isatty(),stderr=sys.stderr.isatty())))\npathlib.Path('src/task.txt').write_text('terminal quick-fix')\n");
        var spec = InteractiveTerminal.CreateStartInfo(_target);
        spec.ArgumentList.Add("-Command");
        spec.ArgumentList.Add("& '" + EvidenceAcquisitionTests.Python.Replace("'", "''") + "' './terminal-smoke.py'; exit $LASTEXITCODE");
        using var process = Process.Start(spec)!;
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, process.ExitCode);
        var terminal = JsonNode.Parse(File.ReadAllText(Path.Combine(_target, "terminal-result.json")))!;
        Assert.True(terminal["stdin"]!.GetValue<bool>());
        Assert.True(terminal["stdout"]!.GetValue<bool>());
        Assert.True(terminal["stderr"]!.GetValue<bool>());
        Assert.Equal("terminal quick-fix", File.ReadAllText(Path.Combine(_target, "src", "task.txt")));
        Assert.Equal(before, JsonSerializer.Serialize(await session.OpenAsync(stream.WorkstreamId), JsonDefaults.Options));
        Configure(session, stream.WorkstreamId);
        session.Preferences(stream.WorkstreamId).ExternalTerminalOpened = true;
        await session.SendAsync(stream.WorkstreamId, "Tiếp tục kiểm tra target hiện tại sau quick-fix; chỉ đọc.", Config, false);
        var resumed = await session.OpenAsync(stream.WorkstreamId);
        Assert.Equal("terminal quick-fix", resumed.Inspections.Single().Findings!.ObservedEvidence);
        Assert.Empty(resumed.Executions);
        Assert.All(resumed.Calls, c => Assert.Null(c.ExecutionBaseline!.Binding.Authority));
    }
    private sealed class FileCredentials(string path) : ICredentialStore
    {
        public string? ReadSecret(string targetName) => File.ReadLines(path).First(l => l.StartsWith("OPENAI_API_KEY=", StringComparison.Ordinal))["OPENAI_API_KEY=".Length..].Trim().Trim('"', '\'');
        public bool IsReadable(string targetName) => File.Exists(path);
        public void WriteSecret(string targetName, string userName, string secret) => throw new NotSupportedException();
        public bool DeleteSecret(string targetName) => throw new NotSupportedException();
    }
    [Fact, Trait("Category", "LiveSmoke")]
    public Task Gui_LiveSynthetic_ApiEvidenceHandoffCliMutationAndInterpretation() => GuiHardeningTests.OnUi(async () =>
    {
        var envFile = Environment.GetEnvironmentVariable("REVAMP_M4_ENV_FILE");
        var campaign = Environment.GetEnvironmentVariable("REVAMP_M4_LIVE_ROOT");
        Assert.False(string.IsNullOrWhiteSpace(envFile)); Assert.False(string.IsNullOrWhiteSpace(campaign));
        Assert.False(Directory.Exists(campaign)); Directory.CreateDirectory(campaign!);
        var package = Path.Combine(campaign!, "synthetic-package"); Directory.CreateDirectory(package);
        var entries = new List<object>();
        foreach (var key in new[] { "core", "history", "architecture", "verification", "handoff" })
        {
            var bytes = Encoding.UTF8.GetBytes(key == "core" ? "Reason from available evidence. Answer in Vietnamese. Preserve user authority and constraints. Never invent work or verification." : "Synthetic reference.");
            File.WriteAllBytes(Path.Combine(package, key + ".txt"), bytes);
            entries.Add(new { key, canonical_relative_path = "synthetic/" + key, packaged_resource_path = key + ".txt", byte_size = bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() });
        }
        File.WriteAllText(Path.Combine(package, "manifest.json"), JsonSerializer.Serialize(new { repository_head = "synthetic-only", package_version = "fixture", files = entries }));
        var credentials = new FileCredentials(envFile!); using var adapter = new OpenAiResponsesAdapter(credentials);
        var loader = new SemanticPackageLoader(package); var root = Path.Combine(campaign!, "data");
        var session = new WorkbenchSession(root, p => new(new(root), loader, adapter,
            new CodexReadOnlyInspectionClient(p.CodexPath), new CodexExecutionClient(p.CodexPath)));
        using var legacy = new IssueCoordinator(new(root), loader, credentials, adapter);
        legacy.SaveConfig(new() { MaxContextChars = 300_000, TimeoutSeconds = 300 });
        var w = new WorkbenchWindow(session, legacy, root);
        try
        {
            w.Show();
            Control<TextBox>(w, "TargetBox").Text = _target; Control<TextBox>(w, "ClientBox").Text = EvidenceAcquisitionTests.Codex;
            Control<TextBox>(w, "ScopeBox").Text = "src"; Control<TextBox>(w, "DependenciesBox").Text = "src/task.txt";
            Control<CheckBox>(w, "InspectPermission").IsChecked = true;
            Control<TextBox>(w, "Composer").Text = "Hãy kiểm tra source trong target đã bind và đề xuất sửa nội dung task thành after. Tôi chưa cung cấp source; cần đọc target trước, chưa được sửa hay chạy test. Có thể dùng Python: " + EvidenceAcquisitionTests.Python;
            await w.SendAsync(); var id = session.ListIds().Single(); var stream = await session.OpenAsync(id);
            Assert.NotEmpty(stream.Inspections); Assert.All(stream.Inspections, r => Assert.Equal(InspectionStatus.Completed, r.Status));
            Assert.Equal(CallStatus.Completed, stream.Calls.Last().Status);
            Assert.Contains("reasoner", Control<TextBox>(w, "Transcript").Text);
            Control<TextBox>(w, "Composer").Text = "Correction: giữ nguyên tên file và cấu trúc, chỉ đổi nội dung task thành after. Chưa chạy.";
            await w.SendAsync(); stream = await session.OpenAsync(id); Assert.Equal(CallStatus.Completed, stream.Calls.Last().Status);
            Control<TextBox>(w, "Composer").Text = "Chốt phương án đó, tạo handoff tự đủ; chưa thực thi.";
            await w.SendAsync(); stream = await session.OpenAsync(id);
            Assert.Equal(ExecutionProcessState.Prepared, stream.Executions.Last().ProcessState);
            Assert.False(stream.Executions.Last().ExecutionRequested);
            Assert.Equal("before", File.ReadAllText(Path.Combine(_target, "src", "task.txt")));
            Control<TextBox>(w, "Composer").Text = "Chốt và áp dụng phương án đó ngay; chỉ sửa src/task.txt thành after và kiểm tra bằng Python rằng nội dung đúng after. Chỉ local edit/test, không stage/commit/push/deploy.";
            Control<CheckBox>(w, "ExecutionPermission").IsChecked = true;
            await w.SendAsync(); stream = await session.OpenAsync(id); var run = stream.Executions.Last();
            Assert.Equal(ExecutionProcessState.Completed, run.ProcessState);
            Assert.True(run.TaskOutcome is ExecutionTaskOutcome.Succeeded or ExecutionTaskOutcome.Partial);
            Assert.Contains($"Task: {run.TaskOutcome}", Control<TextBox>(w, "ExecutionProjection").Text);
            Assert.NotNull(run.Report);
            Assert.Contains($"Verification: {run.Verification}", Control<TextBox>(w, "ExecutionProjection").Text);
            Assert.Equal("after", File.ReadAllText(Path.Combine(_target, "src", "task.txt")).Trim());
            Assert.Equal(FormationAction.RESPOND, stream.Turns.Last().Output!.Action);
            Assert.Contains("cli-execution:", stream.Calls.Last().Request.UserPayload);
            Control<Expander>(w, "LogDrawer").IsExpanded = true; await w.RefreshCurrentAsync();
            Assert.Contains("stdout:", Control<TextBox>(w, "RawLogs").Text);
            File.WriteAllText(Path.Combine(campaign!, "gui-transcript.txt"), Control<TextBox>(w, "Transcript").Text);
            File.WriteAllText(Path.Combine(campaign!, "gui-execution.txt"), Control<TextBox>(w, "ExecutionProjection").Text);
            w.UpdateLayout();
            Capture(w, Path.Combine(campaign!, "workbench.png"));
            var secret = credentials.ReadSecret("")!;
            foreach (var file in Directory.EnumerateFiles(campaign!, "*.json", SearchOption.AllDirectories)) Assert.DoesNotContain(secret, File.ReadAllText(file));
        }
        finally { w.Close(); }
    });
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
