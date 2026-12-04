using System.Text.Json.Nodes;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class StructureAndContinuityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "revamp-structure-" + Guid.NewGuid().ToString("N"));
    private const string Valid = """
        {"current_understanding":"Hiểu","material_claims":[{"claim_text":"Claim","classification":"INFERRED","basis_status":"SUPPLIED_SOURCE","basis_reference":"Context"}],"unknowns":[],"diagnosis":"Chẩn đoán","current_conclusion":"UNKNOWN","conclusion_explanation":"Thiếu dữ liệu","local_correction":null,"proposal":null,"evidence_needed_next":null}
        """;

    [Theory]
    [InlineData("current_conclusion", "\"999\"")]
    [InlineData("current_conclusion", "999")]
    [InlineData("current_conclusion", "\"0\"")]
    [InlineData("current_conclusion", "\"UNKNOWN, PROPOSAL\"")]
    [InlineData("classification", "\"999\"")]
    [InlineData("classification", "0")]
    [InlineData("classification", "\"OBSERVED, INFERRED\"")]
    [InlineData("basis_status", "\"999\"")]
    [InlineData("basis_status", "1")]
    [InlineData("basis_status", "\"SUPPLIED_SOURCE, UNAVAILABLE_FOR_CHECK\"")]
    public void InvalidEnumRepresentationsAreRejected(string name, string value)
    {
        var obj = JsonNode.Parse(Valid)!;
        var target = name == "current_conclusion" ? obj : obj["material_claims"]![0]!;
        target[name] = JsonNode.Parse(value);
        Assert.Throws<InvalidWorkProductException>(() => WorkProductValidator.ParseWorkProductJson(obj.ToJsonString(), "Reasoner"));
    }

    [Theory]
    [InlineData("\"current_conclusion\":\"UNKNOWN\"", "\"current_conclusion\":\"UNKNOWN\",\"current_conclusion\":\"PROPOSAL\"")]
    [InlineData("\"classification\":\"INFERRED\"", "\"classification\":\"INFERRED\",\"classification\":\"OBSERVED\"")]
    public void DuplicateFieldsAreRejected(string before, string after) =>
        Assert.Throws<InvalidWorkProductException>(() => WorkProductValidator.ParseWorkProductJson(Valid.Replace(before, after), "Reasoner"));

    [Fact]
    public async Task OlderDecisionContent_RemainsIntelligible_WhenLatestChanges_OrBlocksIfMissing()
    {
        var store = new IssueStore(_root);
        var adapter = new HardeningTests.ControlledAdapter();
        adapter.Completion.SetResult(HardeningTests.Success("DECISION_TARGET_OLD_CONTENT"));
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
        var issue = await coord.CreateIssueAsync("Continuity", "Problem", "Context");
        var first = (await coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig())).Result!;
        await coord.RecordDecisionAsync(issue.IssueId, UserDecisionKind.AcceptConclusion, "Giữ kết luận này",
            first.ResultId, first.InputRevisionId);
        (await adapter.Completion.Task).WorkProduct!.CurrentUnderstanding = "LATEST_UNRELATED_CONTENT";
        var second = await coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        Assert.NotEqual(first.ResultId, second.Result!.ResultId);
        var third = await coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        Assert.Contains("Decision target content", third.CallRecord.EffectiveInput.UserPayloadText);
        Assert.Contains("DECISION_TARGET_OLD_CONTENT", third.CallRecord.EffectiveInput.UserPayloadText);
        var context = third.CallRecord.EffectiveInput.UserPayloadText;
        Assert.Contains(first.ResultId, context);
        File.Delete(Path.Combine(_root, "issues", issue.IssueId, "results", first.ResultId + ".json"));
        var count = store.LoadIssue(issue.IssueId).Calls.Count;
        await Assert.ThrowsAsync<InvalidDataException>(() => coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig()));
        Assert.Equal(count, store.LoadIssue(issue.IssueId).Calls.Count);
    }

    [Fact]
    public async Task ResultWriteFailure_PreservesPreviousPointer_AndCompleteOrphanIsNotPromoted()
    {
        var store = new IssueStore(_root);
        var adapter = new HardeningTests.ControlledAdapter();
        adapter.Completion.SetResult(HardeningTests.Success());
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
        var issue = await coord.CreateIssueAsync("Commit boundary", "Problem", "");
        var first = await coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        var issueWrites = 0;
        store.BeforeWrite = path =>
        {
            if (Path.GetFileName(path) == "issue.json" && ++issueWrites == 2)
                throw new IOException("INJECTED_POINTER_WRITE_FAILURE");
        };
        await Assert.ThrowsAsync<IOException>(() => coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig()));
        Assert.Equal(first.Result!.ResultId, store.LoadIssue(issue.IssueId).CurrentResultId);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_root, "issues", issue.IssueId, "results")).Length);
        Assert.True(coord.HasActiveCall(issue.IssueId)); // Terminal issue commit has not happened.
        store.BeforeWrite = null;
        using var restarted = new IssueCoordinator(new IssueStore(_root), new SemanticPackageLoader(), new HardeningTests.Cred(), adapter);
        var reopened = await restarted.OpenIssueAsync(issue.IssueId);
        Assert.Equal(first.Result.ResultId, reopened.CurrentResult!.ResultId);
        Assert.Equal(CallStatus.Interrupted, reopened.Issue.Calls.Last().Status);
        Assert.Equal(CallStatus.Interrupted, reopened.CallRecords.Last().Status);
    }

    [Fact]
    public async Task ArtifactExistenceDoesNotEstablishValidity()
    {
        var store = new IssueStore(_root);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new HardeningTests.Cred(), new HardeningTests.ControlledAdapter());
        var issue = await coord.CreateIssueAsync("Corrupt", "Problem", "");
        var dir = Path.Combine(_root, "issues", issue.IssueId, "results");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "RES-BAD.json"), "{}");
        Assert.False(store.ResultExists(issue.IssueId, "RES-BAD"));
        issue.CurrentResultId = "RES-BAD";
        Assert.Throws<InvalidDataException>(() => store.SaveIssue(issue));
        Assert.Null(store.LoadIssue(issue.IssueId).CurrentResultId);
    }

    [Fact]
    public void EscapedProviderCaptureAndEveryWorkProductField_AreProtected()
    {
        const string secret = "opaque-credential+/=12345678";
        var wp = new SemanticWorkProduct
        {
            CurrentUnderstanding = secret, Diagnosis = secret, ConclusionExplanation = secret,
            LocalCorrection = secret, Proposal = secret, EvidenceNeededNext = secret,
            Unknowns = [secret], MaterialClaims = [new ClaimRecord { ClaimText = secret,
                BasisReference = secret, ClassificationSource = secret }]
        };
        var clean = SecretSanitizer.Protect(wp, [secret]);
        Assert.True(clean.DataWasSanitized);
        Assert.DoesNotContain(secret, System.Text.Json.JsonSerializer.Serialize(clean));
        var raw = System.Text.Json.JsonSerializer.Serialize(new { error = secret });
        var capture = SecretSanitizer.SanitizeCapture(raw, [secret]);
        Assert.DoesNotContain(secret, JsonNode.Parse(capture)!["error"]!.GetValue<string>());
        Assert.Contains("dataWasSanitized", capture);
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
