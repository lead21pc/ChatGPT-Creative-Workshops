using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net;
using System.Net.Sockets;
using RevampNext.Core;
using Xunit;
using Xunit.Abstractions;

namespace RevampNext.Tests;

public sealed class TokenAttributionTests(ITestOutputHelper output)
{
    internal static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    internal static List<(string Name, AssembledContext Context)> Scenarios()
    {
        var package = new SemanticPackageLoader().Load();
        var issue = new Issue { IssueId = "ISS-T1", Title = "Đo context", CurrentRevisionId = "R1",
            CurrentRevisionNumber = 1, ProblemStatement = "Kiểm tra vấn đề 🐦", SuppliedContext = "Bằng chứng ban đầu" };
        var result = new ReasonerResult { ResultId = "RES-T1", CallId = "CALL-T1", IssueId = issue.IssueId,
            InputRevisionId = "R1", InputRevisionNumber = 1, PackageProvenance = package.Provenance,
            WorkProduct = new SemanticWorkProduct { CurrentUnderstanding = "Đã hiểu", Diagnosis = "Chưa đủ dữ liệu",
                CurrentConclusion = ConclusionType.UNKNOWN, ConclusionExplanation = "Cần kiểm chứng",
                MaterialClaims = [new ClaimRecord { ClaimText = "Có nguồn", Classification = ClaimClassification.OBSERVED,
                    BasisStatus = BasisStatus.SUPPLIED_SOURCE, BasisReference = "Context" }],
                Unknowns = ["Nguyên nhân?"], LocalCorrection = "Kiểm tra local", Proposal = "Đề xuất được ghi nhận" } };
        AssembledContext Build(ReasonerResult? previous = null, LoadedSemanticPackage? p = null) =>
            ContextAssembler.Build(issue, p ?? package, previous, 120_000);
        var scenarios = new List<(string, AssembledContext)> { ("A", Build()), ("B", Build()) };
        issue.CurrentRevisionId = "R2"; issue.CurrentRevisionNumber = 2;
        issue.ProblemStatement += " — đã sửa"; issue.SuppliedContext += "\nBổ sung";
        scenarios.Add(("C", Build()));
        scenarios.Add(("D", Build(result)));
        issue.Corrections.Add(new UserCorrection { CorrectionId = "COR-1", CreatedInRevisionId = "R2",
            CreatedAtUtc = DateTimeOffset.UnixEpoch, Text = "Chỉ dùng dữ liệu đã cung cấp" });
        scenarios.Add(("E", Build(result)));
        issue.Decisions.Add(new UserDecision { DecisionId = "DEC-1", TargetRevisionId = "R1", TargetResultId = result.ResultId,
            CreatedAtUtc = DateTimeOffset.UnixEpoch, Kind = UserDecisionKind.ContinueInvestigation, Note = "Kiểm thêm" });
        scenarios.Add(("F", Build(result)));
        scenarios.Add(("G", Build(result, new SemanticPackageLoader().Load(["history"]))));
        return scenarios;
    }

    [Fact]
    public void ProviderRequest_MatchesPreT1Baseline_ForAllScenarios()
    {
        // Captured against unmodified production code at 889eb1f, before T1 instrumentation.
        var expected = new[] {
            "dcc1a753ed6d17e8c55dd4cfd7dab42d0c43d9738c90464570d52b84671c53d5",
            "dcc1a753ed6d17e8c55dd4cfd7dab42d0c43d9738c90464570d52b84671c53d5",
            "7310133706111404d94d980b2a49959f9e7ec9d3f9e8a561e7e57e6ea08ada61",
            "6093ea51f40e01e6c365f067fed9cc5a10e3a564cd74f44ee14c073c631d5441",
            "eae7dfbe2315d91aa7efcd38eab05f973f87ea0dcb4b7e931cc4ae0043bcb480",
            "3354fcc0a7f2f83abc423e064e8acdfd23c066c6accfd802aa783d8d34a15763",
            "5a44d6cba52a267e4ab605197bfad2e13270873e70ddd17f82c7d8529717a613" };
        var index = 0;
        foreach (var (name, context) in Scenarios())
        {
            var request = new ReasonerInvocationRequest("CALL-T1", "gpt-6.1-sol", "unused", context.Instructions,
                context.UserPayload, 16_384, 300);
            // Normalize platform line endings before JSON escaping, only for portable golden hashes.
            request = request with { Instructions = request.Instructions.Replace("\r\n", "\n"),
                UserPayload = request.UserPayload.Replace("\r\n", "\n") };
            output.WriteLine($"{name}: {Hash(OpenAiResponsesAdapter.BuildRequestBody(request))}");
            Assert.Equal(expected[index++], Hash(OpenAiResponsesAdapter.BuildRequestBody(request)));
        }
    }

