using System.Security.Cryptography;
using System.Text.Json.Nodes;
using RevampNext.Core;
using Xunit;
using Xunit.Abstractions;

namespace RevampNext.Tests;

[Trait("Category", "Qualification")]
public sealed class OfficialQualificationTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Q1ThroughQ8_RetainsEveryAttempt_ThroughProductionCoordinator()
    {
        Assert.Equal("1", Environment.GetEnvironmentVariable("REVAMP_RUN_QUALIFICATION"));
        var runRoot = Environment.GetEnvironmentVariable("REVAMP_QUALIFICATION_ROOT");
        var revision = Environment.GetEnvironmentVariable("REVAMP_APPLICATION_REVISION");
        Assert.False(string.IsNullOrWhiteSpace(runRoot));
        Assert.Matches("^[a-f0-9]{40}$", revision ?? "");
        Assert.False(Directory.Exists(runRoot), "Mỗi campaign phải có thư mục mới; không ghi đè evidence cũ.");
        Directory.CreateDirectory(runRoot!);
        var caseText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "qualification", "cases-v1.json"));
        var cases = JsonNode.Parse(caseText)!;
        var sourceConfig = new IssueStore().LoadConfig();
        Assert.Equal("openai", sourceConfig.ProviderId);
        Assert.Equal("gpt-6.1-sol", sourceConfig.ConfiguredModelId);
        var config = new AppConfig
        {
            ProviderId = sourceConfig.ProviderId, ConfiguredModelId = sourceConfig.ConfiguredModelId,
            CredentialTargetName = sourceConfig.CredentialTargetName,
            TimeoutSeconds = 300, MaxOutputTokens = 16_384, MaxContextChars = 120_000
        }; // Campaign-specific values; never overwrite the user's persisted config.
        var cred = new WindowsCredentialManagerStore();
        var package = new SemanticPackageLoader().Load();
        Assert.Equal(cases["packageRevision"]!.GetValue<string>(), package.Provenance.PackageRevision);
        AtomicFileStore.WriteJsonAtomic(Path.Combine(runRoot!, "campaign.json"), new
        {
            StartedAtUtc = DateTimeOffset.UtcNow, ApplicationRevision = revision,
            CaseSet = cases, CaseSetSha256 = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(caseText))).ToLowerInvariant(),
            Config = config, Package = package.Provenance,
            CredentialReadable = cred.IsReadable(config.CredentialTargetName),
            MaxLiveCalls = 10, Evaluator = "External Codex review; target Reasoner never receives rubrics",
            SemanticVerdict = "UNKNOWN", UserReadability = "PENDING_USER"
        });
        Assert.True(cred.IsReadable(config.CredentialTargetName), "Không đọc được credential đã chỉ định trong Windows Credential Manager.");
        var structuralFailures = new List<string>();
        var liveCalls = 0;
        foreach (var item in cases["cases"]!.AsArray())
        {
            var c = item!;
            var id = c["id"]!.GetValue<string>();
            var caseRoot = Path.Combine(runRoot!, id);
            Directory.CreateDirectory(caseRoot);
            AtomicFileStore.WriteJsonAtomic(Path.Combine(caseRoot, "case.json"), c);
            var dataRoot = Path.Combine(caseRoot, "app-data");
            var store = new IssueStore(dataRoot);
            store.SaveConfig(config);
            using var adapter = new OpenAiResponsesAdapter(cred);
            using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), cred, adapter);
            var refs = c["refs"]?.AsArray().Select(n => n!.GetValue<string>()).ToArray() ?? [];
            // Only natural task inputs enter the product. Rubric/expected judgments stay outside it.
            var issue = await coord.CreateIssueAsync(id, c["problem"]!.GetValue<string>(), c["context"]!.GetValue<string>(), refs);
            var reports = new List<CallExecutionReport>();
            async Task<CallExecutionReport> Invoke(IssueCoordinator coordinator)
            {
                Assert.True(++liveCalls <= 10, "Vượt giới hạn campaign.");
                var report = await coordinator.SubmitReasonerCallAsync(issue.IssueId, config);
                reports.Add(report);
                output.WriteLine($"{id} call {report.CallRecord.CallId}: {report.CallRecord.Status}; tokens={report.CallRecord.Usage?.TotalTokens}; conclusion={report.Result?.WorkProduct.CurrentConclusion}");
                return report;
            }
            bool? persistencePass = null;
            try
            {
                if (c["correction"] is not null)
                {
                    var initial = await Invoke(coord);
                    if (initial.Result is null) throw new InvalidOperationException("Initial call không có kết quả hợp lệ; không chấm continuity.");
                    if (c["decision"] is not null)
                    {
                        await coord.RecordDecisionAsync(issue.IssueId, UserDecisionKind.AcceptConclusion,
                            c["decision"]!.GetValue<string>(), initial.Result.ResultId, initial.Result.InputRevisionId);
                    }
                    await coord.AddCorrectionAsync(issue.IssueId, c["correction"]!.GetValue<string>());
                    if (id == "Q8")
                    {
                        await coord.SetIssueStatusAsync(issue.IssueId, IssueStatus.Closed);
                        // Fresh instances reconstruct context exclusively from actual local files.
                        using var reopenedAdapter = new OpenAiResponsesAdapter(cred);
                        using var reopened = new IssueCoordinator(new IssueStore(dataRoot), new SemanticPackageLoader(), cred, reopenedAdapter);
                        var view = await reopened.OpenIssueAsync(issue.IssueId);
                        Assert.Single(view.Issue.Decisions);
                        Assert.Single(view.Issue.Corrections);
                        Assert.Equal(initial.Result.ResultId, view.LatestValidResult!.ResultId);
                        Assert.NotEmpty(view.LatestValidResult.WorkProduct.Unknowns);
                        Assert.Equal(IssueStatus.Closed, view.Issue.Status);
                        await reopened.SetIssueStatusAsync(issue.IssueId, IssueStatus.Open);
                        persistencePass = true;
                        await Invoke(reopened);
                    }
                    else await Invoke(coord);
                }
                else await Invoke(coord);
            }
            catch (Exception ex)
            {
                AtomicFileStore.WriteJsonAtomic(Path.Combine(caseRoot, "application-error.json"), new { Error = SecretSanitizer.Sanitize(ex.Message).SanitizedText });
                structuralFailures.Add(id);
            }
            var structuralPass = reports.Count > 0 && reports.All(r => r.CallRecord.Status == CallStatus.Completed && r.WasPromotedToCurrent);
            if (!structuralPass) structuralFailures.Add(id);
            AtomicFileStore.WriteJsonAtomic(Path.Combine(caseRoot, "evaluation.json"), new
            {
                CaseId = id, ApplicationRevision = revision, Provider = config.ProviderId, Model = config.ConfiguredModelId,
                PackageRevision = package.Provenance.PackageRevision,
                Calls = reports.Select(r => new { r.CallRecord.CallId, r.CallRecord.Status, r.CallRecord.ResultId }).ToArray(),
                StructuralCheck = structuralPass ? "PASS" : "FAIL", PersistenceCheck = persistencePass,
                SemanticJudgment = "UNKNOWN", EvaluatorRationale = "Chờ review output ngoài target Reasoner.",
                UserReadability = "PENDING_USER"
            });
        }
        output.WriteLine($"Evidence retained: {runRoot}; calls={liveCalls}");
        Assert.Empty(structuralFailures.Distinct()); // Never equate this structural test with semantic PASS.
    }
}
