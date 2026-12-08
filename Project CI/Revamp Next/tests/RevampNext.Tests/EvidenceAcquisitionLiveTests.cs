using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RevampNext.Core;
using Xunit;
using Xunit.Abstractions;

namespace RevampNext.Tests;

[Trait("Category", "LiveSmoke")]
public sealed class EvidenceAcquisitionLiveTests(ITestOutputHelper output)
{
    private sealed class LocalCredentials(string envFile) : ICredentialStore
    {
        public string? ReadSecret(string targetName) => File.ReadLines(envFile)
            .First(line => line.StartsWith("OPENAI_API_KEY=", StringComparison.Ordinal))["OPENAI_API_KEY=".Length..].Trim().Trim('"', '\'');
        public bool IsReadable(string targetName) => File.Exists(envFile);
        public void WriteSecret(string targetName, string userName, string secret) => throw new NotSupportedException();
        public bool DeleteSecret(string targetName) => throw new NotSupportedException();
    }

    [Fact]
    public async Task NaturalDiscovery_ApiToRealCliToApi_ReadOnlyEndToEnd()
    {
        var envFile = Environment.GetEnvironmentVariable("REVAMP_M2_ENV_FILE");
        var campaignRoot = Environment.GetEnvironmentVariable("REVAMP_M2_LIVE_ROOT");
        Assert.False(string.IsNullOrWhiteSpace(envFile));
        Assert.False(string.IsNullOrWhiteSpace(campaignRoot));
        Assert.False(Directory.Exists(campaignRoot));
        Directory.CreateDirectory(campaignRoot!);
        // Only synthetic data is sent externally; no repository semantic package or source is loaded.
        var target = Path.Combine(Path.GetTempPath(), "revamp-m2-synthetic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "README.md"), "Personal local calculator. One source module and no plugin system. No deployment is requested.");
        File.WriteAllText(Path.Combine(target, "calculator.py"), """
            def total_cost(traffic, unit_cost):
                return traffic * unit_cost
            """);
        var before = EvidenceAcquisitionTests.Fingerprint(target);
        using var adapter = new OpenAiResponsesAdapter(new LocalCredentials(envFile!));
        var store = new ConversationStore(Path.Combine(campaignRoot!, "data"));
        var packageRoot = Path.Combine(campaignRoot!, "synthetic-package");
        Directory.CreateDirectory(packageRoot);
        var entries = new List<object>();
        foreach (var key in new[] { "core", "history", "architecture", "verification", "handoff" })
        {
            var text = key == "core" ? "Reason carefully from supplied evidence. Answer in Vietnamese. Do not invent observations or user approval." : "Synthetic test reference.";
            var bytes = Encoding.UTF8.GetBytes(text);
            File.WriteAllBytes(Path.Combine(packageRoot, key + ".txt"), bytes);
            entries.Add(new { key, canonical_relative_path = "synthetic/" + key,
                packaged_resource_path = key + ".txt", byte_size = bytes.Length,
                sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() });
        }
        File.WriteAllText(Path.Combine(packageRoot, "manifest.json"), JsonSerializer.Serialize(new {
            repository_head = "synthetic-test-only", package_version = "fixture", files = entries }));
        var coordinator = new ConversationCoordinator(store, new SemanticPackageLoader(packageRoot), adapter,
            new CodexReadOnlyInspectionClient(EvidenceAcquisitionTests.Codex));
        var stream = await coordinator.CreateAsync("Ứng dụng nhỏ này có đang thêm tầng không cần thiết không? Xem hiện trạng rồi cho tôi nhận xét có căn cứ.");
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var result = await coordinator.RespondWithEvidenceAsync(stream.WorkstreamId,
            new AppConfig { MaxContextChars = 250_000, MaxOutputTokens = 6000, TimeoutSeconds = 120 },
            new("local", target, true), cts.Token, inspectionTimeoutSeconds: 120);
        output.WriteLine("Campaign: " + campaignRoot);
        output.WriteLine("Workstream: " + stream.WorkstreamId);
        output.WriteLine("Blocker: " + (result.Blocker ?? "none"));
        Assert.Null(result.Blocker);
        var reopened = await coordinator.OpenAsync(stream.WorkstreamId);
        Assert.Equal(FormationAction.REQUEST_TARGET_EVIDENCE, reopened.Calls.First().Outcome!.Formation!.Action);
        Assert.NotEmpty(result.Runs);
        Assert.All(result.Runs, run =>
        {
            output.WriteLine($"Run {run.RunId}: {run.Status}; exit={run.Process?.ExitCode}; anchors={run.Findings?.SourceAnchors.Count}");
            Assert.Equal(InspectionStatus.Completed, run.Status);
            Assert.Equal(0, run.Process!.ExitCode);
            Assert.NotEmpty(run.Findings!.ObservedEvidence);
            Assert.NotEmpty(run.Findings.SourceAnchors);
        });
        Assert.True(result.Formation!.WasPromotedToCurrent);
        Assert.NotEqual(FormationAction.REQUEST_TARGET_EVIDENCE, result.Formation.Call.Outcome!.Formation!.Action);
        Assert.True(reopened.Calls.Count >= 2);
        Assert.Contains(reopened.Turns, t => t.Role == "evidence");
        Assert.Equal(before, EvidenceAcquisitionTests.Fingerprint(target));
        var resumedPayload = reopened.Calls.Last().Request.UserPayload;
        Assert.Contains("cli-inspection:", resumedPayload);
        var secret = new LocalCredentials(envFile!).ReadSecret("")!;
        foreach (var path in Directory.GetFiles(campaignRoot!, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain(secret, File.ReadAllText(path));
        output.WriteLine("Reply: " + result.Formation.Call.Outcome.Formation.Reply);
    }
}
