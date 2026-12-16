sealed class SemanticRuntime:IDisposable
{
    readonly string root,binding,session,epoch,thread,turn,prompt;
    readonly int generation;
    readonly SemanticStateStore store;
    readonly RoutingCatalog catalog;
    readonly RoutingControl route;
    readonly SemanticDelivery delivery;
    string? pendingAnswer;
    int pendingRevision;
    bool invalid,accepted,issueFallback;
    string IssueRevisionKey=>turn+":"+route.Revision;
    readonly Conversation conversation;
    void RequireIssueFull(string reason)
    {
        issueFallback=true;pendingAnswer=null;pendingRevision=0;Answer=null;
        store.Save("requirement",turn+":"+route.Revision+":92-full-fallback",new {session,epoch,route.Revision,source=IssueSource.PathName,reason},"ISSUE_FULL_FALLBACK");
    }
    public static object Tool(string name,object properties,string[] required)=>new {type="function",name,description="Giao thức FTH; phải hoàn thành trước câu trả lời.",inputSchema=new {type="object",properties,required,additionalProperties=false}};
    public static object[] Tools=>[
        SourceBroker.Tool,
        Tool("fth_route_plan",new {direct=new {type="array",items=new {type="string"}},conditions=new {type="object",additionalProperties=new {type="boolean"}},basis=new {type="string"},cancel_revision=new {type="boolean"},required_sources=new {type="array",items=new {type="string"}},required_issue_scopes=new {type="array",items=new {type="string"}},issue_coverage=new {type="string",@enum=new[]{"narrow","full","uncertain"}}},["direct","conditions","basis"]),
        Tool("fth_list_issue_groups",new {},[]),
        Tool("fth_read_issue_group",new {address=new {type="string"}},["address"]),
        Tool("fth_source_next",new {delivery_id=new {type="string"}},["delivery_id"]),
        Tool("fth_source_ack",new {delivery_id=new {type="string"},terminal_token=new {type="string"}},["delivery_id","terminal_token"]),
        Tool("fth_submit_answer",new {revision=new {type="integer"},answer=new {type="string"}},["revision","answer"])
    ];
    public string? Answer {get;private set;}
    public SemanticRuntime(string root,Conversation c,string binding,string thread,string prompt,string? stateDirectory=null)
    {
        conversation=c;this.prompt=prompt;this.root=root;this.binding=binding;this.thread=thread;session=c.SemanticId;epoch=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(binding)));turn=Guid.NewGuid().ToString("N");
        store=c.StateStore??=new(root,stateDirectory);catalog=new(root);route=new(catalog);
        var prior=store.Load("session",session);generation=(int?)prior?["generation"]??0;
        // Continuity is deliberately not inferred after a process restart or reconnect.
        bool newGen=c.Delivery==null || c.DeliveryThread!=thread || c.DeliveryBinding!=binding;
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
    public object Dispatch(string name,JsonNode args)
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
                    if(catalog.FindNodeIdByPath(canonicalPath) is string nodeId && (!route.Declared || !route.Active.Contains(nodeId)))
                        throw new IOException($"Nguồn {canonicalPath} ({nodeId}) thuộc catalog; phải khai báo trong fth_route_plan(direct) trước khi đọc.");
                    if(canonicalPath==IssueSource.PathName && route.IssueCoverage=="narrow")RequireIssueFull("Model yêu cầu FULL_FILE tường minh.");
                    result=delivery.Read(args);break;
                case "fth_source_next":result=delivery.Next(args,IssueRevisionKey);break;
                case "fth_source_ack":result=delivery.Ack(args,IssueRevisionKey);break;
                case "fth_submit_answer":
                    int rev=(int?)args["revision"]??0;
                    Validate(rev);
                    var answer=(string?)args["answer"];if(string.IsNullOrWhiteSpace(answer))throw new IOException("Answer rỗng.");
                    store.Save("turn",turn,new {session,epoch,prompt,revision=rev,answer,status="PENDING_SUBMISSION"},"SUBMIT_PENDING");
                    pendingAnswer=answer;pendingRevision=rev;
                    result=new {pending=true,revision=rev};break;
                default:throw new IOException("Công cụ không được phép.");
            }
            return new {success=true,contentItems=new[]{new {type="inputText",text=JsonSerializer.Serialize(result)}}};
        }catch(Exception ex){
            if(name is "fth_list_issue_groups" or "fth_read_issue_group" || name=="fth_submit_answer" && route.IssueCoverage=="narrow")RequireIssueFull(ex.Message);
            store.Save("rejection",turn,new {tool=name,error=ex.Message},name=="fth_submit_answer"?"SUBMIT_REJECT":"TOOL_REJECT");return new {success=false,contentItems=new[]{new {type="inputText",text=ex.Message+(issueFallback?" Yêu cầu đọc và ACK 92 FULL_FILE; scoped không đủ căn cứ.":"")}}};}
    }
    void Validate(int revision)
    {
        if(invalid || !route.Declared || route.Revision!=revision || route.Missing.Length!=0)throw new IOException("Route/revision/judgments chưa hoàn tất.");
        catalog.Validate(root);
        bool needsBootstrap=route.Direct.Count>0 || route.Active.Count>0 || route.Required.Contains("91_RECONCILIATION_RECORD.md");
        foreach(var path in Semantic.Controls.Take(2).Concat(needsBootstrap?new[]{Semantic.Controls[2],"00_AETHERFIRE_CONSOLIDATION_INDEX.md"}:Array.Empty<string>()).Concat(route.Required))if(!delivery.Satisfied(path))throw new IOException("Thiếu delivery/ACK: "+path);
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
        Validate(pendingRevision);
        store.SaveMany(
            ("turn",turn,new {session,epoch,prompt,revision=pendingRevision,answer=pendingAnswer,status="ACCEPTED"},"SUBMIT_ACCEPT"),
            ("chat",session,new {id=session,title=conversation.Title,model=conversation.Model?.Name,log=conversation.Log.Concat(new[]{new Message("Codex",pendingAnswer)})},"ANSWER_COMMIT"));
        Answer=pendingAnswer;accepted=true;return Answer;
    }
    public void Dispose(){if(!accepted){try{store.Save("turn",turn,new {session,epoch,prompt,status="INTERRUPTED"},"TURN_INTERRUPTED");}catch{}}/* Delivery retained for verified in-process continuity; store lives with it. */}
}
