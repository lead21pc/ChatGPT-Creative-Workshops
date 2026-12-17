static class Semantic
{
    public const string EditInstructions="Chỉ trả lời bằng văn bản, không dùng công cụ, không ghi tệp. Mọi đề xuất đều chờ tác giả duyệt.";

    public static readonly string[] Controls=["AGENTS.md",
        "Project Feather Core CI/FTH_CI_version_v3.5.md",
        "Anti-Drift Source/FTH_Anti_Drift_Source_Router_v6.0.yaml",
        "Anti-Drift Source/FTH_Authoring_Pipeline_v1.1.md"];

    public static JsonObject EditSchema()=>JsonNode.Parse("""
        {"type":"object","properties":{"target":{"type":"string"},"basis":{"type":"string"},"replacement":{"type":"string"}},"required":["target","basis","replacement"],"additionalProperties":false}
        """)!.AsObject();

    public static string Source(string root,string relative)
    {
        if(relative.Contains(':') || relative.Contains('\0') || Path.IsPathRooted(relative) || relative.Replace('\\','/').Split('/').Any(p=>
            p.Length==0 || p.EndsWith('.') || p.EndsWith(' ') || p.Equals("Source_Archive",StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Đường nguồn không hợp lệ hoặc thuộc Source_Archive.");
        return new Workspace(root,"").Target(Path.Combine(root,relative));
    }
    public static string Binding(string root,string provider,string model,string effort)
    {
        if(string.IsNullOrWhiteSpace(provider)) throw new IOException("Thiếu định danh provider.");
        var parts=new List<string>{"A3_SOURCE_BROKER_V2",provider,Path.GetFullPath(root),model,effort};
        foreach(var file in Controls)
            parts.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Source(root,file)))));
        return JsonSerializer.Serialize(parts);
    }
    public static string Bind(Conversation session,string root,string provider,string model,string effort)
    {
        var binding=Binding(root,provider,model,effort);
        if(session.Binding!=binding || session.ProviderId!=provider) {session.Thread=null;session.Binding=binding;session.ProviderId=provider;}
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
        "Bắt buộc khai route qua fth_route_plan(direct chỉ gồm ID lore AFM-*, conditions là object rỗng, basis). Applicability Anti-Drift do classifier riêng đánh giá; primary không sửa conditions. Đọc và ACK đầy đủ controls cùng mọi required source. fth_read_source trả chunk đầu; gọi fth_source_next theo delivery_id tới is_last; sau đó fth_source_ack bằng terminal_token cuối. Reuse=true nghĩa ACK còn hợp lệ. Kết thúc bằng fth_submit_answer(revision,answer); text tự do không được nghiệm thu. Nguồn AFM-* chỉ khai qua direct; nguồn Anti-Drift do Host đưa vào required (không đưa vào required_sources); chỉ đưa 91, Pipeline và nguồn lịch sử cần thiết vào required_sources. Có thể mở rộng route; hủy revision rõ khi cần bỏ requirement. " +
        "92 mặc định FULL_FILE. Chỉ tác vụ hẹp với coverage đủ căn cứ mới khai issue_coverage=narrow và required_issue_scopes là địa chỉ từ discovery. Gọi fth_list_issue_groups, đọc đủ chunk và ACK discovery, rồi fth_read_issue_group(address) cho từng scope khai báo, đọc hết và ACK. ACK scope không thỏa required_sources theo path. Khi mở rộng phạm vi, khai thêm scope và ACK; hủy revision phải đọc/ACK scope cho revision mới. Broad audit, coverage uncertain, parser/closure lỗi hoặc nguồn đổi: issue_coverage=full/uncertain và fth_read_source(92,FULL_FILE). Host chỉ mở các cạnh cấu trúc đã ghi, model tự đánh giá relevance và cần mở thêm khi có phụ thuộc ngữ nghĩa. Không thấy issue không chứng minh đã giải quyết. " +
        "Phiên thảo luận FTH chỉ đọc tại LOCAL_CURRENT_SOURCE = "+root+". " +
        "Dùng fth_read_source(relative_path, read_mode=FULL_FILE) cùng bộ công cụ fth_route_plan/fth_source_next/fth_source_ack/fth_submit_answer. Đầu tiên yêu cầu AGENTS.md đầy đủ và tuân entry tại root này; đọc đầy đủ CI 3.5 trước công việc phụ thuộc FTH. " +
        "CI quyết định source planning khi cần Router 6.0 hoặc Pipeline 1.1; Host quyết định activation control; không nạp bootstrap/lore/controls khi chỉ biến đổi đầu vào độc lập. " +
        "Dùng fth_read_source hoặc các công cụ 92 scoped đúng hợp đồng Router để đọc nguồn cần thiết; không dùng shell, filesystem, ảnh hoặc công cụ native khác. Model tự đánh giá phạm vi và nguồn; Host sở hữu Anti-Drift. " +
        "Chỉ đọc trong root đã chọn. Cấm đọc, liệt kê, tìm trong thành phần Source_Archive ở mọi cấp, không phân biệt hoa thường; " +
        "không theo liên kết/junction hoặc thoát root, không dùng bản sao khác, Memory hay nguồn thay thế. " +
        "90/93 chỉ cho nhu cầu lịch sử tường minh theo Router. " +
        "FULL_FILE hoặc group closure đã truyền đủ và ACK theo Router mới là bằng chứng đọc tương ứng; không tráo hai loại. Broker không hỗ trợ khoảng hoặc tìm kiếm; nguồn lớn được truyền tuần tự tới EOF. Không thay thế bằng nguồn khác. " +
        "Không coi kết quả công cụ thành công, header, snippet hay dấu vết lệnh là chứng minh đã đọc đầy đủ. " +
        "Thiếu nguồn quyết định thì chặn phần phụ thuộc và nêu rõ. " +
        "Cấm ghi tệp, sửa Git, mạng, ứng dụng ngoài, MCP, nâng quyền hoặc gọi thao tác Canon/Apply. " +
        "Phản hồi chỉ là thảo luận/đề xuất, không tự nhận canon hoặc quyền ghi.";

    public static async Task<string> RunTurnAsync(
        IFthProvider provider,
        string root,
        ProviderModel model,
        string reasoning,
        string prompt,
        bool edit,
        Conversation? session,
        CancellationToken ct=default,
        Action<string>? stream=null,
        string? stateDirectory=null,
        IReadOnlyList<ProviderMessage>? history=null,
        ControlOptions? controlOptions=null,
        VerificationOptions? verificationOptions=null)
    {
        if(provider.Capabilities.ReasoningControl && model.HasReasoning) {
            if(!string.IsNullOrEmpty(reasoning) && !model.ReasoningLevels.Contains(reasoning))
                throw new IOException($"Mức suy luận không hợp lệ: {reasoning}");
        } else {
            reasoning="";
        }

        if(edit) {
            var missingEdit=provider.Capabilities.MissingForEdit(model);
            if(missingEdit.Length>0)
                throw new IOException(Ui.Format("Provider không hỗ trợ chế độ sửa có cấu trúc: thiếu {0}.",string.Join(", ",missingEdit)));
            var editResult=await provider.RunTurnAsync(new ProviderTurnRequest(
                SessionId:null,
                Root:root,
                Model:model.Name,
                Reasoning:reasoning,
                Instructions:EditInstructions,
                Prompt:prompt,
                History:[],
                Edit:true,
                Tools:[],
                OutputSchema:EditSchema(),
                OnToolCall:null,
                OnContextInvalidated:null,
                OnTextDelta:stream,
                MaxOutputTokens:model.MaxOutputTokens),ct);
            HttpProviderSupport.RequireActualModel(editResult.ActualModel,model.Name);
            if(string.IsNullOrWhiteSpace(editResult.Text))
                throw new IOException("Provider trả phản hồi rỗng.");
            return editResult.Text;
        }

        if(session==null) throw new IOException("Thiếu phiên hội thoại FTH.");
        var missingSemantic=provider.Capabilities.MissingForSemantic();
        if(missingSemantic.Length>0)
            throw new IOException(Ui.Format("Chế độ ngữ nghĩa FTH bị chặn: thiếu {0}.",string.Join(", ",missingSemantic)));

        var control=new TurnControlState(controlOptions??new(false,FthOperation.Discussion,[]),provider.Id,model.Name,reasoning,prompt);
        var previousControl=session.ControlState;
        session.ControlState=control;
        session.Verification.BeginTurn(control.TurnId);
        session.ControlChanged?.Invoke(control.Trace(1,Array.Empty<object>()));
        try {
            var classification=TurnControlState.Classify(provider,model,reasoning,root,prompt,control,ct);
            session.ControlChanged?.Invoke(control.Trace(1,Array.Empty<object>()));
            await classification;
            session.ControlChanged?.Invoke(control.Trace(1,(control.Decision?.Expanded??[]).Select(id=>new {id,path=control.Catalog.Resource(id),delivery="pending",ack=false}).ToArray()));
        }catch {
            session.StateStore??=new(root,stateDirectory);
            var failed=control.Snapshot(1,Array.Empty<object>(),Array.Empty<object>(),null);
            session.StateStore.Save("evidence",failed.EvidenceSha256,failed,"CONTROL_BLOCKED");
            VerificationRunner.RecordFailure(session,failed,root);
            session.ControlChanged?.Invoke(control.Trace(1,Array.Empty<object>()));
            throw;
        }
        try {
        var binding=Bind(session,root,provider.Id,model.Name,reasoning);
        var tools=SemanticRuntime.ToolSpecs;
        var instructions=Instructions(root)+"\nM2 Host có thẩm quyền Anti-Drift cao hơn metadata chuyển tiếp CI/Router: không tự activate/deactivate control. fth_route_plan chỉ nhận direct AFM-* và conditions={}. Control do Host yêu cầu: "+JsonSerializer.Serialize(control.Decision?.Expanded??[])+". Khi cần thêm control chỉ nêu nhu cầu; không tuyên bố routing thành công. Gate: "+(control.Enabled?"ON":"OFF / UNCONTROLLED")+".";
        if(control.Operation==FthOperation.ControlledAuthoringApply)
            instructions+="\nControlled authoring apply: hoàn tất delivery/ACK trong chính lượt soạn bản sửa. fth_submit_answer.answer phải là chuỗi JSON object đúng ba field target, basis, replacement theo yêu cầu. Không thêm markdown hoặc prose; không ghi tệp. Chỉ dẫn không dùng công cụ trong input không thay thế giao thức Host.";
        if(previousControl!=null && (previousControl.Enabled!=control.Enabled || JsonSerializer.Serialize(previousControl.Decision)!=JsonSerializer.Serialize(control.Decision) || previousControl.Operation!=control.Operation))session.Thread=null;
        if(session.Thread==null)
            session.Thread=await provider.CreateSessionAsync(new ProviderSessionRequest(root,model.Name,false,instructions,tools),ct);

        bool allowCrossTurnReuse=provider.Capabilities.ContextContinuity;
        if(!allowCrossTurnReuse) {
            session.Delivery=null;session.DeliveryThread=null;session.DeliveryBinding=null;
        }

        using var runtime=new SemanticRuntime(root,session,binding,session.Thread,prompt,stateDirectory,allowCrossTurnReuse,control);
        var turnHistory=history??session.Log
            .Where(m=>m.Role=="Tác giả" || Message.IsAssistant(m.Role))
            .Select(m=>new ProviderMessage(m.Role=="Tác giả"?"user":"assistant",m.Text))
            .ToArray();
        try {
            var result=await provider.RunTurnAsync(new ProviderTurnRequest(
                SessionId:session.Thread,
                Root:root,
                Model:model.Name,
                Reasoning:reasoning,
                Instructions:instructions,
                Prompt:prompt,
                History:turnHistory,
                Edit:false,
                Tools:tools,
                OutputSchema:null,
                OnToolCall:(call,_)=> {
                    var outcome=runtime.DispatchTool(call.Name,call.Arguments);
                    return Task.FromResult(outcome with {CallId=call.Id});
                },
                OnContextInvalidated:()=>runtime.Invalidate(),
                OnTextDelta:stream,
                MaxOutputTokens:model.MaxOutputTokens),ct);
            HttpProviderSupport.RequireActualModel(result.ActualModel,model.Name);
            var currentBinding=Binding(root,provider.Id,model.Name,reasoning);
            if(currentBinding!=binding) {
                session.Thread=null;
                throw new IOException(Ui.Text("Bộ điều khiển FTH đã đổi trong lượt; mở lượt mới để đọc lại căn cứ."));
            }
            var answer=runtime.Complete(currentBinding);
            await VerificationRunner.RunAsync(provider,model,reasoning,root,session,verificationOptions??new(),ct);
            return answer;
        } catch(Exception ex) {
            control.Block(ex);
            if(ex is OperationCanceledException)session.Thread=null;
            throw;
        }
        }catch(Exception ex) {
            control.Block(ex);
            session.StateStore??=new(root,stateDirectory);
            var failed=control.Snapshot(1,session.Delivery?.FrozenEvidence()??Array.Empty<object>(),new[]{ex.Message},null);
            session.StateStore.Save("evidence",failed.EvidenceSha256,failed,"CONTROL_TURN_BLOCKED");
            VerificationRunner.RecordFailure(session,failed,root);
            session.ControlChanged?.Invoke(control.Trace(1,Array.Empty<object>()));
            throw;
        }
    }
}
