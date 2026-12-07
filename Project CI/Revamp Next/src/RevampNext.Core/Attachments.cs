using System.Security.Cryptography;
using System.Text;

namespace RevampNext.Core;

public enum AttachmentSourceKind { File, Clipboard }
public sealed record AttachmentRecord(string AttachmentId, string DisplayName, string? OriginalPath,
    AttachmentSourceKind SourceKind, string MediaType, long ByteSize, string? SourceSha256,
    string SnapshotSha256, DateTimeOffset CapturedAtUtc, bool DataWasSanitized);
public sealed record IncludedAttachment(string AttachmentId, string DisplayName, AttachmentSourceKind SourceKind,
    string MediaType, long SnapshotByteSize, string? SourceSha256, string SnapshotSha256,
    bool DataWasSanitized, string DeliveryKind, int PartIndex);
public sealed record AttachmentLimits(long MaxTextBytes = 2 * 1024 * 1024,
    long MaxDraftAttachmentBytes = 24 * 1024 * 1024);

// Owns a private byte copy. Approval is tied to this immutable snapshot, never to a path.
public sealed class CandidateSnapshot
{
    private readonly byte[] _bytes;
    public string IssueId { get; }
    public AttachmentRecord Record { get; }
    public string? ApprovedSnapshotSha256 { get; private set; }
    public bool IsApproved => !Record.DataWasSanitized || ApprovedSnapshotSha256 == Record.SnapshotSha256;
    internal CandidateSnapshot(string issueId, AttachmentRecord record, byte[] bytes)
    { IssueId = issueId; Record = record; _bytes = bytes.ToArray(); }
    public byte[] CopyBytes() => _bytes.ToArray();
    public string Text => AttachmentCapture.StrictUtf8.GetString(_bytes);
    public void ApproveSanitized(string sha256)
    {
        if (sha256 != Record.SnapshotSha256) throw new InvalidOperationException("Bản xác nhận không khớp nội dung đã xem.");
        ApprovedSnapshotSha256 = sha256;
    }
    private bool _invalidated;
    public void VerifySourceUnchanged()
    {
        if (_invalidated) throw new InvalidOperationException("Bản nháp đã mất hiệu lực; cần chọn lại tệp.");
        if (Record.OriginalPath is null) return;
        try
        {
            if (AttachmentCapture.Hash(AttachmentCapture.ReadBounded(Record.OriginalPath,
                    new AttachmentLimits().MaxTextBytes)) == Record.SourceSha256) return;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        _invalidated = true;
        throw new InvalidOperationException("Nguồn đã đổi hoặc không đọc được; cần chọn và xem lại tệp.");
    }
}

public sealed class AttachmentDraft(string issueId, AttachmentLimits? limits = null)
{
    private readonly List<CandidateSnapshot> _candidates = [];
    private readonly AttachmentLimits _limits = limits ?? new();
    public IReadOnlyList<CandidateSnapshot> Candidates => _candidates.AsReadOnly();
    public void Add(CandidateSnapshot candidate)
    {
        if (candidate.IssueId != issueId || _candidates.Any(c => c.Record.AttachmentId == candidate.Record.AttachmentId))
            throw new InvalidDataException("Tệp nháp không thuộc vấn đề này hoặc trùng định danh.");
        if (_candidates.Sum(c => c.Record.ByteSize) + candidate.Record.ByteSize > _limits.MaxDraftAttachmentBytes)
            throw new InvalidDataException("Tổng dung lượng tệp nháp vượt giới hạn; các tệp đã có vẫn được giữ.");
        _candidates.Add(candidate);
    }
    public void Remove(string id) => _candidates.RemoveAll(c => c.Record.AttachmentId == id);
}

public static class AttachmentCapture
{
    public static readonly UTF8Encoding StrictUtf8 = new(false, true);
    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    public static byte[] ReadBounded(string path, long cap)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > cap) throw new InvalidDataException("Tệp vượt giới hạn dung lượng.");
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = stream.Read(buffer)) > 0)
        {
            if (memory.Length + n > cap) throw new InvalidDataException("Tệp vượt giới hạn dung lượng.");
            memory.Write(buffer, 0, n);
        }
        return memory.ToArray();
    }
    public static CandidateSnapshot TextFile(string issueId, string path, AttachmentLimits? limits = null)
    {
        if (!SourceResolver.Supported(path))
            throw new InvalidDataException("Revamp hiện chỉ nhận nguồn dạng văn bản UTF-8 thuộc loại tệp được hỗ trợ.");
        path = Path.GetFullPath(path);
        var raw = ReadBounded(path, (limits ?? new()).MaxTextBytes);
        var text = StrictUtf8.GetString(raw);
        if (text.StartsWith('\uFEFF')) text = text[1..];
        var clean = SecretSanitizer.Sanitize(text);
        var bytes = StrictUtf8.GetBytes(clean.SanitizedText);
        if (bytes.LongLength > (limits ?? new()).MaxTextBytes) throw new InvalidDataException("Bản sẽ gửi vượt giới hạn dung lượng.");
        return new CandidateSnapshot(issueId,
            new AttachmentRecord("ATT-" + Guid.NewGuid().ToString("N"), Path.GetFileName(path), path,
                AttachmentSourceKind.File, "text/plain", bytes.LongLength, Hash(raw), Hash(bytes),
                DateTimeOffset.UtcNow, clean.WasModified), bytes);
    }
}