    private static void AssertMeasurement(ContextSegmentMeasurement measurement, string text, bool present)
    {
        Assert.Equal(present, measurement.Present);
        Assert.Equal(text.Length, measurement.CharacterCount);
        Assert.Equal(Encoding.UTF8.GetByteCount(text), measurement.Utf8ByteCount);
        Assert.Equal(Hash(text), measurement.Sha256);
    }

    [Fact]
    public void Segments_CoverExactSentText_WithoutOverlap_IncludingUnicodeAndPlaceholders()
    {
        foreach (var (_, context) in Scenarios())
        {
            var segments = context.Snapshot.ContextSegments!;
            Assert.Equal(13, segments.Count);
            Assert.Equal(segments.Count, segments.Select(s => s.Key).Distinct().Count());
            Assert.Equal(context.Instructions.Length + context.UserPayload.Length, segments.Sum(s => s.CharacterCount));
            Assert.Equal(Encoding.UTF8.GetByteCount(context.Instructions) + Encoding.UTF8.GetByteCount(context.UserPayload),
                segments.Sum(s => s.Utf8ByteCount));
            var core = new SemanticPackageLoader().Load().CoreText + Environment.NewLine;
            AssertMeasurement(segments.Single(s => s.Key == "semantic_core"), core, true);
            var runtimeStart = context.Instructions.LastIndexOf(Environment.NewLine + "---" + Environment.NewLine +
                "## Runtime envelope", StringComparison.Ordinal);
            AssertMeasurement(segments.Single(s => s.Key == "runtime_envelope"), context.Instructions[runtimeStart..], true);
            var starts = new[] { "# REVAMP ISSUE", "## Current Problem", "## Explicitly Supplied", "## Active User Corrections",
                "## Active User Decisions", "## Latest Relevant Semantic Result" }
                .Select(header => context.UserPayload.IndexOf(header, StringComparison.Ordinal)).ToArray();
            var keys = new[] { "issue_metadata", "problem_statement", "supplied_context", "active_corrections", "active_decisions", "previous_semantic_result" };
            for (var i = 0; i < keys.Length; i++)
            {
                var end = i + 1 < keys.Length ? starts[i + 1] : context.UserPayload.Length;
                var text = context.UserPayload[starts[i]..end];
                if (keys[i] == "active_decisions" && text.Contains("Decision target content"))
                {
                    var targetStart = text.IndexOf("Decision target content", StringComparison.Ordinal);
                    var targetText = text[targetStart..^Environment.NewLine.Length];
                    AssertMeasurement(segments.Single(s => s.Key == "decision_target_content"), targetText, true);
                    text = text[..targetStart] + Environment.NewLine;
                }
                var present = keys[i] switch {
                    "active_corrections" => !text.Contains("(none)"),
                    "active_decisions" => !text.Contains("(none)"),
                    "previous_semantic_result" => !text.Contains("(none yet)"), _ => true };
                AssertMeasurement(segments.Single(s => s.Key == keys[i]), text, present);
            }
            foreach (var key in SemanticPackageLoader.ConditionalReferenceKeys)
            {
                var refMeasurement = segments.Single(s => s.Key == $"conditional_reference:{key}");
                if (key == "history" && context.Snapshot.PackageProvenance.ConditionalReferencesSent.Count > 0)
                    AssertMeasurement(refMeasurement, context.Instructions[core.Length..runtimeStart], true);
                else AssertMeasurement(refMeasurement, "", false);
            }
        }
    }

