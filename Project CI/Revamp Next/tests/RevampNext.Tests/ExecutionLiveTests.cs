using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RevampNext.Core;
using Xunit;
using Xunit.Abstractions;

namespace RevampNext.Tests;

[Trait("Category", "LiveSmoke")]
public sealed class ExecutionLiveTests(ITestOutputHelper output)
{
    private sealed class Credentials(string path) : ICredentialStore
    {
        public string? ReadSecret(string targetName) => File.ReadLines(path).First(l => l.StartsWith("OPENAI_API_KEY=", StringComparison.Ordinal))
            ["OPENAI_API_KEY=".Length..].Trim().Trim('"', '\'');
        public bool IsReadable(string targetName) => File.Exists(path);
        public void WriteSecret(string targetName, string userName, string secret) => throw new NotSupportedException();
        public bool DeleteSecret(string targetName) => throw new NotSupportedException();
    }

    [Fact]
    public async Task NaturalProposal_AcceptanceThenExecution_RealApiCliMutationAndInterpretation()
    {
        var envFile = Environment.GetEnvironmentVariable("REVAMP_M3_ENV_FILE");
        var campaign = Environment.GetEnvironmentVariable("REVAMP_M3_LIVE_ROOT");
        Assert.False(string.IsNullOrWhiteSpace(envFile));
        Assert.False(string.IsNullOrWhiteSpace(campaign));
        Assert.False(Directory.Exists(campaign));
        Directory.CreateDirectory(campaign!);
        // The API/CLI receive only synthetic fixture content. Never load the private repository package/source.
        var target = Path.Combine(Path.GetTempPath(), "revamp-m3-synthetic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(target, "src"));
        const string before = "def total_cost(traffic, unit_cost):\n    return traffic + unit_cost\n";
        const string tests = """
            import unittest
            from calculator import total_cost
            class CalculatorTests(unittest.TestCase):
                def test_cost(self): self.assertEqual(total_cost(3, 4), 12)
                def test_zero(self): self.assertEqual(total_cost(0, 7), 0)
            """;
        File.WriteAllText(Path.Combine(target, "src", "calculator.py"), before);
        File.WriteAllText(Path.Combine(target, "src", "test_calculator.py"), tests);
        File.WriteAllText(Path.Combine(target, "outside.txt"), "Preserve this unrelated fixture file.");
        using (var git = Process.Start(new ProcessStartInfo("git") { ArgumentList = { "init", "--quiet", target }, UseShellExecute = false, CreateNoWindow = true }))
        { Assert.NotNull(git); await git.WaitForExitAsync(); Assert.Equal(0, git.ExitCode); }
        var package = Path.Combine(campaign!, "synthetic-package");
        Directory.CreateDirectory(package);
        var entries = new List<object>();
        foreach (var key in new[] { "core", "history", "architecture", "verification", "handoff" })
        {
            var bytes = Encoding.UTF8.GetBytes(key == "core" ? "Reason from available evidence. Answer in Vietnamese. Preserve user authority and constraints. Never invent work or verification." : "Synthetic reference.");
            File.WriteAllBytes(Path.Combine(package, key + ".txt"), bytes);
            entries.Add(new { key, canonical_relative_path = "synthetic/" + key, packaged_resource_path = key + ".txt",
                byte_size = bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() });
        }
        File.WriteAllText(Path.Combine(package, "manifest.json"), JsonSerializer.Serialize(new { repository_head = "synthetic-only", package_version = "fixture", files = entries }));
        var credentials = new Credentials(envFile!);
        using var adapter = new OpenAiResponsesAdapter(credentials);
        var store = new ConversationStore(Path.Combine(campaign!, "data"));
        var coordinator = new ConversationCoordinator(store, new SemanticPackageLoader(package), adapter,
            executionClient: new CodexExecutionClient(EvidenceAcquisitionTests.Codex));
        var config = new AppConfig { MaxContextChars = 250_000, MaxOutputTokens = 16_384, TimeoutSeconds = 300 };
        var binding = new ExecutionBinding(new("local", target, true), ["src"], ["src/calculator.py", "src/test_calculator.py"]);
        var gitBefore = ExecutionTargetState.Capture(binding).GitMetadata;
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(7));
        var stream = await coordinator.CreateAsync("Hàm tính tổng chi phí đang cộng traffic với đơn giá, đáng ra phải nhân. Bạn đề xuất sửa thế nào cho gọn và kiểm được? Chưa thực hiện.",
            [new("synthetic:src/calculator.py", before), new("synthetic:src/test_calculator.py", tests),
                new("synthetic:runtime", "Available Python executable: " + EvidenceAcquisitionTests.Python)]);
        var proposed = await coordinator.RespondAsync(stream.WorkstreamId, config, cts.Token, executionBinding: binding);
        Assert.True(proposed.WasPromotedToCurrent, proposed.Call.Error);
        Assert.NotEqual(FormationAction.REQUEST_EXECUTION, proposed.Call.Outcome!.Formation!.Action);
        await coordinator.AppendUserAsync(stream.WorkstreamId, "Chốt phương án đó, chuẩn bị handoff tự đủ, chưa thực hiện.");
        var prepared = await coordinator.RespondWithExecutionAsync(stream.WorkstreamId, config, binding, cts.Token);
        Assert.Null(prepared.Blocker);
        Assert.Equal(ExecutionProcessState.Prepared, prepared.Run!.ProcessState);
        Assert.False(prepared.Run.ExecutionRequested);
        Assert.Equal(before, File.ReadAllText(Path.Combine(target, "src", "calculator.py")));
        stream = await coordinator.AppendUserAsync(stream.WorkstreamId, "Chốt, áp dụng phương án đó; chỉ sửa local và chạy test, không thao tác Git hay deploy.");
        binding = binding with { Authority = ExecutionAuthority.Bind(stream.Turns.Last(), ExecutionPermission.Inspect | ExecutionPermission.Edit | ExecutionPermission.Test) };
        var result = await coordinator.RespondWithExecutionAsync(stream.WorkstreamId, config, binding, cts.Token, executionTimeoutSeconds: 180);
        output.WriteLine("Campaign: " + campaign);
        output.WriteLine("Workstream: " + stream.WorkstreamId);
        output.WriteLine("Blocker: " + (result.Blocker ?? "none"));
        if (result.Run is not null) output.WriteLine($"Process={result.Run.ProcessState}; task={result.Run.TaskOutcome}; verification={result.Run.Verification}");
        Assert.Null(result.Blocker);
        Assert.Equal(ExecutionProcessState.Completed, result.Run!.ProcessState);
        Assert.Equal(ExecutionTaskOutcome.Succeeded, result.Run.TaskOutcome);
        Assert.Equal(ExecutionVerification.Passed, result.Run.Verification);
        Assert.True(result.Run.ReportedVerificationComplete);
        var after = File.ReadAllText(Path.Combine(target, "src", "calculator.py"));
        Assert.NotEqual(before, after);
        Assert.Contains("traffic * unit_cost", after);
        Assert.Equal("Preserve this unrelated fixture file.", File.ReadAllText(Path.Combine(target, "outside.txt")));
        Assert.True(ExecutionTargetState.EqualHashes(gitBefore, ExecutionTargetState.Capture(binding).GitMetadata));
        Assert.False(File.Exists(Path.Combine(target, ".git", "index")));
        Assert.Empty(Directory.GetFiles(Path.Combine(target, ".git", "refs"), "*", SearchOption.AllDirectories));
        Assert.NotNull(result.Formation);
        Assert.True(result.Formation.WasPromotedToCurrent, result.Formation.Call.Error);
        Assert.Equal("CLI_REPORT_ONLY", result.Run.VerificationSource);
        var reopened = await coordinator.OpenAsync(stream.WorkstreamId);
        Assert.Equal(ExecutionProcessState.Completed, reopened.Executions.Last().ProcessState);
        Assert.Equal(FormationAction.RESPOND, result.Formation.Call.Outcome!.Formation!.Action);
        Assert.Contains("cli-execution:", result.Formation.Call.Request.UserPayload);
        // A separate harness check establishes the synthetic behavior, beyond the CLI's own report.
        using var verify = Process.Start(new ProcessStartInfo(EvidenceAcquisitionTests.Python)
        { WorkingDirectory = target, ArgumentList = { "-B", "-m", "unittest", "discover", "-s", "src" },
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
        var verifyOut = verify.StandardOutput.ReadToEndAsync();
        var verifyErr = verify.StandardError.ReadToEndAsync();
        await verify.WaitForExitAsync(cts.Token);
        Assert.Equal(0, verify.ExitCode);
        File.WriteAllText(Path.Combine(campaign!, "independent-fixture-verification.txt"), await verifyOut + await verifyErr);
        var secret = credentials.ReadSecret("")!;
        foreach (var path in Directory.GetFiles(campaign!, "*", SearchOption.AllDirectories)) Assert.DoesNotContain(secret, File.ReadAllText(path));
        output.WriteLine("Reply: " + result.Formation.Call.Outcome.Formation.Reply);
    }
}
