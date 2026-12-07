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
public enum RequestContentKind { Text, Image }

// Transport-neutral immutable content. Image bytes are copied in and out, never serialized.
public sealed class RequestContentPart
{
    private readonly byte[]? _imageBytes;
    public RequestContentKind Kind { get; }
    public string Content { get; }
    public string? MediaType { get; }
    public string? AttachmentId { get; }
    public string? SnapshotSha256 { get; }
    public long ByteSize { get; }
    private RequestContentPart(RequestContentKind kind, string content, string? mediaType, byte[]? imageBytes,
        string? attachmentId, string? snapshotSha256, long byteSize)
    {
        Kind = kind; Content = content; MediaType = mediaType; _imageBytes = imageBytes?.ToArray();
        AttachmentId = attachmentId; SnapshotSha256 = snapshotSha256; ByteSize = byteSize;
    }
    public static RequestContentPart Text(string content, string? attachmentId = null,
        string? snapshotSha256 = null, long byteSize = 0) =>
        new(RequestContentKind.Text, content, null, null, attachmentId, snapshotSha256, byteSize);
    public static RequestContentPart Image(string mediaType, byte[] bytes, string attachmentId, string snapshotSha256) =>
        new(RequestContentKind.Image, string.Empty, mediaType, bytes, attachmentId, snapshotSha256, bytes.LongLength);
    public byte[] CopyImageBytes() => _imageBytes?.ToArray() ?? throw new InvalidOperationException("Phần nội dung không phải ảnh.");
}
public sealed record AttachmentLimits(long MaxTextBytes = 2 * 1024 * 1024, long MaxImageBytes = 8 * 1024 * 1024,
    long MaxTotalImageBytes = 20 * 1024 * 1024, int MaxImageCount = 6,
    long MaxImagePixelCount = 24_000_000, long MaxDraftAttachmentBytes = 24 * 1024 * 1024);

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
                    Math.Max(new AttachmentLimits().MaxImageBytes, new AttachmentLimits().MaxTextBytes))) == Record.SourceSha256) return;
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
        AttachmentCapture.ValidateImageTotals(_candidates.Select(c => c.Record).Append(candidate.Record), _limits);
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
        path = Path.GetFullPath(path);
        var raw = ReadBounded(path, (limits ?? new()).MaxTextBytes);
        var text = StrictUtf8.GetString(raw);
        if (text.StartsWith('\uFEFF')) text = text[1..];
        var clean = SecretSanitizer.Sanitize(text);
        var bytes = StrictUtf8.GetBytes(clean.SanitizedText);
        if (bytes.LongLength > (limits ?? new()).MaxTextBytes) throw new InvalidDataException("Bản sẽ gửi vượt giới hạn dung lượng.");
        return Create(issueId, Path.GetFileName(path), path, "text/plain", raw, bytes, clean.WasModified);
    }
    public static CandidateSnapshot Image(string issueId, string name, string? path, byte[] bytes,
        string mediaType, AttachmentLimits? limits = null)
    {
        if (bytes.LongLength > (limits ?? new()).MaxImageBytes) throw new InvalidDataException("Ảnh vượt giới hạn dung lượng.");
        using var stream = new MemoryStream(bytes, false);
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(stream,
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnDemand);
        mediaType = decoder switch {
            System.Windows.Media.Imaging.PngBitmapDecoder => "image/png",
            System.Windows.Media.Imaging.JpegBitmapDecoder => "image/jpeg",
            _ => throw new InvalidDataException("Chỉ hỗ trợ ảnh PNG và JPEG có định dạng hợp lệ.") };
        if (decoder.Frames.Count != 1) throw new InvalidDataException("Ảnh phải có một khung hình.");
        var frame = decoder.Frames[0];
        if ((long)frame.PixelWidth * frame.PixelHeight > (limits ?? new()).MaxImagePixelCount)
            throw new InvalidDataException("Ảnh vượt giới hạn số điểm ảnh.");
        var stride = checked((frame.PixelWidth * frame.Format.BitsPerPixel + 7) / 8);
        frame.CopyPixels(new byte[checked(stride * frame.PixelHeight)], stride, 0);
        return Create(issueId, name, path is null ? null : Path.GetFullPath(path), mediaType,
            path is null ? null : bytes, bytes, false);
    }
    private static CandidateSnapshot Create(string issueId, string name, string? path, string mediaType,
        byte[]? raw, byte[] bytes, bool sanitized) => new(issueId,
            new AttachmentRecord("ATT-" + Guid.NewGuid().ToString("N"), name, path,
                path is null ? AttachmentSourceKind.Clipboard : AttachmentSourceKind.File, mediaType,
                bytes.LongLength, raw is null ? null : Hash(raw), Hash(bytes), DateTimeOffset.UtcNow, sanitized), bytes);
    public static void ValidateImageTotals(IEnumerable<AttachmentRecord> records, AttachmentLimits limits)
    {
        var images = records.Where(r => r.MediaType.StartsWith("image/", StringComparison.Ordinal)).ToList();
        if (images.Count > limits.MaxImageCount || images.Sum(r => r.ByteSize) > limits.MaxTotalImageBytes)
            throw new InvalidDataException("Tổng số ảnh hoặc dung lượng ảnh vượt giới hạn.");
    }
}
