static class AntiDriftChecks
{
    sealed class Fake(string raw):IFthProvider
    {
        public string Id=>"fixture";public string DisplayName=>Id;public bool Alive=>true;
        public ProviderCapabilities Capabilities=>new(true,true,true,true,false,true,false,false);
        public int Calls;
        public Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct=default)=>throw new NotSupportedException();
        public Task<string> CreateSessionAsync(ProviderSessionRequest r,CancellationToken ct=default) {
            if(r.Tools.Count!=0 || r.Edit)throw new Exception("Classifier session isolation");return Task.FromResult("isolated");
        }
        public Task CloseSessionAsync(string id,CancellationToken ct=default)=>Task.CompletedTask;
        public Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest r,CancellationToken ct=default) {
            Calls++;if(r.Tools.Count!=0 || r.History.Count!=0 || r.MaxOutputTokens!=2048 || r.OutputSchema==null)throw new Exception("Classifier bounds");
            return Task.FromResult(new ProviderTurnResult(raw,r.Model));
        }
        public void Dispose(){}
    }
    public static int Run()
    {
        var log=new StringBuilder();
        void Check(bool yes,string label){if(!yes)throw new Exception(label);log.AppendLine(label+" PASS");}
        void Reject(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception(label);}
        try {
            var catalog=new AntiDriftCatalog();
            string Raw(string[] ids,string? condition=null,string value="no")=>JsonSerializer.Serialize(new {selected_ids=ids,conditional_flags=catalog.Conditions.ToDictionary(k=>k,k=>k==condition?value:"no"),short_reason="fixture"});
            var model=new ProviderModel("fixture",[],"");
            using var fake=new Fake(Raw([]));
            var off=new TurnControlState(new(false,FthOperation.Discussion,[]),fake.Id,model.Name,"","input");
            TurnControlState.Classify(fake,model,"","unused","input",off,default).GetAwaiter().GetResult();
            Check(fake.Calls==0 && off.Status=="UNCONTROLLED" && off.Classifier=="NOT RUN","OFF skips classifier / uncontrolled");
            var on=new TurnControlState(new(true,FthOperation.Discussion,["UNDIE"]),fake.Id,model.Name,"","input");
            TurnControlState.Classify(fake,model,"","unused","input",on,default).GetAwaiter().GetResult();
            Check(fake.Calls==1 && on.Classifier=="ACCEPTED" && on.Decision!.Expanded.Contains("MCA"),"ON / pinned union / hard expansion / isolated request");
            Reject(()=>catalog.Validate(Raw(["UNKNOWN"]),[]),"invalid ID blocked");
            var missing=JsonNode.Parse(Raw([]))!;missing["conditional_flags"]!.AsObject().Remove(catalog.Conditions[0]);
            Reject(()=>catalog.Validate(missing.ToJsonString(),[]),"missing condition blocked");
            Reject(()=>catalog.Validate(Raw([],catalog.Conditions[0],"false"),[]),"malformed condition blocked");
            Reject(()=>catalog.Validate(Raw([]),["UNKNOWN"]),"unknown pin blocked");
            foreach(var value in new[]{"yes","uncertain"}) {
                var result=catalog.Validate(Raw(["UNDIE"],"institutional_interface_material",value),[]);
                Check(result.Expanded.Contains("WIL"),value+" conditional expansion");
                Check(value!="uncertain" || result.Uncertainty.Length>0,"uncertainty retained "+value);
            }
            Check(!catalog.Validate(Raw(["UNDIE"]),[]).Expanded.Contains("WIL"),"no excludes conditional dependency");
            var trace=JsonSerializer.SerializeToNode(on.Trace(7,Array.Empty<object>()))!;
            Check((string?)trace["Classifier"]==on.Classifier && (int?)trace["Revision"]==7,"trace reads Host state");
            var one=TurnEvidenceSnapshot.Create(new {b=2,a=1});var two=TurnEvidenceSnapshot.Create(new {a=1,b=2});
            Check(one.EvidenceSha256==two.EvidenceSha256,"snapshot stable property order");
            Check(one.EvidenceSha256!=TurnEvidenceSnapshot.Create(new {a=2,b=2}).EvidenceSha256,"snapshot material change");
            var actualSnapshot=on.Snapshot(1,Array.Empty<object>(),Array.Empty<object>(),null);
            Check(actualSnapshot.EvidenceSha256==on.Snapshot(1,Array.Empty<object>(),Array.Empty<object>(),null).EvidenceSha256,"actual turn snapshot stable");
            Check(actualSnapshot.EvidenceSha256!=on.Snapshot(1,Array.Empty<object>(),new[]{"rejection"},null).EvidenceSha256,"actual turn rejection changes identity");
            foreach(var op in Enum.GetValues<FthOperation>().Where(o=>o!=FthOperation.Discussion))Check(new ControlOptions(false,op,[]).Controlled,"operation forces gate "+op);
            var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),@"CI Versioning Audit & Changelog\Project Feather Core");
            var route=new RoutingControl(new RoutingCatalog(root),on);
            JsonNode Plan(string[] ids,bool cancel=false)=>JsonSerializer.SerializeToNode(new {direct=ids,conditions=new {},basis="fixture",cancel_revision=cancel})!;
            route.Declare(Plan([]));Check(route.Active.Count==0 && on.Decision!.Expanded.All(id=>route.Required.Contains(catalog.Resource(id))),"route preserves Host control union");
            Reject(()=>route.Declare(Plan(["TW"])),"primary cannot add control");
            route.Declare(Plan([],true));Check(route.Required.Contains(catalog.Resource("UNDIE")),"primary cancellation cannot remove pinned control");
            var dir=Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","m2-"+Guid.NewGuid().ToString("N"));
            var conversation=new Conversation("M2",model);
            var binding=Semantic.Binding(root,"fixture",model.Name,"");
            using(var runtime=new SemanticRuntime(root,conversation,binding,"thread","input",dir,true,on)) {
                Check(runtime.DispatchTool("fth_route_plan",Plan([])).Success,"runtime accepts source-only plan");
                Check(!runtime.DispatchTool("fth_submit_answer",JsonSerializer.SerializeToNode(new {revision=1,answer="premature"})!).Success,"controls require real delivery ACK");
                foreach(var id in on.Decision!.Expanded) {
                    var chunk=JsonNode.Parse(runtime.DispatchTool("fth_read_source",JsonSerializer.SerializeToNode(new {relative_path=catalog.Resource(id),read_mode="FULL_FILE"})!).Content)!;
                    while((bool?)chunk["is_last"]!=true)chunk=JsonNode.Parse(runtime.DispatchTool("fth_source_next",new JsonObject {["delivery_id"]=(string)chunk["delivery_id"]!}).Content)!;
                    Check(runtime.DispatchTool("fth_source_ack",new JsonObject {["delivery_id"]=(string)chunk["delivery_id"]!,["terminal_token"]=(string)chunk["terminal_token"]!}).Success,"control ACK "+id);
                }
            }
            var saved=conversation.StateStore!.All("evidence");
            Check(saved.Length>0,"immutable evidence persisted");
            Check(saved.Select(n=>JsonNode.Parse((string)n["Json"]!)!).Any(n=>n["delivery_evidence"] is JsonArray a && a.Any(d=>(bool?)d?["Ack"]==true && !string.IsNullOrEmpty((string?)d?["content"]))),"snapshot embeds ACK and actual body independent of mutable path");
            conversation.StateStore.Dispose();
            // Qualification contract fixtures: canned output tests mechanics, NOT live accuracy.
            var cases=new[]{("incidental mention","Một ca sĩ Undie được nhắc thoáng qua.",Raw([])),("material applicability","Salon Undie tự cấp quyền bắt giữ người rời hội.",Raw(["UNDIE"],"institutional_interface_material","yes")),("mixed-domain","Hợp đồng Undie tác động đến luật lệ hội.",Raw(["UNDIE"],"economic_mechanism_material","yes")),("uncertain","Quyền can thiệp của salon chưa rõ.",Raw(["UNDIE"],"institutional_interface_material","uncertain")),("negative/exclusion","Chỉ sửa dấu câu văn bản được cung cấp.",Raw([]))};
            foreach(var (name,input,raw) in cases){using var provider=new Fake(raw);var state=new TurnControlState(new(true,FthOperation.Discussion,[]),provider.Id,model.Name,"",input);TurnControlState.Classify(provider,model,"",root,input,state,default).GetAwaiter().GetResult();Check(state.Classifier=="ACCEPTED","qualification contract (canned): "+name);}
            log.AppendLine("Live semantic accuracy: NOT VERIFIED");return 0;
        }catch(Exception ex){log.AppendLine(ex.ToString());return 1;}
        finally {File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","m2-test.log"),log.ToString());}
    }
}
