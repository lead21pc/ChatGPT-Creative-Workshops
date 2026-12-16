static class Semantic
{
    public static readonly string[] Controls=["AGENTS.md",
        "Project Feather Core CI/FTH_CI_version_v3.5.md",
        "Anti-Drift Source/FTH_Anti_Drift_Source_Router_v6.0.yaml",
        "Anti-Drift Source/FTH_Authoring_Pipeline_v1.1.md"];

    public static string Source(string root,string relative)
    {
        if(relative.Contains(':') || relative.Contains('\0') || Path.IsPathRooted(relative) || relative.Replace('\\','/').Split('/').Any(p=>
            p.Length==0 || p.EndsWith('.') || p.EndsWith(' ') || p.Equals("Source_Archive",StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Đường nguồn không hợp lệ hoặc thuộc Source_Archive.");
        return new Workspace(root,"").Target(Path.Combine(root,relative));
    }
    public static string Binding(string root,string model,string effort)
    {
        var parts=new List<string>{"A3_SOURCE_BROKER_V1",Path.GetFullPath(root),model,effort};
        foreach(var file in Controls)
            parts.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Source(root,file)))));
        return JsonSerializer.Serialize(parts);
    }
    public static string Bind(Conversation session,string root,string model,string effort)
    {
        var binding=Binding(root,model,effort);
        if(session.Binding!=binding) {session.Thread=null;session.Binding=binding;}
        session.Trace.Clear();
        return binding;
    }
    public static void Confirm(JsonNode reply,string root)
    {
        if((string?)reply["cwd"]!=root || reply["thread"]?["environments"] is not JsonArray environments || environments.Count!=0 ||
            reply["runtimeWorkspaceRoots"] is not JsonArray roots || roots.Count!=0 ||
            reply["instructionSources"] is not JsonArray sources || sources.Count!=0)
            throw new IOException("Codex chưa xác nhận phiên broker không có truy cập môi trường hoặc nguồn tự nạp. " +
                JsonSerializer.Serialize(new {cwdMatches=(string?)reply["cwd"]==root,environments=reply["thread"]?["environments"] is JsonArray e?e.Count:-1,runtimeWorkspaceRoots=reply["runtimeWorkspaceRoots"] is JsonArray r?r.Count:-1,instructionSources=reply["instructionSources"] is JsonArray i?i.Count:-1}));
    }
    public static string Instructions(string root)=>
        "Bắt buộc khai route qua fth_route_plan(direct gồm ID lore AFM-* và Anti-Drift, conditions boolean, basis). Điều kiện thiếu phải được đánh giá, không mặc định false. Đọc và ACK đầy đủ controls cùng mọi required source. fth_read_source trả chunk đầu; gọi fth_source_next theo delivery_id tới is_last; sau đó fth_source_ack bằng terminal_token cuối. Reuse=true nghĩa ACK còn hợp lệ. Kết thúc bằng fth_submit_answer(revision,answer); text tự do không được nghiệm thu. Nguồn AFM-* và Anti-Drift chỉ khai qua direct (không đưa vào required_sources); chỉ đưa 91, Pipeline và nguồn lịch sử cần thiết vào required_sources. Có thể mở rộng route; hủy revision rõ khi cần bỏ requirement. " +
        "92 mặc định FULL_FILE. Chỉ tác vụ hẹp với coverage đủ căn cứ mới khai issue_coverage=narrow và required_issue_scopes là địa chỉ từ discovery. Gọi fth_list_issue_groups, đọc đủ chunk và ACK discovery, rồi fth_read_issue_group(address) cho từng scope khai báo, đọc hết và ACK. ACK scope không thỏa required_sources theo path. Khi mở rộng phạm vi, khai thêm scope và ACK; hủy revision phải đọc/ACK scope cho revision mới. Broad audit, coverage uncertain, parser/closure lỗi hoặc nguồn đổi: issue_coverage=full/uncertain và fth_read_source(92,FULL_FILE). Host chỉ mở các cạnh cấu trúc đã ghi, model tự đánh giá relevance và cần mở thêm khi có phụ thuộc ngữ nghĩa. Không thấy issue không chứng minh đã giải quyết. " +
        "Phiên thảo luận FTH chỉ đọc tại LOCAL_CURRENT_SOURCE = "+root+". " +
        "Dùng fth_read_source(relative_path, read_mode=FULL_FILE) cùng bộ công cụ fth_route_plan/fth_source_next/fth_source_ack/fth_submit_answer. Đầu tiên yêu cầu AGENTS.md đầy đủ và tuân entry tại root này; đọc đầy đủ CI 3.5 trước công việc phụ thuộc FTH. " +
        "CI quyết định khi nào cần Router 6.0 hoặc Pipeline 1.1; không nạp bootstrap/lore/controls khi chỉ biến đổi đầu vào độc lập. " +
        "Dùng fth_read_source hoặc các công cụ 92 scoped đúng hợp đồng Router để đọc nguồn cần thiết; không dùng shell, filesystem, ảnh hoặc công cụ native khác. Model tự đánh giá phạm vi, nguồn và điều kiện Anti-Drift. " +
        "Chỉ đọc trong root đã chọn. Cấm đọc, liệt kê, tìm trong thành phần Source_Archive ở mọi cấp, không phân biệt hoa thường; " +
        "không theo liên kết/junction hoặc thoát root, không dùng bản sao khác, Memory hay nguồn thay thế. " +
        "90/93 chỉ cho nhu cầu lịch sử tường minh theo Router. " +
        "FULL_FILE hoặc group closure đã truyền đủ và ACK theo Router mới là bằng chứng đọc tương ứng; không tráo hai loại. Broker không hỗ trợ khoảng hoặc tìm kiếm; nguồn lớn được truyền tuần tự tới EOF. Không thay thế bằng nguồn khác. " +
        "Không coi kết quả công cụ thành công, header, snippet hay dấu vết lệnh là chứng minh đã đọc đầy đủ. " +
        "Thiếu nguồn quyết định thì chặn phần phụ thuộc và nêu rõ. " +
        "Cấm ghi tệp, sửa Git, mạng, ứng dụng ngoài, MCP, nâng quyền hoặc gọi thao tác Canon/Apply. " +
        "Phản hồi chỉ là thảo luận/đề xuất, không tự nhận canon hoặc quyền ghi.";
}
