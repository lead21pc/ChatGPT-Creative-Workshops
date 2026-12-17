sealed class SemanticRuntime:IDisposable
{
    readonly string root,binding,session,epoch,thread,turn,prompt;
    readonly int generation;
    readonly bool allowCrossTurnReuse;
    readonly SemanticStateStore store;
    readonly RoutingCatalog catalog;
    readonly RoutingControl route;
    readonly SemanticDelivery delivery;
    string? pendingAnswer;
    int pendingRevision;
    bool invalid,accepted,issueFallback;
    int validatedRevision;
    string IssueRevisionKey=>turn+":"+route.Revision;
    readonly Conversation conversation;
    readonly TurnControlState? controls;
    readonly List<object> controlEvents=[];
    void RequireIssueFull(string reason)
    {
        issueFallback=true;pendingAnswer=null;pendingRevision=0;Answer=null;
        store.Save("requirement",turn+":"+route.Revision+":92-full-fallback",new {session,epoch,route.Revision,source=IssueSource.PathName,reason},"ISSUE_FULL_FALLBACK");
    }
    static ToolSpec Spec(string name,object properties,string[] required)=>new(
        name,
        "Giao thức FTH; phải hoàn thành trước câu trả lời.",
        JsonSerializer.SerializeToNode(new {type="object",properties,required,additionalProperties=false})!.AsObject());
    static ToolSpec SourceReadSpec()=>new(
        "fth_read_source",
        "Đọc nguồn local chính xác FULL_FILE. Không tìm kiếm hoặc thay thế nguồn. Lỗi chặn phần suy luận phụ thuộc.",
        JsonSerializer.SerializeToNode(new {type="object",properties=new {relative_path=new {type="string"},read_mode=new {type="string",@enum=new[]{"FULL_FILE"}}},required=new[]{"relative_path","read_mode"},additionalProperties=false})!.AsObject());
    public static ToolSpec[] ToolSpecs=>[
        SourceReadSpec(),
        Spec("fth_route_plan",new {direct=new {type="array",items=new {type="string"}},conditions=new {type="object",additionalProperties=new {type="boolean"}},basis=new {type="string"},cancel_revision=new {type="boolean"},required_sources=new {type="array",items=new {type="string"}},required_issue_scopes=new {type="array",items=new {type="string"}},issue_coverage=new {type="string",@enum=new[]{"narrow","full","uncertain"}}},["direct","conditions","basis"]),
        Spec("fth_list_issue_groups",new {},[]),
        Spec("fth_read_issue_group",new {address=new {type="string"}},["address"]),
        Spec("fth_source_next",new {delivery_id=new {type="string"}},["delivery_id"]),
        Spec("fth_source_ack",new {delivery_id=new {type="string"},terminal_token=new {type="string"}},["delivery_id","terminal_token"]),
        Spec("fth_submit_answer",new {revision=new {type="integer"},answer=new {type="string"}},["revision","answer"])
    ];
    public static object[] Tools=>ToolSpecs.Select(t=>(object)new {type="function",name=t.Name,description=t.Description,inputSchema=t.InputSchema}).ToArray();
    public string? Answer {get;private set;}
    public SemanticRuntime(string root,Conversation c,string binding,string thread,string prompt,string? stateDirectory=null,bool allowCrossTurnReuse=true,TurnControlState? controls=null)
    {
        this.controls=controls;conversation=c;this.prompt=prompt;this.root=root;this.binding=binding;this.thread=thread;this.allowCrossTurnReuse=allowCrossTurnReuse;
        session=c.SemanticId;epoch=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(binding)));turn=controls?.TurnId??Guid.NewGuid().ToString("N");
        store=c.StateStore??=new(root,stateDirectory);catalog=new(root);route=new(catalog,controls);
        var prior=store.Load("session",session);generation=(int?)prior?["generation"]??0;
        // Continuity is deliberately not inferred after a process restart or reconnect, or when provider lacks continuity guarantee.
        bool newGen=!allowCrossTurnReuse || c.Delivery==null || c.DeliveryThread!=thread || c.DeliveryBinding!=binding;
        if(newGen){generation++;c.Delivery=new(root,store,session,epoch,thread,generation);c.DeliveryThread=thread;c.DeliveryBinding=binding;}
        delivery=c.Delivery!;
        store.SaveMany(
            ("session",session,new {root,binding,epoch,thread,generation,status="ACTIVE"},newGen?"SESSION_GENERATION_START":"SESSION_REUSE"),
            ("turn",turn,new {session,epoch,prompt,status="IN_PROGRESS"},"TURN_START"));
    }
    public void Invalidate()
    {
        invalid=true;pendingAnswer=null;pendingRevision=0;
        conversation.Delivery=null;conversation.DeliveryThread=null;conversation.DeliveryBinding=null;conversation.Thread=null;
        store.Save("session",session,new {root,binding,epoch,thread,generation=generation+1,status="NEEDS_REHYDRATION"},"CONTEXT_INVALIDATE");
    }
    public ToolResult DispatchTool(string name,JsonNode args)
    {
        try {
            if(accepted)throw new IOException("Answer đã commit; không sửa route sau nghiệm thu.");
            if(invalid)throw new IOException("Ngữ cảnh đã mất liên tục; mở lượt mới.");
            object result;
            switch(name){
                case "fth_route_plan":
                    pendingAnswer=null;pendingRevision=0;Answer=null;result=route.Declare(args);
                    object routeState=new {session,epoch,prompt,route.Revision,route.Direct,route.Active,route.Required,route.Judgments,route.IssueCoverage,route.IssueScopes,issueFallback,status="ROUTED"};
                    var writes=new List<(string,string,object,string)>{("turn",turn,routeState,route.LastEvent)};
                    foreach(var judgment in route.Judgments)writes.Add(("condition",turn+":"+route.Revision+":"+judgment.Key,new {session,epoch,route.Revision,condition=judgment.Key,value=judgment.Value},"CONDITION_JUDGMENT"));
                    foreach(var required in route.Required)writes.Add(("requirement",turn+":"+route.Revision+":"+required,new {session,epoch,route.Revision,source=required},"DEPENDENCY_REQUIRE"));
                    foreach(var scope in route.IssueScopes)writes.Add(("requirement",turn+":"+route.Revision+":issue:"+scope,new {session,epoch,route.Revision,scope},"ISSUE_SCOPE_REQUIRE"));
                    store.SaveMany(writes.ToArray());break;
                case "fth_list_issue_groups":result=delivery.IssueCatalog();break;
                case "fth_read_issue_group":
                    var address=(string?)args["address"]??throw new IOException("Thiếu address.");
                    if(!route.Declared || route.IssueCoverage!="narrow" || !route.IssueScopes.Contains(address))throw new IOException("Scope chưa khai trong route narrow.");
                    result=delivery.IssueGroup(address,IssueRevisionKey);break;
                case "fth_read_source":
                    var rawPath=(string?)args["relative_path"]??throw new IOException("Thiếu đường dẫn.");
                    var canonicalPath=Path.GetRelativePath(root,Semantic.Source(root,rawPath)).Replace('\\','/');
                    if(controls!=null && canonicalPath.StartsWith("Anti-Drift Source/",StringComparison.OrdinalIgnoreCase) && !Semantic.Controls.Contains(canonicalPath) &&
                        !(controls.Decision?.Expanded??[]).Any(id=>controls.Catalog.Resource(id)==canonicalPath))
                        throw new IOException("Nguồn control chưa được Host kích hoạt.");
                    if(catalog.FindNodeIdByPath(canonicalPath) is string nodeId && (!route.Declared || !(controls!=null && controls.Catalog.Controls.ContainsKey(nodeId)?(controls.Decision?.Expanded??[]).Contains(nodeId):route.Active.Contains(nodeId))))
                        throw new IOException($"Nguồn {canonicalPath} ({nodeId}) thuộc catalog; phải khai báo trong fth_route_plan(direct) trước khi đọc.");
                    if(canonicalPath==IssueSource.PathName && route.IssueCoverage=="narrow")RequireIssueFull("Model yêu cầu FULL_FILE tường minh.");
                    result=delivery.Read(args);break;
                case "fth_source_next":result=delivery.Next(args,IssueRevisionKey);break;
                case "fth_source_ack":result=delivery.Ack(args,IssueRevisionKey);break;
                case "fth_submit_answer":
                    int rev=(int?)args["revision"]??0;
                    Validate(rev);validatedRevision=rev;
                    var answer=(string?)args["answer"];if(string.IsNullOrWhiteSpace(answer))throw new IOException("Answer rỗng.");
                    store.Save("turn",turn,new {session,epoch,prompt,revision=rev,answer,status="PENDING_SUBMISSION"},"SUBMIT_PENDING");
                    pendingAnswer=answer;pendingRevision=rev;
                    result=new {pending=true,revision=rev};break;
                default:throw new IOException("Công cụ không được phép.");
            }
            controlEvents.Add(new {tool=name,args=args.ToJsonString(),success=true,result=JsonSerializer.Serialize(result)});
            PublishControls();
            return new("",true,JsonSerializer.Serialize(result));
        }catch(Exception ex){
            if(name is "fth_list_issue_groups" or "fth_read_issue_group" || name=="fth_submit_answer" && route.IssueCoverage=="narrow")RequireIssueFull(ex.Message);
            controlEvents.Add(new {tool=name,args=args.ToJsonString(),success=false,error=ex.Message});
            PublishControls();
            store.Save("rejection",turn,new {tool=name,error=ex.Message},name=="fth_submit_answer"?"SUBMIT_REJECT":"TOOL_REJECT");
            return new("",false,ex.Message+(issueFallback?" Yêu cầu đọc và ACK 92 FULL_FILE; scoped không đủ căn cứ.":""));
        }
    }
    public object Dispatch(string name,JsonNode args)
    {
        var r=DispatchTool(name,args);
        return new {success=r.Success,contentItems=new[]{new {type="inputText",text=r.Content}}};
    }
    string[] RequiredFullFiles()
    {
        bool bootstrap=route.Direct.Count>0 || route.Active.Count>0 || route.Required.Contains("91_RECONCILIATION_RECORD.md") || (controls?.Decision?.Expanded.Length??0)>0;
        return Semantic.Controls.Take(2).Concat(bootstrap?new[]{Semantic.Controls[2],"00_AETHERFIRE_CONSOLIDATION_INDEX.md"}:Array.Empty<string>()).Concat(route.Required)
            .Concat((bootstrap || route.IssueScopes.Count>0) && (issueFallback || route.IssueCoverage!="narrow")?new[]{IssueSource.PathName}:Array.Empty<string>()).Distinct().Order().ToArray();
    }
    void Validate(int revision)
    {
        if(invalid || !route.Declared || route.Revision!=revision || route.Missing.Length!=0)throw new IOException("Route/revision/judgments chưa hoàn tất.");
        catalog.Validate(root);
        bool needsBootstrap=route.Direct.Count>0 || route.Active.Count>0 || route.Required.Contains("91_RECONCILIATION_RECORD.md") || (controls?.Decision?.Expanded.Length??0)>0;
        foreach(var path in RequiredFullFiles())if(!delivery.Satisfied(path))throw new IOException("Thiếu delivery/ACK: "+path);
        if(needsBootstrap || route.IssueScopes.Count>0) {
            if(issueFallback || route.IssueCoverage!="narrow") {
                if(!delivery.Satisfied(IssueSource.PathName))throw new IOException("Thiếu 92 FULL_FILE ACK.");
                return;
            }
            if(!delivery.IssueSatisfied("","",true))throw new IOException("Thiếu discovery ACK hoặc stale.");
            foreach(var scope in route.IssueScopes)if(!delivery.IssueSatisfied(scope,IssueRevisionKey))throw new IOException("Thiếu/stale scoped ACK: "+scope);
        }
    }
    public string Complete(string currentBinding)
    {
        if(currentBinding!=binding)throw new IOException("Binding đã đổi.");
        if(accepted && Answer!=null){Validate(route.Revision);return Answer;}
        if(pendingAnswer==null)throw new IOException("Chưa submit answer được nghiệm thu.");
        Validate(pendingRevision);validatedRevision=pendingRevision;
        store.SaveMany(
            ("turn",turn,new {session,epoch,prompt,revision=pendingRevision,answer=pendingAnswer,status="ACCEPTED"},"SUBMIT_ACCEPT"),
            ("chat",session,new {id=session,title=conversation.Title,provider=conversation.ProviderId,model=conversation.Model?.Name,log=conversation.Log.Concat(new[]{new Message(Message.Assistant,pendingAnswer)})},"ANSWER_COMMIT"));
        Answer=pendingAnswer;accepted=true;PublishControls();return Answer;
    }
    void PublishControls()
    {
        if(controls==null)return;
        var sources=(controls.Decision?.Expanded??[]).Select(id=>new {id,path=controls.Catalog.Resource(id),delivery=delivery.ControlStatus(controls.Catalog.Resource(id)),ack=delivery.ControlStatus(controls.Catalog.Resource(id))=="ACK"}).ToArray();
        conversation.ControlChanged?.Invoke(controls.Trace(route.Revision,sources));
        var snapshot=controls.Snapshot(route.Revision,delivery.FrozenEvidence(),controlEvents,Answer,new {turn_id=turn,session,accepted,invalid,required_full_files=RequiredFullFiles(),validated_revision=validatedRevision,revision=route.Revision,binding,thread,generation,requirements=route.Required.Order().ToArray(),catalog_basis=catalog.Basis,issue_coverage=route.IssueCoverage,issue_scopes=route.IssueScopes.Order().ToArray(),issue_fallback=issueFallback});
        conversation.Evidence=snapshot;conversation.Verification.SetEvidence(snapshot);
        store.Save("evidence",snapshot.EvidenceSha256,snapshot,"TURN_EVIDENCE_SNAPSHOT");
    }
    public void Dispose()
    {
        PublishControls();
        if(!accepted && controls!=null){controls.Block(new IOException("Lượt chưa nghiệm thu."));PublishControls();}
        if(!accepted){try{store.Save("turn",turn,new {session,epoch,prompt,status="INTERRUPTED"},"TURN_INTERRUPTED");}catch{}}
        if(!allowCrossTurnReuse){conversation.Delivery=null;conversation.DeliveryThread=null;conversation.DeliveryBinding=null;}
        /* Delivery retained only when verified in-process continuity is supported; store lives with conversation. */
    }
}
