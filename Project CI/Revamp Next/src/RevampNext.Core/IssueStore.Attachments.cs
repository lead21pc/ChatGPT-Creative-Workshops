namespace RevampNext.Core;

public sealed partial class IssueStore
{
    public string AttachmentPath(string issueId, string attachmentId)
    {
        ValidateSafeId(issueId, nameof(issueId)); ValidateSafeId(attachmentId, nameof(attachmentId));
        return Path.Combine(GetIssueDir(issueId), "attachments", attachmentId);
    }
    public byte[] ReadAttachment(string issueId, AttachmentRecord record)
    {
        if (record.MediaType != "text/plain") throw new InvalidDataException("Revamp hiện chỉ đọc bản lưu tệp văn bản cho đầu vào mới.");
        var bytes = AttachmentCapture.ReadBounded(AttachmentPath(issueId, record.AttachmentId),
            new AttachmentLimits().MaxTextBytes);
        if (bytes.LongLength != record.ByteSize || AttachmentCapture.Hash(bytes) != record.SnapshotSha256)
            throw new InvalidDataException("Bản lưu tệp bị thiếu hoặc sai hash; không thể chạy.");
        return bytes;
    }
    internal void WriteAttachment(CandidateSnapshot candidate)
    {
        if (!candidate.IsApproved) throw new InvalidOperationException("Cần xác nhận bản đã che thông tin nhạy cảm.");
        candidate.VerifySourceUnchanged();
        var path = AttachmentPath(candidate.IssueId, candidate.Record.AttachmentId);
        BeforeWrite?.Invoke(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = candidate.CopyBytes();
        if (AttachmentCapture.Hash(bytes) != candidate.Record.SnapshotSha256) throw new InvalidDataException("Sai hash bản nháp.");
        if (File.Exists(path)) { ReadAttachment(candidate.IssueId, candidate.Record); return; }
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            { stream.Write(bytes); stream.Flush(true); }
            File.Move(temp, path, false);
            ReadAttachment(candidate.IssueId, candidate.Record);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static void ValidateAttachments(Issue issue)
    {
        if (issue.Attachments.Select(a => a.AttachmentId).Distinct(StringComparer.Ordinal).Count() != issue.Attachments.Count)
            throw new InvalidDataException("Trùng định danh tệp đính kèm.");
        foreach (var revision in issue.Revisions)
            if (revision.ActiveAttachmentIds.Distinct(StringComparer.Ordinal).Count() != revision.ActiveAttachmentIds.Count
                || revision.ActiveAttachmentIds.Any(id => !issue.Attachments.Any(a => a.AttachmentId == id)))
                throw new InvalidDataException("Danh sách tệp của bản đầu vào không hợp lệ.");
    }
}
