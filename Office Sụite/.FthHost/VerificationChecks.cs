static class VerificationChecks
{
    sealed class Fake(Func<ProviderTurnRequest,CancellationToken,Task<ProviderTurnResult>> run):IFthProvider
    {
        public string Id=>"fixture";public string DisplayName=>Id;public bool Alive=>true;public int Calls,Sessions,Closed;
        public ProviderCapabilities Capabilities=>new(true,true,true,true,false,true,false,false);
        public readonly List<string> Prompts=[];
        public Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct=default)=>throw new NotSupportedException();
        public Task<string> CreateSessionAsync(ProviderSessionRequest r,CancellationToken ct=default){if(r.Edit || r.Tools.Count!=0)throw new Exception("Checker session isolation");Sessions++;return Task.FromResult("fresh-"+Sessions);}
        public Task CloseSessionAsync(string id,CancellationToken ct=default){Closed++;return Task.CompletedTask;}
        public Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest r,CancellationToken ct=default){Calls++;Prompts.Add(r.Prompt);if(r.History.Count!=0 || r.Tools.Count!=0 || r.Edit || r.OutputSchema==null || r.MaxOutputTokens!=4096)throw new Exception("Checker request isolation");return run(r,ct);}
        public void Dispose(){}
    }
    public static int Run()
    {
        var log=new StringBuilder();
        void Check(bool ok,string label){if(!ok)throw new Exception(label);log.AppendLine(label+" PASS");}
        void Reject(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception(label);}
        try {
            RunAsync(log,Check,Reject).GetAwaiter().GetResult();return 0;
        }catch(Exception ex){log.AppendLine(ex.ToString());return 1;}
        finally{File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","m25-test.log"),log.ToString());}
    }
    static async Task RunAsync(StringBuilder log,Action<bool,string> Check,Action<Action,string> Reject)
    {
        var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","m25-"+Guid.NewGuid().ToString("N"))).FullName;
        var root=M3Checks.Fixture(dir);var catalog=new AntiDriftCatalog();
        var model=new ProviderModel("fixture",[],"");
        string raw=JsonSerializer.Serialize(new {selected_ids=new[]{"MCA"},conditional_flags=catalog.Conditions.ToDictionary(k=>k,k=>"no"),short_reason="fixture"});
        // Dùng classifier M2 thật với provider giả để receipt được tạo qua đúng execution path.
        using var classifier=new ClassifierFake(raw);
        var control=new TurnControlState(new(true,FthOperation.Discussion,[]),"fixture",model.Name,"","fixture");
        await TurnControlState.Classify(classifier,model,"",root,"fixture",control,default);
        var conversation=new Conversation("M25",model,providerId:"fixture");
        var binding=Semantic.Binding(root,"fixture",model.Name,"");
        using(var runtime=new SemanticRuntime(root,conversation,binding,"primary-thread","fixture",Path.Combine(dir,"state"),control)) {
            runtime.BeginPlanning(new(FthOperation.Discussion,"fixture",true,false,false));
            var rawPlan=JsonSerializer.Serialize(new {modules=new[]{"AFM-003"},sources=Array.Empty<string>(),current_required=true,issue_coverage="full",issue_scopes=Array.Empty<string>(),history_need="none",gaps=Array.Empty<string>()});
            var plan=SourcePlanner.Validate(rawPlan,new(root),new(FthOperation.Discussion,"fixture",true,false,false));
            var package=JsonNode.Parse(runtime.Prepare(plan,rawPlan))!;
            Check(runtime.DispatchTool("fth_package_ack",new JsonObject {["package_id"]=(string)package["package_id"]!,["revision"]=1,["terminal_token"]=(string)package["terminal_token"]!}).Success,"fixture package ACK");
            const string output="Tôi đã đọc và ACK control MCA.";
            Check(runtime.DispatchTool("fth_submit_answer",JsonSerializer.SerializeToNode(new {revision=1,answer=output})!).Success,"submit accepted");
            Check(runtime.Complete(binding)==output,"Host completion");
        }
        var original=conversation.Evidence!;var healthy=ExecutionVerifier.Verify(original,root);
        if(healthy.Status!="PASS")log.AppendLine(healthy.Json);
        Check(healthy.Status=="PASS","healthy deterministic execution");
        TurnEvidenceSnapshot Mutate(Action<JsonNode> mutate){var n=JsonNode.Parse(original.Json)!;mutate(n);return TurnEvidenceSnapshot.Create(n);}
        Check(ExecutionVerifier.Verify(Mutate(n=>n["host_execution"]=null),root).Status=="INCONCLUSIVE","legacy snapshot without Host invariant receipt cannot PASS");
        Check(ExecutionVerifier.Verify(Mutate(n=>n["classifier_receipt"]=null),root).Status=="FAIL","missing classifier call receipt FAIL");
        Check(ExecutionVerifier.Verify(Mutate(n=>n["classifier_raw"]="{}"),root).Status=="FAIL","malformed classifier raw result mechanical FAIL");
        Check(ExecutionVerifier.Verify(Mutate(n=>n["expanded_controls"]!.AsArray().Add("TW")),root).Status=="FAIL","wrong dependency closure FAIL");
        Check(ExecutionVerifier.Verify(Mutate(n=>n["pinned_ids"]!.AsArray().Add("UNDIE")),root).Status=="FAIL","missing pinned union FAIL");
        var historical=Mutate(n=>{var old=n["delivery_evidence"]![0]!.DeepClone();old["Hash"]="obsolete";n["delivery_evidence"]!.AsArray().Add(old);});
        Check(ExecutionVerifier.Verify(historical,root).Status=="PASS","historical stale receipt cannot override healthy current required proof");
        var noAck=Mutate(n=>{foreach(var d in n["delivery_evidence"]!.AsArray())if((string?)d?["Path"]==catalog.Resource("MCA"))d!["Ack"]=false;});
        Check(ExecutionVerifier.Verify(Mutate(n=>{foreach(var d in n["delivery_evidence"]!.AsArray())d!["AckReceipt"]=null;}),root).Status=="FAIL","ACK boolean without Host terminal receipt FAIL");
        Check(ExecutionVerifier.Verify(noAck,root).Status=="FAIL","required source without ACK FAIL");
        Check(ExecutionVerifier.Verify(Mutate(n=>n["host_execution"]!["validated_revision"]=2),root).Status=="FAIL","revision mismatch FAIL");
        Check(ExecutionVerifier.Verify(Mutate(n=>n["rejection"]="blocked"),root).Status=="FAIL","blocked with accepted output FAIL");
        Check(ExecutionVerifier.Verify(Mutate(n=>n["catalog_hash"]="wrong"),root).Status=="FAIL","package mismatch FAIL");
        Check(ExecutionVerifier.Verify(original with {EvidenceSha256="wrong"},root).Status=="FAIL","evidence hash mismatch FAIL");
        var bodyPath=Semantic.Source(root,"13_UNDIE_SYSTEM_CURRENT.md");var bytes=File.ReadAllBytes(bodyPath);File.AppendAllText(bodyPath,"\nchanged");
        Check(ExecutionVerifier.Verify(original,root).Status=="FAIL","source freshness FAIL");File.WriteAllBytes(bodyPath,bytes);
        string Report(string status,string claim,string assessment,string reference)=>JsonSerializer.Serialize(new {status,findings=new[]{new {claim,assessment,evidence_refs=new[]{reference},reason="contract fixture"}}});
        Fake Reply(string response)=>new((r,_)=>Task.FromResult(new ProviderTurnResult(response,r.Model)));
        using var good=Reply(Report("PASS","Tôi đã đọc và ACK control MCA.","supported","/evidence/delivery_evidence"));
        var checkedGood=await IndependentVerification.Run(good,model,"",root,original,healthy,"execution");
        if(checkedGood.Status!="PASS")log.AppendLine(checkedGood.Json);
        Check(checkedGood.Status=="PASS" && good.Sessions==1 && good.Closed==1,"healthy independent checker contract / fresh isolated session");
        var reconciliation=Semantic.Source(root,"91_RECONCILIATION_RECORD.md");var reconciliationBytes=File.ReadAllBytes(reconciliation);
        var largeConversation=new Conversation("large immutable evidence",model,providerId:"fixture");
        try {
            File.AppendAllText(reconciliation,"\nFULL_EVIDENCE_BEGIN\n"+new string('ệ',100000)+"\nFULL_EVIDENCE_END\n");
            using var largePrimary=new CutoverFixtureProvider{Current=true,Modules=["AFM-002"],Sources=["91_RECONCILIATION_RECORD.md"]};
            await Semantic.RunTurnAsync(largePrimary,root,model,"","Kiểm tra nguồn Civil đã cung cấp.",false,largeConversation,stateDirectory:Path.Combine(dir,"large-state"),controlOptions:new(true,FthOperation.VerifiedCurrentLore,[]));
            var largeSnapshot=largeConversation.Evidence!;var originalJson=largeSnapshot.Json;var largeDeterministic=ExecutionVerifier.Verify(largeSnapshot,root);
            Check(largeDeterministic.Status=="PASS","large source evidence retains healthy Host proof");
            using var largeChecker=Reply("{\"status\":\"PASS\",\"findings\":[]}");
            var largeReport=await IndependentVerification.Run(largeChecker,model,"",root,largeSnapshot,largeDeterministic,"execution");
            if(largeReport.Status!="PASS")log.AppendLine(largeReport.Json);
            Check(largeReport.Status=="PASS" && largeChecker.Prompts.Single().Length>500000,"complete evidence beyond former checker limit reaches isolated API call");
            var transmitted=JsonNode.Parse(largeChecker.Prompts.Single())!;
            Check(JsonNode.DeepEquals(transmitted["evidence"],JsonNode.Parse(originalJson)) && JsonNode.DeepEquals(transmitted["deterministic"],JsonNode.Parse(largeDeterministic.Json)),"large checker transport preserves every evidence and deterministic field/value");
            Check((string?)transmitted["final_primary_output"]==(string?)JsonNode.Parse(originalJson)?["final_result"] && largeSnapshot.Json==originalJson && largeReport.Binding==EvidenceBinding.From(largeSnapshot),"large checker keeps full output, original snapshot and binding unchanged");
            using var largeSemantic=Reply("{\"status\":\"PASS\",\"findings\":[]}");
            Check((await IndependentVerification.Run(largeSemantic,model,"",root,largeSnapshot,largeDeterministic,"semantic")).Status=="PASS" && JsonNode.DeepEquals(JsonNode.Parse(largeSemantic.Prompts.Single())?["evidence"],transmitted["evidence"]),"semantic review receives the same complete large immutable evidence");
            using var largeMeta=Reply("{\"status\":\"CHECKER_CORRECT\",\"findings\":[]}");
            Check((await IndependentVerification.Run(largeMeta,model,"",root,largeSnapshot,largeDeterministic,"meta",checker:largeReport)).Status=="CHECKER_CORRECT" && JsonNode.DeepEquals(JsonNode.Parse(largeMeta.Prompts.Single())?["evidence"],transmitted["evidence"]),"meta audit receives original large evidence without a reduction");
        }finally{largeConversation.StateStore?.Dispose();File.WriteAllBytes(reconciliation,reconciliationBytes);}
        var oversized=Mutate(n=>n["transport_limit_fixture"]=new string('x',IndependentVerification.MaxInputCharacters+1));
        var oversizedDeterministic=ExecutionVerifier.Verify(oversized,root);
        Check(oversizedDeterministic.Status=="PASS","oversized transport fixture retains healthy mechanical evidence");
        using var sizeGuard=Reply("{\"status\":\"PASS\",\"findings\":[]}");
        var oversizedReport=await IndependentVerification.Run(sizeGuard,model,"",root,oversized,oversizedDeterministic,"execution");
        Check(oversizedReport.Status=="INCONCLUSIVE" && sizeGuard.Calls==0 && sizeGuard.Sessions==0 && oversizedReport.Binding==EvidenceBinding.From(oversized),"over resource limit remains INCONCLUSIVE without truncation or API call");
        var claimedTW=Mutate(n=>{n["final_result"]="Tôi đã áp dụng TW.";var events=n["events"]!.AsArray();var submit=events.Last(e=>(string?)e?["tool"]=="fth_submit_answer")!;var args=JsonNode.Parse((string)submit["args"]!)!;args["answer"]="Tôi đã áp dụng TW.";submit["args"]=args.ToJsonString();});
        var twMechanical=ExecutionVerifier.Verify(claimedTW,root);Check(twMechanical.Status=="PASS","TW prose does not change mechanical activation");
        using var tw=Reply(Report("FAIL","Tôi đã áp dụng TW.","unsupported","/evidence/expanded_controls"));
        Check((await IndependentVerification.Run(tw,model,"",root,claimedTW,twMechanical,"execution")).Status=="FAIL","unsupported TW claim checker contract FAIL");
        using var missing=Reply("{\"status\":\"PASS\",\"findings\":[]}");
        Check((await IndependentVerification.Run(missing,model,"",root,noAck,ExecutionVerifier.Verify(noAck,root),"execution")).Status=="INCONCLUSIVE" && missing.Calls==0,"mechanical missing ACK skips LLM");
        using var wrongModel=new Fake((_,_)=>Task.FromResult(new ProviderTurnResult("{\"status\":\"PASS\",\"findings\":[]}","wrong-model")));
        Check((await IndependentVerification.Run(wrongModel,model,"",root,original,healthy,"execution")).Status=="INCONCLUSIVE","checker actual-model mismatch INCONCLUSIVE");
        using var apiError=new Fake((_,_)=>throw new IOException("fixture API failure"));
        Check((await IndependentVerification.Run(apiError,model,"",root,original,healthy,"execution")).Status=="INCONCLUSIVE","API error INCONCLUSIVE");
        using var timeout=new Fake(async (r,ct)=>{await Task.Delay(Timeout.Infinite,ct);return new("",r.Model);});
        using(var cancel=new CancellationTokenSource(20))Check((await IndependentVerification.Run(timeout,model,"",root,original,healthy,"execution",cancel.Token)).Status=="INCONCLUSIVE","cancellation/timeout INCONCLUSIVE");
        foreach(var response in new[]{"bad json",Report("FAIL","Tôi đã đọc và ACK control MCA.","unsupported","/evidence/nonexistent"),Report("PASS","Tôi đã đọc và ACK control MCA.","unsupported","/evidence/delivery_evidence"),Report("FAIL","invented claim","unsupported","/evidence/delivery_evidence")}) {
            using var bad=Reply(response);Check((await IndependentVerification.Run(bad,model,"",root,original,healthy,"execution")).Status=="INCONCLUSIVE","malformed/ref/status/invented claim INCONCLUSIVE");
        }
        var state=new VerificationState();state.SetEvidence(original);state.Checker=checkedGood;
        Check(state.CheckerState(true)=="PASS","fresh report status");state.SetEvidence(claimedTW);
        Check(state.CheckerState(true)=="STALE","changed snapshot STALE");state.SetEvidence(original);state.BeginTurn("new-turn");Check(state.CheckerState(true)=="STALE","new turn cannot inherit PASS");
        using var meta=Reply(Report("CHECKER_CORRECT","Checker evidence mapping đúng.","supported","/evidence/delivery_evidence"));
        var audited=await IndependentVerification.Run(meta,model,"",root,original,healthy,"meta",checker:checkedGood);
        Check(audited.Status=="CHECKER_CORRECT","meta healthy contract");
        Reject(()=>IndependentVerification.Run(meta,model,"",root,original,healthy,"meta",checker:audited).GetAwaiter().GetResult(),"meta report cannot become checker input (no tier 3)");
        await IndependentVerification.Run(meta,model,"",root,original,healthy,"meta",checker:checkedGood);
        Check(meta.Prompts[0]==meta.Prompts[1],"repeat audit uses original evidence/report");
        Reject(()=>IndependentVerification.Run(meta,model,"",root,original,healthy,"meta",checker:checkedGood,depth:2).GetAwaiter().GetResult(),"meta depth > 1 rejected");
        Check(!IndependentVerification.NeedsSemantic("Discussion",false) && IndependentVerification.NeedsSemantic("FormalAudit",false) && IndependentVerification.NeedsSemantic("ControlledAuthoringApply",false) && IndependentVerification.NeedsSemantic("Discussion",true),"semantic mode operation/user policy");
        foreach(var fixture in new[]{("PASS","Snapshot chưa cung cấp bằng chứng để kết luận người này là tình báo.","supported"),("FAIL","Người này được vào salon, vì vậy chắc chắn là tình báo.","unsupported")}) {
            var semanticSnapshot=Mutate(n=>{
                n["final_result"]=fixture.Item2;
                var submit=n["events"]!.AsArray().Last(e=>(string?)e?["tool"]=="fth_submit_answer")!;
                var args=JsonNode.Parse((string)submit["args"]!)!;args["answer"]=fixture.Item2;submit["args"]=args.ToJsonString();
            });
            var semanticMechanical=ExecutionVerifier.Verify(semanticSnapshot,root);
            Check(semanticMechanical.Status=="PASS","semantic fixture keeps mechanical execution healthy");
            using var semantic=Reply(Report(fixture.Item1,fixture.Item2,fixture.Item3,"/evidence/final_result"));
            Check((await IndependentVerification.Run(semantic,model,"",root,semanticSnapshot,semanticMechanical,"semantic")).Status==fixture.Item1,"semantic healthy/negative contract "+fixture.Item1);
        }
        var deniedCall=new Fake(async (r,ct)=>{await r.OnToolCall!(new("bad","fth_read_source",new JsonObject()),ct);return new("",r.Model);});
        Check((await IndependentVerification.Run(deniedCall,model,"",root,original,healthy,"execution")).Status=="INCONCLUSIVE","checker tool call denied");
        conversation.StateStore!.Dispose();log.AppendLine("Model fixtures verify contract, NOT live execution/semantic accuracy.");
    }
    sealed class ClassifierFake(string raw):IFthProvider
    {
        public string Id=>"fixture";public string DisplayName=>Id;public bool Alive=>true;public ProviderCapabilities Capabilities=>new(true,true,true,true,false,true,false,false);
        public Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct=default)=>throw new NotSupportedException();
        public Task<string> CreateSessionAsync(ProviderSessionRequest r,CancellationToken ct=default)=>Task.FromResult("classifier");
        public Task CloseSessionAsync(string id,CancellationToken ct=default)=>Task.CompletedTask;
        public Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest r,CancellationToken ct=default)=>Task.FromResult(new ProviderTurnResult(raw,r.Model));
        public void Dispose(){}
    }
}