    [Fact]
    public void ConditionalReferences_AccountForActualSelectedText_InSelectionOrder()
    {
        var package = new SemanticPackageLoader().Load(["handoff", "verification", "architecture", "history"]);
        var context = ContextAssembler.Build(new Issue(), package, null, 120_000);
        foreach (var reference in package.Provenance.ConditionalReferencesSent)
        {
            var text = Environment.NewLine + "---" + Environment.NewLine +
                $"## Conditional Reference: {reference.CanonicalPath} (sha256: {reference.Sha256})" +
                Environment.NewLine + Environment.NewLine + package.ConditionalReferenceTexts[reference.Key] + Environment.NewLine;
            AssertMeasurement(context.Snapshot.ContextSegments!.Single(s => s.Key == $"conditional_reference:{reference.Key}"), text, true);
        }
    }

    [Fact]
    public void MultipleDecisionTargets_AggregateWithoutCountingMetadataOrInactiveDecisions()
    {
        var issue = new Issue { IssueId = "ISS-MULTI", CurrentRevisionId = "R1", CurrentRevisionNumber = 1,
            Revisions = [new InputRevision { RevisionId = "R1", ProblemStatement = "Đích", SuppliedContext = "Nguồn" }],
            Decisions = [new UserDecision { DecisionId = "D1", TargetRevisionId = "R1" },
                new UserDecision { DecisionId = "D2", TargetRevisionId = "R1" },
                new UserDecision { DecisionId = "INACTIVE", IsActive = false }],
            Corrections = [new UserCorrection { CorrectionId = "INACTIVE", IsActive = false }] };
        var context = ContextAssembler.Build(issue, new SemanticPackageLoader().Load(), null, 120_000);
        var targetText = "Decision target request: Đích\nTarget context: Nguồn" + Environment.NewLine;
        AssertMeasurement(context.Snapshot.ContextSegments!.Single(s => s.Key == "decision_target_content"), targetText + targetText, true);
        Assert.DoesNotContain("INACTIVE", context.UserPayload);
        Assert.Equal(context.Instructions.Length + context.UserPayload.Length, context.Snapshot.ContextSegments!.Sum(s => s.CharacterCount));
    }

    [Fact]
    public void AdjacentSnapshots_ExposeSameChangedAddedRemoved_AndLegacyGap()
    {
        var scenarios = Scenarios();
        var a = scenarios[0].Context.Snapshot;
        Assert.All(ContextAttribution.Compare(a, scenarios[1].Context.Snapshot)!, row => Assert.Equal("SAME", row.State));
        Assert.Equal("CHANGED", ContextAttribution.Compare(a, scenarios[2].Context.Snapshot)!.Single(s => s.Key == "problem_statement").State);
        Assert.Equal("ADDED", ContextAttribution.Compare(scenarios[2].Context.Snapshot, scenarios[3].Context.Snapshot)!.Single(s => s.Key == "previous_semantic_result").State);
        Assert.Equal("REMOVED", ContextAttribution.Compare(scenarios[3].Context.Snapshot, scenarios[2].Context.Snapshot)!.Single(s => s.Key == "previous_semantic_result").State);
        Assert.Null(ContextAttribution.Compare(a, new EffectiveInputSnapshot { IssueId = a.IssueId }));
        Assert.Throws<ArgumentException>(() => ContextAttribution.Compare(a, new EffectiveInputSnapshot { IssueId = "OTHER" }));
        var reportPath = Environment.GetEnvironmentVariable("REVAMP_T1_MEASUREMENTS_PATH");
        if (!string.IsNullOrEmpty(reportPath))
            File.WriteAllText(reportPath, JsonSerializer.Serialize(scenarios.Select((s, i) => new {
                Scenario = s.Name, s.Context.Snapshot.IssueId, s.Context.Snapshot.InputRevisionId,
                s.Context.Snapshot.ContextSegments,
                Comparison = i == 0 ? null : ContextAttribution.Compare(scenarios[i - 1].Context.Snapshot, s.Context.Snapshot)
            }), JsonDefaults.Options));
    }

