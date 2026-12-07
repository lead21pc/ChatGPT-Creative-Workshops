using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class HardeningTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "revamp-hardening-" + Guid.NewGuid().ToString("N"));
    internal sealed class Cred : ICredentialStore
    {
        public bool IsReadable(string name) => false;
        public string? ReadSecret(string name) => null;
        public void WriteSecret(string name, string user, string secret) => throw new NotSupportedException();
        public bool DeleteSecret(string name) => false;
    }
    internal sealed class ControlledAdapter : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) =>
            ("https://fixture.invalid/", OpenAiResponsesAdapter.BuildRequestBody(request, auditCapture: true));
        public TaskCompletionSource<AdapterCallOutcome> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken token)
        {
            Arrived.TrySetResult();
            return Completion.Task; // Deliberately ignore cancellation to test late success.
        }
    }
    internal static AdapterCallOutcome Success(string text = "Hợp lệ") => new(AdapterOutcomeKind.Success,
        new SemanticWorkProduct { CurrentUnderstanding = text, Diagnosis = text,
            CurrentConclusion = ConclusionType.UNKNOWN, ConclusionExplanation = text }, null, null, null, null, "", "");

    [Fact]
    public async Task TerminalCommit_RetainsOwnership_AndOpenCannotInterruptLiveCall()
    {
        var store = new IssueStore(_root);
        var adapter = new ControlledAdapter();
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new Cred(), adapter);
        var issue = await coord.CreateIssueAsync("Race", "Problem", "");
        var task = coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        await adapter.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var inCommit = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        store.BeforeWrite = path =>
        {
            if (!path.Contains("results")) return;
            inCommit.Set();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
        };
        adapter.Completion.SetResult(Success());
        Assert.True(inCommit.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(coord.HasActiveCall(issue.IssueId));
        var open = coord.OpenIssueAsync(issue.IssueId);
        Assert.False(open.IsCompleted);
        release.Set();
        var report = await task;
        Assert.True(report.WasPromotedToCurrent);
        Assert.Equal(CallStatus.Completed, (await open).Issue.Calls.Single().Status);
        Assert.False(coord.HasActiveCall(issue.IssueId));
    }

    [Fact]
    public async Task CancelBeforeSuccess_IgnoredByAdapter_CannotPromote()
    {
        var store = new IssueStore(_root);
        var adapter = new ControlledAdapter();
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), new Cred(), adapter);
        var issue = await coord.CreateIssueAsync("Cancel", "Problem", "");
        var task = coord.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        await adapter.Arrived.Task;
        Assert.False(coord.CancelActiveCall(issue.IssueId, "wrong-call"));
        Assert.True(coord.CancelActiveCall(issue.IssueId, coord.GetActiveCallId(issue.IssueId)));
        adapter.Completion.SetResult(Success());
        var report = await task;
        Assert.Equal(CallStatus.Cancelled, report.CallRecord.Status);
        Assert.False(report.WasPromotedToCurrent);
        Assert.Null((await coord.OpenIssueAsync(issue.IssueId)).CurrentResult);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
