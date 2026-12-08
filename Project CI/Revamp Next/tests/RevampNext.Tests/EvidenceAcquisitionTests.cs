using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class EvidenceAcquisitionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "revamp-m2-" + Guid.NewGuid().ToString("N"));
    private readonly string _target;
    private readonly string _script;
    internal static string Python => Environment.GetEnvironmentVariable("REVAMP_M2_PYTHON")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python", "Python311", "python.exe");
    internal static string Codex => Environment.GetEnvironmentVariable("REVAMP_M2_CODEX")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@openai", "codex",
            "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe");
    private static AppConfig Config => new() { ConfiguredModelId = "fixture-model", MaxContextChars = 250_000 };
    private InspectionTarget Target => new("local", _target, true);
    private static TargetEvidenceRequest Request(string scope = "relevant source", string question = "What does the implementation do?") =>
        new(question, "local", scope, "source behavior", "READ_ONLY");
    private static AdapterCallOutcome Output(FormationOutput output) => new(AdapterOutcomeKind.Success, null, null, null,
        null, null, "", "", output);
    private static FormationOutput Need(TargetEvidenceRequest? request = null) =>
        new("Cần kiểm nguồn hiện tại.", "Chưa có evidence target.", FormationAction.REQUEST_TARGET_EVIDENCE, EvidenceRequest: request ?? Request());

    private sealed class Adapter(Func<ReasonerInvocationRequest, AdapterCallOutcome> reply) : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public List<ReasonerInvocationRequest> Requests { get; } = [];
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) => ("fixture", "{}");
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken)
        { Requests.Add(request); return Task.FromResult(reply(request)); }
    }

    private sealed class PythonClient(string script, string mode, bool sandbox = false) : IInspectionCliClient
    {
        public string Identity => sandbox ? "fixture / real Codex Windows sandbox" : "fixture / test process only";
        public InspectionProcessSpec Prepare(InspectionTarget target, TargetEvidenceRequest request)
        {
            var args = new[] { script, mode };
            return sandbox ? new(Codex, new[] { "sandbox", "-P", ":read-only", "-c", "windows.sandbox=\"elevated\"", "-C", target.RootPath, "--", Python }
                .Concat(args).ToArray(), target.RootPath, InspectionContract.Prompt(request), "real Windows read-only sandbox")
                : new(Python, args, target.RootPath, InspectionContract.Prompt(request), "TEST_ONLY: no enforcement claimed");
        }
        public InspectionFindings Parse(string stdout) => InspectionContract.ParseFindings(stdout);
    }

    public EvidenceAcquisitionTests()
    {
        _target = Path.Combine(_root, "target");
        Directory.CreateDirectory(_target);
        File.WriteAllText(Path.Combine(_target, "source.txt"), "traffic=180; SQLite; local only");
        _script = Path.Combine(_target, "inspect.py");
        File.WriteAllText(_script, """
            import sys,json,pathlib,time
            mode=sys.argv[1]
            request=sys.stdin.read()
            if mode=='nonzero':
                print('CLI failure',file=sys.stderr); sys.exit(7)
            if mode=='invalid':
                print('not json'); sys.exit(0)
            if mode=='hang':
                print('started',flush=True); time.sleep(30)
            if mode=='slow': time.sleep(0.5)
            if mode=='flood':
                while True: print('x'*10000,flush=True)
            if mode=='both':
                sys.stderr.write('e'*70000); sys.stderr.flush()
            denied=False
            if mode=='denywrite':
                try: pathlib.Path('source.txt').write_text('MUTATED')
                except PermissionError: denied=True
                if not denied: sys.exit(9)
            print(json.dumps({'observed_evidence':pathlib.Path('source.txt').read_text(),
                'source_anchors':['source.txt:1'],'unknowns':['runtime not executed'],
                'reported_conflicts':[], 'limitations':['write_denied='+str(denied)]}))
            """);
    }

    private ConversationCoordinator Coordinator(ConversationStore store, IReasonerAdapter adapter, string mode = "ok", bool sandbox = false) =>
        new(store, new SemanticPackageLoader(), adapter, new PythonClient(_script, mode, sandbox));

    [Fact]
    public async Task ProcessEvidence_ResumesAutomatically_WithAppBindingAndProvenance()
    {
        var calls = 0;
        var adapter = new Adapter(request =>
        {
            if (++calls == 1) return Output(Need());
            var payload = JsonNode.Parse(request.UserPayload)!;
            var turn = payload["turns"]!.AsArray().Last()!;
            Assert.Equal("evidence", turn["role"]!.GetValue<string>());
            var evidence = JsonNode.Parse(turn["evidence"]![0]!["content"]!.GetValue<string>())!;
            Assert.Contains("CLI inspection", evidence["source"]!.GetValue<string>());
            Assert.Equal(_target, evidence["target"]!.GetValue<string>());
            Assert.Equal("relevant source", evidence["scope"]!.GetValue<string>());
            Assert.Equal("Completed", evidence["completionStatus"]!.GetValue<string>());
            Assert.Contains("traffic=180", evidence["findings"]!["observedEvidence"]!.GetValue<string>());
            Assert.NotEmpty(evidence["findings"]!["limitations"]!.AsArray());
            return Output(new("CLI báo traffic 180; chưa chạy runtime.", "SQLite; local only; traffic 180; evidence là báo cáo CLI.", FormationAction.RESPOND));
        });
        var store = new ConversationStore(_root);
        var coordinator = Coordinator(store, adapter, "both");
        var stream = await coordinator.CreateAsync("Ứng dụng này có overdesign không?");
        var report = await coordinator.RespondWithEvidenceAsync(stream.WorkstreamId, Config, Target);
        Assert.Null(report.Blocker);
        Assert.Equal(2, calls);
        var run = Assert.Single(report.Runs);
        Assert.Equal(InspectionStatus.Completed, run.Status);
        Assert.True(run.Process!.Stderr.Length >= 70000);
        Assert.Equal(_target, run.Invocation.WorkingDirectory);
        Assert.DoesNotContain("Ứng dụng này có overdesign", run.Invocation.StandardInput);
        var reopened = await Coordinator(new(_root), adapter).OpenAsync(stream.WorkstreamId);
        Assert.Equal(4, reopened.Turns.Count);
        Assert.Contains("traffic 180", reopened.Snapshot!.State);
        Assert.Equal(InspectionStatus.Completed, reopened.Inspections.Single().Status);
        Assert.Equal(2, calls); // reopening cannot invoke API or CLI.
    }

    [Fact]
    public async Task ActualReadOnlySandbox_DeniesMutation_AndTargetFingerprintIsUnchanged()
    {
        var calls = 0;
        var adapter = new Adapter(_ => Output(++calls == 1 ? Need() : new("Đã nhận evidence chỉ đọc.", "traffic 180", FormationAction.RESPOND)));
        var coordinator = Coordinator(new(_root), adapter, "denywrite", true);
        var before = Fingerprint(_target);
        var stream = await coordinator.CreateAsync("Kiểm hiện trạng.");
        var result = await coordinator.RespondWithEvidenceAsync(stream.WorkstreamId, Config, Target);
        Assert.Null(result.Blocker);
        Assert.Equal(before, Fingerprint(_target));
        Assert.Contains("write_denied=True", result.Runs.Single().Findings!.Limitations);
        Assert.Equal(0, result.Runs.Single().Process!.ExitCode);
    }

    [Theory]
    [InlineData("nonzero", "INSPECTION_FAILED_OR_CANCELLED")]
    [InlineData("invalid", "INVALID_INSPECTION_OUTPUT")]
    [InlineData("hang", "INSPECTION_TIMED_OUT")]
    [InlineData("flood", "INSPECTION_OUTPUT_LIMIT")]
    public async Task FailedInspection_NeverCreatesEvidence_AndConversationRemainsUsable(string mode, string code)
    {
        var adapter = new Adapter(_ => Output(Need()));
        var coordinator = Coordinator(new(_root), adapter, mode);
        var stream = await coordinator.CreateAsync("Thiếu source.");
        var report = await coordinator.RespondWithEvidenceAsync(stream.WorkstreamId, Config, Target,
            inspectionTimeoutSeconds: mode == "hang" ? 1 : 10, maxOutputChars: 5000);
        Assert.Contains(code, report.Blocker);
        Assert.Equal(InspectionStatus.Failed, report.Runs.Single().Status);
        var reopened = await coordinator.OpenAsync(stream.WorkstreamId);
        Assert.DoesNotContain(reopened.Turns, t => t.Role == "evidence");
        await coordinator.AppendUserAsync(stream.WorkstreamId, "Tôi cung cấp source thay thế.", [new("user:source", "traffic=180")]);
        var fallback = new ConversationCoordinator(new(_root), new SemanticPackageLoader(),
            new Adapter(_ => Output(new("Đã nhận source user.", "traffic 180", FormationAction.RESPOND))));
        Assert.True((await fallback.RespondAsync(stream.WorkstreamId, Config)).WasPromotedToCurrent);
    }

    [Fact]
    public async Task Cancellation_IsDurable_AndNoEvidenceIsInvented()
    {
        var coordinator = Coordinator(new(_root), new Adapter(_ => Output(Need())), "hang");
        var stream = await coordinator.CreateAsync("Thiếu evidence.");
        using var cts = new CancellationTokenSource();
        var task = coordinator.RespondWithEvidenceAsync(stream.WorkstreamId, Config, Target, cts.Token);
        await WaitForRunning(coordinator, stream.WorkstreamId);
        cts.Cancel();
        var report = await task;
        Assert.Equal(InspectionStatus.Cancelled, report.Runs.Single().Status);
        var reopened = await Coordinator(new(_root), new Adapter(_ => throw new Exception("must not replay"))).OpenAsync(stream.WorkstreamId);
        Assert.Equal(InspectionStatus.Cancelled, reopened.Inspections.Single().Status);
        Assert.DoesNotContain(reopened.Turns, t => t.Role == "evidence");
    }

    [Fact]
    public async Task RestartDuringProcess_MarksInterrupted_NoReplayOrLateRevival()
    {
        var adapter = new Adapter(_ => Output(Need()));
        var coordinator = Coordinator(new(_root), adapter, "hang");
        var stream = await coordinator.CreateAsync("Thiếu evidence.");
        using var cts = new CancellationTokenSource();
        var task = coordinator.RespondWithEvidenceAsync(stream.WorkstreamId, Config, Target, cts.Token);
        await WaitForRunning(coordinator, stream.WorkstreamId);
        var restarted = Coordinator(new(_root), adapter);
        var reopened = await restarted.OpenAsync(stream.WorkstreamId);
        Assert.Equal(InspectionStatus.Interrupted, reopened.Inspections.Single().Status);
        cts.Cancel();
        Assert.Contains("INTERRUPTED", (await task).Blocker);
        var retry = await restarted.RespondWithEvidenceAsync(stream.WorkstreamId, Config, Target);
        Assert.Contains("REPEATED_EVIDENCE_REQUEST", retry.Blocker);
        Assert.Single(adapter.Requests);
        Assert.DoesNotContain((await restarted.OpenAsync(stream.WorkstreamId)).Turns, t => t.Role == "evidence");
    }

    [Fact]
    public async Task LateInspectionAfterNewUserInput_IsHistorical_AndCannotResumeFormation()
    {
        var coordinator = Coordinator(new(_root), new Adapter(_ => Output(Need())), "slow");
        var stream = await coordinator.CreateAsync("A");
        using var cts = new CancellationTokenSource();
        var task = coordinator.RespondWithEvidenceAsync(stream.WorkstreamId, Config, Target, cts.Token, inspectionTimeoutSeconds: 10);
        await WaitForRunning(coordinator, stream.WorkstreamId);
        await coordinator.AppendUserAsync(stream.WorkstreamId, "B correction");
        var result = await task;
        Assert.NotNull(result.Blocker);
        var reopened = await coordinator.OpenAsync(stream.WorkstreamId);
        Assert.Equal(InspectionStatus.Completed, reopened.Inspections.Single().Status);
        Assert.False(reopened.Turns.Last().Accepted);
        Assert.Equal("B correction", reopened.Turns.Last(t => t.Role == "user").Text);
        Assert.Single(reopened.Calls);
    }

    [Fact]
    public async Task RepeatedEvidenceRequest_IsBlocked_ButDifferentScopeCanRun()
    {
        var calls = 0;
        var adapter = new Adapter(_ => Output(Need(Request(++calls == 1 ? "source A" : "source B", "question " + calls))));
        var coordinator = Coordinator(new(_root), adapter);
        var stream = await coordinator.CreateAsync("inspect");
        var report = await coordinator.RespondWithEvidenceAsync(stream.WorkstreamId, Config, Target);
        Assert.Contains("REPEATED_EVIDENCE_REQUEST", report.Blocker);
        Assert.Equal(2, report.Runs.Count);
        Assert.Equal(3, calls);
        Assert.All(report.Runs, r => Assert.Equal(InspectionStatus.Completed, r.Status));
    }

    [Fact]
    public async Task BindingMismatchOrMissingAuthority_DoesNotStartProcess()
    {
        foreach (var request in new[] { Request() with { TargetId = "other" }, Request() })
        {
            var coordinator = Coordinator(new(_root), new Adapter(_ => Output(Need(request))));
            var stream = await coordinator.CreateAsync("inspect");
            var target = request.TargetId == "other" ? Target : Target with { ReadOnlyAuthorized = false };
            var report = await coordinator.RespondWithEvidenceAsync(stream.WorkstreamId, Config, target);
            Assert.NotNull(report.Blocker);
            Assert.Empty((await coordinator.OpenAsync(stream.WorkstreamId)).Inspections);
        }
    }

    [Fact]
    public async Task CommitFailure_DoesNotAdoptOrphanEvidenceOnRestart()
    {
        var store = new ConversationStore(_root);
        var coordinator = Coordinator(store, new Adapter(_ => Output(Need())));
        var stream = await coordinator.CreateAsync("inspect");
        store.BeforeWrite = path =>
        {
            if (!path.EndsWith("conversation.json")) return;
            var artifactDir = Path.Combine(Path.GetDirectoryName(path)!, "inspections");
            if (Directory.Exists(artifactDir) && Directory.GetFiles(artifactDir).Any(p => AtomicFileStore.ReadJson<InspectionRun>(p).Status == InspectionStatus.Completed))
                throw new IOException("simulated evidence commit failure");
        };
        await Assert.ThrowsAsync<IOException>(() => coordinator.RespondWithEvidenceAsync(stream.WorkstreamId, Config, Target));
        var restarted = Coordinator(new(_root), new Adapter(_ => throw new Exception("must not replay")));
        var reopened = await restarted.OpenAsync(stream.WorkstreamId);
        Assert.Equal(InspectionStatus.Interrupted, reopened.Inspections.Single().Status);
        Assert.DoesNotContain(reopened.Turns, t => t.Role == "evidence");
    }

    [Fact]
    public void ModelCannotSupplyExecutableArgumentsOrAuthority()
    {
        var good = """{"reply":"cần nguồn","state":"unknown","action":"REQUEST_TARGET_EVIDENCE","evidence_request":{"question":"what?","target_id":"local","scope":"source","evidence_kind":"behavior","authority":"READ_ONLY"}}""";
        Assert.Equal(FormationAction.REQUEST_TARGET_EVIDENCE, FormationContract.Parse(good).Action);
        Assert.Throws<InvalidWorkProductException>(() => FormationContract.Parse(good.Replace("READ_ONLY", "EXECUTE")));
        Assert.Throws<InvalidWorkProductException>(() => FormationContract.Parse(good.Replace("\"question\":", "\"executable\":\"cmd.exe\",\"question\":")));
        var spec = new CodexReadOnlyInspectionClient(Codex).Prepare(Target, Request());
        Assert.Contains("read-only", spec.Arguments);
        Assert.Contains("approval_policy=\"never\"", spec.Arguments);
        Assert.DoesNotContain("--dangerously-bypass-approvals-and-sandbox", spec.Arguments);
    }

    private static async Task WaitForRunning(ConversationCoordinator coordinator, string id)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!(await coordinator.OpenAsync(id)).Inspections.Any(r => r.Status == InspectionStatus.Running))
            await Task.Delay(20, cts.Token);
    }

    internal static string Fingerprint(string root) => string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .OrderBy(p => p, StringComparer.Ordinal).Select(p => Path.GetRelativePath(root, p) + ":" +
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))));

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
