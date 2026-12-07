using System.Text.Json;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class HostBoundaryTests : IDisposable
{
    internal readonly string Root = Path.Combine(Path.GetTempPath(), "revamp-m3b-" + Guid.NewGuid().ToString("N"));
    internal readonly IssueStore Store;
    internal readonly IssueCoordinator Coordinator;
    internal sealed class Adapter : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request) =>
            ("https://fixture.invalid/", OpenAiResponsesAdapter.BuildRequestBody(request, auditCapture: true));
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken token) =>
            Task.FromResult(HardeningTests.Success("Nội dung semantic fixture"));
    }
    public HostBoundaryTests()
    {
        Store = new IssueStore(Root);
        Coordinator = new(Store, new SemanticPackageLoader(), new HardeningTests.Cred(), new Adapter());
    }
    internal static HostPacketRecord Fields() => new() {
        Target = "fixture/invoice", Scope = "render_summary và test liên quan", Baseline = "B0: HEAD cố định + SHA256 nội dung + dirty snapshot",
        Plan = "Giữ quy tắc tính tiền; thêm số dòng hợp lệ.", BasisAndUnknowns = "Chưa kiểm target, cần Host challenge độc lập.",
        AcceptanceCriteria = "Danh sách hỗn hợp/rỗng/void cho đúng tổng và số dòng.", VerificationRequirements = "Chạy các test liên quan; ghi NOT RUN.",
        Constraints = "Drift material: dừng/challenge. Không đổi quy tắc tính tiền.", ReturnRequirements = "Báo baseline, diff, commands/results, evidence references và unknowns.",
        AllowedOperations = "Sửa render_summary và tests trong fixture; chạy test cục bộ.", ForbiddenOperations = "Không sửa total_due, không publication.",
        SourceEditPermission = "Chỉ render_summary và test liên quan tại fixture/invoice", TestPermission = "Chạy test fixture cục bộ, không mạng" };
    internal static HostPacketRecord AuditFields() => Fields() with {
        SourceEditPermission = "NOT AUTHORIZED", TestPermission = "NOT AUTHORIZED", PacketType = HostPacketType.AUDIT };
    internal static string Response(HostPacketRecord p, string id = "HR-1", string? status = null, string body = "Host evidence: cần kiểm premise.", bool drift = false, bool deviation = false) => $"""
        <!-- REVAMP_HOST_RESPONSE
        ResponseId: {id}
        PacketId: {p.PacketId}
        PacketDigest: {p.Digest}
        IssueId: {p.IssueId}
        ResponseType: {(p.PacketType == HostPacketType.AUDIT ? "AUDIT_RESPONSE" : "EXECUTION_RESULT")}
        HostLabel: Local fixture Host
        Status: {status ?? (p.PacketType == HostPacketType.AUDIT ? "CHALLENGE" : "COMPLETED")}
        StartingBaseline: B0; observed SHA and dirty state
        EndingState: B1; scope unchanged outside plan
        MaterialDrift: {drift.ToString().ToLowerInvariant()}
        Deviation: {deviation.ToString().ToLowerInvariant()}
        -->
        {body}
        """;
    internal async Task<(Issue Issue, HostPacketRecord Audit)> Audit()
    {
        var issue = await Coordinator.CreateIssueAsync("M3B", "Kiểm tra invoice", "Nguồn được cung cấp");
        var audit = await Coordinator.PrepareHostPacketAsync(issue.IssueId, AuditFields());
        await Coordinator.SaveHostPacketAsync(issue.IssueId, audit);
        return (issue, audit);
    }
    internal async Task<(Issue Issue, HostPacketRecord Draft)> Implementation()
    {
        var (issue, audit) = await Audit();
        await Coordinator.ImportHostResponseAsync(issue.IssueId, Response(audit));
        var result = (await Coordinator.SubmitReasonerCallAsync(issue.IssueId, new AppConfig())).Result!;
        await Coordinator.RecordDecisionAsync(issue.IssueId, UserDecisionKind.AcceptConclusion, "Chấp nhận kết luận, chưa cấp quyền execution", result.ResultId, result.InputRevisionId);
        var draft = await Coordinator.PrepareHostPacketAsync(issue.IssueId, Fields() with {
            PacketType = HostPacketType.IMPLEMENTATION, SourceResultId = result.ResultId,
            AuditResponseId = "HR-1", ChallengeDisposition = "Giữ total_due; final plan đã chốt, phần phụ thuộc được audit đủ." });
        return (Store.LoadIssue(issue.IssueId), draft);
    }
    [Fact]
    public async Task NarrowExecutionScope_CanBeReviewedWithoutTreatingTextEqualityAsAuditCoverage()
    {
        var (issue, draft) = await Implementation();
        var narrow = await Coordinator.PrepareHostPacketAsync(issue.IssueId, draft with {
            Scope = "chỉ render_summary trong fixture/invoice", ChallengeDisposition = "Audit đã bao phủ render_summary; chỉ triển khai phần hẹp này." });
        var packet = (await Coordinator.SaveHostPacketAsync(issue.IssueId, narrow, true)).Issue.HostPackets.Last();
        Assert.Equal(narrow.Scope, packet.Scope);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Coordinator.PrepareHostPacketAsync(issue.IssueId, draft with { Target = "uninspected-target" }));
    }
    [Fact]
    public async Task Q1_AuditExport_IsReadOnlyBoundAndIndependentOfHiddenHistory()
    {
        var (issue, audit) = await Audit();
        var md = await Coordinator.ExportHostPacketAsync(issue.IssueId, audit.PacketId);
        await File.WriteAllTextAsync(Path.Combine(Root, "audit.md"), md);
        Assert.Contains(audit.PacketId, md); Assert.Contains(audit.Digest, md);
        Assert.Equal(audit.Digest, HostPacketFormat.Hash(md.Replace(audit.Digest, "")));
        Assert.Contains("NO TARGET MUTATION", md); Assert.Contains("không stage/commit/push/deploy", md);
        Assert.Null(audit.AuthorizedAtUtc); Assert.Equal("", audit.AuthoritySource);
        var restored = Store.LoadIssue(issue.IssueId).HostPackets.Single();
        Assert.Equal(audit, restored); Assert.Equal(md, HostPacketFormat.Render(restored));
        await Assert.ThrowsAsync<InvalidDataException>(() => Coordinator.PrepareHostPacketAsync(issue.IssueId, AuditFields() with { PushPermission = "mọi ref" }));
    }
    [Fact]
    public async Task Q2_ChallengeImport_PreservesEvidenceWithoutSemanticPromotion()
    {
        var (issue, audit) = await Audit();
        var result = await Coordinator.ImportHostResponseAsync(issue.IssueId, Response(audit, body: "Challenge; evidence file:///missing-artifact; sk-fake123456789"));
        var r = result.Issue.HostResponses.Single();
        Assert.Equal(audit.PacketId, r.PacketId); Assert.True(r.DataWasSanitized);
        Assert.Contains("missing-artifact", r.Markdown); Assert.DoesNotContain("sk-fake123456789", r.Markdown);
        Assert.Null(result.Issue.CurrentResultId); Assert.Empty(result.Issue.Decisions); Assert.Empty(result.Issue.Results);
        Assert.Equal(IssueStatus.Open, result.Issue.Status); Assert.Null(result.Issue.HostPackets.Single().AuthorizedAtUtc);
    }
    [Fact]
    public async Task Q3_SemanticAcceptancePreviewAndSavedDraft_DoNotAuthorize()
    {
        var (issue, draft) = await Implementation();
        Assert.Null(issue.CurrentResultId); Assert.Equal("R1", draft.SourceRevisionId); Assert.Equal("R2", draft.PreparedRevisionId);
        Assert.All(issue.Decisions, d => Assert.Equal(UserDecision.SemanticOnlyAuthorityScope, d.AuthorityScope));
        Assert.Contains("NOT AUTHORIZED FOR EXECUTION", HostPacketFormat.Render(draft));
        await Coordinator.SaveHostPacketAsync(issue.IssueId, draft);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Coordinator.ExportHostPacketAsync(issue.IssueId, draft.PacketId));
        Assert.Null(Store.LoadIssue(issue.IssueId).HostPackets.Last().AuthorizedAtUtc);
    }
    [Fact]
    public async Task Q4_ExplicitAuthority_PinsExactPlanScopeBaselineAndSeparatePermissions_AcrossReload()
    {
        var (issue, draft) = await Implementation();
        var saved = (await Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true)).Issue.HostPackets.Last();
        Assert.NotEqual(draft.PacketId, saved.PacketId); Assert.NotEqual(draft.Digest, saved.Digest);
        Assert.NotNull(saved.AuthorizedAtUtc); Assert.Equal("User confirmed locally", saved.AuthoritySource);
        Assert.Equal(draft.Plan, saved.Plan); Assert.Equal(draft.Target, saved.Target); Assert.Equal(draft.Scope, saved.Scope); Assert.Equal(draft.Baseline, saved.Baseline);
        Assert.Equal("NOT AUTHORIZED", saved.CommitPermission); Assert.Equal("NOT AUTHORIZED", saved.PushPermission); Assert.Equal("NOT AUTHORIZED", saved.DeployPermission);
        var reopened = new IssueStore(Root).LoadIssue(issue.IssueId);
        Assert.Equal(saved, reopened.HostPackets.Last()); Assert.Contains(saved.Digest, await Coordinator.ExportHostPacketAsync(issue.IssueId, saved.PacketId));
        Assert.Equal(draft.SourceResultId, saved.SourceResultId); Assert.All(reopened.Decisions, d => Assert.Equal(UserDecision.SemanticOnlyAuthorityScope, d.AuthorityScope));
    }
    [Fact]
    public async Task Q5_MaterialDrift_StopsOldBranchWithoutRetargetingOrAutomaticResult()
    {
        var (issue, draft) = await Implementation();
        var packet = (await Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true)).Issue.HostPackets.Last();
        var sibling = (await Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true)).Issue.HostPackets.Last();
        var view = await Coordinator.ImportHostResponseAsync(issue.IssueId, Response(packet, "HR-DRIFT", "BLOCKED", drift: true));
        Assert.Equal("DRIFT_REPORTED", IssueCoordinator.HostPacketRelationship(view.Issue, packet));
        Assert.Equal(packet.Baseline, view.Issue.HostPackets.Last().Baseline); Assert.Null(view.Issue.CurrentResultId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Coordinator.ExportHostPacketAsync(issue.IssueId, packet.PacketId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Coordinator.ExportHostPacketAsync(issue.IssueId, sibling.PacketId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Coordinator.PrepareHostPacketAsync(issue.IssueId, draft));
    }
    [Theory]
    [InlineData("missing")][InlineData("unknown")][InlineData("digest")][InlineData("issue")]
    [InlineData("type")][InlineData("status")][InlineData("baseline")][InlineData("duplicate-field")]
    [InlineData("numeric-type")][InlineData("flag")][InlineData("revision")]
    public async Task Q6_InvalidImport_DoesNotChangeDisk(string defect)
    {
        var (issue, audit) = await Audit();
        var path = Path.Combine(Root, "issues", issue.IssueId, "issue.json");
        var before = File.ReadAllText(path); var text = Response(audit);
        text = defect switch {
            "missing" => text.Replace("PacketId: " + audit.PacketId, "PacketId: "),
            "unknown" => text.Replace(audit.PacketId, "UNKNOWN"),
            "digest" => text.Replace(audit.Digest, "WRONG"),
            "issue" => text.Replace(issue.IssueId, "OTHER"),
            "type" => text.Replace("AUDIT_RESPONSE", "EXECUTION_RESULT"),
            "numeric-type" => text.Replace("AUDIT_RESPONSE", "0"),
            "status" => text.Replace("Status: CHALLENGE", "Status: PASS"),
            "baseline" => text.Replace("StartingBaseline: B0; observed SHA and dirty state", "StartingBaseline: "),
            "flag" => text.Replace("MaterialDrift: false", "MaterialDrift: maybe"),
            "revision" => text.Replace("Status: CHALLENGE", "SourceRevisionId: WRONG\nStatus: CHALLENGE"),
            _ => text.Replace("Status: CHALLENGE", "Status: CHALLENGE\nStatus: BLOCKED") };
        await Assert.ThrowsAsync<InvalidDataException>(() => Coordinator.ImportHostResponseAsync(issue.IssueId, text));
        Assert.Equal(before, File.ReadAllText(path));
    }
    [Fact]
    public async Task Q7_HistoryAndDuplicates_AreDeterministicAndAppendOnly()
    {
        var (issue, audit) = await Audit();
        await Coordinator.AddCorrectionAsync(issue.IssueId, "Thay đổi premise");
        var text = Response(audit); await Coordinator.ImportHostResponseAsync(issue.IssueId, text);
        await Coordinator.ImportHostResponseAsync(issue.IssueId, text);
        Assert.Single(Store.LoadIssue(issue.IssueId).HostResponses);
        await Assert.ThrowsAsync<InvalidDataException>(() => Coordinator.ImportHostResponseAsync(issue.IssueId, text + "khác"));
        var view = await Coordinator.ImportHostResponseAsync(issue.IssueId, Response(audit, "HR-2"));
        Assert.Equal(2, view.Issue.HostResponses.Count);
        Assert.Equal("HISTORICAL_REVIEW_REQUIRED", IssueCoordinator.HostPacketRelationship(view.Issue, audit));
        Assert.Equal("R2", view.Issue.CurrentRevisionId); Assert.Empty(view.Issue.Decisions);
    }
    [Fact]
    public async Task Q8_HostCompletedAndPass_DoNotAcceptOrCloseIssue()
    {
        var (issue, draft) = await Implementation();
        var p = (await Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true)).Issue.HostPackets.Last();
        var before = Store.LoadIssue(issue.IssueId);
        var view = await Coordinator.ImportHostResponseAsync(issue.IssueId, Response(p, "HR-DONE", body: "9/9 PASS. Host says accepted."));
        Assert.Equal("COMPLETED", view.Issue.HostResponses.Last().Status); Assert.Equal(before.CurrentResultId, view.Issue.CurrentResultId);
        Assert.Equal(before.Decisions.Count, view.Issue.Decisions.Count); Assert.Equal(before.Results.Count, view.Issue.Results.Count);
        Assert.Equal(IssueStatus.Open, view.Issue.Status);
        // Optional retention for direct GUI inspection; never reads production application data.
        var fixtureRoot = Environment.GetEnvironmentVariable("REVAMP_M3B_GUI_FIXTURE_ROOT");
        if (!string.IsNullOrWhiteSpace(fixtureRoot))
        {
            Assert.False(Directory.Exists(fixtureRoot));
            Directory.CreateDirectory(fixtureRoot);
            foreach (var file in Directory.GetFiles(Root, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(fixtureRoot, Path.GetRelativePath(Root, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(file, destination);
            }
            await File.WriteAllTextAsync(Path.Combine(fixtureRoot, "host-packet.md"), await Coordinator.ExportHostPacketAsync(issue.IssueId, p.PacketId));
            await File.WriteAllTextAsync(Path.Combine(fixtureRoot, "host-response.md"), Response(p, "HR-DONE"));
        }
    }
    [Fact]
    public async Task Q9_FiftyKbArtifact_IsAbsentUntilUserSavesSelectedSuppliedContext()
    {
        var (issue, audit) = await Audit();
        var package = new SemanticPackageLoader().Load();
        var before = ContextAssembler.Build(Store.LoadIssue(issue.IssueId), package, null, 120000);
        var body = "SELECTED_MATERIAL\n" + new string('z', 51000) + "HOST_HISTORY_SENTINEL";
        var view = await Coordinator.ImportHostResponseAsync(issue.IssueId, Response(audit, body: body));
        var after = ContextAssembler.Build(view.Issue, package, null, 120000);
        Assert.Equal(before.Instructions, after.Instructions); Assert.Equal(before.UserPayload, after.UserPayload);
        Assert.Equal(before.Snapshot.ContextSegments, after.Snapshot.ContextSegments);
        var context = await Coordinator.PrepareHostEvidenceContextAsync(issue.IssueId, "HR-1", "SELECTED_MATERIAL");
        Assert.Equal(before.UserPayload, ContextAssembler.Build(Store.LoadIssue(issue.IssueId), package, null, 120000).UserPayload);
        var saved = await Coordinator.UpdateProblemAndContextAsync(issue.IssueId, issue.Title, issue.ProblemStatement, context);
        var selected = ContextAssembler.Build(saved.Issue, package, null, 120000);
        Assert.Contains("SELECTED_MATERIAL", selected.UserPayload); Assert.Contains(audit.PacketId, selected.UserPayload);
        Assert.DoesNotContain("HOST_HISTORY_SENTINEL", selected.UserPayload); Assert.Equal(before.Instructions, selected.Instructions);
        Assert.DoesNotContain(selected.Snapshot.ContextSegments!, s => s.Key.Contains("host", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("HOST_HISTORY_SENTINEL", Store.LoadIssue(issue.IssueId).HostResponses.Single().Markdown);
    }
    [Fact]
    public async Task Q10_WriteFailureKeepsPriorState_AndReloadKeepsAllBindings()
    {
        var (issue, draft) = await Implementation();
        var path = Path.Combine(Root, "issues", issue.IssueId, "issue.json");
        var before = File.ReadAllText(path); Store.BeforeWrite = _ => throw new IOException("M3B_WRITE_FAILURE");
        await Assert.ThrowsAsync<IOException>(() => Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true));
        Assert.Equal(before, File.ReadAllText(path));
        Store.BeforeWrite = null;
        var p = (await Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true)).Issue.HostPackets.Last();
        Store.BeforeWrite = _ => throw new IOException("M3B_IMPORT_WRITE_FAILURE");
        await Assert.ThrowsAsync<IOException>(() => Coordinator.ImportHostResponseAsync(issue.IssueId, Response(p, "HR-DONE")));
        Assert.Single(Store.LoadIssue(issue.IssueId).HostResponses); Store.BeforeWrite = null;
        await Coordinator.ImportHostResponseAsync(issue.IssueId, Response(p, "HR-DONE"));
        using var reopened = new IssueCoordinator(new IssueStore(Root), new SemanticPackageLoader(), new HardeningTests.Cred(), new Adapter());
        var view = await reopened.OpenIssueAsync(issue.IssueId);
        Assert.Equal(p, view.Issue.HostPackets.Last()); Assert.Equal(p.Digest, view.Issue.HostResponses.Last().PacketDigest);
    }
    [Fact]
    public async Task LegacyIssueAndImmutabilityAndNonMaterialTitleChange_ArePreserved()
    {
        var (issue, audit) = await Audit();
        var legacy = JsonSerializer.Deserialize<Issue>("{\"issueId\":\"OLD\"}", JsonDefaults.Options)!;
        Store.SaveIssue(legacy); Assert.Empty(Store.LoadIssue("OLD").HostPackets); Assert.Empty(Store.LoadIssue("OLD").HostResponses);
        var renamed = await Coordinator.UpdateProblemAndContextAsync(issue.IssueId, "Khác tiêu đề", issue.ProblemStatement, issue.SuppliedContext);
        Assert.Equal("CURRENT_SOURCE", IssueCoordinator.HostPacketRelationship(renamed.Issue, audit));
        var changed = audit with { Plan = "Plan khác" }; changed = changed with { Digest = HostPacketFormat.Digest(changed) };
        renamed.Issue.HostPackets[0] = changed;
        Assert.Throws<InvalidDataException>(() => Store.SaveIssue(renamed.Issue));
        Assert.Equal(audit, Store.LoadIssue(issue.IssueId).HostPackets.Single());
    }
    [Fact]
    public async Task NewResultSameRevision_AndChangedSemanticInput_InvalidatePreparedAuthority()
    {
        var (issue, draft) = await Implementation();
        await Coordinator.SubmitReasonerCallAsync(issue.IssueId, new AppConfig());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true));
        Assert.Equal("HISTORICAL_REVIEW_REQUIRED", IssueCoordinator.HostPacketRelationship(Store.LoadIssue(issue.IssueId), draft));
    }
    [Fact]
    public async Task SanitizationIsReviewedBeforeDigest_AndGrantedPublicationRequiresScope()
    {
        var (issue, _) = await Audit();
        var sanitized = await Coordinator.PrepareHostPacketAsync(issue.IssueId, AuditFields() with { Plan = "Đọc sk-fake123456789" });
        Assert.True(sanitized.DataWasSanitized); Assert.DoesNotContain("sk-fake123456789", sanitized.Plan);
        Assert.Equal(sanitized.Digest, HostPacketFormat.Digest(sanitized));
        await Coordinator.SaveHostPacketAsync(issue.IssueId, sanitized);
        Assert.DoesNotContain("sk-fake123456789", await Coordinator.ExportHostPacketAsync(issue.IssueId, sanitized.PacketId));
        var (_, draft) = await Implementation();
        await Assert.ThrowsAsync<InvalidDataException>(() => Coordinator.PrepareHostPacketAsync(draft.IssueId, draft with { PushPermission = "YES" }));
    }
    public void Dispose() { Coordinator.Dispose(); if (Directory.Exists(Root)) Directory.Delete(Root, true); }
}

