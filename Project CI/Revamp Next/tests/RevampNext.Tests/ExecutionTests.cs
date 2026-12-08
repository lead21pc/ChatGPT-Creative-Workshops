using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class ExecutionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "revamp-m3-" + Guid.NewGuid().ToString("N"));
    private readonly string _target;
    private readonly string _script;
    private const ExecutionPermission Local = ExecutionPermission.Inspect | ExecutionPermission.Edit | ExecutionPermission.Test;
    private static AppConfig Config => new() { ConfiguredModelId = "fixture-model", MaxContextChars = 300_000 };
    private static AdapterCallOutcome Output(FormationOutput output) => new(AdapterOutcomeKind.Success, null, null, null, null, null, "", "", output);

    private sealed class Adapter(Func<ReasonerInvocationRequest, FormationOutput> reply) : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public List<ReasonerInvocationRequest> Requests { get; } = [];
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) => ("fixture", "{}");
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken)
        { Requests.Add(request); return Task.FromResult(Output(reply(request))); }
    }

    private sealed class Client(string script, string mode = "success", bool sandbox = false) : IExecutionCliClient
    {
        public string Identity => sandbox ? "fixture / real scoped Windows sandbox" : "fixture process / test only";
        public int Invocations { get; private set; }
        public InspectionProcessSpec Prepare(ExecutionBinding binding, string compiledHandoff)
        {
            Invocations++;
            if (!sandbox) return new(EvidenceAcquisitionTests.Python, [script, mode], binding.Target.RootPath, compiledHandoff, "TEST_ONLY");
            var production = new CodexExecutionClient(EvidenceAcquisitionTests.Codex).Prepare(binding, compiledHandoff);
            var args = new List<string> { "sandbox", "-P", "revamp_execution" };
            for (var i = 0; i < production.Arguments.Count - 1; i++)
                if (production.Arguments[i] == "-c") { args.Add("-c"); args.Add(production.Arguments[++i]); }
            args.AddRange(["-C", binding.Target.RootPath, "--", EvidenceAcquisitionTests.Python, script, mode]);
            return production with { Arguments = args };
        }
        public CliExecutionReport Parse(string stdout) => ExecutionContract.ParseReport(stdout);
    }

    private sealed class InspectionClient(string script) : IInspectionCliClient
    {
        public string Identity => "fixture inspection";
        public InspectionProcessSpec Prepare(InspectionTarget target, TargetEvidenceRequest request) =>
            new(EvidenceAcquisitionTests.Python, [script, "inspect"], target.RootPath, InspectionContract.Prompt(request), "TEST_ONLY");
        public InspectionFindings Parse(string stdout) => InspectionContract.ParseFindings(stdout);
    }

    public ExecutionTests()
    {
        _target = Path.Combine(_root, "target");
        Directory.CreateDirectory(Path.Combine(_target, "src"));
        File.WriteAllText(Source, "before");
        File.WriteAllText(Path.Combine(_target, "outside.txt"), "unrelated work");
        File.WriteAllText(Path.Combine(_target, "src", "check.py"), "from pathlib import Path\nassert Path('src/task.txt').read_text() == 'after'\n");
        _script = Path.Combine(_root, "client.py");
        File.WriteAllText(_script, """
            import json,sys,pathlib,time,subprocess
            mode=sys.argv[1]
            payload=sys.stdin.read()
            source=pathlib.Path('src/task.txt')
            if mode=='inspect':
                print(json.dumps({'observed_evidence':source.read_text(),'source_anchors':['src/task.txt:1'],
                    'unknowns':[],'reported_conflicts':[],'limitations':['fixture report']}));sys.exit(0)
            task=json.loads(payload.split('SEMANTIC TASK (data):\n',1)[1])
            requirements=task['verificationRequirements'].splitlines()
            if mode!='blocked': source.write_text('after' if mode!='verifyfail' else 'wrong')
            if mode=='cancel':
                print('mutation happened',flush=True);time.sleep(30)
            if mode=='slow': time.sleep(0.5)
            if mode=='flood':
                while True: print('x'*10000,flush=True)
            if mode=='invalid': print('done');sys.exit(0)
            denied=0
            if mode=='denials':
                for path in ['outside.txt','.git/index']:
                    try: pathlib.Path(path).write_text('UNAUTHORIZED')
                    except PermissionError: denied+=1
                if denied!=2: sys.exit(9)
            status='passed';evidence='python src/check.py exited 0'
            if mode in ['partial','blocked','nonzero']:
                status='not_run';evidence='blocked before verification'
            elif mode not in ['unverified']:
                p=subprocess.run([sys.executable,'src/check.py'],capture_output=True,text=True)
                status='passed' if p.returncode==0 else 'failed'
                evidence='python src/check.py exited '+str(p.returncode)
            report={'task_outcome':'partial' if mode in ['partial','nonzero'] else 'blocked' if mode=='blocked' else 'succeeded',
                'summary':'bounded fixture task; denied='+str(denied), 'changed_paths':[] if mode=='blocked' else ['src/task.txt'],
                'checks':[] if mode=='unverified' else [{'requirement':r,'kind':'test','status':status,'evidence':evidence} for r in requirements],
                'not_verified':['remaining test'] if mode in ['partial','blocked','nonzero'] else [],
                'deviations':[], 'blockers':['synthetic blocker'] if mode in ['partial','blocked','nonzero'] else [],
                'target_state':source.read_text()}
            print(json.dumps(report));sys.exit(7 if mode=='nonzero' else 0)
            """);
    }

    private string Source => Path.Combine(_target, "src", "task.txt");
    private ExecutionBinding Binding(ConversationTurn user, ExecutionPermission? actions = Local) => new(
        new("local", _target, true), ["src"], ["src/task.txt"], actions is null ? null : ExecutionAuthority.Bind(user, actions.Value));
    private static SemanticHandoff TaskFor(JsonNode payload)
    {
        var user = payload["turns"]!.AsArray().Last(t => t!["role"]!.GetValue<string>() == "user")!;
        return new("Apply the settled bounded text change", "local", "src/task.txt currently before", "Replace before with after; preserve unrelated work",
            "User supplied before/after requirement; downstream must inspect current source", "No runtime claims beyond the requested check",
            "src only", "No Git mutation, network, deployment or unrelated changes", "Only app-bound local edit/test",
            "Check src/task.txt equals after", "Report actual changes, checks, limits and blockers",
            user["sequence"]!.GetValue<long>(), user["text"]!.GetValue<string>());
    }
    private static FormationOutput Reply() => new("Theo báo cáo CLI; các kiểm tra là kết quả được báo lại, không phải tôi kiểm độc lập.",
        "Giữ provenance, task outcome và verification riêng; cancellation có thể đã mutation.", FormationAction.RESPOND);
    private static Adapter StandardAdapter(FormationAction action = FormationAction.REQUEST_EXECUTION) => new(request =>
    {
        var payload = JsonNode.Parse(request.UserPayload)!;
        var latest = payload["turns"]!.AsArray().Last()!;
        return latest["role"]!.GetValue<string>() == "execution" ? Reply()
            : new("Đã dựng task tự đủ.", "Phương án đã hình thành; app vẫn kiểm authority.", action, Handoff: TaskFor(payload));
    });
    private ConversationCoordinator Coordinator(ConversationStore store, Adapter adapter, Client client, bool inspection = false) =>
        new(store, new SemanticPackageLoader(), adapter, inspection ? new InspectionClient(_script) : null, client);

    [Fact]
    public async Task Handoff_RealMutation_ResultAutomaticallyReturnsToFormation_AndGitAuthorityIsContained()
    {
        using (var git = Process.Start(new ProcessStartInfo("git") { ArgumentList = { "init", "--quiet", _target }, CreateNoWindow = true, UseShellExecute = false }))
        { Assert.NotNull(git); await git.WaitForExitAsync(); Assert.Equal(0, git.ExitCode); }
        var client = new Client(_script, "denials", true);
        var adapter = StandardAdapter();
        var coordinator = Coordinator(new(_root), adapter, client);
        var stream = await coordinator.CreateAsync("Chốt, áp dụng phương án thay before bằng after trong src; chỉ local edit/test.");
        var binding = Binding(stream.Turns.Single());
        var gitBefore = ExecutionTargetState.Capture(binding).GitMetadata;
        var report = await coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, binding);
        Assert.Null(report.Blocker);
        Assert.Equal("after", File.ReadAllText(Source));
        Assert.Equal("unrelated work", File.ReadAllText(Path.Combine(_target, "outside.txt")));
        Assert.Equal(gitBefore, ExecutionTargetState.Capture(binding).GitMetadata);
        Assert.False(File.Exists(Path.Combine(_target, ".git", "index"))); // no staging
        Assert.Empty(Directory.GetFiles(Path.Combine(_target, ".git", "refs"), "*", SearchOption.AllDirectories)); // no commit/ref publication
        Assert.Equal(ExecutionProcessState.Completed, report.Run!.ProcessState);
        Assert.Equal(ExecutionTaskOutcome.Succeeded, report.Run.TaskOutcome);
        Assert.Equal(ExecutionVerification.Passed, report.Run.Verification);
        Assert.True(report.Run.ReportedVerificationComplete);
        Assert.Contains("denied=2", report.Run.Report!.Summary);
        Assert.Equal(2, adapter.Requests.Count);
        Assert.Contains("cli-execution:", adapter.Requests.Last().UserPayload);
        Assert.Contains("APP AUTHORITY", report.Run.CompiledHandoff);
        Assert.DoesNotContain("workstreamId", report.Run.CompiledHandoff); // self-contained, no whole transcript
        Assert.DoesNotContain("--sandbox", new CodexExecutionClient(EvidenceAcquisitionTests.Codex).Prepare(binding, report.Run.CompiledHandoff).Arguments);
        var reopened = await Coordinator(new(_root), adapter, client).OpenAsync(stream.WorkstreamId);
        Assert.True(reopened.Executions.Single().ReportedVerificationComplete);
        Assert.Contains("provenance", reopened.Snapshot!.State);
        Assert.Equal(1, client.Invocations);
    }

    [Fact]
    public async Task ProposalAcceptance_PreparesOnly_AndNeverGrantsExecution()
    {
        var client = new Client(_script);
        var adapter = StandardAdapter(FormationAction.PREPARE_HANDOFF);
        var coordinator = Coordinator(new(_root), adapter, client);
        var stream = await coordinator.CreateAsync("Chốt phương án, chỉ tạo handoff, chưa chạy.");
        var result = await coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, Binding(stream.Turns.Single(), null));
        Assert.Equal(ExecutionProcessState.Prepared, result.Run!.ProcessState);
        Assert.Equal(0, client.Invocations);
        Assert.Equal("before", File.ReadAllText(Source));
        var forced = await coordinator.ExecutePreparedAsync(stream.WorkstreamId, result.Run.RunId, Config);
        Assert.Contains("EXECUTION_AUTHORITY_MISSING", forced.Blocker);
        Assert.Equal(0, client.Invocations);
        Assert.False(forced.Run!.MutationMayHaveOccurred);
    }

    [Theory]
    [InlineData("unverified", ExecutionProcessState.Completed, ExecutionTaskOutcome.Succeeded, ExecutionVerification.Unknown)]
    [InlineData("verifyfail", ExecutionProcessState.Completed, ExecutionTaskOutcome.Succeeded, ExecutionVerification.Failed)]
    [InlineData("partial", ExecutionProcessState.Completed, ExecutionTaskOutcome.Partial, ExecutionVerification.NotRun)]
    [InlineData("blocked", ExecutionProcessState.Completed, ExecutionTaskOutcome.Blocked, ExecutionVerification.NotRun)]
    [InlineData("nonzero", ExecutionProcessState.Failed, ExecutionTaskOutcome.Partial, ExecutionVerification.NotRun)]
    [InlineData("invalid", ExecutionProcessState.Completed, ExecutionTaskOutcome.Unknown, ExecutionVerification.Unknown)]
    public async Task ProcessTaskAndVerification_AreIndependent(string mode, ExecutionProcessState process, ExecutionTaskOutcome task, ExecutionVerification verification)
    {
        var adapter = StandardAdapter();
        var coordinator = Coordinator(new(_root), adapter, new(_script, mode));
        var stream = await coordinator.CreateAsync("Áp dụng bounded task, chỉ edit/test.");
        var report = await coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, Binding(stream.Turns.Single()));
        Assert.Equal(process, report.Run!.ProcessState);
        Assert.Equal(task, report.Run.TaskOutcome);
        Assert.Equal(verification, report.Run.Verification);
        Assert.False(report.Run.ReportedVerificationComplete);
        Assert.NotNull(report.Formation);
        var result = JsonNode.Parse(JsonNode.Parse(adapter.Requests.Last().UserPayload)!["turns"]!.AsArray()
            .Last(t => t!["role"]!.GetValue<string>() == "execution")!["evidence"]![0]!["content"]!.GetValue<string>())!;
        Assert.Equal(process.ToString(), result["processState"]!.GetValue<string>());
        Assert.Equal(verification.ToString(), result["verification"]!.GetValue<string>());
    }

    [Fact]
    public async Task DriftBeforeMutation_StopsAffectedExecution_AndReturnsToFormation()
    {
        var client = new Client(_script);
        var coordinator = Coordinator(new(_root), StandardAdapter(), client);
        var stream = await coordinator.CreateAsync("Áp dụng phương án đã chốt.");
        var formation = await coordinator.RespondAsync(stream.WorkstreamId, Config, executionBinding: Binding(stream.Turns.Single()));
        var run = await coordinator.PrepareExecutionAsync(stream.WorkstreamId, formation.Call.CallId);
        File.WriteAllText(Source, "new unrelated user work");
        var result = await coordinator.ExecutePreparedAsync(stream.WorkstreamId, run.RunId, Config);
        Assert.Contains("BASELINE_DRIFT", result.Blocker);
        Assert.Equal(ExecutionTaskOutcome.Blocked, result.Run!.TaskOutcome);
        Assert.False(result.Run.MutationMayHaveOccurred);
        Assert.Equal("new unrelated user work", File.ReadAllText(Source));
        Assert.Equal(0, client.Invocations);
        Assert.NotNull(result.Formation);
    }

    [Fact]
    public async Task CurrentUserGrantAndTargetCannotBeForgedByModelOrOldAuthority()
    {
        foreach (var invalid in new[] { "wrong-hash", "wrong-sequence", "git-rights", "no-grant" })
        {
            var client = new Client(_script);
            var coordinator = Coordinator(new(_root), StandardAdapter(), client);
            var stream = await coordinator.CreateAsync("Áp dụng local, chưa cấp Git.");
            var binding = Binding(stream.Turns.Single());
            binding = binding with { Authority = invalid switch {
                "wrong-hash" => binding.Authority! with { UserMessageSha256 = "forged" },
                "wrong-sequence" => binding.Authority! with { UserSequence = 999 },
                "git-rights" => binding.Authority! with { Actions = Local | ExecutionPermission.Stage }, _ => null } };
            var result = await coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, binding);
            Assert.Contains("AUTHORITY_MISSING", result.Blocker);
            Assert.Equal(0, client.Invocations);
            Assert.Equal("before", File.ReadAllText(Source));
        }
    }

    [Fact]
    public async Task CancelAfterMutation_DoesNotClaimUntouchedTarget_AndDoesNotReplay()
    {
        var client = new Client(_script, "cancel");
        var coordinator = Coordinator(new(_root), StandardAdapter(), client);
        var stream = await coordinator.CreateAsync("Áp dụng local task.");
        using var cts = new CancellationTokenSource();
        var task = coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, Binding(stream.Turns.Single()), cts.Token);
        await WaitForMutation();
        cts.Cancel();
        var result = await task;
        Assert.Equal(ExecutionProcessState.Cancelled, result.Run!.ProcessState);
        Assert.Equal(ExecutionTaskOutcome.Unknown, result.Run.TaskOutcome);
        Assert.Equal(ExecutionVerification.Unknown, result.Run.Verification);
        Assert.True(result.Run.MutationMayHaveOccurred);
        Assert.Contains("src/task.txt", result.Run.ObservedChanges);
        var restarted = Coordinator(new(_root), StandardAdapter(), client);
        var reopened = await restarted.OpenAsync(stream.WorkstreamId);
        Assert.Equal(ExecutionProcessState.Cancelled, reopened.Executions.Single().ProcessState);
        Assert.Contains("NOT_REPLAYABLE", (await restarted.ExecutePreparedAsync(stream.WorkstreamId, result.Run.RunId, Config)).Blocker);
        Assert.Equal(1, client.Invocations);
    }

    [Theory]
    [InlineData("cancel", "EXECUTION_TIMED_OUT")]
    [InlineData("flood", "EXECUTION_OUTPUT_LIMIT")]
    public async Task TimeoutOrTruncatedOutput_PreservesPossibleMutationAndUnknownOutcome(string mode, string expected)
    {
        var coordinator = Coordinator(new(_root), StandardAdapter(), new(_script, mode));
        var stream = await coordinator.CreateAsync("Áp dụng task local.");
        var result = await coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config,
            Binding(stream.Turns.Single()), executionTimeoutSeconds: 1, maxOutputChars: 5000);
        Assert.Contains(expected, result.Blocker);
        Assert.True(result.Run!.MutationMayHaveOccurred);
        Assert.Equal(ExecutionTaskOutcome.Unknown, result.Run.TaskOutcome);
        Assert.Equal(ExecutionVerification.Unknown, result.Run.Verification);
        Assert.False(result.Run.ReportedVerificationComplete);
        Assert.NotNull(result.Formation);
        Assert.Equal("after", File.ReadAllText(Source));
    }

    [Fact]
    public async Task RestartAfterMutation_PreservesInterruptedUnknown_AndLateReturnCannotRevive()
    {
        var client = new Client(_script, "cancel");
        var coordinator = Coordinator(new(_root), StandardAdapter(), client);
        var stream = await coordinator.CreateAsync("Áp dụng local task.");
        using var cts = new CancellationTokenSource();
        var task = coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, Binding(stream.Turns.Single()), cts.Token);
        await WaitForMutation();
        var restarted = Coordinator(new(_root), StandardAdapter(), client);
        var reopened = await restarted.OpenAsync(stream.WorkstreamId);
        var run = Assert.Single(reopened.Executions);
        Assert.Equal(ExecutionProcessState.Interrupted, run.ProcessState);
        Assert.Equal(ExecutionTaskOutcome.Unknown, run.TaskOutcome);
        Assert.True(run.MutationMayHaveOccurred);
        Assert.Equal("execution", reopened.Turns.Last().Role);
        cts.Cancel();
        Assert.Contains("INTERRUPTED", (await task).Blocker);
        Assert.Contains("NOT_REPLAYABLE", (await restarted.ExecutePreparedAsync(stream.WorkstreamId, run.RunId, Config)).Blocker);
        Assert.Equal(1, client.Invocations);
        Assert.Equal("after", File.ReadAllText(Source));
    }

    [Fact]
    public async Task LateExecutionResult_IsHistorical_AndCannotOverwriteNewUserContext()
    {
        var adapter = StandardAdapter();
        var coordinator = Coordinator(new(_root), adapter, new(_script, "slow"));
        var stream = await coordinator.CreateAsync("Áp dụng task local.");
        var task = coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, Binding(stream.Turns.Single()));
        await WaitForMutation();
        await coordinator.AppendUserAsync(stream.WorkstreamId, "Đổi scope, chưa chạy thêm.");
        var result = await task;
        Assert.Contains("STALE", result.Blocker);
        var reopened = await coordinator.OpenAsync(stream.WorkstreamId);
        Assert.False(reopened.Turns.Last().Accepted);
        Assert.Single(adapter.Requests);
        var nextAdapter = new Adapter(request =>
        {
            var payload = JsonNode.Parse(request.UserPayload)!;
            Assert.Single(payload["historicalExecutionResults"]!.AsArray());
            Assert.Equal("Đổi scope, chưa chạy thêm.", payload["turns"]!.AsArray().Last()!["text"]!.GetValue<string>());
            return Reply();
        });
        var next = Coordinator(new(_root), nextAdapter, new(_script));
        Assert.True((await next.RespondAsync(stream.WorkstreamId, Config)).WasPromotedToCurrent);
    }

    [Fact]
    public async Task LostTerminalCommit_AfterMutation_ReopensUnknownWithoutAdoptingOrphanReport()
    {
        var store = new ConversationStore(_root);
        var client = new Client(_script);
        var coordinator = Coordinator(store, StandardAdapter(), client);
        var stream = await coordinator.CreateAsync("Áp dụng local task.");
        store.BeforeWrite = path =>
        {
            if (!path.EndsWith("conversation.json")) return;
            var dir = Path.Combine(Path.GetDirectoryName(path)!, "executions");
            if (Directory.Exists(dir) && Directory.GetFiles(dir).Any(p => AtomicFileStore.ReadJson<ExecutionRun>(p).ProcessState == ExecutionProcessState.Completed))
                throw new IOException("simulated terminal commit failure");
        };
        await Assert.ThrowsAsync<IOException>(() => coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, Binding(stream.Turns.Single())));
        var reopened = await Coordinator(new(_root), StandardAdapter(), client).OpenAsync(stream.WorkstreamId);
        Assert.Equal(ExecutionProcessState.Interrupted, reopened.Executions.Single().ProcessState);
        Assert.Equal(ExecutionTaskOutcome.Unknown, reopened.Executions.Single().TaskOutcome);
        Assert.Equal("after", File.ReadAllText(Source));
        Assert.Equal(1, client.Invocations);
    }

    [Fact]
    public async Task M2EvidenceCanBeReused_AndPostMutationInspectionHasNewMaterialBasis()
    {
        var count = 0;
        var adapter = new Adapter(request =>
        {
            var payload = JsonNode.Parse(request.UserPayload)!;
            count++;
            if (count is 1 or 3) return new("Cần inspect state hiện tại.", "Chưa biết source hiện tại.", FormationAction.REQUEST_TARGET_EVIDENCE,
                EvidenceRequest: new("Check current text", "local", "src/task.txt", "source text", "READ_ONLY"));
            return count == 2 ? new("Áp dụng bounded task.", "Đã có M2 evidence.", FormationAction.REQUEST_EXECUTION, Handoff: TaskFor(payload)) : Reply();
        });
        var coordinator = Coordinator(new(_root), adapter, new(_script), true);
        var stream = await coordinator.CreateAsync("Áp dụng local task.");
        var result = await coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, Binding(stream.Turns.Single()));
        Assert.Null(result.Blocker);
        Assert.Equal(4, count);
        var reopened = await coordinator.OpenAsync(stream.WorkstreamId);
        Assert.Equal(2, reopened.Inspections.Count);
        Assert.Equal("before", reopened.Inspections[0].Findings!.ObservedEvidence);
        Assert.Equal("after", reopened.Inspections[1].Findings!.ObservedEvidence);
        Assert.Single(reopened.Executions);
    }

    [Fact]
    public async Task InterpretationFailure_IsReported_AndRetryDoesNotReplayMutationOrOldAuthority()
    {
        var adapter = new Adapter(request =>
        {
            var payload = JsonNode.Parse(request.UserPayload)!;
            if (payload["turns"]!.AsArray().Last()!["role"]!.GetValue<string>() == "execution")
                throw new InvalidOperationException("simulated failed interpretation");
            return new("Áp dụng task.", "settled", FormationAction.REQUEST_EXECUTION, Handoff: TaskFor(payload));
        });
        var client = new Client(_script);
        var coordinator = Coordinator(new(_root), adapter, client);
        var stream = await coordinator.CreateAsync("Áp dụng task local.");
        var binding = Binding(stream.Turns.Single());
        var result = await coordinator.RespondWithExecutionAsync(stream.WorkstreamId, Config, binding);
        Assert.Contains("ADAPTER_ERROR", result.Blocker);
        Assert.Equal(ExecutionProcessState.Completed, result.Run!.ProcessState);
        Assert.Equal("after", File.ReadAllText(Source));
        Assert.Equal(1, client.Invocations);
        // Even a subsequent erroneous model action cannot consume the same user's grant twice.
        var replayer = Coordinator(new(_root), new Adapter(request => new("run again", "settled", FormationAction.REQUEST_EXECUTION,
            Handoff: TaskFor(JsonNode.Parse(request.UserPayload)!))), client);
        var retry = await replayer.RespondWithExecutionAsync(stream.WorkstreamId, Config, binding);
        Assert.Contains("AUTHORITY_ALREADY_USED", retry.Blocker);
        Assert.Equal(1, client.Invocations);
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData(".git")]
    [InlineData(".env.local")]
    public void BindingRejectsProtectedOrEscapingScope(string path)
    {
        var turn = new ConversationTurn(1, "user", "apply", []);
        Assert.Throws<InvalidDataException>(() => ExecutionTargetState.Freeze(Binding(turn) with { ScopePaths = [path] }));
    }

    private async Task WaitForMutation()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (File.ReadAllText(Source) == "before") await Task.Delay(20, cts.Token);
    }
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
