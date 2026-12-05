namespace RevampNext.Core;

public sealed partial class IssueCoordinator
{
    public async Task<HostPacketRecord> PrepareHostPacketAsync(string issueId, HostPacketRecord selected)
    {
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            if (!Enum.IsDefined(selected.PacketType)) throw new InvalidDataException("Loại packet không hợp lệ.");
            var sourceRevision = issue.CurrentRevisionId;
            if (selected.SourceResultId is not null)
            {
                var result = _store.TryLoadResult(issueId, selected.SourceResultId)
                    ?? throw new InvalidDataException("Không tìm thấy result nguồn.");
                if (!issue.Results.Any(r => r.ResultId == result.ResultId)) throw new InvalidDataException("Result nguồn chưa được ghi vào Issue.");
                sourceRevision = result.InputRevisionId;
                if (selected.PacketType == HostPacketType.IMPLEMENTATION)
                {
                    if (!issue.Decisions.Any(d => d.IsActive && d.Kind == UserDecisionKind.AcceptConclusion
                        && d.TargetResultId == result.ResultId && d.TargetRevisionId == sourceRevision))
                        throw new InvalidOperationException("Cần quyết định chấp nhận đúng result nguồn; quyết định này vẫn chỉ có quyền ngữ nghĩa.");
                    var revision = issue.Revisions.Single(r => r.RevisionId == sourceRevision);
                    // Acceptance itself advances the revision. A changed request/correction must be reasoned about again.
                    if (revision.ProblemStatement != issue.ProblemStatement || revision.SuppliedContext != issue.SuppliedContext
                        || HostPacketFormat.AttachmentManifest(issue, revision) != HostPacketFormat.AttachmentManifest(issue)
                        || !revision.SelectedReferenceKeys.SequenceEqual(issue.SelectedReferenceKeys)
                        || !revision.ActiveCorrectionIds.SequenceEqual(issue.Corrections.Where(c => c.IsActive).Select(c => c.CorrectionId))
                        || issue.Decisions.Any(d => d.IsActive && d.Kind == UserDecisionKind.RejectConclusion && d.TargetResultId == result.ResultId)
                        || issue.LatestValidResultId != result.ResultId)
                        throw new InvalidOperationException("Nguồn plan đã thay đổi hoặc có quyết định mâu thuẫn; cần rà soát kết quả trước khi chuẩn bị triển khai.");
                }
            }
            var draft = selected with {
                UsesThreeStateDriftTemplate = true,
                AttachmentManifestDigest = HostPacketFormat.AttachmentManifest(issue),
                PacketId = "HP-" + Guid.NewGuid().ToString("N"), IssueId = issueId,
                PreparedRevisionId = issue.CurrentRevisionId, SourceRevisionId = sourceRevision,
                SourceStateDigest = HostPacketFormat.SourceState(issue), CreatedAtUtc = DateTimeOffset.UtcNow,
                AuthoritySource = "", AuthorizedAtUtc = null, Digest = "" };
            draft = SecretSanitizer.Protect(draft);
            draft = draft with { Digest = HostPacketFormat.Digest(draft) };
            HostPacketFormat.ValidatePacket(draft);
            ValidateAuditForImplementation(issue, draft);
            return draft;
        }
        finally { gate.Release(); }
    }

    private static void ValidateAuditForImplementation(Issue issue, HostPacketRecord packet)
    {
        if (packet.PacketType != HostPacketType.IMPLEMENTATION) return;
        var response = issue.HostResponses.SingleOrDefault(r => r.ResponseId == packet.AuditResponseId
            && r.ResponseType == HostResponseType.AUDIT_RESPONSE)
            ?? throw new InvalidDataException("Phải chọn audit response thực sự đã lưu.");
        var audit = issue.HostPackets.Single(p => p.PacketId == response.PacketId);
        if (audit.Target != packet.Target)
            throw new InvalidOperationException("Target chưa khớp audit; cần audit target đã chọn trước triển khai.");
        // Inspection may be broader than mutation scope. Coverage of the final scope is
        // explicitly reviewed in ChallengeDisposition and the pinned User confirmation;
        // the Core does not infer semantic containment from free-form scope text.
        if (response.MaterialDrift != HostMaterialDriftState.FALSE || response.Status is "BLOCKED" or "INSUFFICIENT_EVIDENCE")
            throw new InvalidOperationException("Audit còn drift/blocker hoặc thiếu evidence; cần audit đủ trước triển khai.");
        var relatedPackets = issue.HostPackets.Where(p => p.AuditResponseId == response.ResponseId).Select(p => p.PacketId).ToHashSet();
        if (issue.HostResponses.Any(r => relatedPackets.Contains(r.PacketId) && (r.MaterialDrift != HostMaterialDriftState.FALSE || r.Deviation || r.Status == "DEVIATED")))
            throw new InvalidOperationException("Nhánh triển khai của audit này đã báo drift/deviation; cần audit mới cho baseline/phạm vi đã rà soát.");
    }

    public static string HostPacketRelationship(Issue issue, HostPacketRecord packet)
    {
        var auditResponseIds = packet.PacketType == HostPacketType.AUDIT
            ? issue.HostResponses.Where(r => r.PacketId == packet.PacketId).Select(r => r.ResponseId).ToHashSet()
            : new HashSet<string>([packet.AuditResponseId!]);
        var branch = issue.HostPackets.Where(p => p.PacketId == packet.PacketId || (p.AuditResponseId is not null && auditResponseIds.Contains(p.AuditResponseId)))
            .Select(p => p.PacketId).ToHashSet();
        if (packet.AuditResponseId is not null)
        {
            var audit = issue.HostResponses.FirstOrDefault(r => r.ResponseId == packet.AuditResponseId);
            if (audit is not null) branch.Add(audit.PacketId);
        }
        if (issue.HostResponses.Any(r => branch.Contains(r.PacketId) && r.MaterialDrift == HostMaterialDriftState.TRUE))
            return "DRIFT_REPORTED";
        if (issue.HostResponses.Any(r => branch.Contains(r.PacketId) && r.MaterialDrift == HostMaterialDriftState.UNKNOWN))
            return "BASELINE_UNVERIFIED";
        if (issue.HostResponses.Any(r => branch.Contains(r.PacketId) && (r.Deviation || r.Status == "DEVIATED")))
            return "DEVIATION_REPORTED";
        return HostPacketFormat.SourceState(issue) == packet.SourceStateDigest
            && HostPacketFormat.AttachmentManifest(issue) == (packet.AttachmentManifestDigest ?? HostPacketFormat.EmptyAttachmentManifest) ? "CURRENT_SOURCE" : "HISTORICAL_REVIEW_REQUIRED";
    }

    public async Task<HydratedIssueView> SaveHostPacketAsync(string issueId, HostPacketRecord reviewed, bool authorizeExecution = false)
    {
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            HostPacketFormat.ValidatePacket(reviewed);
            if (reviewed.IssueId != issueId || HostPacketRelationship(issue, reviewed) != "CURRENT_SOURCE")
                throw new InvalidOperationException("Bản nháp không còn khớp Issue/nguồn đã xem; hãy chuẩn bị và xem lại.");
            if (reviewed.AuthorizedAtUtc is not null || reviewed.AuthoritySource != "")
                throw new InvalidOperationException("Không nhập quyền từ bản nháp; dùng bước xác nhận riêng.");
            var clean = SecretSanitizer.Protect(reviewed);
            if (clean != reviewed) throw new InvalidOperationException("Nội dung cần lọc bí mật; hãy chuẩn bị và xem lại trước khi lưu/cấp quyền.");
            ValidateAuditForImplementation(issue, reviewed);
            var packet = reviewed;
            if (authorizeExecution)
            {
                if (packet.PacketType != HostPacketType.IMPLEMENTATION) throw new InvalidOperationException("Audit không được cấp quyền thực thi.");
                packet = packet with { PacketId = "HP-" + Guid.NewGuid().ToString("N"),
                    CreatedAtUtc = DateTimeOffset.UtcNow, AuthoritySource = "User confirmed locally", AuthorizedAtUtc = DateTimeOffset.UtcNow, Digest = "" };
                packet = packet with { Digest = HostPacketFormat.Digest(packet) };
            }
            var existing = issue.HostPackets.SingleOrDefault(p => p.PacketId == packet.PacketId);
            if (existing is not null && existing != packet) throw new InvalidDataException("PacketId đã có nội dung khác.");
            if (existing is null) issue.HostPackets.Add(packet);
            issue.LastModifiedAtUtc = DateTimeOffset.UtcNow;
            return HydrateIssue(_store.SaveIssue(issue));
        }
        finally { gate.Release(); }
    }

    public async Task<string> ExportHostPacketAsync(string issueId, string packetId)
    {
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            var packet = issue.HostPackets.SingleOrDefault(p => p.PacketId == packetId)
                ?? throw new InvalidDataException("Packet chưa được lưu.");
            if (packet.PacketType == HostPacketType.IMPLEMENTATION
                && (packet.AuthorizedAtUtc is null || HostPacketRelationship(issue, packet) != "CURRENT_SOURCE"))
                throw new InvalidOperationException("Packet triển khai chưa được cấp quyền hoặc cần rà soát/drift; không xuất để thực thi.");
            var markdown = HostPacketFormat.Render(packet);
            if (SecretSanitizer.Sanitize(markdown).WasModified)
                throw new InvalidOperationException("Bản xuất cần lọc bí mật; không xuất snapshot khác nội dung đã xác nhận.");
            return markdown;
        }
        finally { gate.Release(); }
    }

    public async Task<HydratedIssueView> ImportHostResponseAsync(string issueId, string markdown)
    {
        var response = HostPacketFormat.ParseResponse(markdown);
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            var existing = issue.HostResponses.SingleOrDefault(r => r.ResponseId == response.ResponseId);
            if (existing is not null)
            {
                if (existing.Markdown != response.Markdown) throw new InvalidDataException("ResponseId đã có nội dung khác; không ghi đè.");
                return HydrateIssue(issue);
            }
            issue.HostResponses.Add(response);
            HostPacketFormat.ValidateCollections(issue);
            issue.LastModifiedAtUtc = DateTimeOffset.UtcNow;
            return HydrateIssue(_store.SaveIssue(issue));
        }
        finally { gate.Release(); }
    }

    public async Task<string> PrepareHostEvidenceContextAsync(string issueId, string responseId, string selectedText)
    {
        HostPacketFormat.Require(selectedText, "phần bằng chứng được chọn/viết");
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            var response = issue.HostResponses.SingleOrDefault(r => r.ResponseId == responseId)
                ?? throw new InvalidDataException("Không tìm thấy phản hồi nguồn.");
            var clean = SecretSanitizer.Sanitize(selectedText).SanitizedText;
            return issue.SuppliedContext + $"\n\nBằng chứng do người dùng chọn/diễn đạt từ Host {response.HostLabel}; ResponseId={response.ResponseId}; PacketId={response.PacketId}. Đây là Host-reported evidence, chưa phải kiểm chứng độc lập.\n{clean}";
        }
        finally { gate.Release(); }
    }
}