public sealed class HostMaterialDriftTests
{
    [Theory]
    [InlineData("false", HostMaterialDriftState.FALSE)]
    [InlineData("true", HostMaterialDriftState.TRUE)]
    [InlineData("unknown", HostMaterialDriftState.UNKNOWN)]
    [InlineData("UNKNOWN", HostMaterialDriftState.UNKNOWN)]
    public void Parser_AcceptsOnlyThreeDriftMeanings(string text, HostMaterialDriftState expected)
    {
        var packet = new HostPacketRecord { PacketId = "HP-DRIFT", Digest = "digest", IssueId = "ISS-DRIFT" };
        var response = HostPacketFormat.ParseResponse(HostBoundaryTests.Response(packet).Replace("MaterialDrift: false", "MaterialDrift: " + text));
        Assert.Equal(expected, response.MaterialDrift);
        var json = JsonSerializer.Serialize(response, JsonDefaults.Options);
        Assert.Contains("\"materialDrift\": \"" + expected.ToString().ToLowerInvariant() + "\"", json);
    }

    [Theory]
    [InlineData("maybe")][InlineData("n/a")][InlineData("unclear")][InlineData("unsure")][InlineData("0")][InlineData("")]
    public void Parser_RejectsOtherDriftValues(string text)
    {
        var packet = new HostPacketRecord { PacketId = "HP-DRIFT", Digest = "digest", IssueId = "ISS-DRIFT" };
        Assert.Throws<InvalidDataException>(() => HostPacketFormat.ParseResponse(HostBoundaryTests.Response(packet).Replace("MaterialDrift: false", "MaterialDrift: " + text)));
    }

