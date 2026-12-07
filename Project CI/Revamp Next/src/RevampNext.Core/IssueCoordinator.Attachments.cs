using System.Text;

namespace RevampNext.Core;

public sealed record SourcePreflight(string AttachmentId, string DisplayName, string State);
public sealed record MentionPreflight(string Mention, List<string> Matches);
public sealed record RunSourceResolution(string RevisionId, IReadOnlyList<string> KeepStoredAttachmentIds,
    IReadOnlyList<string> ExplicitlySkippedSourceMentions);

public sealed partial class IssueCoordinator
{
    public byte[] LoadAttachmentSnapshot(string issueId, string attachmentId)
    {
        var issue = _store.LoadIssue(issueId);
        return _store.ReadAttachment(issueId, issue.Attachments.Single(a => a.AttachmentId == attachmentId));
    }
    public async Task<HydratedIssueView> SaveInputAsync(string issueId, string title, string problem, string context,
        IEnumerable<string> references, IReadOnlyList<string> attachmentIds, IReadOnlyList<CandidateSnapshot> candidates,
        string? activeScopePath = null)
    {
        var gate = GetLock(issueId); await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            if (candidates.Any(c => c.IssueId != issueId) || candidates.Select(c => c.Record.AttachmentId).Distinct().Count() != candidates.Count
                || attachmentIds.Distinct().Count() != attachmentIds.Count)
                throw new InvalidDataException("Danh sách tệp nháp không hợp lệ.");
            if (candidates.Sum(c => c.Record.ByteSize) > new AttachmentLimits().MaxDraftAttachmentBytes)
                throw new InvalidDataException("Tổng dung lượng bản nháp vượt giới hạn.");
            if (!string.IsNullOrWhiteSpace(activeScopePath))
            {
                var workspace = _store.LoadConfig().WorkspaceRoot;
                if (string.IsNullOrWhiteSpace(workspace)) throw new InvalidDataException("Cần chọn thư mục làm việc trước khi đặt phạm vi tìm kiếm.");
                SourceResolver.Root(workspace, activeScopePath);
            }
            var current = issue.Revisions.Single(r => r.RevisionId == issue.CurrentRevisionId);
            if (candidates.Any(c => c.Record.MediaType != "text/plain")
                || attachmentIds.Any(id => issue.Attachments.Any(a => a.AttachmentId == id && a.MediaType != "text/plain")
                    && !current.ActiveAttachmentIds.Contains(id)))
                throw new InvalidDataException(TextOnlyInputMessage);
            foreach (var c in candidates)
            {
                if (!attachmentIds.Contains(c.Record.AttachmentId) || issue.Attachments.Any(a => a.AttachmentId == c.Record.AttachmentId && a != c.Record))
                    throw new InvalidDataException("Định danh tệp không khớp.");
                _store.WriteAttachment(c);
                if (!issue.Attachments.Any(a => a.AttachmentId == c.Record.AttachmentId)) issue.Attachments.Add(c.Record);
            }
            var selected = attachmentIds.Select(id => issue.Attachments.SingleOrDefault(a => a.AttachmentId == id)
                ?? throw new InvalidDataException("Không tìm thấy tệp đã chọn.")).ToList();
            // Existing legacy selections are metadata only; saving text must not open their blobs.
            foreach (var a in selected.Where(a => a.MediaType == "text/plain")) _store.ReadAttachment(issueId, a);
            var clean = SecretSanitizer.Protect(new InputRevision { ProblemStatement = problem, SuppliedContext = context });
            var refs = NormalizeReferenceKeys(references);
            var changed = issue.ProblemStatement != clean.ProblemStatement || issue.SuppliedContext != clean.SuppliedContext
                || !issue.SelectedReferenceKeys.SequenceEqual(refs) || !current.ActiveAttachmentIds.SequenceEqual(attachmentIds);
            issue.Title = string.IsNullOrWhiteSpace(title) ? issue.Title : title.Trim();
            issue.ActiveScopePath = string.IsNullOrWhiteSpace(activeScopePath) ? null : activeScopePath;
            issue.LastModifiedAtUtc = DateTimeOffset.UtcNow;
            if (changed)
            {
                issue.ProblemStatement = clean.ProblemStatement; issue.SuppliedContext = clean.SuppliedContext; issue.SelectedReferenceKeys = refs;
                issue.CurrentRevisionId = $"R{++issue.CurrentRevisionNumber}"; issue.CurrentResultId = null;
                var revision = BuildRevisionSnapshot(issue, issue.CurrentRevisionNumber, issue.CurrentRevisionId, issue.LastModifiedAtUtc, "InputUpdated");
                revision.ActiveAttachmentIds = attachmentIds.ToList(); issue.Revisions.Add(revision);
            }
            return HydrateIssue(_store.SaveIssue(issue));
        }
        finally { gate.Release(); }
    }
    public List<SourcePreflight> CheckSources(Issue issue)
    {
        EnsureTextOnlyInput(issue);
        var statuses = new List<SourcePreflight>();
        foreach (var record in ActiveAttachments(issue))
        {
            _store.ReadAttachment(issue.IssueId, record); // Missing/corrupt snapshot always blocks.
            if (record.OriginalPath is null) continue;
            var state = "UNCHANGED";
            try
            {
                if (AttachmentCapture.Hash(AttachmentCapture.ReadBounded(record.OriginalPath,
                    new AttachmentLimits().MaxTextBytes)) != record.SourceSha256) state = "CHANGED";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { state = "UNAVAILABLE"; }
            if (state != "UNCHANGED") statuses.Add(new(record.AttachmentId, record.DisplayName, state));
        }
        return statuses;
    }
    public static List<AttachmentRecord> ActiveAttachments(Issue issue) => issue.Revisions.Single(r => r.RevisionId == issue.CurrentRevisionId)
        .ActiveAttachmentIds.Select(id => issue.Attachments.Single(a => a.AttachmentId == id)).ToList();
    public static List<MentionPreflight> CheckMentions(Issue issue, AppConfig config)
    {
        var root = SourceResolver.Root(config.WorkspaceRoot, issue.ActiveScopePath);
        var active = ActiveAttachments(issue);
        return SourceResolver.Mentions(issue.ProblemStatement + "\n" + issue.SuppliedContext, root)
            .Select(m => new MentionPreflight(m, SourceResolver.Resolve(root, m)))
            .Where(m => !active.Any(a => a.OriginalPath is not null && (m.Matches.Contains(a.OriginalPath, StringComparer.OrdinalIgnoreCase)
                || a.OriginalPath.Equals(m.Mention, StringComparison.OrdinalIgnoreCase)
                || (!m.Mention.Contains('\\') && !m.Mention.Contains('/') && a.DisplayName.Equals(m.Mention, StringComparison.OrdinalIgnoreCase)))))
            .ToList();
    }
    private const string TextOnlyInputMessage = "Revamp hiện chỉ nhận nguồn dạng văn bản. Hãy gỡ ảnh hoặc tệp không được hỗ trợ khỏi đầu vào và lưu trước khi chạy.";
    private static void EnsureTextOnlyInput(Issue issue)
    {
        if (ActiveAttachments(issue).Any(a => a.MediaType != "text/plain"))
            throw new InvalidOperationException(TextOnlyInputMessage);
    }
    private List<string> PrepareAttachments(Issue issue, EffectiveInputSnapshot snapshot)
    {
        var parts = new List<string>(); snapshot.IncludedAttachments = [];
        foreach (var record in ActiveAttachments(issue))
        {
            var bytes = _store.ReadAttachment(issue.IssueId, record);
            var text = $"AttachmentId: {record.AttachmentId}\nDisplayName: {record.DisplayName}\nSnapshotSha256: {record.SnapshotSha256}\n";
            text += $"DataWasSanitized: {record.DataWasSanitized}\n\n{AttachmentCapture.StrictUtf8.GetString(bytes)}";
            var index = parts.Count + 1;
            parts.Add(text);
            var encoded = Encoding.UTF8.GetBytes(text);
            snapshot.ContextSegments!.Add(new($"attachment:{record.AttachmentId}", true, text.Length, encoded.Length, AttachmentCapture.Hash(encoded).ToLowerInvariant()));
            snapshot.IncludedAttachments.Add(new(record.AttachmentId, record.DisplayName, record.SourceKind, record.MediaType,
                record.ByteSize, record.SourceSha256, record.SnapshotSha256, record.DataWasSanitized, "Text", index));
        }
        return parts;
    }
}
