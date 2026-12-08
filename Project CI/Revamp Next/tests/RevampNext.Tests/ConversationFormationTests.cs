using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class ConversationFormationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "revamp-formation-" + Guid.NewGuid().ToString("N"));
    private static AppConfig Config => new() { ConfiguredModelId = "fixture-model", MaxContextChars = 200_000 };
    private static AdapterCallOutcome Success(string state, string reply = "Đã ghi nhận.",
        FormationAction action = FormationAction.RESPOND) => new(AdapterOutcomeKind.Success,
            null, "fixture-model", null, null, null, "", "", new(reply, state, action));

    private sealed class ScriptAdapter(Func<ReasonerInvocationRequest, CancellationToken, Task<AdapterCallOutcome>> run) : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) =>
            ("https://fixture.invalid/", OpenAiResponsesAdapter.BuildRequestBody(request));
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken) => run(request, cancellationToken);
    }

    private sealed class Credentials : ICredentialStore
    {
        public bool IsReadable(string targetName) => true;
        public string? ReadSecret(string targetName) => "fixture-secret-never-persist";
        public void WriteSecret(string targetName, string userName, string secret) => throw new NotSupportedException();
        public bool DeleteSecret(string targetName) => throw new NotSupportedException();
    }

    private ConversationCoordinator Coordinator(ConversationStore store, IReasonerAdapter adapter) =>
        new(store, new SemanticPackageLoader(), adapter);

    [Fact]
    public async Task RawStart_Correction_Decision_ReloadAndRebuild_UseProductionTransport()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(new Credentials(), new($"http://127.0.0.1:{port}/v1/responses"));
        var store = new ConversationStore(_root);
        var coordinator = Coordinator(store, adapter);
        var stream = await coordinator.CreateAsync("Revamp Next này có vẻ overdesign, xem giúp tôi.");

        async Task<FormationExecutionReport> Reply(string state, string action = "RESPOND", params string[] expected)
        {
            var serve = Task.Run(async () =>
            {
                var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10));
                using var reader = new StreamReader(context.Request.InputStream);
                var body = JsonNode.Parse(await reader.ReadToEndAsync())!;
                var output = JsonSerializer.Serialize(new { reply = "Trả lời tự nhiên.", state, action });
                var envelope = JsonSerializer.Serialize(new { status = "completed", model = "fixture-model", output = new[] {
                    new { type = "message", role = "assistant", status = "completed", content = new[] { new { type = "output_text", text = output } } } } });
                var bytes = Encoding.UTF8.GetBytes(envelope);
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes);
                context.Response.Close();
                Assert.Empty(body["tools"]!.AsArray());
                Assert.Equal("none", body["tool_choice"]!.GetValue<string>());
                Assert.False(body["store"]!.GetValue<bool>());
                Assert.Equal("revamp_formation", body["text"]!["format"]!["name"]!.GetValue<string>());
                var payload = body["input"]![0]!["content"]!.GetValue<string>();
                foreach (var text in expected) Assert.Contains(text, DecodedStrings(JsonNode.Parse(payload)!));
                Assert.Contains("Preserve the exact scope/conditions", body["instructions"]!.GetValue<string>());
            });
            var report = await coordinator.RespondAsync(stream.WorkstreamId, Config);
            await serve;
            Assert.True(report.WasPromotedToCurrent, report.Call.Error);
            Assert.Equal(CallStatus.Completed, report.Call.Status);
            Assert.Equal(state, report.Call.Outcome!.Formation!.State);
            return report;
        }

        var initial = await Reply("Chưa đủ source để kết luận overdesign.", "NEED_USER_INPUT", ["Revamp Next này có vẻ overdesign"]);
        Assert.Equal(FormationAction.NEED_USER_INPUT, initial.Call.Outcome!.Formation!.Action);
        await coordinator.AppendUserAsync(stream.WorkstreamId, "traffic 60; giữ SQLite.", [new("user:log", "traffic=60")]);
        await Reply("traffic 60; SQLite đang dùng.", expected: ["user:log", "traffic=60"]);
        await coordinator.AppendUserAsync(stream.WorkstreamId, "traffic thực tế là 180, không phải 60 như tôi nói trước.");
        await Reply("traffic 180; giữ SQLite.", expected: ["traffic thực tế là 180", "SQLite đang dùng."]);
        await coordinator.AppendUserAsync(stream.WorkstreamId, "chốt hướng A nhưng chỉ cho phần local, chưa đổi provider.");
        const string finalState = "traffic 180; giữ SQLite; chốt A chỉ local; chưa cho đổi provider.";
        await Reply(finalState, expected: ["chốt hướng A nhưng chỉ cho phần local, chưa đổi provider."]);

        foreach (var staleCache in new[] { false, true })
        {
            var node = JsonNode.Parse(File.ReadAllText(store.PathFor(stream.WorkstreamId)))!;
            if (staleCache)
            {
                node["snapshot"] = JsonSerializer.SerializeToNode((await coordinator.OpenAsync(stream.WorkstreamId)).Snapshot, JsonDefaults.Options);
                node["snapshot"]!["state"] = "traffic 60; được đổi provider";
            }
            else node.AsObject().Remove("snapshot");
            File.WriteAllText(store.PathFor(stream.WorkstreamId), node.ToJsonString());
            var reopened = await Coordinator(new(_root), adapter).OpenAsync(stream.WorkstreamId);
            Assert.Equal(finalState, reopened.Snapshot!.State);
            Assert.Equal(Enumerable.Range(1, 8).Select(i => (long)i), reopened.Turns.Select(t => t.Sequence));
            Assert.Single(reopened.Turns.SelectMany(t => t.Evidence));
            Assert.Equal(reopened.Calls.Last().Basis, reopened.Snapshot.Basis);
        }
        coordinator = Coordinator(new(_root), adapter);
        await coordinator.AppendUserAsync(stream.WorkstreamId, "tiếp tục trong phạm vi đã chốt");
        await Reply(finalState, expected: ["chưa đổi provider.", "traffic thực tế là 180", "user:log"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateA_NeverPromotesOverNewInputOrResponseB(bool bFinishesFirst)
    {
        var startedA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishA = new TaskCompletionSource<AdapterCallOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishB = new TaskCompletionSource<AdapterCallOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        var adapter = new ScriptAdapter((_, _) =>
        {
            if (Interlocked.Increment(ref count) == 1) { startedA.SetResult(); return finishA.Task; }
            startedB.SetResult(); return finishB.Task;
        });
        var coordinator = Coordinator(new(_root), adapter);
        var stream = await coordinator.CreateAsync("A");
        var a = coordinator.RespondAsync(stream.WorkstreamId, Config);
        await startedA.Task;
        await Assert.ThrowsAsync<ActiveCallExistsException>(() => coordinator.RespondAsync(stream.WorkstreamId, Config));
        await coordinator.AppendUserAsync(stream.WorkstreamId, "B correction");
        var b = coordinator.RespondAsync(stream.WorkstreamId, Config);
        await startedB.Task;
        if (bFinishesFirst) { finishB.SetResult(Success("state B")); Assert.True((await b).WasPromotedToCurrent); }
        finishA.SetResult(Success("state A"));
        Assert.False((await a).WasPromotedToCurrent);
        var afterA = await coordinator.OpenAsync(stream.WorkstreamId);
        if (!bFinishesFirst) Assert.Null(afterA.Snapshot);
        if (!bFinishesFirst) { finishB.SetResult(Success("state B")); Assert.True((await b).WasPromotedToCurrent); }
        var reopened = await Coordinator(new(_root), adapter).OpenAsync(stream.WorkstreamId);
        Assert.Equal("state B", reopened.Snapshot!.State);
        Assert.Single(reopened.Turns, t => !t.Accepted);
        Assert.Equal(CallStatus.CompletedStale, reopened.Calls.First().Status);
    }

    [Theory]
    [InlineData("REQUEST_TARGET_EVIDENCE")]
    [InlineData("EXECUTE_HANDOFF")]
    [InlineData("UNSUPPORTED_FUTURE_ACTION")]
    public async Task FutureAction_IsExplicitAndCannotExecute(string action)
    {
        var parsed = FormationContract.Parse(JsonSerializer.Serialize(new { reply = "Cần nguồn.", state = "Chưa inspect; cần user cung cấp nguồn.", action }));
        var adapter = new ScriptAdapter((_, _) => Task.FromResult(Success(parsed.State) with { Formation = parsed }));
        var coordinator = Coordinator(new(_root), adapter);
        var stream = await coordinator.CreateAsync("kiểm source giúp tôi");
        var report = await coordinator.RespondAsync(stream.WorkstreamId, Config);
        Assert.Equal(FormationAction.UNSUPPORTED_FUTURE_ACTION, report.Call.Outcome!.Formation!.Action);
        Assert.Equal(action, report.Call.Outcome.Formation.RequestedAction);
        Assert.Contains("M1 chưa hỗ trợ", report.Call.Outcome.Formation.Reply);
        Assert.Contains("chưa inspect hoặc chạy target", report.Call.Outcome.Formation.Reply);
        Assert.Equal(parsed.State, (await coordinator.OpenAsync(stream.WorkstreamId)).Snapshot!.State);
    }

    [Fact]
    public async Task CancelledLateSuccess_DoesNotBecomeState()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<AdapterCallOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = Coordinator(new(_root), new ScriptAdapter((_, _) => { started.SetResult(); return response.Task; }));
        var stream = await coordinator.CreateAsync("hello");
        using var cts = new CancellationTokenSource();
        var call = coordinator.RespondAsync(stream.WorkstreamId, Config, cts.Token);
        await started.Task;
        cts.Cancel();
        response.SetResult(Success("không được promote"));
        Assert.Equal(CallStatus.Cancelled, (await call).Call.Status);
        var reopened = await coordinator.OpenAsync(stream.WorkstreamId);
        Assert.Single(reopened.Turns);
        Assert.Null(reopened.Snapshot);
    }

    [Fact]
    public async Task ArtifactBeforePointer_CommitFailure_RestartDoesNotReplayOrAdoptOrphan()
    {
        var store = new ConversationStore(_root);
        var invocations = 0;
        var adapter = new ScriptAdapter((_, _) =>
        {
            invocations++;
            store.BeforeWrite = path => { if (path.EndsWith("conversation.json")) throw new IOException("simulated commit failure"); };
            return Task.FromResult(Success("orphan"));
        });
        var coordinator = Coordinator(store, adapter);
        var stream = await coordinator.CreateAsync("hello");
        await Assert.ThrowsAsync<IOException>(() => coordinator.RespondAsync(stream.WorkstreamId, Config));
        var durable = AtomicFileStore.ReadJson<ConversationWorkstream>(store.PathFor(stream.WorkstreamId));
        Assert.Equal(CallStatus.Pending, durable.Calls.Single().Status);
        var artifact = AtomicFileStore.ReadJson<ConversationCall>(store.CallPath(stream.WorkstreamId, durable.Calls[0].CallId));
        Assert.Equal(CallStatus.Completed, artifact.Status);
        var reopened = await Coordinator(new(_root), adapter).OpenAsync(stream.WorkstreamId);
        Assert.Equal(CallStatus.Interrupted, reopened.Calls.Single().Status);
        Assert.Null(reopened.Snapshot);
        Assert.Single(reopened.Turns);
        Assert.Equal(1, invocations);
    }

    [Fact]
    public async Task RestartWhilePending_OriginalLateReturnCannotReviveCall()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<AdapterCallOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new ScriptAdapter((_, _) => { started.SetResult(); return response.Task; });
        var first = Coordinator(new(_root), adapter);
        var stream = await first.CreateAsync("hello");
        var task = first.RespondAsync(stream.WorkstreamId, Config);
        await started.Task;
        var restarted = Coordinator(new(_root), adapter);
        Assert.Equal(CallStatus.Interrupted, (await restarted.OpenAsync(stream.WorkstreamId)).Calls.Single().Status);
        response.SetResult(Success("late"));
        Assert.False((await task).WasPromotedToCurrent);
        Assert.Null((await restarted.OpenAsync(stream.WorkstreamId)).Snapshot);
    }

    [Fact]
    public async Task ContextLimitAndInvalidOutput_DoNotInventTurnsOrLoseUserInput()
    {
        var count = 0;
        var coordinator = Coordinator(new(_root), new ScriptAdapter((_, _) =>
        {
            count++;
            return Task.FromResult(Success(""));
        }));
        var stream = await coordinator.CreateAsync("hello");
        var small = Config;
        small.MaxContextChars = 10;
        await Assert.ThrowsAsync<ContextTooLargeException>(() => coordinator.RespondAsync(stream.WorkstreamId, small));
        Assert.Equal(0, count);
        Assert.Empty((await coordinator.OpenAsync(stream.WorkstreamId)).Calls);
        Assert.Equal(CallStatus.Failed, (await coordinator.RespondAsync(stream.WorkstreamId, Config)).Call.Status);
        Assert.Single((await coordinator.OpenAsync(stream.WorkstreamId)).Turns);
    }

    [Fact]
    public async Task LegacyIssueBytesAndReader_AreUnaffected()
    {
        var issues = new IssueStore(_root);
        var adapter = new ScriptAdapter((_, _) => Task.FromResult(Success("hello")));
        using var legacy = new IssueCoordinator(issues, new SemanticPackageLoader(), new Credentials(), adapter);
        var issue = await legacy.CreateIssueAsync("legacy", "old request", "old evidence");
        await legacy.AddCorrectionAsync(issue.IssueId, "old correction");
        await legacy.RecordDecisionAsync(issue.IssueId, UserDecisionKind.ContinueInvestigation, "local only");
        var path = Path.Combine(_root, "issues", issue.IssueId, "issue.json");
        var before = File.ReadAllBytes(path);
        var coordinator = Coordinator(new(_root), adapter);
        var stream = await coordinator.CreateAsync("new conversation");
        await coordinator.RespondAsync(stream.WorkstreamId, Config);
        Assert.Equal(before, File.ReadAllBytes(path));
        var old = await legacy.OpenIssueAsync(issue.IssueId);
        Assert.Single(old.Issue.Corrections);
        Assert.Single(old.Issue.Decisions);
        Assert.Equal("old evidence", old.Issue.SuppliedContext);
    }

    [Theory]
    [InlineData("{\"reply\":\"a\",\"reply\":\"b\",\"state\":\"s\",\"action\":\"RESPOND\"}")]
    [InlineData("{\"reply\":\"a\",\"state\":null,\"action\":\"RESPOND\"}")]
    [InlineData("{\"reply\":\"a\",\"state\":\"s\",\"action\":\"RESPOND\",\"extra\":true}")]
    public void InvalidFormation_IsRejected(string json) => Assert.Throws<InvalidWorkProductException>(() => FormationContract.Parse(json));

    private static string DecodedStrings(JsonNode node) => node switch
    {
        JsonObject obj => string.Join("\n", obj.Select(p => p.Value is null ? "" : DecodedStrings(p.Value))),
        JsonArray array => string.Join("\n", array.Select(p => p is null ? "" : DecodedStrings(p))),
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        _ => ""
    };

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