    private const string WorkProductJson = """
        {"current_understanding":"Hiểu","material_claims":[],"unknowns":[],"diagnosis":"Chẩn đoán","current_conclusion":"UNKNOWN","conclusion_explanation":"Cần kiểm chứng","local_correction":null,"proposal":null,"evidence_needed_next":null}
        """;

    [Theory]
    [InlineData("{\"cached_tokens\":80}", 80)]
    [InlineData("{\"cached_tokens\":0}", 0)]
    [InlineData("{}", null)]
    [InlineData("null", null)]
    [InlineData("{\"cached_tokens\":null}", null)]
    public void ResponsesUsage_PreservesCachedInput_WithoutInventingCacheWrites(string details, int? expected)
    {
        var envelope = System.Text.Json.Nodes.JsonNode.Parse("""
            {"status":"completed","model":"fixture-model","usage":{"input_tokens":100,"output_tokens":20,"total_tokens":120},"output":[{"type":"message","role":"assistant","status":"completed","content":[{"type":"output_text","text":""}]}]}
            """)!;
        envelope["usage"]!["input_tokens_details"] = System.Text.Json.Nodes.JsonNode.Parse(details);
        envelope["output"]![0]!["content"]![0]!["text"] = WorkProductJson;
        var usage = OpenAiResponsesAdapter.ParseResponsesApiEnvelope(envelope.ToJsonString(), "openai", "fixture-model").Usage!;
        Assert.Equal(100, usage.InputTokens); Assert.Equal(20, usage.OutputTokens); Assert.Equal(120, usage.TotalTokens);
        Assert.Equal(expected, usage.CachedInputTokens);
        Assert.Equal(expected.HasValue ? 100 - expected : null, usage.NonCachedInputTokens);
        var restored = JsonSerializer.Deserialize<ProviderUsage>(JsonSerializer.Serialize(usage, JsonDefaults.Options), JsonDefaults.Options)!;
        Assert.Equal(usage, restored);
    }

    [Fact]
    public void LegacyUsageAndSnapshot_RemainReadable_WithUnknownAttributionAndCachedInput()
    {
        var usage = JsonSerializer.Deserialize<ProviderUsage>("{\"inputTokens\":100,\"outputTokens\":20,\"totalTokens\":120}", JsonDefaults.Options)!;
        Assert.Equal(100, usage.InputTokens); Assert.Null(usage.CachedInputTokens); Assert.Null(usage.NonCachedInputTokens);
        Assert.Null(JsonSerializer.Deserialize<EffectiveInputSnapshot>("{}", JsonDefaults.Options)!.ContextSegments);
    }

