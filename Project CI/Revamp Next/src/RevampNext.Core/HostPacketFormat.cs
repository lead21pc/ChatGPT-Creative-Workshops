using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RevampNext.Core;

// Only a bounded metadata header is parsed. The report body remains external evidence.
public static class HostPacketFormat
{
    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    internal static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonDefaults.Options);
    public static string Digest(HostPacketRecord packet) => Hash(RenderSnapshot(packet with { Digest = "" }));

    public static string SourceState(Issue issue) => Hash(Json(new
    {
        issue.ProblemStatement, issue.SuppliedContext, issue.SelectedReferenceKeys,
        Corrections = issue.Corrections.Where(c => c.IsActive),
        Decisions = issue.Decisions.Where(d => d.IsActive),
        issue.LatestValidResultId
    }));

    public static string AttachmentManifest(Issue issue, InputRevision? revision = null)
    {
        revision ??= issue.Revisions.Single(r => r.RevisionId == issue.CurrentRevisionId);
        return Hash(Json(revision.ActiveAttachmentIds.Select(id => new {
            AttachmentId = id, issue.Attachments.Single(a => a.AttachmentId == id).SnapshotSha256
        }).ToList()));
    }
    public static string EmptyAttachmentManifest => Hash(Json(new object[0]));

    public static void ValidatePacket(HostPacketRecord p)
    {
        foreach (var (name, value) in new[] {
            ("PacketId", p.PacketId), ("IssueId", p.IssueId), ("PreparedRevisionId", p.PreparedRevisionId),
            ("SourceRevisionId", p.SourceRevisionId), ("SourceStateDigest", p.SourceStateDigest),
            ("target", p.Target), ("scope", p.Scope), ("plan", p.Plan),
            ("basis/unknowns", p.BasisAndUnknowns), ("acceptance", p.AcceptanceCriteria), ("constraints", p.Constraints), ("return", p.ReturnRequirements) })
            Require(value, name);
        if (!Enum.IsDefined(p.PacketType) || p.CreatedAtUtc == default || Digest(p) != p.Digest)
            throw new InvalidDataException("Packet có loại, thời điểm hoặc digest không hợp lệ.");
        if (p.PacketType == HostPacketType.AUDIT)
        {
            if (p.AuthorizedAtUtc is not null || p.AuthoritySource != ""
                || Permissions(p).Any(x => x != "NOT AUTHORIZED"))
                throw new InvalidDataException("Audit Packet không được chứa quyền thực thi.");
        }
        else
        {
            Require(p.SourceResultId, "SourceResultId");
            Require(p.AuditResponseId, "AuditResponseId");
            Require(p.ChallengeDisposition, "challenge disposition");
            Require(p.Baseline, "baseline");
            Require(p.AllowedOperations, "allowed operations");
            Require(p.ForbiddenOperations, "forbidden operations");
            Require(p.VerificationRequirements, "verification");
            foreach (var permission in Permissions(p))
            {
                Require(permission, "permission scope");
                if (new[] { "YES", "TRUE", "ALLOW", "AUTHORIZED" }.Contains(permission.Trim().ToUpperInvariant()))
                    throw new InvalidDataException("Quyền được cấp phải ghi phạm vi/đích cụ thể; không dùng YES hoặc full access.");
            }
            if ((p.AuthorizedAtUtc is null) != (p.AuthoritySource == ""))
                throw new InvalidDataException("Ảnh chụp quyền thiếu nguồn hoặc thời điểm.");
            if (p.AuthorizedAtUtc is not null && p.AuthoritySource != "User confirmed locally")
                throw new InvalidDataException("Nguồn quyền không phải hành động xác nhận cục bộ.");
        }
    }

    private static IEnumerable<string> Permissions(HostPacketRecord p) =>
        [p.SourceEditPermission, p.TestPermission, p.StagePermission, p.CommitPermission, p.PushPermission, p.DeployPermission];

    internal static void Require(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException($"Thiếu {field}.");
    }

    public static string Render(HostPacketRecord p)
    {
        ValidatePacket(p);
        return RenderSnapshot(p);
    }

    private static string RenderSnapshot(HostPacketRecord p)
    {
        var implementation = p.PacketType == HostPacketType.IMPLEMENTATION;
        var b = new StringBuilder();
        b.AppendLine(implementation ? "[REVAMP TRANSFER | IMPLEMENTATION]" : "[REVAMP TRANSFER | AUDIT]");
        b.AppendLine("<!-- REVAMP_PACKET");
        b.AppendLine($"PacketId: {p.PacketId}\nPacketType: {p.PacketType}\nIssueId: {p.IssueId}\nPacketDigest: {p.Digest}\nSourceRevisionId: {p.SourceRevisionId}\nSourceResultId: {p.SourceResultId ?? "NONE"}\nPreparedRevisionId: {p.PreparedRevisionId}\nSourceStateDigest: {p.SourceStateDigest}");
        if (p.AttachmentManifestDigest is not null) b.AppendLine($"AttachmentManifestDigest: {p.AttachmentManifestDigest}");
        b.AppendLine("-->");
        b.AppendLine(implementation && p.AuthorizedAtUtc is null ? "# NOT AUTHORIZED FOR EXECUTION" : "# Gói công việc cho Host bên ngoài");
        void Section(string title, string value) { b.AppendLine($"\n## {title}\n{value}"); }
        Section("Nguồn", $"Revamp Next; tạo lúc {p.CreatedAtUtc:O}; {(p.DataWasSanitized ? "nội dung đã lọc bí mật" : "nội dung được chọn rõ ràng")}");
        Section("Target", p.Target); Section("Phạm vi", p.Scope);
        Section("Baseline đã lưu/khai báo, chưa xác minh target hiện tại", string.IsNullOrWhiteSpace(p.Baseline) ? "UNKNOWN — Host phải kiểm target thực tế." : p.Baseline);
        Section(implementation ? "Final plan cố định" : "Nội dung cần audit", p.Plan);
        Section("Căn cứ / giả định / điểm chưa rõ", p.BasisAndUnknowns);
        Section("Tiêu chí / câu hỏi nghiệm thu", p.AcceptanceCriteria);
        Section("Kiểm chứng cần thực hiện", p.VerificationRequirements);
        Section("Ràng buộc và điều kiện dừng", p.Constraints);
        if (implementation)
        {
            Section("Audit và xử lý challenge", $"ResponseId: {p.AuditResponseId}\n{p.ChallengeDisposition}");
            Section("Thao tác được phép trong phạm vi", p.AllowedOperations);
            Section("Thao tác bị cấm", p.ForbiddenOperations + "\nQuyền NOT AUTHORIZED luôn giới hạn mô tả thao tác tổng quát; không suy quyền publication từ quyền sửa nguồn.");
            Section("Quyền ghi nhận từ người dùng", $"{(p.AuthorizedAtUtc is null ? "NOT AUTHORIZED" : $"{p.AuthoritySource}; {p.AuthorizedAtUtc:O}")}\nSửa nguồn: {p.SourceEditPermission}\nChạy kiểm tra: {p.TestPermission}\nStage: {p.StagePermission}\nCommit: {p.CommitPermission}\nPush: {p.PushPermission}\nDeploy: {p.DeployPermission}");
            Section("Trách nhiệm Host", "Kiểm quyền còn hiệu lực và baseline material trước mutation. Drift material hoặc thiếu căn cứ an toàn: dừng phần bị ảnh hưởng và challenge. Host là writer duy nhất trong bounded scope; không sửa ngoài scope. Được chọn cơ chế triển khai tương đương, không đổi behavior/architecture/scope/quyền/operating burden. Packet chỉ ghi quyền; không tạo quyền hoặc vượt kiểm soát tại target.");
        }
        else Section("Read-only", "NO TARGET MUTATION. Không sửa source, dữ liệu/config/runtime bền vững; không stage/commit/push/deploy. Chỉ inspect và diagnostic không phá hủy khi target-local controls cho phép. Challenge độc lập bằng evidence rồi dừng trước execution.");
        Section("Bằng chứng phải trả", p.ReturnRequirements);
        Section("Kiểm tra bản chuyển", "PacketDigest là SHA-256 của toàn bộ Markdown UTF-8 không BOM, newline LF, giữ newline cuối; để trống giá trị hai dòng PacketDigest trong metadata packet và mẫu phản hồi khi tính. Nếu sửa nội dung snapshot thì cần packet mới. Digest chỉ kiểm nội dung, không xác thực Host hoặc tạo quyền.");
        Section("Mẫu metadata phản hồi", ResponseTemplate(p));
        return b.ToString().Replace("\r\n", "\n");
    }

    public static string ResponseTemplate(HostPacketRecord p) => $"""
        ```text
        <!-- REVAMP_HOST_RESPONSE
        ResponseId: <unique-id>
        PacketId: {p.PacketId}
        PacketDigest: {p.Digest}
        IssueId: {p.IssueId}
        ResponseType: {(p.PacketType == HostPacketType.AUDIT ? "AUDIT_RESPONSE" : "EXECUTION_RESULT")}
        HostLabel: <Host thực sự trả lời>
        Status: <{(p.PacketType == HostPacketType.AUDIT ? "NO_MATERIAL_CHALLENGE | CHALLENGE | BLOCKED | INSUFFICIENT_EVIDENCE" : "COMPLETED | PARTIAL | BLOCKED | DEVIATED")}>
        StartingBaseline: <baseline thực sự đã inspect; không đủ quyền truy cập thì ghi rõ>
        EndingState: <bắt buộc với execution, kể cả chưa mutation>
        MaterialDrift: {(p.UsesThreeStateDriftTemplate ? "false | true | unknown" : "false")}
        Deviation: false
        -->
        <báo cáo findings/challenge/actions/verification/evidence references/NOT RUN/blockers>
        ```
        HostReportedAtUtc là trường ISO-8601 tùy chọn. Xóa dấu hàng rào code khi trả artifact. Host report không phải Revamp acceptance.
        """ + (p.UsesThreeStateDriftTemplate ? "\nChọn đúng một giá trị MaterialDrift: false, true hoặc unknown; unknown nghĩa là Host chưa xác định được drift/baseline, cần dừng và rà soát." : "");

    public static HostMaterialDriftState ParseMaterialDrift(string value) => value.ToLowerInvariant() switch {
        "false" => HostMaterialDriftState.FALSE,
        "true" => HostMaterialDriftState.TRUE,
        "unknown" => HostMaterialDriftState.UNKNOWN,
        _ => throw new InvalidDataException("MaterialDrift phải là false, true hoặc unknown.") };

    public static HostResponseRecord ParseResponse(string markdown)
    {
        var (clean, modified) = SecretSanitizer.Sanitize(markdown);
        clean = clean.Replace("\r\n", "\n");
        const string start = "<!-- REVAMP_HOST_RESPONSE\n";
        if (!clean.StartsWith(start, StringComparison.Ordinal)) throw new InvalidDataException("Phản hồi phải bắt đầu bằng metadata REVAMP_HOST_RESPONSE.");
        var end = clean.IndexOf("\n-->", start.Length, StringComparison.Ordinal);
        if (end < 0) throw new InvalidDataException("Metadata phản hồi chưa đóng.");
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var allowed = new HashSet<string>(["ResponseId", "PacketId", "PacketDigest", "IssueId", "ResponseType", "HostLabel", "Status", "StartingBaseline", "EndingState", "MaterialDrift", "Deviation", "HostReportedAtUtc"]);
        foreach (var line in clean[start.Length..end].Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || !allowed.Contains(line[..colon]) || !fields.TryAdd(line[..colon], line[(colon + 1)..].Trim()))
                throw new InvalidDataException("Metadata phản hồi chứa trường sai hoặc trùng.");
        }
        string Get(string key) { var value = fields.GetValueOrDefault(key); Require(value, key); return value!; }
        var typeText = Get("ResponseType");
        if (!Enum.GetNames<HostResponseType>().Contains(typeText)) throw new InvalidDataException("ResponseType không hợp lệ.");
        bool Flag(string key) => Get(key) switch { "true" => true, "false" => false, _ => throw new InvalidDataException($"{key} phải là true hoặc false.") };
        DateTimeOffset? reported = null;
        if (fields.TryGetValue("HostReportedAtUtc", out var date))
        {
            if (!DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
                throw new InvalidDataException("HostReportedAtUtc không hợp lệ.");
            reported = parsed;
        }
        Require(clean[(end + 4)..], "nội dung báo cáo");
        var response = new HostResponseRecord {
            DataWasSanitized = modified, ResponseId = Get("ResponseId"), PacketId = Get("PacketId"),
            PacketDigest = Get("PacketDigest"), IssueId = Get("IssueId"), ResponseType = Enum.Parse<HostResponseType>(typeText),
            HostLabel = Get("HostLabel"), Status = Get("Status"), StartingBaseline = Get("StartingBaseline"),
            EndingState = fields.GetValueOrDefault("EndingState") ?? "", MaterialDrift = ParseMaterialDrift(Get("MaterialDrift")),
            Deviation = Flag("Deviation"), ImportedAtUtc = DateTimeOffset.UtcNow, HostReportedAtUtc = reported, Markdown = clean };
        ValidateResponse(response);
        return response;
    }

    public static void ValidateResponse(HostResponseRecord r)
    {
        if (!Enum.IsDefined(r.MaterialDrift)) throw new InvalidDataException("MaterialDrift không hợp lệ.");
        foreach (var value in new[] { r.ResponseId, r.PacketId, r.PacketDigest, r.IssueId, r.HostLabel, r.StartingBaseline, r.Markdown }) Require(value, "metadata phản hồi");
        var statuses = r.ResponseType switch {
            HostResponseType.AUDIT_RESPONSE => new[] { "NO_MATERIAL_CHALLENGE", "CHALLENGE", "BLOCKED", "INSUFFICIENT_EVIDENCE" },
            HostResponseType.EXECUTION_RESULT => ["COMPLETED", "PARTIAL", "BLOCKED", "DEVIATED"],
            _ => [] };
        if (!statuses.Contains(r.Status)) throw new InvalidDataException("Status Host không hợp lệ cho loại phản hồi.");
        if (r.ResponseType == HostResponseType.EXECUTION_RESULT) Require(r.EndingState, "EndingState");
    }

    public static void ValidateCollections(Issue issue)
    {
        if (issue.HostPackets is null || issue.HostResponses is null) throw new InvalidDataException("Danh sách Host không được null.");
        if (issue.HostPackets.Select(p => p.PacketId).Distinct().Count() != issue.HostPackets.Count
            || issue.HostResponses.Select(r => r.ResponseId).Distinct().Count() != issue.HostResponses.Count)
            throw new InvalidDataException("Định danh Host bị trùng.");
        foreach (var p in issue.HostPackets)
        {
            ValidatePacket(p);
            if (p.IssueId != issue.IssueId || !issue.Revisions.Any(r => r.RevisionId == p.PreparedRevisionId)
                || !issue.Revisions.Any(r => r.RevisionId == p.SourceRevisionId)
                || (p.SourceResultId is not null && !issue.Results.Any(r => r.ResultId == p.SourceResultId && r.InputRevisionId == p.SourceRevisionId)))
                throw new InvalidDataException("Nguồn packet không thuộc Issue/revision/result đã lưu.");
            if (p.PacketType == HostPacketType.IMPLEMENTATION && !issue.HostResponses.Any(r => r.ResponseId == p.AuditResponseId && r.ResponseType == HostResponseType.AUDIT_RESPONSE))
                throw new InvalidDataException("Implementation Packet thiếu audit response đã lưu.");
        }
        foreach (var r in issue.HostResponses)
        {
            ValidateResponse(r);
            var parsed = ParseResponse(r.Markdown);
            if (parsed with { ImportedAtUtc = r.ImportedAtUtc, DataWasSanitized = r.DataWasSanitized } != r)
                throw new InvalidDataException("Metadata phản hồi không khớp artifact đã lưu.");
            var p = issue.HostPackets.SingleOrDefault(p => p.PacketId == r.PacketId);
            if (p is null || r.IssueId != issue.IssueId || r.PacketDigest != p.Digest
                || (p.PacketType == HostPacketType.AUDIT) != (r.ResponseType == HostResponseType.AUDIT_RESPONSE)
                || (r.ResponseType == HostResponseType.EXECUTION_RESULT && p.AuthorizedAtUtc is null))
                throw new InvalidDataException("Phản hồi không khớp packet, Issue, digest hoặc quyền.");
        }
    }
}
