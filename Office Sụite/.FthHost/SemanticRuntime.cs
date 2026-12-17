enum TurnStage { ADMISSION, CLASSIFYING, PLANNING, LOADING, PACKAGE_PENDING, EXECUTING, REENTRY, SUBMITTED, COMPLETE, BLOCKED, INTERRUPTED }
enum TurnOutcome { COMPLETE, PARTIAL, BLOCKED, INTERRUPTED }
sealed class SemanticRuntime:IDisposable
{
    readonly string root,binding,session,epoch,thread,turn,prompt;
    int generation;
    readonly SemanticStateStore store;
    readonly RoutingCatalog catalog;
    readonly RoutingControl route;
    SemanticDelivery delivery;
    readonly Conversation conversation;
    readonly IReadOnlyList<ProviderMessage> reference;
    readonly TurnControlState controls;
    readonly List<object> events=[];
    readonly List<(string Id,string Token)> packageReceipts=[];
    string? packageId,packageToken,pendingAnswer;
    string? plannerRaw,preparedPackage,plannerIssueHash,plannerObservedIssueHash;
    readonly string modelInstructions;
    int validatedRevision;
    bool accepted,invalid,packageAck,issueFallback;
    OperationState? operation;
    public TurnStage Stage {get;private set;}=TurnStage.ADMISSION;
    public TurnOutcome Outcome {get;private set;}=TurnOutcome.PARTIAL;
    public string? InformationNeed {get;private set;}
    public string? Answer {get;private set;}
    public int Revision=>route.Revision;
    string RevisionKey=>turn+":"+Revision;
    static ToolSpec Spec(string name,object properties,string[] required)=>new(name,"Host control-plane contract.",JsonSerializer.SerializeToNode(new {type="object",properties,required,additionalProperties=false})!.AsObject());
    public static ToolSpec[] ToolSpecs=>[
        Spec("fth_package_ack",new {package_id=new {type="string"},revision=new {type="integer"},terminal_token=new {type="string"}},["package_id","revision","terminal_token"]),
        Spec("fth_information_need",new {need=new {type="string"}},["need"]),
        Spec("fth_submit_answer",new {revision=new {type="integer"},answer=new {type="string"}},["revision","answer"])
    ];
    public static object[] Tools=>ToolSpecs.Select(t=>(object)new {type="function",name=t.Name,description=t.Description,inputSchema=t.InputSchema}).ToArray();
    public SemanticRuntime(string root,Conversation c,string binding,string thread,string prompt,string? stateDirectory=null,TurnControlState? controls=null,IReadOnlyList<ProviderMessage>? reference=null,string? modelInstructions=null)
    {
        this.modelInstructions=modelInstructions??Semantic.Instructions(root);this.reference=reference??[];this.root=root;conversation=c;this.binding=binding;this.thread=thread;this.prompt=prompt;
        this.controls=controls??new(new(false,FthOperation.Discussion,[]),c.ProviderId??"fixture",c.Model?.Name??"fixture","",prompt);
        turn=this.controls.TurnId;session=c.SemanticId;epoch=AntiDriftCatalog.Digest(binding);
        store=c.StateStore??=new(root,stateDirectory);catalog=new(root);route=new(catalog,this.controls);
        generation=((int?)store.Load("session",session)?["generation"]??0)+1;
        delivery=new(root,store,session,epoch,thread,generation);
        store.Save("turn",turn,new {session,status="IN_PROGRESS",revision=Revision},"TURN_START");
        store.Save("session",session,new {root,binding,thread,generation,status="ACTIVE"},"SESSION_GENERATION_START");Publish();
    }
    public void BeginPlanning(OperationState state)
    {
        if(Stage is not (TurnStage.ADMISSION or TurnStage.REENTRY))throw new IOException("Sai stage admission/planning.");
        state.Admit();operation=state;
        if(state.GateRequired && !controls.Enabled)throw new IOException("Controlled operation cần gate ON.");
        Stage=TurnStage.CLASSIFYING;
        if(controls.Enabled && (controls.Classifier!="ACCEPTED" || controls.ClassifierReceipt==null))throw new IOException("Classifier chưa hoàn tất.");
        Stage=TurnStage.PLANNING;Publish();
    }
    public string Prepare(SourcePlan plan,string raw,string? expectedIssueHash=null,bool discoveryObserved=true)
    {
        if(Stage!=TurnStage.PLANNING || operation==null)throw new IOException("Source planning chưa được admission.");
        // Revalidate ở ranh giới Host, không tin object do caller dựng.
        plan=SourcePlanner.Validate(raw,catalog,operation);plannerRaw=raw;
        if(operation.RequiresControlled(plan.CurrentRequired) && !controls.Enabled){Block("Biến đổi phụ thuộc current lore cần gate ON và classifier.");throw new IOException("Controlled source transition required.");}
        if(plan.Gaps.Length>0){Block("Decisive source gap: "+string.Join("; ",plan.Gaps));throw new IOException("Source package bị chặn bởi decisive gap.");}
        plannerIssueHash=plan.CurrentRequired?expectedIssueHash:null;
        if(plan.CurrentRequired){catalog.Validate(root);if(plannerIssueHash!=null){plannerObservedIssueHash=RuntimeResource.Hash(root,IssueSource.PathName);if(plannerObservedIssueHash!=plannerIssueHash){Block("Issue discovery đã đổi sau planning.");throw new IOException("Stale source-planning discovery.");}}}
        bool discoveryFallback=plan.CurrentRequired && plan.IssueCoverage=="narrow" && !discoveryObserved;
        route.Apply(discoveryFallback?plan with {IssueCoverage="full"}:plan,packageId!=null);InformationNeed=null;pendingAnswer=null;packageAck=false;issueFallback=discoveryFallback;packageReceipts.Clear();
        generation++;delivery=new(root,store,session,epoch,thread,generation);Stage=TurnStage.LOADING;
        var resources=new List<object>();
        void Collect(object first) {
            var chunks=new List<JsonNode>();var chunk=JsonSerializer.SerializeToNode(first)!;
            if((bool?)chunk["reused"]==true)throw new IOException("Package revision mới không được bỏ delivery proof.");
            while(true){chunks.Add(chunk.DeepClone());if((bool?)chunk["is_last"]==true)break;chunk=JsonSerializer.SerializeToNode(delivery.Next(new JsonObject {["delivery_id"]=(string)chunk["delivery_id"]!},RevisionKey))!;}
            packageReceipts.Add(((string)chunk["delivery_id"]!,(string)chunk["terminal_token"]!));
            var sourceId=(string)chunk["source_id"]!;var truthStatus=sourceId.StartsWith("@control/",StringComparison.Ordinal)?"SEMANTIC_POLICY_NOT_CANON":sourceId is "90_DESIGN_HISTORY_AND_RECONSIDERATIONS.md" or "93_SUPERSEDED_IDEAS.md"?"HISTORICAL_PROVENANCE_ONLY":"CURRENT_SOURCE_CONTENT_NOT_AUTOMATIC_CANON";
            resources.Add(new {source_id=sourceId,truth_status=truthStatus,chunks});
        }
        try {
            foreach(var path in route.Required.Order())Collect(delivery.Read(new JsonObject {["relative_path"]=path,["read_mode"]="FULL_FILE"}));
            if(plan.CurrentRequired && route.IssueCoverage=="narrow") {
                try {
                    var source=new IssueSource(root);
                    foreach(var scope in route.IssueScopes)_=source.Closure(scope);
                    Collect(delivery.IssueCatalog());
                    // Discovery acknowledgement ở package terminal; group loading không tự nhận discovery đã đọc.
                    foreach(var scope in route.IssueScopes)Collect(delivery.PreparedIssueGroup(scope,RevisionKey));
                }catch(IOException) {
                    issueFallback=true;route.Required.Add(IssueSource.PathName);Collect(delivery.Read(new JsonObject {["relative_path"]=IssueSource.PathName,["read_mode"]="FULL_FILE"}));
                }
            }
            packageId=Guid.NewGuid().ToString("N");packageToken=Guid.NewGuid().ToString("N");Stage=TurnStage.PACKAGE_PENDING;
            var package=JsonSerializer.Serialize(new {user_request=prompt,conversation_reference=reference,conversation_reference_status="NOT_CANON_EVIDENCE",operation,revision=Revision,truth_state=new {anti_drift=controls.Enabled?"ON":"OFF",classifier=controls.Classifier,verification_scope=controls.Enabled?"CONTROLLED_PACKAGE":"UNCONTROLLED",source_status="CURRENT_PACKAGE_NOT_CANON_AUTHORITY",unknown="PRESERVED",canon_authority="USER_ONLY",history_scope=plan.HistoryNeed},active_controls=controls.Decision?.Expanded??[],sources=resources,package_id=packageId,terminal_token=packageToken});
            if(package.Length>2000000)throw new IOException("Source package vượt giới hạn; không cắt nội dung.");
            preparedPackage=PreparedPackageEvidence.Encode(package);
            events.Add(new {tool="HOST_PACKAGE_PREPARE",revision=Revision,package_id=packageId,package_hash=AntiDriftCatalog.Digest(package),planner_raw=raw});Publish();return package;
        }catch(Exception ex){Block(ex.Message);throw;}
    }
    public ToolResult DispatchTool(string name,JsonNode args)
    {
        try {
            if(accepted || invalid || Stage is TurnStage.BLOCKED or TurnStage.INTERRUPTED)throw new IOException("Lượt đã đóng hoặc bị chặn.");
            object result;
            switch(name) {
                case "fth_package_ack":
                    if((string?)args["package_id"]!=packageId || (int?)args["revision"]!=Revision || (string?)args["terminal_token"]!=packageToken)throw new IOException("Package ACK sai terminal/revision/stage.");
                    if(packageAck && Stage is TurnStage.EXECUTING or TurnStage.SUBMITTED){Validate(Revision);result=new {acked=true,reused=true,revision=Revision};break;}
                    if(Stage!=TurnStage.PACKAGE_PENDING)throw new IOException("Package ACK sai stage.");
                    try {foreach(var receipt in packageReceipts)delivery.Ack(new JsonObject {["delivery_id"]=receipt.Id,["terminal_token"]=receipt.Token},RevisionKey);}
                    catch(Exception ex){Block(ex.Message);throw;}
                    packageAck=true;Stage=TurnStage.EXECUTING;result=new {acked=true,revision=Revision};break;
                case "fth_information_need":
                    if(Stage!=TurnStage.EXECUTING)throw new IOException("InformationNeed cần package hiện hành đã ACK.");
                    var need=(string?)args["need"];if(string.IsNullOrWhiteSpace(need) || need.Length>4000)throw new IOException("InformationNeed không hợp lệ.");
                    InformationNeed=need;pendingAnswer=null;packageAck=false;Stage=TurnStage.REENTRY;Outcome=TurnOutcome.PARTIAL;
                    result=new {reentry_pending=true,publish_dependent_conclusion=false,revision=Revision};break;
                case "fth_submit_answer":
                    int revision=(int?)args["revision"]??0;Validate(revision);
                    var answer=(string?)args["answer"];if(string.IsNullOrWhiteSpace(answer))throw new IOException("Answer rỗng.");
                    store.Save("turn",turn,new {session,status="PENDING_SUBMISSION",stage="SUBMITTED",revision,pending_answer_hash=AntiDriftCatalog.Digest(answer)},"SUBMIT_PENDING");
                    pendingAnswer=answer;validatedRevision=revision;Stage=TurnStage.SUBMITTED;result=new {pending=true,revision};break;
                default:throw new IOException("Công cụ đã retire hoặc không được phép: "+name);
            }
            events.Add(new {tool=name,args=args.ToJsonString(),success=true,result=JsonSerializer.Serialize(result)});Publish();return new("",true,JsonSerializer.Serialize(result));
        }catch(Exception ex){events.Add(new {tool=name,args=args.ToJsonString(),success=false,error=ex.Message});Publish();return new("",false,ex.Message);}
    }
    public object Dispatch(string name,JsonNode args){var r=DispatchTool(name,args);return new {success=r.Success,contentItems=new[]{new {type="inputText",text=r.Content}}};}
    void Validate(int revision)
    {
        if(invalid || !route.Declared || revision!=Revision || !packageAck || Stage is not (TurnStage.EXECUTING or TurnStage.SUBMITTED or TurnStage.COMPLETE))throw new IOException("Submit/Complete stage, package ACK hoặc revision chưa hợp lệ.");
        try {
        operation!.Admit();if(operation.RequiresControlled(route.SourcePlan!.CurrentRequired) && (!controls.Enabled || controls.Classifier!="ACCEPTED"))throw new IOException("Controlled gate chưa hoàn tất.");
        if(route.SourcePlan!.CurrentRequired){catalog.Validate(root);if(plannerIssueHash!=null && RuntimeResource.Hash(root,IssueSource.PathName)!=plannerIssueHash)throw new IOException("Planner discovery generation đã stale.");}foreach(var id in controls.Decision?.Expanded??[])_=controls.Catalog.Payload(id);
        foreach(var path in route.Required)if(!delivery.Satisfied(path))throw new IOException("Thiếu FULL_FILE/ACK/freshness: "+path);
        if(route.SourcePlan!.CurrentRequired && route.IssueCoverage=="narrow" && !issueFallback) {
            if(!delivery.IssueSatisfied("","",true))throw new IOException("Thiếu discovery ACK.");
            foreach(var scope in route.IssueScopes)if(!delivery.IssueSatisfied(scope,RevisionKey))throw new IOException("Thiếu issue closure ACK/revision.");
        }
        }catch(Exception ex){Block(ex.Message);throw;}
    }
    public string Complete(string currentBinding)
    {
        if(currentBinding!=binding || pendingAnswer==null)throw new IOException("Chưa có output hợp lệ hoặc binding đã đổi.");
        if(accepted && Answer!=null){Validate(Revision);return Answer;}
        Validate(Revision);validatedRevision=Revision;var answer=pendingAnswer;
        store.SaveMany(("turn",turn,new {session,status="ACCEPTED",outcome="COMPLETE",answer,revision=Revision},"SUBMIT_ACCEPT"),("chat",session,new {id=session,title=conversation.Title,provider=conversation.ProviderId,model=conversation.Model?.Name,log=conversation.Log.Concat(new[]{new Message(Message.Assistant,answer)})},"ANSWER_COMMIT"));
        Answer=answer;accepted=true;Stage=TurnStage.COMPLETE;Outcome=TurnOutcome.COMPLETE;Publish();return Answer;
    }
    public void Block(string reason){controls.Block(new IOException(reason));Stage=TurnStage.BLOCKED;Outcome=TurnOutcome.BLOCKED;pendingAnswer=null;store.Save("turn",turn,new {session,status="BLOCKED",reason,revision=Revision},"TURN_BLOCKED");Publish();}
    public void Interrupt(string reason){controls.Block(new IOException(reason));Stage=TurnStage.INTERRUPTED;Outcome=TurnOutcome.INTERRUPTED;pendingAnswer=null;store.Save("turn",turn,new {session,status="INTERRUPTED",reason,revision=Revision},"TURN_INTERRUPTED");Publish();}
    public void Invalidate(){invalid=true;conversation.Thread=null;store.Save("session",session,new {status="NEEDS_REHYDRATION",generation=generation+1},"CONTEXT_INVALIDATE");Block("Ngữ cảnh không còn liên tục.");}
    void Publish()
    {
        var snapshot=controls.Snapshot(Revision,delivery.FrozenEvidence(),events,Answer,new {turn_id=turn,session,accepted,invalid,required_full_files=route.Required.Order().ToArray(),validated_revision=validatedRevision,revision=Revision,binding,thread,generation,requirements=route.Required.Order().ToArray(),catalog_basis=catalog.Basis,module_projection=catalog.Nodes.Values.Select(n=>new {n.Id,n.Path,n.Domain,available=!catalog.Unavailable.ContainsKey(n.Id)}).ToArray(),module_projection_role="OBSERVED_NAVIGATION_NOT_CANON_AUTHORITY",issue_coverage=route.IssueCoverage,issue_scopes=route.IssueScopes.Order().ToArray(),issue_fallback=issueFallback,stage=Stage.ToString(),outcome=Outcome.ToString(),operation,planner_raw=plannerRaw,planner_issue_hash=plannerIssueHash,planner_observed_issue_hash=plannerObservedIssueHash,prepared_package_gzip_base64=preparedPackage,model_instructions=modelInstructions,module_dependencies=catalog.Nodes.Values.ToDictionary(n=>n.Id,n=>n.Requires),node_dependency_fallbacks=catalog.NodeDependencies,package_id=packageId,package_ack=packageAck});
        conversation.Evidence=snapshot;conversation.Verification.SetEvidence(snapshot);store.Save("evidence",snapshot.EvidenceSha256,snapshot,"TURN_EVIDENCE_SNAPSHOT");
        var trace=JsonSerializer.SerializeToNode(controls.Trace(Revision,(controls.Decision?.Expanded??[]).Select(id=>new {id,path=controls.Catalog.Resource(id),delivery=delivery.ControlStatus(controls.Catalog.Resource(id)),ack=delivery.ControlStatus(controls.Catalog.Resource(id))=="ACK"}).ToArray()))!.AsObject();
        trace["Stage"]=Stage.ToString();trace["Outcome"]=Outcome.ToString();trace["Operation"]=operation?.Kind;trace["Scope"]=operation?.Scope;
        trace["Authorization"]=JsonSerializer.SerializeToNode(new {canon=operation?.CanonAuthorized??false,history=operation?.HistoryAuthorized??false,model_write=false});
        conversation.ControlChanged?.Invoke(trace);

    }
    public void Dispose()
    {
        if(!accepted && Stage is not (TurnStage.BLOCKED or TurnStage.INTERRUPTED))Interrupt("Lượt chưa Complete.");
        conversation.Delivery=null;conversation.DeliveryThread=null;conversation.DeliveryBinding=null;
    }
}