    private sealed class RecordingAdapter : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) =>
            ("https://fixture.invalid/", OpenAiResponsesAdapter.BuildRequestBody(request, auditCapture: true));
        public ReasonerInvocationRequest? LastRequest { get; private set; }
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(HardeningTests.Success() with { Usage = new ProviderUsage(100, 20, 120, 80) });
        }
    }

    [Fact]
    public async Task ProductionCoordinator_PersistsExactCallMeasurementsAndUsage_AcrossReopen()
    {
        var root = Path.Combine(Path.GetTempPath(), "revamp-t1-" + Guid.NewGuid().ToString("N"));
        var store = new IssueStore(root);
        var adapter = new RecordingAdapter();
        using var coordinator = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
        var issue = await coordinator.CreateIssueAsync("Đo", "Vấn đề", "Nguồn");
        var first = await coordinator.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        var second = await coordinator.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        var view = await coordinator.OpenIssueAsync(issue.IssueId);
        var persisted = new IssueStore(root).TryLoadCall(issue.IssueId, second.CallRecord.CallId)!;
        Assert.Equal(adapter.LastRequest!.Instructions, persisted.EffectiveInput.InstructionsText);
        Assert.Equal(adapter.LastRequest.UserPayload, persisted.EffectiveInput.UserPayloadText);
        Assert.Equal(adapter.PrepareAuditCapture(adapter.LastRequest).RequestBodyJson, persisted.EffectiveInput.RequestBodyJson);
        Assert.DoesNotContain("contextSegments", persisted.EffectiveInput.RequestBodyJson);
        Assert.Equal(second.CallRecord.EffectiveInput.ContextSegments, persisted.EffectiveInput.ContextSegments);
        Assert.Equal(80, persisted.Usage!.CachedInputTokens);
        Assert.Equal(80, view.CurrentResult!.Usage!.CachedInputTokens);
        Assert.Equal(80, view.Issue.Calls.Last().Usage!.CachedInputTokens);
        var comparison = ContextAttribution.Compare(view.CallRecords[0].EffectiveInput, view.CallRecords[1].EffectiveInput)!;
        Assert.Equal("SAME", comparison.Single(s => s.Key == "semantic_core").State);
        Assert.Equal("ADDED", comparison.Single(s => s.Key == "previous_semantic_result").State);
        Assert.Equal(issue.CurrentRevisionId, persisted.EffectiveInput.InputRevisionId);
    }

    private sealed class FixtureCredential : ICredentialStore
    {
        public bool IsReadable(string targetName) => true;
        public string? ReadSecret(string targetName) => "fixture-credential-only";
        public void WriteSecret(string targetName, string userName, string secret) => throw new NotSupportedException();
        public bool DeleteSecret(string targetName) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ProductionAdapter_TcpFixture_PreservesRequestAndParsesCachedUsage()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var response = JsonSerializer.Serialize(new {
            status = "completed", model = "fixture-model",
            usage = new { input_tokens = 100, input_tokens_details = new { cached_tokens = 80 }, output_tokens = 20, total_tokens = 120 },
            output = new[] { new { type = "message", role = "assistant", status = "completed",
                content = new[] { new { type = "output_text", text = WorkProductJson } } } }
        });
        async Task<string> Serve()
        {
            using var client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream = client.GetStream();
            using var headerBytes = new MemoryStream();
            var one = new byte[1];
            var header = "";
            while (!header.EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                Assert.Equal(1, await stream.ReadAsync(one, timeout.Token));
                headerBytes.WriteByte(one[0]);
                Assert.True(headerBytes.Length < 16_384);
                header = Encoding.ASCII.GetString(headerBytes.ToArray());
            }
            var length = int.Parse(header.Split("\r\n").Single(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
            var body = new byte[length];
            await stream.ReadExactlyAsync(body, timeout.Token);
            var bytes = Encoding.UTF8.GetBytes(response);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"), timeout.Token);
            await stream.WriteAsync(bytes, timeout.Token);
            return Encoding.UTF8.GetString(body);
        }
        var served = Serve();
        using var adapter = OpenAiResponsesAdapter.CreateForLoopbackTest(new FixtureCredential(), new Uri($"http://127.0.0.1:{port}/v1/responses"));
        var context = Scenarios().Last().Context;
        var request = new ReasonerInvocationRequest("CALL-TCP", "fixture-model", "unused", context.Instructions, context.UserPayload, 16_384, 5);
        var expectedBody = OpenAiResponsesAdapter.BuildRequestBody(request);
        var outcome = await adapter.InvokeAsync(request, timeout.Token);
        Assert.Equal(AdapterOutcomeKind.Success, outcome.Kind);
        Assert.Equal(new ProviderUsage(100, 20, 120, 80), outcome.Usage);
        Assert.Equal(expectedBody, await served);
        Assert.Equal("Hiểu", outcome.WorkProduct!.CurrentUnderstanding);
    }
}
