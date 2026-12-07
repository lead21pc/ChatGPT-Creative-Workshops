using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class PersistenceAndRevisionTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), $"revamp-persist-test-{Guid.NewGuid():N}");

    private sealed class DummyCredStore : ICredentialStore
    {
        public bool IsReadable(string targetName) => false;
        public string? ReadSecret(string targetName) => null;
        public void WriteSecret(string targetName, string userName, string secret) { }
        public bool DeleteSecret(string targetName) => false;
    }

    private sealed class DummyAdapter : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) =>
            ("https://fixture.invalid/", OpenAiResponsesAdapter.BuildRequestBody(request, auditCapture: true));
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task SaveLoadAndReopenContinuity_PreservesRevisionsCorrectionsDecisionsAndStatus()
    {
        var store1 = new IssueStore(_dataRoot);
        using var coord1 = new IssueCoordinator(store1, new SemanticPackageLoader(), new DummyCredStore(), new DummyAdapter());

        var created = await coord1.CreateIssueAsync("Kiểm thử lưu trữ", "Vấn đề R1", "Ngữ cảnh ban đầu", ["history"]);
        Assert.Equal("R1", created.CurrentRevisionId);

        var v2 = await coord1.AddCorrectionAsync(created.IssueId, "Bổ sung correction R2");
        Assert.Equal("R2", v2.Issue.CurrentRevisionId);

        var v3 = await coord1.RecordDecisionAsync(created.IssueId, UserDecisionKind.ContinueInvestigation, "Cần kiểm thêm");
        Assert.Equal("R3", v3.Issue.CurrentRevisionId);
        Assert.Equal(UserDecision.SemanticOnlyAuthorityScope, v3.Issue.Decisions[0].AuthorityScope);

        // Close/reopen does NOT increment revision
        var closed = await coord1.SetIssueStatusAsync(created.IssueId, IssueStatus.Closed);
        Assert.Equal(IssueStatus.Closed, closed.Issue.Status);
        Assert.Equal("R3", closed.Issue.CurrentRevisionId);

        // Reopen with brand new IssueStore + IssueCoordinator instance
        var store2 = new IssueStore(_dataRoot);
        using var coord2 = new IssueCoordinator(store2, new SemanticPackageLoader(), new DummyCredStore(), new DummyAdapter());
        var reopened = await coord2.OpenIssueAsync(created.IssueId);

        Assert.Equal("Kiểm thử lưu trữ", reopened.Issue.Title);
        Assert.Equal("Vấn đề R1", reopened.Issue.ProblemStatement);
        Assert.Equal("Ngữ cảnh ban đầu", reopened.Issue.SuppliedContext);
        Assert.Equal(["history"], reopened.Issue.SelectedReferenceKeys);
        Assert.Equal("R3", reopened.Issue.CurrentRevisionId);
        Assert.Equal(3, reopened.Issue.Revisions.Count);
        Assert.Single(reopened.Issue.Corrections);
        Assert.Equal("Bổ sung correction R2", reopened.Issue.Corrections[0].Text);
        Assert.Single(reopened.Issue.Decisions);
        Assert.Equal(UserDecisionKind.ContinueInvestigation, reopened.Issue.Decisions[0].Kind);
        Assert.Equal(IssueStatus.Closed, reopened.Issue.Status);
    }

    [Fact]
    public async Task RestartWithPendingCall_MarksInterruptedAndDoesNotPromoteOrphanedResult()
    {
        var store1 = new IssueStore(_dataRoot);
        using var coord1 = new IssueCoordinator(store1, new SemanticPackageLoader(), new DummyCredStore(), new DummyAdapter());
        var issue = await coord1.CreateIssueAsync("Crash boundary", "Vấn đề", "");

        var pendingCall = new ReasonerCallRecord
        {
            CallId = "CALL-PENDING-CRASH",
            IssueId = issue.IssueId,
            InputRevisionId = "R1",
            InputRevisionNumber = 1,
            StartedAtUtc = DateTimeOffset.UtcNow,
            ProviderId = "openai",
            ConfiguredModelId = "gpt-6.1-sol",
            PackageRevision = "74ea83efca906759712ccb229d9ef15f23218beb",
            Status = CallStatus.Pending,
            EffectiveInput = new EffectiveInputSnapshot
            {
                IssueId = issue.IssueId,
                InputRevisionId = "R1",
                PackageProvenance = new SemanticPackageLoader().Load().Provenance
            }
        };
        store1.SaveCall(issue.IssueId, pendingCall);
        issue.Calls.Add(new ReasonerCallSummary
        {
            CallId = pendingCall.CallId,
            InputRevisionId = "R1",
            InputRevisionNumber = 1,
            StartedAtUtc = pendingCall.StartedAtUtc,
            ProviderId = "openai",
            ConfiguredModelId = "gpt-6.1-sol",
            Status = CallStatus.Pending
        });
        store1.SaveIssue(issue);

        // Write an orphaned result artifact not committed to issue.json
        var orphanResult = new ReasonerResult
        {
            ResultId = "RES-ORPHAN",
            IssueId = issue.IssueId,
            CallId = pendingCall.CallId,
            InputRevisionId = "R1",
            InputRevisionNumber = 1,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            ProviderId = "openai",
            ConfiguredModelId = "gpt-6.1-sol",
            PackageProvenance = new SemanticPackageLoader().Load().Provenance,
            WorkProduct = new SemanticWorkProduct
            {
                CurrentUnderstanding = "Orphan",
                Diagnosis = "Orphan",
                CurrentConclusion = ConclusionType.UNKNOWN,
                ConclusionExplanation = "Orphan"
            },
            SanitizedResponseSummary = "orphan"
        };
        store1.SaveResult(issue.IssueId, orphanResult);

        // Saving issue with CurrentResultId pointing to non-existent result must fail loudly
        issue.CurrentResultId = "RES-NON-EXISTENT";
        Assert.Throws<InvalidOperationException>(() => store1.SaveIssue(issue));
        issue.CurrentResultId = null;

        // Fresh reopen
        var store2 = new IssueStore(_dataRoot);
        using var coord2 = new IssueCoordinator(store2, new SemanticPackageLoader(), new DummyCredStore(), new DummyAdapter());
        var view = await coord2.OpenIssueAsync(issue.IssueId);

        Assert.Null(view.Issue.CurrentResultId);
        Assert.Null(view.Issue.LatestValidResultId);
        Assert.Single(view.Issue.Calls);
        Assert.Equal(CallStatus.Interrupted, view.Issue.Calls[0].Status);
        Assert.Equal(CallStatus.Interrupted, view.CallRecords[0].Status);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            Directory.Delete(_dataRoot, recursive: true);
        }
    }
}
