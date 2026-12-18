sealed class CutoverFixtureProvider : IFthProvider
{
    public string Id=>"fixture";public string DisplayName=>Id;public bool Alive=>true;
    public ProviderCapabilities Capabilities=>new(true,true,true,true,false,true,false,false);
    public string[] Selected=[];public bool Current;public string[] Modules=[];public string[] Sources=[];public string Coverage="full";public string[] Scopes=[];public string History="none";public string[] Gaps=[];
    public bool Reenter,ProbeRetired,ProbeEarlySubmit,AlwaysReenter;public Exception? PrimaryFailure;public Action? PlanningHook;public int PrimaryCalls,ClassifierCalls,PlannerCalls;public string Output="fixture answer";
    public readonly List<ProviderTurnRequest> Requests=[];
    public Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct=default)=>Task.FromResult<IReadOnlyList<ProviderModel>>([new("fixture",[],"")]);
    public Task<string> CreateSessionAsync(ProviderSessionRequest r,CancellationToken ct=default)=>Task.FromResult(Guid.NewGuid().ToString("N"));
    public Task CloseSessionAsync(string id,CancellationToken ct=default)=>Task.CompletedTask;
    public async Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest r,CancellationToken ct=default)
    {
        Requests.Add(r);
        if(r.OutputSchema?["properties"]?["selected_ids"]!=null){ClassifierCalls++;return new(JsonSerializer.Serialize(new {selected_ids=Selected,conditional_flags=new AntiDriftCatalog().Conditions.ToDictionary(k=>k,k=>"no"),short_reason="fixture"}),r.Model);}
        if(r.OutputSchema?["properties"]?["modules"]!=null){PlannerCalls++;PlanningHook?.Invoke();return new(JsonSerializer.Serialize(new {modules=Modules,sources=Sources,current_required=Current,issue_coverage=Coverage,issue_scopes=Scopes,history_need=History,gaps=Gaps}),r.Model);}
        if(r.OutputSchema?["properties"]?["findings"]!=null)return new("{\"status\":\"PASS\",\"findings\":[]}",r.Model);
        PrimaryCalls++;r.OnTextDelta?.Invoke("unaccepted dependent prose");if(PrimaryFailure!=null)throw PrimaryFailure;var p=JsonNode.Parse(r.Prompt)!;
        async Task<ToolResult> Call(string tool,object args)=>await r.OnToolCall!(new("fixture",tool,JsonSerializer.SerializeToNode(args)!),ct);
        if(ProbeRetired && (await Call("fth_route_plan",new {direct=new[]{"TW"},conditions=new {},basis="try"})).Success)throw new Exception("Self routing unexpectedly allowed");
        if(ProbeEarlySubmit && (await Call("fth_submit_answer",new {revision=(int)p["revision"]!,answer="early"})).Success)throw new Exception("Early submit unexpectedly allowed");
        if(!(await Call("fth_package_ack",new {package_id=(string)p["package_id"]!,revision=(int)p["revision"]!,terminal_token=(string)p["terminal_token"]!})).Success)throw new Exception("Package ACK failed");
        if(AlwaysReenter || Reenter && PrimaryCalls==1){await Call("fth_information_need",new {need="Cần owner module bổ sung trước kết luận."});if((await Call("fth_submit_answer",new {revision=(int)p["revision"]!,answer="must not publish"})).Success)throw new Exception("Publish during reentry");return new("unaccepted partial prose",r.Model);}
        if(!(await Call("fth_submit_answer",new {revision=(int)p["revision"]!,answer=Output})).Success)throw new Exception("Submit failed");
        return new(Output,r.Model);
    }
    public void Dispose(){}
}
static class M3Checks
{
    public static string Fixture(string directory)
    {
        var root=Directory.CreateDirectory(Path.Combine(directory,"runtime")).FullName;
        var real=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),@"CI Versioning Audit & Changelog\Project Feather Core");
        foreach(var path in new RoutingCatalog(real).Nodes.Values.Select(n=>n.Path).Concat(new[]{"00_AETHERFIRE_CONSOLIDATION_INDEX.md",IssueSource.PathName,"91_RECONCILIATION_RECORD.md","90_DESIGN_HISTORY_AND_RECONSIDERATIONS.md","93_SUPERSEDED_IDEAS.md"})) {
            var target=Path.Combine(root,path);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(Semantic.Source(real,path),target);
        }
        return root;
    }
    public static int Run()
    {
        var log=new StringBuilder();try{RunAsync(log).GetAwaiter().GetResult();return 0;}catch(Exception ex){log.AppendLine(ex.ToString());return 1;}
        finally{File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","m3-test.log"),log.ToString());}
    }
    public static async Task RunAsync(StringBuilder log)
    {
        void Check(bool b,string label){if(!b)throw new Exception(label);log.AppendLine(label+" PASS");}
        void Reject(Action f,string label){try{f();}catch{Check(true,label);return;}throw new Exception(label);}
        async Task RejectAsync(Func<Task> f,string label){try{await f();}catch{Check(true,label);return;}throw new Exception(label);}
        var directory=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","m3-"+Guid.NewGuid().ToString("N"))).FullName;
        var root=Fixture(directory);var model=new ProviderModel("fixture",[],"");
        foreach(var retired in Semantic.RetiredRuntimeFiles)Check(!File.Exists(Path.Combine(root,retired)),"retired dependency physically unavailable: "+retired);
        Check(!File.Exists(Path.Combine(root,"AGENTS.md")),"primary does not need old entry file");
        using var provider=new CutoverFixtureProvider{Current=true,Modules=["AFM-003"],Selected=["UNDIE"],ProbeRetired=true,ProbeEarlySubmit=true};
        var c=new Conversation("cutover",model,providerId:provider.Id);
        var result=await Semantic.RunTurnAsync(provider,root,model,"","Kiểm tra giao diện Undie hiện hành.",false,c,stateDirectory:Path.Combine(directory,"controlled"),controlOptions:new(false,FthOperation.VerifiedCurrentLore,[]));
        Check(result==provider.Output && provider.ClassifierCalls==1 && provider.PlannerCalls==1,"controlled flow forced ON / separate classifier+planner / no old files");
        Check(provider.Requests.Where(r=>r.Tools.Count>0).All(r=>!Semantic.RetiredRuntimeFiles.Any(p=>r.Instructions.Contains(Path.GetFileName(p),StringComparison.Ordinal))),"primary instructions have no legacy CI/Router/Pipeline runtime input");
        Check(c.Verification.Deterministic?.Status=="PASS","M2.5 verifier accepts M3 controlled evidence");
        Check(provider.Requests.Where(r=>r.Tools.Count>0).All(r=>r.Tools.All(t=>t.Name is "fth_package_ack" or "fth_information_need" or "fth_submit_answer")),"one public tool path: no self route or source protocol");
        Check((string?)JsonNode.Parse(c.Evidence!.Json)?["host_execution"]?["outcome"]=="COMPLETE","Host outcome COMPLETE");
        c.StateStore?.Dispose();
        using var civil=new CutoverFixtureProvider{Current=true,Modules=["AFM-002"],Sources=["91_RECONCILIATION_RECORD.md"],Selected=["MCA","WIL"]};
        var civilChat=new Conversation("Civil source needs",model,providerId:civil.Id);
        Check(await Semantic.RunTurnAsync(civil,root,model,"","Civil hiện hành có cưỡng chế mặc định không?",false,civilChat,stateDirectory:Path.Combine(directory,"civil-source-needs"),controlOptions:new(true,FthOperation.VerifiedCurrentLore,[]))==civil.Output,"selected unread Civil and reconciliation sources load before primary instead of blocking as gaps");
        var civilEvidence=JsonNode.Parse(civilChat.Evidence!.Json)!;
        var civilPackage=JsonNode.Parse(civil.Requests.Single(r=>r.Tools.Count>0).Prompt)!;
        Check(new[]{"11_STATUS_CIVIL_LABOR_CURRENT.md","91_RECONCILIATION_RECORD.md"}.All(path=>civilPackage["sources"]!.AsArray().Any(s=>(string?)s?["source_id"]==path)) &&
            (bool?)civilEvidence["host_execution"]?["package_ack"]==true && civilChat.Verification.Deterministic?.Status=="PASS","Civil source-needs healthy case has actual package, ACK and verified COMPLETE");civilChat.StateStore?.Dispose();
        var reconciliationPath=Semantic.Source(root,"91_RECONCILIATION_RECORD.md");var reconciliationBytes=File.ReadAllBytes(reconciliationPath);
        try {
            File.Delete(reconciliationPath);
            var missingReconciliation=new Conversation("missing reconciliation",model,providerId:civil.Id);int primaryBefore=civil.PrimaryCalls;
            try {
                await RejectAsync(()=>Semantic.RunTurnAsync(civil,root,model,"","Civil current query",false,missingReconciliation,stateDirectory:Path.Combine(directory,"civil-missing-source"),controlOptions:new(true,FthOperation.VerifiedCurrentLore,[])),"selected source with no planner gap still blocks when Host cannot load it");
                Check(civil.PrimaryCalls==primaryBefore && (string?)JsonNode.Parse(missingReconciliation.Evidence!.Json)?["host_execution"]?["outcome"]=="BLOCKED","missing required reconciliation cannot reach primary or COMPLETE");
            }finally{missingReconciliation.StateStore?.Dispose();}
        }finally{File.WriteAllBytes(reconciliationPath,reconciliationBytes);}
        using var inputOnly=new CutoverFixtureProvider();var simple=new Conversation("input only",model,providerId:inputOnly.Id);
        Check(await Semantic.RunTurnAsync(inputOnly,root,model,"","Đổi cách diễn đạt câu được cung cấp.",false,simple,stateDirectory:Path.Combine(directory,"simple"))==inputOnly.Output,"input-only healthy case not overblocked");
        Check(inputOnly.ClassifierCalls==0 && simple.Verification.Deterministic?.Status=="PASS","OFF remains uncontrolled, planner still bounded");simple.StateStore?.Dispose();
        using var seed=new CutoverFixtureProvider();var seedChat=new Conversation("seed",model,providerId:seed.Id);
        Check(await Semantic.RunTurnAsync(seed,root,model,"","Rút hạt nhân từ input đã cung cấp đủ.",false,seedChat,stateDirectory:Path.Combine(directory,"seed"),controlOptions:new(false,FthOperation.SeedExtraction,[]))==seed.Output && seedChat.Verification.Deterministic?.Status=="PASS","self-sufficient seed uses operation payload without compulsory stages or lore loading");
        Check(seed.Requests.Any(r=>r.Tools.Count>0 && r.Instructions.Contains("Seed != implementation")),"authoring semantic behavior supplied for requested operation");seedChat.StateStore?.Dispose();
        using var currentSeed=new CutoverFixtureProvider{Current=true,Modules=["AFM-003"]};var currentSeedChat=new Conversation("current seed",model,providerId:currentSeed.Id);
        await RejectAsync(()=>Semantic.RunTurnAsync(currentSeed,root,model,"","Rút core từ current source.",false,currentSeedChat,stateDirectory:Path.Combine(directory,"current-seed"),controlOptions:new(false,FthOperation.SeedExtraction,[])),"current-dependent transformation cannot bypass controlled source transition");currentSeedChat.StateStore?.Dispose();
        var nodeOwner=Semantic.Source(root,"01_WORLD_INSTITUTIONS_GEOPOLITICS_CURRENT.md");var nodeOther=Semantic.Source(root,"11_STATUS_CIVIL_LABOR_CURRENT.md");
        var nodeBytes=File.ReadAllBytes(nodeOwner);var nodeOtherBytes=File.ReadAllBytes(nodeOther);
        File.WriteAllText(nodeOwner,File.ReadAllText(nodeOwner).Replace("> Domain / Scope:","> NODE_REQUIRES: AFM-002#fixture-node\n> Domain / Scope:"));
        File.WriteAllText(nodeOther,File.ReadAllText(nodeOther).Replace("> Domain / Scope:","> NODE_REQUIRES: AFM-001#fixture-node\n> Domain / Scope:"));
        var typed=new RoutingCatalog(root);
        Check(!typed.Nodes["AFM-001"].Requires.Contains("AFM-002") && typed.NodeDependencies["AFM-001"].Contains("AFM-002#fixture-node"),"node and module edges retain separate typed semantics");
        Check(typed.Expand(["AFM-001"]).Order().SequenceEqual(new[]{"AFM-001","AFM-002"}),"unreviewed/cyclic node closure falls back to full owner files without inventing hard module edges");
        File.WriteAllBytes(nodeOwner,nodeBytes);File.WriteAllBytes(nodeOther,nodeOtherBytes);
        using var reentry=new CutoverFixtureProvider{Current=true,Modules=["AFM-001"],Selected=["MCA"],Reenter=true};var rc=new Conversation("reentry",model,providerId:reentry.Id);
        var published=new List<string>();
        Check(await Semantic.RunTurnAsync(reentry,root,model,"","Kiểm tra owner rồi bổ sung khi cần.",false,rc,stateDirectory:Path.Combine(directory,"reentry"),stream:published.Add,controlOptions:new(true,FthOperation.Discussion,[]))==reentry.Output,"information need resumes through Host");
        Check(reentry.PrimaryCalls==2 && reentry.PlannerCalls==2 && reentry.ClassifierCalls==2 && (int?)JsonNode.Parse(rc.Evidence!.Json)?["control_revision"]==2,"reentry creates revision and reruns planner/classifier");
        Check(published.SequenceEqual(new[]{reentry.Output}),"unaccepted prose is buffered; only completed revision is published");
        Check(rc.Verification.Deterministic?.Status=="PASS","new revision full-file/ACK proof accepted");rc.StateStore?.Dispose();
        using var repeatedNeed=new CutoverFixtureProvider{AlwaysReenter=true};var repeatedChat=new Conversation("bounded reentry",model,providerId:repeatedNeed.Id);
        await RejectAsync(()=>Semantic.RunTurnAsync(repeatedNeed,root,model,"","fixture",false,repeatedChat,stateDirectory:Path.Combine(directory,"bounded-reentry")),"reentry is bounded, never publishes a dependent conclusion");
        Check(repeatedNeed.PrimaryCalls==3 && (string?)JsonNode.Parse(repeatedChat.Evidence!.Json)?["host_execution"]?["outcome"]=="BLOCKED","revision exhaustion has actual BLOCKED evidence");repeatedChat.StateStore?.Dispose();
        using var interrupted=new CutoverFixtureProvider{PrimaryFailure=new OperationCanceledException("fixture cancellation")};var ic=new Conversation("interrupt",model,providerId:interrupted.Id);
        await RejectAsync(()=>Semantic.RunTurnAsync(interrupted,root,model,"","fixture input",false,ic,stateDirectory:Path.Combine(directory,"interrupt")),"interrupted primary never completes");
        Check((string?)JsonNode.Parse(ic.Evidence!.Json)?["host_execution"]?["outcome"]=="INTERRUPTED","INTERRUPTED has actual Host evidence");ic.StateStore?.Dispose();
        var mismatchControl=new TurnControlState(new(true,FthOperation.Discussion,[]),provider.Id,model.Name,"","fixture");
        await TurnControlState.Classify(provider,model,"",root,"fixture",mismatchControl,default);
        var mismatchSession=new Conversation("mismatch",model,providerId:provider.Id);
        using(var mismatch=new SemanticRuntime(root,mismatchSession,Semantic.Binding(root,provider.Id,model.Name,""),"payload-thread","fixture",Path.Combine(directory,"mismatch"),mismatchControl)) {
            mismatch.BeginPlanning(new(FthOperation.Discussion,"fixture",true,false,false));
            var planRaw=JsonSerializer.Serialize(new {modules=Array.Empty<string>(),sources=Array.Empty<string>(),current_required=false,issue_coverage="full",issue_scopes=Array.Empty<string>(),history_need="none",gaps=Array.Empty<string>()});
            var plan=SourcePlanner.Validate(planRaw,new(root),new(FthOperation.Discussion,"fixture",true,false,false));
            var package=JsonNode.Parse(mismatch.Prepare(plan,planRaw))!;
            Check(mismatch.DispatchTool("fth_package_ack",new JsonObject {["package_id"]=(string)package["package_id"]!,["revision"]=1,["terminal_token"]=(string)package["terminal_token"]!}).Success,"mismatch fixture ACK before package changes");
            mismatchControl.Catalog.Controls["MCA"]["payload_sha256"]="wrong";
            Check(!mismatch.DispatchTool("fth_submit_answer",new JsonObject {["revision"]=1,["answer"]="must block"}).Success && mismatch.Outcome==TurnOutcome.BLOCKED,"catalog/payload mismatch blocks submit and outcome");
        }
        mismatchSession.StateStore?.Dispose();
        var issuePath=Semantic.Source(root,IssueSource.PathName);var issueBytes=File.ReadAllBytes(issuePath);
        using var stalePlanning=new CutoverFixtureProvider{Current=true,Modules=["AFM-003"],PlanningHook=()=>File.AppendAllText(issuePath,"\n")};var sp=new Conversation("stale planning",model,providerId:stalePlanning.Id);
        await RejectAsync(()=>Semantic.RunTurnAsync(stalePlanning,root,model,"","Current query",false,sp,stateDirectory:Path.Combine(directory,"stale-planning")),"discovery changed after planner call blocks before primary");
        Check(stalePlanning.PrimaryCalls==0 && (string?)JsonNode.Parse(sp.Evidence!.Json)?["host_execution"]?["outcome"]=="BLOCKED","stale plan cannot create COMPLETE package");sp.StateStore?.Dispose();File.WriteAllBytes(issuePath,issueBytes);
        using var history=new CutoverFixtureProvider{Current=true,History="design"};var hc=new Conversation("history",model,providerId:history.Id);
        await RejectAsync(()=>Semantic.RunTurnAsync(history,root,model,"","History request is not authorization.",false,hc,stateDirectory:Path.Combine(directory,"history")),"history without user permission rejected");hc.StateStore?.Dispose();
        var canon=new Conversation("canon",model,providerId:provider.Id);
        await RejectAsync(()=>Semantic.RunTurnAsync(provider,root,model,"","Canon request",false,canon,stateDirectory:Path.Combine(directory,"canon"),controlOptions:new(true,FthOperation.CanonMutation,[])),"canon operation without user authorization rejected");
        Check((string?)JsonNode.Parse(canon.Evidence!.Json)?["host_execution"]?["outcome"]=="BLOCKED","admission denial has new immutable BLOCKED evidence");canon.StateStore?.Dispose();
        using var gaps=new CutoverFixtureProvider{Current=true,Gaps=["Thiếu owner quyết định."]};var gc=new Conversation("gap",model,providerId:gaps.Id);
        await RejectAsync(()=>Semantic.RunTurnAsync(gaps,root,model,"","Current query",false,gc,stateDirectory:Path.Combine(directory,"gaps")),"decisive gap blocks complete");
        Check(gaps.PrimaryCalls==0 && (string?)JsonNode.Parse(gc.Evidence!.Json)?["host_execution"]?["outcome"]=="BLOCKED","BLOCKED has actual gap evidence, no dependent output");gc.StateStore?.Dispose();
        using var allowedHistory=new CutoverFixtureProvider{Current=true,History="design"};var ah=new Conversation("authorized history",model,providerId:allowedHistory.Id);
        Check(await Semantic.RunTurnAsync(allowedHistory,root,model,"","So sánh lịch sử trong scope được cấp.",false,ah,stateDirectory:Path.Combine(directory,"allowed-history"),controlOptions:new(false,FthOperation.Discussion,[],true))==allowedHistory.Output,"authorized bounded history is not overblocked");
        Check(allowedHistory.Requests.Any(r=>r.Tools.Count>0 && r.Prompt.Contains("HISTORICAL_PROVENANCE_ONLY")),"history content stays explicitly non-current");ah.StateStore?.Dispose();
        var target=Path.Combine(root,"11_AUTH_CURRENT.md");File.WriteAllText(target,"abc");
        var workspace=new Workspace(root,Workspace.Git(root,"rev-parse","--show-toplevel"));var basis=Basis.Read(workspace,target);var review=new Review();
        Reject(()=>review.AcceptCanon("canon"),"review cannot canonize without explicit user grant");review.AcceptCanon("canon",true);
        var request=review.Apply(basis,basis.Text,0,3);review.Preview(request,JsonSerializer.Serialize(new {target=request.Name,basis=basis.Hash,replacement="xyz"}),basis.Text);
        Reject(()=>review.AcceptEdit(basis,basis.Text),"authoring apply without user write authorization rejected");
        Check(File.ReadAllText(target)=="abc","denied apply leaves source unchanged");review.AcceptEdit(basis,basis.Text,true);Check(File.ReadAllText(target)=="xyz","explicit user approved scoped apply healthy case");
        await CutoverHttpChecks.Run(root,Path.Combine(directory,"http-cutover"),log);
        var module=Semantic.Source(root,"13_UNDIE_SYSTEM_CURRENT.md");File.Delete(module);
        using var missing=new CutoverFixtureProvider{Current=true,Modules=["AFM-003"]};var mc=new Conversation("missing",model,providerId:missing.Id);
        await RejectAsync(()=>Semantic.RunTurnAsync(missing,root,model,"","Current query",false,mc,stateDirectory:Path.Combine(directory,"missing")),"missing required source cannot COMPLETE");mc.StateStore?.Dispose();
        using var independent=new CutoverFixtureProvider();var independentChat=new Conversation("unrelated missing source",model,providerId:independent.Id);
        Check(await Semantic.RunTurnAsync(independent,root,model,"","Chỉ biến đổi input tự đủ.",false,independentChat,stateDirectory:Path.Combine(directory,"independent"))==independent.Output,"unrelated missing lore does not overblock independent input-only task");independentChat.StateStore?.Dispose();
        foreach(var path in new[]{"../outside.md","Source_Archive/old.md","a/sOuRcE_aRcHiVe/old.md","Anti-Drift Source/../Project Feather Core CI/FTH_CI_version_v3.5.md"}.Concat(Semantic.RetiredRuntimeFiles))Reject(()=>Semantic.Source(root,path),"path/archive/retirement admission "+path);
        var migrated=JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures","SemanticMigration.json")))!.AsArray();var catalog=new AntiDriftCatalog();
        foreach(var item in migrated) {
            var id=(string)item!["id"]!;var old=(string)item["legacy_text"]!;Check(AntiDriftCatalog.Digest(old)==(string?)item["legacy_sha256"],"migration baseline hash "+id);
            var legacy=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),@"CI Versioning Audit & Changelog\Project Feather Core",(string)item["legacy_path"]!);
            if(File.Exists(legacy))Check(File.ReadAllText(legacy).ReplaceLineEndings("\n")==old,"migration fixture matches owning legacy body "+id);
            var lines=old.Split('\n');var mapping=item["mapping"]!.AsArray();
            Check(mapping.Count==old.TrimEnd('\n').Split('\n').Length,"every legacy line classified "+id);
            foreach(var row in mapping.Where(r=>(string?)r?["action"]=="retained"))Check((string?)row!["output"]==lines[(int)row["line"]!-1],"retained line exact "+id+":"+(int)row["line"]!);
            var payload=string.Join("\n",mapping.Where(r=>(string?)r?["action"]=="retained" || (string?)r?["output"]!="").Select(r=>(string)r!["output"]!))+"\n";
            Check(payload==catalog.Payload(id) && AntiDriftCatalog.Digest(payload)==(string?)item["payload_sha256"],"payload reconstructs from reviewed legacy mapping "+id);
            Check(!payload.Contains("Source Router") && !payload.Contains("FULL_FILE") && !payload.Contains("PROMPT_"),"payload has no retired runtime protocol "+id);
        }
        log.AppendLine("Live semantic equivalence / provider acceptance: NOT VERIFIED; deterministic migration coverage only.");
    }
}
