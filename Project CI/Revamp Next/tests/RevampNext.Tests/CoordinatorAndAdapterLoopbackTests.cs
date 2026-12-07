using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class CoordinatorAndAdapterLoopbackTests : IDisposable
{
    private const string SentinelSecret = "sk-test-sentinel-secret-998877665544";
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), $"revamp-loopback-test-{Guid.NewGuid():N}");
    private readonly HttpListener _listener;
    private readonly Uri _loopbackUri;
    private readonly CancellationTokenSource _serverCts = new();
    private readonly Task _serverTask;
    private Func<HttpListenerContext, string, Task> _handler = (_, _) => Task.CompletedTask;

    private sealed class InMemoryCredStore(string? secret) : ICredentialStore
    {
        public bool IsReadable(string targetName) => !string.IsNullOrEmpty(secret);
        public string? ReadSecret(string targetName) => secret;
        public void WriteSecret(string targetName, string userName, string s) => throw new NotSupportedException();
        public bool DeleteSecret(string targetName) => throw new NotSupportedException();
    }

    public CoordinatorAndAdapterLoopbackTests()
    {
        var port = GetFreeTcpPort();
        var prefix = $"http://127.0.0.1:{port}/";
        _loopbackUri = new Uri($"http://127.0.0.1:{port}/v1/responses");
        _listener = new HttpListener();
        _listener.Prefixes.Add(prefix);
        _listener.Start();
        _serverTask = Task.Run(() => ServeLoopAsync(_serverCts.Token));
    }

    private static int GetFreeTcpPort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private async Task ServeLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync();
            }
            catch
            {
                break;
            }

            try
            {
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var body = await reader.ReadToEndAsync(ct);
                await _handler(ctx, body);
            }
            catch
            {
                try { ctx.Response.Abort(); } catch { }
            }
        }
    }

    private static string BuildResponsesEnvelope(
        string conclusion = "NO_DESIGN_NEEDED",
        string understanding = "Đã hiểu vấn đề",
        string reportedModel = "gpt-6.1-sol-2026-12-01")
    {
        var inner = new JsonObject
        {
            ["current_understanding"] = understanding,
            ["material_claims"] = new JsonArray
            {
                new JsonObject
                {
                    ["claim_text"] = "Ngữ cảnh cho thấy không cần kiến trúc mới.",
                    ["classification"] = "INFERRED",
                    ["basis_status"] = "SUPPLIED_SOURCE",
                    ["basis_reference"] = "SuppliedContext"
                }
            },
            ["unknowns"] = new JsonArray(),
            ["diagnosis"] = "Không có failure đòi hỏi thiết kế lại.",
            ["current_conclusion"] = conclusion,
            ["conclusion_explanation"] = "Không cần thay đổi kiến trúc.",
            ["local_correction"] = null,
            ["proposal"] = null,
            ["evidence_needed_next"] = null
        };

        var envelope = new JsonObject
        {
            ["id"] = "resp_test_1",
            ["status"] = "completed",
            ["model"] = reportedModel,
            ["tools"] = new JsonArray(),
            ["tool_choice"] = "none",
            ["usage"] = new JsonObject
            {
                ["input_tokens"] = 123,
                ["output_tokens"] = 45,
                ["total_tokens"] = 168
            },
            ["output"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "message",
                    ["role"] = "assistant",
                    ["status"] = "completed",
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "output_text",
                            ["text"] = inner.ToJsonString()
                        }
                    }
                }
            }
        };

        return envelope.ToJsonString();
    }

    private static async Task WriteResponseAsync(HttpListenerContext ctx, int statusCode, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        ctx.Response.StatusCode = statusCode;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    [Fact]
    public async Task HappyPath_EnforcesPayloadContract_BindsProvenance_AndNeverLeaksSecret()
    {
        string? capturedAuth = null;
        JsonNode? capturedBody = null;
        _handler = async (ctx, body) =>
        {
            capturedAuth = ctx.Request.Headers["Authorization"];
            capturedBody = JsonNode.Parse(body);
            await WriteResponseAsync(ctx, 200, BuildResponsesEnvelope());
        };

        var store = new IssueStore(_dataRoot);
        var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), cred, adapter);

        var config = new AppConfig { ConfiguredModelId = "gpt-6.1-sol", CredentialTargetName = "RevampNext:test" };
        var issue = await coord.CreateIssueAsync("Test Happy", "Kiểm tra request contract", "Bối cảnh R1", ["architecture"]);

        var report = await coord.SubmitReasonerCallAsync(issue.IssueId, config);

        Assert.True(report.WasPromotedToCurrent);
        Assert.False(report.WasStale);
        Assert.Equal(CallStatus.Completed, report.CallRecord.Status);
        Assert.NotNull(report.Result);
        Assert.Equal("gpt-6.1-sol", report.Result!.ConfiguredModelId);
        Assert.Equal("gpt-6.1-sol-2026-12-01", report.Result.ProviderReportedModelId);
        Assert.Equal(168, report.Result.Usage?.TotalTokens);
        Assert.Equal("Reasoner (openai / gpt-6.1-sol-2026-12-01)", report.Result.WorkProduct.MaterialClaims[0].ClassificationSource);
        Assert.Equal(CaptureState.Sanitized, report.Result.CaptureState);

        // Verify strict request contract sent over HTTP
        Assert.Equal($"Bearer {SentinelSecret}", capturedAuth);
        Assert.NotNull(capturedBody);
        Assert.Equal("gpt-6.1-sol", capturedBody!["model"]!.GetValue<string>());
        Assert.Empty(capturedBody["tools"]!.AsArray());
        Assert.Equal("none", capturedBody["tool_choice"]!.GetValue<string>());
        Assert.False(capturedBody["store"]!.GetValue<bool>());
        Assert.False(capturedBody["stream"]!.GetValue<bool>());
        Assert.Null(capturedBody["previous_response_id"]);
        Assert.True(capturedBody["text"]!["format"]!["strict"]!.GetValue<bool>());

        // The durable snapshot must reconstruct exactly the actual wire body, including schema and runtime envelope.
        var snapshot = report.CallRecord.EffectiveInput;
        Assert.True(JsonNode.DeepEquals(capturedBody, JsonNode.Parse(snapshot.RequestBodyJson)));
        Assert.Equal(capturedBody["instructions"]!.GetValue<string>(), snapshot.InstructionsText);
        Assert.Equal(config.TimeoutSeconds, snapshot.TimeoutSeconds);
        Assert.Equal(config.MaxContextChars, snapshot.MaxContextChars);
        Assert.Contains("Runtime envelope", snapshot.InstructionsText);
        Assert.Contains("json_schema", snapshot.RequestBodyJson);
        Assert.Contains("Conditional Reference:", snapshot.InstructionsText);
        Assert.Contains("Architecture Preflight", snapshot.InstructionsText);

        // Verify zero secret leakage across all persisted files
        AssertNoSecretOnDisk(_dataRoot, SentinelSecret);
    }

    [Fact]
    public async Task StaleResultSafety_R1CallFollowedByR2Correction_StoresR1ResultWithoutPromotingToR2()
    {
        var callArrived = new TaskCompletionSource();
        var allowResponse = new TaskCompletionSource();

        _handler = async (ctx, body) =>
        {
            callArrived.TrySetResult();
            await allowResponse.Task;
            await WriteResponseAsync(ctx, 200, BuildResponsesEnvelope(conclusion: "PROPOSAL", understanding: "Kết quả cho R1"));
        };

        var store = new IssueStore(_dataRoot);
        var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), cred, adapter);
        var config = new AppConfig { ConfiguredModelId = "gpt-6.1-sol", CredentialTargetName = "RevampNext:test" };

        var issue = await coord.CreateIssueAsync("Stale test", "Bài toán R1", "");
        var callTask = coord.SubmitReasonerCallAsync(issue.IssueId, config);

        await callArrived.Task;

        // Second concurrent call on same issue must be rejected
        await Assert.ThrowsAsync<ActiveCallExistsException>(() => coord.SubmitReasonerCallAsync(issue.IssueId, config));

        // User adds correction -> creates R2 while R1 call is still in flight
        var updated = await coord.AddCorrectionAsync(issue.IssueId, "Correction mới ở R2");
        Assert.Equal("R2", updated.Issue.CurrentRevisionId);
        Assert.Null(updated.Issue.CurrentResultId);

        // Release R1 response
        allowResponse.TrySetResult();
        var report = await callTask;

        Assert.False(report.WasPromotedToCurrent);
        Assert.True(report.WasStale);
        Assert.Equal(CallStatus.CompletedStale, report.CallRecord.Status);
        Assert.NotNull(report.Result);
        Assert.Equal("R1", report.Result!.InputRevisionId);

        var reopened = await coord.OpenIssueAsync(issue.IssueId);
        Assert.Equal("R2", reopened.Issue.CurrentRevisionId);
        Assert.Null(reopened.Issue.CurrentResultId);
        Assert.Equal(report.Result.ResultId, reopened.Issue.LatestValidResultId);
        Assert.Single(reopened.Issue.Corrections);
        Assert.Equal("Correction mới ở R2", reopened.Issue.Corrections[0].Text);
    }

    [Fact]
    public async Task InvalidAndFailedResponses_PreservePreviousValidResult_AndCommittedCorrections_AndSanitizeSecrets()
    {
        var mode = "valid";
        _handler = async (ctx, _) =>
        {
            switch (mode)
            {
                case "valid":
                    await WriteResponseAsync(ctx, 200, BuildResponsesEnvelope(conclusion: "NO_DESIGN_NEEDED", understanding: "Hợp lệ R1"));
                    break;
                case "invalid_json":
                    await WriteResponseAsync(ctx, 200, "{ \"status\": \"completed\", \"output\": [{\"type\":\"message\",\"role\":\"assistant\",\"status\":\"completed\",\"content\":[{\"type\":\"output_text\",\"text\":\"{truncated\"}]}]}");
                    break;
                case "http_500_with_secret":
                    await WriteResponseAsync(ctx, 500, $"{{\"error\":\"bad key {SentinelSecret} and Bearer {SentinelSecret}\"}}");
                    break;
            }
        };

        var store = new IssueStore(_dataRoot);
        var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), cred, adapter);
        var config = new AppConfig { ConfiguredModelId = "gpt-6.1-sol", CredentialTargetName = "RevampNext:test" };

        var issue = await coord.CreateIssueAsync("Error preservation", "Vấn đề R1", "");
        var r1Report = await coord.SubmitReasonerCallAsync(issue.IssueId, config);
        Assert.True(r1Report.WasPromotedToCurrent);
        var r1ResultId = r1Report.Result!.ResultId;

        // Invalid response on R1 does NOT replace valid R1 result
        mode = "invalid_json";
        var invalidReport = await coord.SubmitReasonerCallAsync(issue.IssueId, config);
        Assert.Equal(CallStatus.Failed, invalidReport.CallRecord.Status);
        Assert.Equal("INVALID_RESPONSE", invalidReport.CallRecord.ErrorCode);

        var afterInvalid = await coord.OpenIssueAsync(issue.IssueId);
        Assert.Equal(r1ResultId, afterInvalid.Issue.CurrentResultId);

        // User commits correction R2, then provider returns HTTP 500 containing secret echo
        await coord.AddCorrectionAsync(issue.IssueId, "Correction đã commit ở R2");
        mode = "http_500_with_secret";
        var errReport = await coord.SubmitReasonerCallAsync(issue.IssueId, config);
        Assert.Equal(CallStatus.Failed, errReport.CallRecord.Status);
        Assert.Equal("HTTP_500", errReport.CallRecord.ErrorCode);
        Assert.DoesNotContain(SentinelSecret, errReport.CallRecord.ErrorMessage);

        var afterErr = await coord.OpenIssueAsync(issue.IssueId);
        Assert.Equal("R2", afterErr.Issue.CurrentRevisionId);
        Assert.Single(afterErr.Issue.Corrections);
        Assert.Equal(r1ResultId, afterErr.Issue.LatestValidResultId);

        AssertNoSecretOnDisk(_dataRoot, SentinelSecret);
    }

    [Fact]
    public async Task ContextAssembly_MarksHistoricalResult_AndStopsLoudlyWhenExceedingLimit()
    {
        string? secondCallUserPayload = null;
        var callCount = 0;
        _handler = async (ctx, body) =>
        {
            callCount++;
            var node = JsonNode.Parse(body)!;
            if (callCount == 2)
            {
                secondCallUserPayload = node["input"]![0]!["content"]!.GetValue<string>();
            }

            await WriteResponseAsync(ctx, 200, BuildResponsesEnvelope(conclusion: "UNKNOWN", understanding: $"Turn {callCount}"));
        };

        var store = new IssueStore(_dataRoot);
        var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), cred, adapter);
        var config = new AppConfig { ConfiguredModelId = "gpt-6.1-sol", CredentialTargetName = "RevampNext:test" };

        var issue = await coord.CreateIssueAsync("Context test", "Vấn đề R1", "");
        await coord.SubmitReasonerCallAsync(issue.IssueId, config);
        await coord.AddCorrectionAsync(issue.IssueId, "Correction R2 cần xuất hiện");
        await coord.SubmitReasonerCallAsync(issue.IssueId, config);

        Assert.NotNull(secondCallUserPayload);
        Assert.Contains("Correction R2 cần xuất hiện", secondCallUserPayload);
        Assert.Contains("HISTORICAL — belongs to R1", secondCallUserPayload);

        // Context too large must stop cleanly without silent truncation
        var tinyConfig = new AppConfig { ConfiguredModelId = "gpt-6.1-sol", CredentialTargetName = "RevampNext:test", MaxContextChars = 500 };
        await Assert.ThrowsAsync<ContextTooLargeException>(() => coord.SubmitReasonerCallAsync(issue.IssueId, tinyConfig));
    }

    [Fact]
    public async Task CancelledCall_LateResponseDoesNotReviveOrPromote()
    {
        var callArrived = new TaskCompletionSource();
        var allowResponse = new TaskCompletionSource();

        _handler = async (ctx, _) =>
        {
            callArrived.TrySetResult();
            await allowResponse.Task;
            await WriteResponseAsync(ctx, 200, BuildResponsesEnvelope());
        };

        var store = new IssueStore(_dataRoot);
        var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), cred, adapter);
        var config = new AppConfig { ConfiguredModelId = "gpt-6.1-sol", CredentialTargetName = "RevampNext:test" };

        var issue = await coord.CreateIssueAsync("Cancel test", "Vấn đề R1", "");
        var callTask = coord.SubmitReasonerCallAsync(issue.IssueId, config);
        await callArrived.Task;

        Assert.True(coord.CancelActiveCall(issue.IssueId));
        var report = await callTask;
        allowResponse.TrySetResult();

        Assert.Equal(CallStatus.Cancelled, report.CallRecord.Status);
        Assert.False(report.WasPromotedToCurrent);
        var reopened = await coord.OpenIssueAsync(issue.IssueId);
        Assert.Null(reopened.Issue.CurrentResultId);
    }

    [Fact]
    public async Task StructuredSuccessAndUserInputs_AreProtectedWithTransformationProvenance()
    {
        _handler = (ctx, _) => WriteResponseAsync(ctx, 200,
            BuildResponsesEnvelope(understanding: "Đã thấy " + SentinelSecret));
        var store = new IssueStore(_dataRoot);
        var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), cred, adapter);
        var issue = await coord.CreateIssueAsync("Secret input", SentinelSecret, "Bearer " + SentinelSecret);
        Assert.True(issue.DataWasSanitized);
        Assert.DoesNotContain(SentinelSecret, issue.ProblemStatement);
        await coord.AddCorrectionAsync(issue.IssueId, "Correction " + SentinelSecret);
        await coord.RecordDecisionAsync(issue.IssueId, UserDecisionKind.ContinueInvestigation, SentinelSecret);
        var report = await coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        Assert.True(report.WasPromotedToCurrent);
        Assert.True(report.Result!.WorkProduct.DataWasSanitized);
        Assert.DoesNotContain(SentinelSecret, report.Result.WorkProduct.CurrentUnderstanding);
        AssertNoSecretOnDisk(_dataRoot, SentinelSecret);
    }

    [Fact]
    public async Task Timeout_RemainsCallState_AndKeepsPriorResult()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delay = false;
        _handler = async (ctx, _) =>
        {
            if (delay) await release.Task;
            await WriteResponseAsync(ctx, 200, BuildResponsesEnvelope());
        };
        var store = new IssueStore(_dataRoot);
        var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), cred, adapter);
        var issue = await coord.CreateIssueAsync("Timeout", "Problem", "");
        var first = await coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        delay = true;
        try
        {
            var timed = await coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig { TimeoutSeconds = 1 });
            Assert.Equal(CallStatus.TimedOut, timed.CallRecord.Status);
            Assert.Null(timed.Result);
            Assert.Equal(first.Result!.ResultId, (await coord.OpenIssueAsync(issue.IssueId)).CurrentResult!.ResultId);
        }
        finally { release.SetResult(); }
    }

    private static void AssertNoSecretOnDisk(string root, string secret)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task StandaloneTextAttachments_ProductionHttpUsesOrderedCommittedSnapshots()
    {
        using var files = new StandaloneAttachmentTests();
        string? received = null;
        _handler = (ctx, body) => { received = body; return WriteResponseAsync(ctx, 200, BuildResponsesEnvelope()); };
        var store = new IssueStore(_dataRoot); var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new(), cred, adapter);
        var issue = await coord.CreateIssueAsync("Mixed HTTP", "Analyze", "");
        var text = AttachmentCapture.TextFile(issue.IssueId, files.Source("{\"token\":\"identifier\"}"));
        text.ApproveSanitized(text.Record.SnapshotSha256);
        var other = AttachmentCapture.TextFile(issue.IssueId, files.Source("Second committed text", "other.md"));
        await coord.SaveInputAsync(issue.IssueId, issue.Title, issue.ProblemStatement, "", [],
            [text.Record.AttachmentId, other.Record.AttachmentId], [text, other]);
        var report = await coord.SubmitReasonerCallAsync(issue.IssueId, new());
        Assert.Equal(CallStatus.Completed, report.CallRecord.Status); Assert.NotNull(received);
        using var body = JsonDocument.Parse(received);
        var parts = body.RootElement.GetProperty("input")[0].GetProperty("content");
        Assert.EndsWith(text.Text, parts[1].GetProperty("text").GetString());
        Assert.EndsWith(other.Text, parts[2].GetProperty("text").GetString());
        Assert.Equal(new[] { "input_text", "input_text", "input_text" }, parts.EnumerateArray().Select(p => p.GetProperty("type").GetString()));
        Assert.Equal(text.CopyBytes(), store.ReadAttachment(issue.IssueId, text.Record));
        Assert.Equal(other.CopyBytes(), store.ReadAttachment(issue.IssueId, other.Record));
        Assert.Equal(received, report.CallRecord.EffectiveInput.RequestBodyJson);
        AssertNoSecretOnDisk(_dataRoot, SentinelSecret);
    }

    [Fact]
    public async Task SelectedLegacyImageNeverReachesProductionHttp()
    {
        var requests = 0;
        _handler = async (ctx, _) => { Interlocked.Increment(ref requests); await WriteResponseAsync(ctx, 200, BuildResponsesEnvelope()); };
        var store = new IssueStore(_dataRoot); var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new(), cred, adapter);
        var issue = await coord.CreateIssueAsync("Legacy", "Analyze", "");
        TextOnlyCleanupTests.SeedLegacyImage(store, issue);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => coord.SubmitReasonerCallAsync(issue.IssueId, new()));
        Assert.Contains("chỉ nhận nguồn dạng văn bản", error.Message);
        Assert.Equal(0, Volatile.Read(ref requests)); Assert.Empty(store.LoadIssue(issue.IssueId).Calls);
    }

    [Theory]
    [InlineData("unknown", "PROVIDER_NOT_INSTALLED")]
    [InlineData("mismatch", "ADAPTER_PROVIDER_MISMATCH")]
    [InlineData("empty-model", "MODEL_NOT_CONFIGURED")]
    public async Task ResolverAndModelFailuresNeverSendHttpOrLeavePending(string scenario, string code)
    {
        var requests = 0;
        _handler = async (ctx, _) => { Interlocked.Increment(ref requests); await WriteResponseAsync(ctx, 200, BuildResponsesEnvelope()); };
        var store = new IssueStore(_dataRoot); var cred = new InMemoryCredStore(SentinelSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new(), cred, id => scenario == "unknown" ? null : adapter);
        var issue = await coord.CreateIssueAsync("Local rejection", "Analyze", "");
        var config = new AppConfig { ProviderId = scenario == "empty-model" ? "openai" : "uninstalled",
            ConfiguredModelId = scenario == "empty-model" ? " " : "fixture-model" };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => coord.SubmitReasonerCallAsync(issue.IssueId, config));
        Assert.StartsWith(code, error.Message);
        Assert.Equal(0, Volatile.Read(ref requests));
        Assert.False(coord.HasActiveCall(issue.IssueId)); Assert.Empty(store.LoadIssue(issue.IssueId).Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingTargetOrSecretCompletesFailedWithoutHttp(bool emptyTarget)
    {
        var requests = 0;
        _handler = async (ctx, _) => { Interlocked.Increment(ref requests); await WriteResponseAsync(ctx, 200, BuildResponsesEnvelope()); };
        var store = new IssueStore(_dataRoot); var cred = new InMemoryCredStore(emptyTarget ? SentinelSecret : null);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        using var coord = new IssueCoordinator(store, new(), cred, id => id == "openai" ? adapter : null);
        var issue = await coord.CreateIssueAsync("Credential", "Analyze", "");
        var report = await coord.SubmitReasonerCallAsync(issue.IssueId,
            new() { CredentialTargetName = emptyTarget ? "" : "missing-target" });
        Assert.Equal(CallStatus.Failed, report.CallRecord.Status); Assert.Null(report.Result);
        Assert.Equal(emptyTarget ? "CREDENTIAL_TARGET_MISSING" : "CREDENTIAL_MISSING", report.CallRecord.ErrorCode);
        Assert.Equal(0, Volatile.Read(ref requests)); Assert.False(coord.HasActiveCall(issue.IssueId));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(401)]
    [InlineData(500)]
    public async Task OpaqueCredentialIsRemovedFromCaptureErrorsAndResponsesWithoutRegexAssumptions(int httpStatus)
    {
        const string opaqueSecret = "opaque-credential-that-is-not-an-openai-key-12345";
        _handler = async (ctx, _) => await WriteResponseAsync(ctx, httpStatus,
            httpStatus == 200 ? BuildResponsesEnvelope(understanding: opaqueSecret) : "{\"message\":\"" + opaqueSecret + "\"}");
        var cred = new InMemoryCredStore(opaqueSecret);
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(cred, _loopbackUri);
        var request = new ReasonerInvocationRequest("CALL-SECRET", "fixture-model", "target", opaqueSecret, "payload", 100, 5);
        var capture = adapter.PrepareAuditCapture(request);
        Assert.Equal(_loopbackUri.AbsoluteUri, capture.Endpoint);
        Assert.DoesNotContain(opaqueSecret, capture.RequestBodyJson);
        var outcome = await adapter.InvokeAsync(request, CancellationToken.None);
        Assert.DoesNotContain(opaqueSecret, JsonSerializer.Serialize(outcome, JsonDefaults.Options));
        Assert.Equal(httpStatus == 200 ? AdapterOutcomeKind.Success : httpStatus == 401
            ? AdapterOutcomeKind.CredentialRejected : AdapterOutcomeKind.TransportError, outcome.Kind);
    }

    public void Dispose()
    {
        _serverCts.Cancel();
        try { _listener.Stop(); } catch { }
        try { _listener.Close(); } catch { }
        _serverCts.Dispose();
        if (Directory.Exists(_dataRoot))
        {
            Directory.Delete(_dataRoot, recursive: true);
        }
    }
}
