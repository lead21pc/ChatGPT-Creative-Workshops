using System.Text;
using System.Text.Json;
using RevampNext.Core;
using Xunit;
using Xunit.Abstractions;

namespace RevampNext.Tests;

public sealed class DecisionTargetSharingTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "revamp-c1-" + Guid.NewGuid().ToString("N"));
    private const string FullHeader = "Decision target content (historical; User authority applies only as recorded):";
    private const string ReferenceHeader = "Decision target reference:";
    private static int Count(string text, string value) => text.Split(value, StringSplitOptions.None).Length - 1;
    private static string Full(ReasonerResult result) => FullHeader + Environment.NewLine
        + JsonSerializer.Serialize(result.WorkProduct, JsonDefaults.Options) + Environment.NewLine;

    private static (Issue Issue, LoadedSemanticPackage Package, Dictionary<string, ReasonerResult> Targets) Fixture(params string[] targets)
    {
        var package = new SemanticPackageLoader().Load();
        var issue = new Issue { IssueId = "ISS-C1", Title = "Đo context", CurrentRevisionId = "R2",
            CurrentRevisionNumber = 2, ProblemStatement = "Kiểm tra vấn đề 🐦", SuppliedContext = "Bằng chứng ban đầu",
            Revisions = [new InputRevision { RevisionId = "R1", RevisionNumber = 1, ProblemStatement = "Đích", SuppliedContext = "Nguồn" },
                new InputRevision { RevisionId = "R2", RevisionNumber = 2 }],
            Corrections = [new UserCorrection { CorrectionId = "COR-1", CreatedInRevisionId = "R2",
                CreatedAtUtc = DateTimeOffset.UnixEpoch, Text = "LATER_CORRECTION" }] };
        var results = new Dictionary<string, ReasonerResult>();
        foreach (var id in new[] { "RES-1", "RES-2" })
            results[id] = new ReasonerResult { ResultId = id, CallId = "CALL-" + id, IssueId = issue.IssueId,
                InputRevisionId = "R1", InputRevisionNumber = 1, PackageProvenance = package.Provenance,
                WorkProduct = new SemanticWorkProduct { CurrentUnderstanding = "Đã hiểu", Diagnosis = "Chưa đủ dữ liệu",
                    CurrentConclusion = ConclusionType.UNKNOWN, ConclusionExplanation = "Cần kiểm chứng",
                    MaterialClaims = [new ClaimRecord { ClaimText = "Có nguồn", Classification = ClaimClassification.OBSERVED,
                        BasisStatus = BasisStatus.SUPPLIED_SOURCE, BasisReference = "Context" }],
                    Unknowns = ["Nguyên nhân?"], LocalCorrection = "Kiểm tra local", Proposal = "Đề xuất được ghi nhận" } };
        foreach (var id in targets)
            issue.Decisions.Add(new UserDecision { DecisionId = "DEC-" + (issue.Decisions.Count + 1), TargetResultId = id,
                TargetRevisionId = "R1", Kind = issue.Decisions.Count % 2 == 0 ? UserDecisionKind.ContinueInvestigation : UserDecisionKind.RejectConclusion,
                Note = "Ghi chú " + issue.Decisions.Count, CreatedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(issue.Decisions.Count) });
        return (issue, package, results);
    }

    [Theory]
    [InlineData("RES-1", 1, 0)]
    [InlineData("RES-1,RES-1,RES-1", 1, 2)]
    [InlineData("RES-1,RES-2,RES-1", 2, 1)]
    [InlineData("RES-1,RES-2", 2, 0)]
    public void FullBodiesAndReferences_PreserveIdentityOrderAndEveryDecision(string ids, int fullCount, int referenceCount)
    {
        var (issue, package, targets) = Fixture(ids.Split(','));
        var context = ContextAssembler.Build(issue, package, null, 120_000, targets);
        Assert.Equal(fullCount, Count(context.UserPayload, Full(targets["RES-1"]))); // Both results deliberately have identical content.
        Assert.Equal(referenceCount, Count(context.UserPayload, ReferenceHeader));
        Assert.Equal(issue.Decisions.Select(d => d.DecisionId), context.Snapshot.IncludedDecisionIds);
        var cursor = -1;
        var seen = new HashSet<string>();
        foreach (var decision in issue.Decisions)
        {
            var metadata = $"- [{decision.DecisionId} | {decision.Kind} | target: {decision.TargetRevisionId} / {decision.TargetResultId} | {decision.AuthorityScope} | {decision.CreatedAtUtc:O} | note: {decision.Note}]";
            var position = context.UserPayload.IndexOf(metadata, StringComparison.Ordinal);
            Assert.True(position > cursor);
            var bodyStart = position + metadata.Length + Environment.NewLine.Length;
            if (seen.Add(decision.TargetResultId!))
                Assert.StartsWith(Full(targets[decision.TargetResultId!]), context.UserPayload[bodyStart..]);
            else
                Assert.StartsWith($"{ReferenceHeader} Issue {issue.IssueId} / result {decision.TargetResultId} / revision {decision.TargetRevisionId}; full historical target already included above in this request; User authority applies only as recorded.", context.UserPayload[bodyStart..]);
            cursor = position;
        }
        // A second assembly must start with a full body again, with no cross-request state.
        Assert.Equal(context.UserPayload, ContextAssembler.Build(issue, package, null, 120_000, targets).UserPayload);
        Assert.Throws<ContextTooLargeException>(() => ContextAssembler.Build(issue, package, null,
            context.Snapshot.TotalCharCount - 1, targets));
        Assert.Equal(context.UserPayload, ContextAssembler.Build(issue, package, null,
            context.Snapshot.TotalCharCount, targets).UserPayload);
    }

    [Theory]
    [InlineData("RES-1")]
    [InlineData("RES-2")]
    public void HistoricalTarget_IsSeparateFromLatestResultAndLaterCorrection(string previousId)
    {
        var (issue, package, targets) = Fixture("RES-1", "RES-1");
        var context = ContextAssembler.Build(issue, package, targets[previousId], 120_000, targets);
        Assert.Equal(1, Count(context.UserPayload, Full(targets["RES-1"])));
        Assert.Equal(1, Count(context.UserPayload, ReferenceHeader));
        Assert.Contains("Issue ISS-C1 / result RES-1 / revision R1", context.UserPayload);
        Assert.Contains("HISTORICAL — belongs to R1, BEFORE later revisions/corrections up to R2", context.UserPayload);
        Assert.Equal(previousId, context.Snapshot.IncludedHistoricalResultId);
        Assert.Equal(1, Count(context.UserPayload, "LATER_CORRECTION"));
        Assert.Contains($"Result ID: {previousId}", context.UserPayload);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("issue")]
    [InlineData("revision")]
    [InlineData("binding")]
    public void InvalidTarget_IsRejectedBeforeSharing(string defect)
    {
        var (issue, package, targets) = Fixture("RES-1", "RES-1");
        switch (defect)
        {
            case "missing": targets.Clear(); break;
            case "issue": targets["RES-1"].IssueId = "OTHER"; break;
            case "revision": issue.Decisions[1].TargetRevisionId = "R2"; break;
            case "binding": targets["RES-1"].ResultId = "RES-2"; break;
        }
        Assert.Throws<InvalidDataException>(() => ContextAssembler.Build(issue, package, null, 120_000, targets));
    }

    [Fact]
    public void SameResultTextInDifferentIssues_DoesNotShareAcrossRequests()
    {
        var (issue, package, targets) = Fixture("RES-1", "RES-1");
        var first = ContextAssembler.Build(issue, package, null, 120_000, targets);
        issue.IssueId = "OTHER";
        targets["RES-1"].IssueId = issue.IssueId;
        var second = ContextAssembler.Build(issue, package, null, 120_000, targets);
        Assert.Equal(1, Count(second.UserPayload, Full(targets["RES-1"])));
        Assert.Contains("Issue OTHER / result RES-1 / revision R1", second.UserPayload);
        Assert.DoesNotContain("Issue ISS-C1 / result", second.UserPayload);
        Assert.NotEqual(first.UserPayload, second.UserPayload);
    }

    [Fact]
    public void SizeFixtures_MeasureExactSentSegmentsAndRequest()
    {
        var rows = new List<object>();
        foreach (var ids in new[] { Array.Empty<string>(), ["RES-1"], ["RES-1", "RES-1"],
                     ["RES-1", "RES-1", "RES-1"], ["RES-1", "RES-2", "RES-1"] })
        {
            var (issue, package, targets) = Fixture(ids);
            var context = ContextAssembler.Build(issue, package, targets["RES-2"], 120_000, targets);
            var body = OpenAiResponsesAdapter.BuildRequestBody(new ReasonerInvocationRequest("CALL-C1", "fixture-model", "unused",
                context.Instructions, context.UserPayload, 16_384, 300));
            var segments = context.Snapshot.ContextSegments!;
            var bytes = Encoding.UTF8.GetByteCount(context.Instructions) + Encoding.UTF8.GetByteCount(context.UserPayload);
            Assert.Equal(bytes, segments.Sum(s => s.Utf8ByteCount));
            var start = context.UserPayload.IndexOf("## Active User Decisions", StringComparison.Ordinal);
            var end = context.UserPayload.IndexOf("## Latest Relevant", StringComparison.Ordinal);
            var decisionSection = context.UserPayload[start..end];
            var lines = decisionSection.Split(Environment.NewLine);
            var targetText = new StringBuilder();
            var inTarget = false;
            foreach (var line in lines[..^1])
            {
                if (line.StartsWith("- [", StringComparison.Ordinal)) inTarget = true;
                else if (inTarget && line.Length > 0) targetText.AppendLine(line);
            }
            var targetMeasurement = segments.Single(s => s.Key == "decision_target_content");
            Assert.Equal(Encoding.UTF8.GetByteCount(targetText.ToString()), targetMeasurement.Utf8ByteCount);
            Assert.Equal(TokenAttributionTests.Hash(targetText.ToString()), targetMeasurement.Sha256);
            if (ids.Length > ids.Distinct().Count())
            {
                // Re-expand only the shared bodies to the pre-C1 representation.
                var oldPayload = context.UserPayload;
                foreach (var line in lines.Where(l => l.StartsWith(ReferenceHeader, StringComparison.Ordinal)))
                    oldPayload = oldPayload.Replace(line + Environment.NewLine, Full(targets["RES-1"]), StringComparison.Ordinal);
                Assert.True(Encoding.UTF8.GetByteCount(oldPayload) > Encoding.UTF8.GetByteCount(context.UserPayload));
                var oldBody = OpenAiResponsesAdapter.BuildRequestBody(new ReasonerInvocationRequest("CALL-C1", "fixture-model", "unused",
                    context.Instructions, oldPayload, 16_384, 300));
                Assert.True(Encoding.UTF8.GetByteCount(oldBody) > Encoding.UTF8.GetByteCount(body));
                // Persisted pre-C1 text is data: deserialization must preserve it rather than migrate it.
                var oldSnapshot = new EffectiveInputSnapshot { IssueId = issue.IssueId, UserPayloadText = oldPayload,
                    InstructionsText = context.Instructions, RequestBodyJson = oldBody };
                var restored = JsonSerializer.Deserialize<EffectiveInputSnapshot>(JsonSerializer.Serialize(oldSnapshot, JsonDefaults.Options), JsonDefaults.Options)!;
                Assert.Equal(oldPayload, restored.UserPayloadText);
                Assert.Equal(oldBody, restored.RequestBodyJson);
                Assert.Null(restored.ContextSegments);
            }
            var scenario = ids.Length == 0 ? "0" : string.Join("→", ids);
            output.WriteLine($"{scenario}: active_decisions={segments.Single(s => s.Key == "active_decisions").Utf8ByteCount}; decision_target_content={targetMeasurement.Utf8ByteCount}; context={bytes}; request={Encoding.UTF8.GetByteCount(body)}");
            rows.Add(new { Scenario = scenario, Snapshot = context.Snapshot, RequestBody = body });
        }
        var path = Environment.GetEnvironmentVariable("REVAMP_C1_MEASUREMENTS_PATH");
        if (!string.IsNullOrEmpty(path)) File.WriteAllText(path, JsonSerializer.Serialize(rows, JsonDefaults.Options));
    }

    private sealed class RecordingAdapter : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) =>
            ("https://fixture.invalid/", OpenAiResponsesAdapter.BuildRequestBody(request, auditCapture: true));
        public int Calls { get; private set; }
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(HardeningTests.Success("HISTORICAL_TARGET"));
        }
    }

    [Fact]
    public async Task Reload_ReconstructsSharingFromExistingDecisionState_AndKeepsOldSnapshotReadable()
    {
        var store = new IssueStore(_root);
        var adapter = new RecordingAdapter();
        using var coordinator = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
        var issue = await coordinator.CreateIssueAsync("Reload", "Problem", "Context");
        var first = await coordinator.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        var result = first.Result!;
        await coordinator.RecordDecisionAsync(issue.IssueId, UserDecisionKind.ContinueInvestigation, "First", result.ResultId, result.InputRevisionId);
        await coordinator.RecordDecisionAsync(issue.IssueId, UserDecisionKind.ContinueInvestigation, "Second", result.ResultId, result.InputRevisionId);
        await coordinator.AddCorrectionAsync(issue.IssueId, "LATER_CORRECTION");
        var before = (await coordinator.SubmitReasonerCallAsync(issue.IssueId, new AppConfig())).CallRecord;
        using var reopened = new IssueCoordinator(new IssueStore(_root), new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
        var view = await reopened.OpenIssueAsync(issue.IssueId);
        var rebuilt = ContextAssembler.Build(view.Issue, new SemanticPackageLoader().Load(), result, 120_000,
            new Dictionary<string, ReasonerResult> { [result.ResultId] = new IssueStore(_root).TryLoadResult(issue.IssueId, result.ResultId)! });
        Assert.Equal(before.EffectiveInput.UserPayloadText, rebuilt.UserPayload);
        Assert.Equal(1, Count(rebuilt.UserPayload, ReferenceHeader));
        Assert.Equal(1, Count(rebuilt.UserPayload, Full(result)));
        var after = await reopened.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        Assert.Equal(1, Count(after.CallRecord.EffectiveInput.UserPayloadText, ReferenceHeader));
        Assert.Equal(view.Issue.Decisions.Select(d => d.DecisionId), after.CallRecord.EffectiveInput.IncludedDecisionIds);
        Assert.Equal(first.CallRecord.EffectiveInput.UserPayloadText,
            new IssueStore(_root).TryLoadCall(issue.IssueId, first.CallRecord.CallId)!.EffectiveInput.UserPayloadText);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("issue")]
    [InlineData("revision")]
    [InlineData("binding")]
    public async Task InvalidPersistedTarget_BlocksProviderAndCallCreation(string defect)
    {
        var store = new IssueStore(_root);
        var adapter = new RecordingAdapter();
        using var coordinator = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
        var issue = await coordinator.CreateIssueAsync("Invalid", "Problem", "Context");
        var result = (await coordinator.SubmitReasonerCallAsync(issue.IssueId, new AppConfig())).Result!;
        await coordinator.RecordDecisionAsync(issue.IssueId, UserDecisionKind.ContinueInvestigation, "First", result.ResultId, result.InputRevisionId);
        await coordinator.RecordDecisionAsync(issue.IssueId, UserDecisionKind.ContinueInvestigation, "Second", result.ResultId, result.InputRevisionId);
        var resultPath = Path.Combine(_root, "issues", issue.IssueId, "results", result.ResultId + ".json");
        switch (defect)
        {
            case "missing": File.Delete(resultPath); break;
            case "issue": result.IssueId = "OTHER"; break;
            case "binding": result.ResultId = "OTHER"; break;
            case "revision":
                var state = store.LoadIssue(issue.IssueId);
                state.Decisions[1].TargetRevisionId = state.CurrentRevisionId;
                store.SaveIssue(state);
                break;
        }
        if (defect is "issue" or "binding") File.WriteAllText(resultPath, JsonSerializer.Serialize(result, JsonDefaults.Options));
        var calls = store.LoadIssue(issue.IssueId).Calls.Count;
        await Assert.ThrowsAsync<InvalidDataException>(() => coordinator.SubmitReasonerCallAsync(issue.IssueId, new AppConfig()));
        Assert.Equal(1, adapter.Calls);
        Assert.Equal(calls, store.LoadIssue(issue.IssueId).Calls.Count);
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
