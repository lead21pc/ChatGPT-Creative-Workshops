using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using RevampNext.App;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class MultiProviderPhase1Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "revamp-providers-" + Guid.NewGuid().ToString("N"));
    private sealed class Cred : ICredentialStore
    {
        public List<string> Checked { get; } = [];
        public bool IsReadable(string target) { Checked.Add(target); return target == "draft-target"; }
        public string? ReadSecret(string target) => null;
        public void WriteSecret(string target, string user, string secret) => throw new InvalidOperationException("Must not write secrets");
        public bool DeleteSecret(string target) => throw new InvalidOperationException("Must not delete secrets");
    }
    private sealed class Adapter(string provider) : IReasonerAdapter
    {
        public string ProviderId => provider;
        public List<ReasonerInvocationRequest> Requests { get; } = [];
        public Func<ReasonerInvocationRequest, Task<AdapterCallOutcome>> Complete { get; set; } =
            _ => Task.FromResult(HardeningTests.Success() with { Usage = new(10, 2, 12) });
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) =>
            ($"https://{provider}.invalid/", JsonSerializer.Serialize(new { request.Instructions, request.UserPayload }));
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken ct)
        { Requests.Add(request); return Complete(request); }
    }

    [Fact]
    public async Task PerCallResolverFreezesIdentityModelTargetAndHistoryAcrossSettingsChanges()
    {
        var store = new IssueStore(_root); var cred = new Cred();
        var a = new Adapter("openai"); var b = new Adapter("fixture-b");
        var completion = new TaskCompletionSource<AdapterCallOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        a.Complete = _ => completion.Task;
        var resolutions = new List<string>();
        using var coord = new IssueCoordinator(store, new(), cred, id =>
        { resolutions.Add(id); return id == "openai" ? a : id == "fixture-b" ? b : null; });
        var config = new AppConfig { ConfiguredModelId = "model-a", CredentialTargetName = "target-a" };
        coord.SaveConfig(config);
        var issue = await coord.CreateIssueAsync("Snapshot", "Analyze", "");
        var pending = coord.SubmitReasonerCallAsync(issue.IssueId, config);
        Assert.Single(a.Requests);
        config.ProviderId = "fixture-b"; config.ConfiguredModelId = "model-b"; config.CredentialTargetName = "target-b";
        coord.SaveConfig(config);
        Assert.Equal(new[] { "openai" }, resolutions);
        completion.SetResult(HardeningTests.Success("A") with { ProviderReportedModelId = "reported-a", Usage = new(10, 2, 12) });
        var first = await pending;
        Assert.Equal("model-a", a.Requests[0].ConfiguredModelId);
        Assert.Equal("target-a", a.Requests[0].CredentialTargetName);
        var callPath = Path.Combine(_root, "issues", issue.IssueId, "calls", first.CallRecord.CallId + ".json");
        var resultPath = Path.Combine(_root, "issues", issue.IssueId, "results", first.Result!.ResultId + ".json");
        var oldCall = File.ReadAllBytes(callPath); var oldResult = File.ReadAllBytes(resultPath);
        var next = await coord.SubmitReasonerCallAsync(issue.IssueId, coord.LoadConfig());
        Assert.Equal(new[] { "openai", "fixture-b" }, resolutions);
        Assert.Equal("model-b", Assert.Single(b.Requests).ConfiguredModelId);
        Assert.Equal("target-b", b.Requests[0].CredentialTargetName);
        Assert.Equal("fixture-b", next.Result!.ProviderId);
        Assert.Equal(oldCall, File.ReadAllBytes(callPath)); Assert.Equal(oldResult, File.ReadAllBytes(resultPath));
        var reopened = store.TryLoadResult(issue.IssueId, first.Result.ResultId)!;
        Assert.Equal("openai", reopened.ProviderId); Assert.Equal("model-a", reopened.ConfiguredModelId);
        Assert.Equal("reported-a", reopened.ProviderReportedModelId); Assert.Equal(12, reopened.Usage!.TotalTokens);
    }

    [Fact]
    public void LegacyCustomTargetAndProviderSwitchRoundTripKeepSeparateBindings()
    {
        var store = new IssueStore(_root);
        store.SaveConfig(JsonSerializer.Deserialize<AppConfig>("""{"providerId":"openai","credentialTargetName":"custom-a"}""", JsonDefaults.Options)!);
        using var coord = new IssueCoordinator(store, new(), new Cred(), new Adapter("openai"));
        var a = coord.LoadConfig(); Assert.Equal("custom-a", a.ProviderCredentialTargets!["openai"]);
        a.ProviderId = "fixture-b"; coord.SaveConfig(a);
        var b = coord.LoadConfig(); Assert.Equal("RevampNext:fixture-b", b.CredentialTargetName);
        b.CredentialTargetName = "custom-b"; coord.SaveConfig(b);
        b = coord.LoadConfig(); b.ProviderId = "openai"; coord.SaveConfig(b);
        var restored = coord.LoadConfig();
        Assert.Equal("custom-a", restored.CredentialTargetName);
        Assert.Equal("custom-b", restored.ProviderCredentialTargets!["fixture-b"]);
        Assert.Equal("custom-a", store.LoadConfig().CredentialTargetName);
    }

    [Fact]
    public void OmittedTargetUsesProviderDefaultOrExplicitMapWithoutOverwritingOtherEntries()
    {
        var store = new IssueStore(_root);
        using var coord = new IssueCoordinator(store, new(), new Cred(), new Adapter("openai"));
        coord.SaveConfig(new() { CredentialTargetName = "legacy-custom" });
        coord.SaveConfig(new() { ProviderId = "fixture-b" });
        Assert.Equal("RevampNext:fixture-b", coord.LoadConfig().CredentialTargetName);
        coord.SaveConfig(new() { ProviderId = "fixture-c", ProviderCredentialTargets = new() { ["fixture-c"] = "mapped-c" } });
        var current = coord.LoadConfig();
        Assert.Equal("mapped-c", current.CredentialTargetName);
        Assert.Equal("legacy-custom", current.ProviderCredentialTargets!["openai"]);
        Assert.Equal("RevampNext:fixture-b", current.ProviderCredentialTargets["fixture-b"]);
    }

    [Fact]
    public async Task CredentialLastCallStatusIsScopedToBothProviderAndTarget()
    {
        var store = new IssueStore(_root); var a = new Adapter("openai"); var b = new Adapter("fixture-b");
        b.Complete = _ => Task.FromResult(new AdapterCallOutcome(AdapterOutcomeKind.CredentialRejected, null, null, null,
            "CREDENTIAL_REJECTED", "Rejected", "", ""));
        using var coord = new IssueCoordinator(store, new(), new Cred(), id => id == "openai" ? a : b);
        var issue = await coord.CreateIssueAsync("Status", "Analyze", "");
        var config = new AppConfig { CredentialTargetName = "shared-target" };
        await coord.SubmitReasonerCallAsync(issue.IssueId, config);
        Assert.Equal(CredentialLastCallStatus.Accepted, coord.GetCredentialStatus(config).LastCallStatus);
        Assert.Equal(CredentialLastCallStatus.NotTested, coord.GetCredentialStatus(new() { CredentialTargetName = "other-target" }).LastCallStatus);
        var other = new AppConfig { ProviderId = "fixture-b", CredentialTargetName = "shared-target" };
        Assert.Equal(CredentialLastCallStatus.NotTested, coord.GetCredentialStatus(other).LastCallStatus);
        await coord.SubmitReasonerCallAsync(issue.IssueId, other);
        Assert.Equal(CredentialLastCallStatus.Rejected, coord.GetCredentialStatus(other).LastCallStatus);
        Assert.Equal(CredentialLastCallStatus.Accepted, coord.GetCredentialStatus(config).LastCallStatus);
        Assert.All((await coord.OpenIssueAsync(issue.IssueId)).CallRecords, c => Assert.NotEqual(CallStatus.Pending, c.Status));
    }

    [Fact]
    public void InvocationOwnsImmutableAttachmentCollectionAndImageSnapshot()
    {
        var bytes = new byte[] { 1, 2, 3 }; var original = bytes.ToArray();
        var image = RequestContentPart.Image("image/png", bytes, "ATT-1", AttachmentCapture.Hash(bytes));
        var parts = new List<RequestContentPart> { RequestContentPart.Text("label"), image };
        var request = new ReasonerInvocationRequest("CALL-1", "model", "target", "instructions", "payload", 100, 10, parts);
        var wire = OpenAiResponsesAdapter.BuildRequestBody(request);
        parts.Clear(); bytes[0] = 99; image.CopyImageBytes()[1] = 99;
        Assert.Equal(original, image.CopyImageBytes());
        Assert.Equal(2, request.AttachmentParts!.Count);
        Assert.Equal(wire, OpenAiResponsesAdapter.BuildRequestBody(request));
        Assert.DoesNotContain("PreparedRequestBody", typeof(ReasonerInvocationRequest).GetProperties().Select(p => p.Name));
        Assert.DoesNotContain("ParseResponsesApiEnvelope", typeof(WorkProductValidator).GetMethods().Select(m => m.Name));
        Assert.DoesNotContain("ParseUsage", typeof(WorkProductValidator).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Select(m => m.Name));
    }

    [Fact]
    public Task SettingsChecksDraftTargetWithoutSavingAndOffersOnlyInstalledOpenAi() => GuiHardeningTests.OnUi(() =>
    {
        var store = new IssueStore(_root); var cred = new Cred();
        using var coord = new IssueCoordinator(store, new(), cred, new Adapter("openai"));
        coord.SaveConfig(new() { CredentialTargetName = "persisted-target", ProviderCredentialTargets = new() { ["fixture-b"] = "target-b" } });
        var w = new SettingsWindow(coord, coord.LoadConfig(), () => { });
        try
        {
            var providers = (ComboBox)w.FindName("ProviderBox");
            Assert.Equal(new[] { "openai" }, providers.Items.Cast<string>());
            Assert.Equal("openai", providers.SelectedItem);
            ((TextBox)w.FindName("CredentialTargetBox")).Text = "draft-target";
            ((Button)w.FindName("RecheckCredButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("draft-target", cred.Checked.Last());
            Assert.Equal("persisted-target", store.LoadConfig().CredentialTargetName);
            ((Button)w.FindName("SaveConfigButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("draft-target", coord.LoadConfig().CredentialTargetName);
            Assert.Equal("target-b", coord.LoadConfig().ProviderCredentialTargets!["fixture-b"]);
        }
        finally { w.Close(); }
        return Task.CompletedTask;
    });

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