    [Theory]
    [InlineData("false", HostMaterialDriftState.FALSE, "CURRENT_SOURCE", false)]
    [InlineData("true", HostMaterialDriftState.TRUE, "DRIFT_REPORTED", true)]
    [InlineData("unknown", HostMaterialDriftState.UNKNOWN, "BASELINE_UNVERIFIED", true)]
    public async Task BlockedResponse_ImportsAndReloadsWithoutSemanticPromotion(string drift, HostMaterialDriftState expected, string relationship, bool exportBlocked)
    {
        using var f = new HostBoundaryTests();
        var (issue, draft) = await f.Implementation();
        var packet = (await f.Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true)).Issue.HostPackets.Last();
        var sibling = (await f.Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true)).Issue.HostPackets.Last();
        var before = f.Store.LoadIssue(issue.IssueId);
        var package = new SemanticPackageLoader().Load();
        var targets = (await f.Coordinator.OpenIssueAsync(issue.IssueId)).ResultRecords.ToDictionary(r => r.ResultId);
        var context = ContextAssembler.Build(before, package, targets[draft.SourceResultId!], 120000, targets);
        var text = HostBoundaryTests.Response(packet, "HR-DRIFT", "BLOCKED", "Drift inspection evidence, no mutation").Replace("MaterialDrift: false", "MaterialDrift: " + drift);
        await f.Coordinator.ImportHostResponseAsync(issue.IssueId, text);
        // Emulate the exact former persisted JSON boolean shape for false/true.
        var path = Path.Combine(f.Root, "issues", issue.IssueId, "issue.json");
        if (expected != HostMaterialDriftState.UNKNOWN)
            File.WriteAllText(path, File.ReadAllText(path).Replace("\"materialDrift\": \"" + drift + "\"", "\"materialDrift\": " + drift));
        var reopened = new IssueStore(f.Root).LoadIssue(issue.IssueId);
        Assert.Equal(expected, reopened.HostResponses.Last().MaterialDrift);
        Assert.Equal(relationship, IssueCoordinator.HostPacketRelationship(reopened, packet));
        Assert.Equal(before.Results.Count, reopened.Results.Count); Assert.Equal(before.Decisions.Count, reopened.Decisions.Count);
        Assert.Equal(before.CurrentResultId, reopened.CurrentResultId); Assert.Equal(before.Status, reopened.Status);
        var afterContext = ContextAssembler.Build(reopened, package, targets[draft.SourceResultId!], 120000, targets);
        Assert.Equal(context.UserPayload, afterContext.UserPayload); Assert.Equal(context.Instructions, afterContext.Instructions);
        Assert.Equal(context.Snapshot.ContextSegments, afterContext.Snapshot.ContextSegments);
        if (exportBlocked) {
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Coordinator.ExportHostPacketAsync(issue.IssueId, packet.PacketId));
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Coordinator.ExportHostPacketAsync(issue.IssueId, sibling.PacketId));
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Coordinator.PrepareHostPacketAsync(issue.IssueId, draft));
        }
        else Assert.Contains(packet.Digest, await f.Coordinator.ExportHostPacketAsync(issue.IssueId, packet.PacketId));
    }

    [Fact]
    public async Task Unknown_AlsoBlocksAuditReuseAndCompletedReport()
    {
        using var f = new HostBoundaryTests();
        var (issue, draft) = await f.Implementation();
        var p = (await f.Coordinator.SaveHostPacketAsync(issue.IssueId, draft, true)).Issue.HostPackets.Last();
        var view = await f.Coordinator.ImportHostResponseAsync(issue.IssueId, HostBoundaryTests.Response(p, "HR-UNKNOWN", "COMPLETED").Replace("MaterialDrift: false", "MaterialDrift: unknown"));
        Assert.Equal("BASELINE_UNVERIFIED", IssueCoordinator.HostPacketRelationship(view.Issue, p));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Coordinator.ExportHostPacketAsync(issue.IssueId, p.PacketId));
        var audit = await f.Coordinator.PrepareHostPacketAsync(issue.IssueId, HostBoundaryTests.AuditFields());
        await f.Coordinator.SaveHostPacketAsync(issue.IssueId, audit);
        await f.Coordinator.ImportHostResponseAsync(issue.IssueId, HostBoundaryTests.Response(audit, "HR-AUDIT-UNKNOWN", "NO_MATERIAL_CHALLENGE").Replace("MaterialDrift: false", "MaterialDrift: unknown"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Coordinator.PrepareHostPacketAsync(issue.IssueId, draft with { AuditResponseId = "HR-AUDIT-UNKNOWN" }));
    }

    [Fact]
    public async Task NewTemplateExposesUnknown_WhileLegacyPacketDigestAndRenderingStayReadable()
    {
        using var f = new HostBoundaryTests();
        var (issue, current) = await f.Audit();
        Assert.Contains("MaterialDrift: false | true | unknown", HostPacketFormat.Render(current));
        var old = current with { UsesThreeStateDriftTemplate = false, PacketId = "HP-LEGACY-TEMPLATE" };
        old = old with { Digest = HostPacketFormat.Digest(old) };
        var legacyJson = JsonSerializer.Serialize(old, JsonDefaults.Options).Replace("\"usesThreeStateDriftTemplate\": false,", "");
        var legacy = JsonSerializer.Deserialize<HostPacketRecord>(legacyJson, JsonDefaults.Options)!;
        await f.Coordinator.SaveHostPacketAsync(issue.IssueId, legacy);
        var exported = await f.Coordinator.ExportHostPacketAsync(issue.IssueId, legacy.PacketId);
        Assert.DoesNotContain("false | true | unknown", exported);
        Assert.Equal(old.Digest, HostPacketFormat.Hash(exported.Replace(old.Digest, "")));
        Assert.Equal(exported, HostPacketFormat.Render(new IssueStore(f.Root).LoadIssue(issue.IssueId).HostPackets.Last()));
        Assert.Equal("MaterialDrift phải là false, true hoặc unknown.", Assert.Throws<InvalidDataException>(() => HostPacketFormat.ParseMaterialDrift("maybe")).Message);
    }
}
