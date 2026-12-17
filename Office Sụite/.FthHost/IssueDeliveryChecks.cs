static class IssueDeliveryChecks
{
    public static void Run(string sourceRoot,string temporary,StringBuilder log)
    {
        void Check(bool value,string label){if(!value)throw new Exception("Issue scope: "+label);log.AppendLine("Issue scope "+label+" PASS");}
        void Reject(Action action,string label){try{action();}catch(IOException){log.AppendLine("Issue scope "+label+" PASS");return;}throw new Exception("Expected rejection: "+label);}
        JsonNode Node(object value)=>JsonSerializer.SerializeToNode(value)!;
        var root=Directory.CreateDirectory(Path.Combine(temporary,"issue-scopes")).FullName;
        var files=new RoutingCatalog(sourceRoot).Nodes.Values.Select(n=>n.Path).Concat(Semantic.Controls).Concat(new[]{"00_AETHERFIRE_CONSOLIDATION_INDEX.md",IssueSource.PathName}).Distinct();
        foreach(var path in files){var target=Path.Combine(root,path);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(Semantic.Source(sourceRoot,path),target);}
        var path92=Semantic.Source(root,IssueSource.PathName);var original=File.ReadAllBytes(path92);
        var source=new IssueSource(root);
        Check(source.Blocks.Count==39,"all Step 1 boundaries");
        var baseline=Encoding.UTF8.GetString(original).Split('\n').Where(l=>!l.StartsWith("<!-- FTH92 ")).ToArray();
        string BaselineRanges(params (int Start,int End)[] ranges)=>string.Concat(ranges.SelectMany(r=>baseline.Skip(r.Start-1).Take(r.End-r.Start+1)).Select(l=>l+"\n"));
        string WithoutFrames(string content)=>string.Concat(content.Split('\n').Where(l=>!l.StartsWith("<!-- context ")).SkipLast(1).Select(l=>l+"\n"));
        Check(WithoutFrames(source.Closure("group:civil-baseline").Content)==BaselineRanges((1,6),(58,75),(150,210),(438,441)),"Civil closure exact baseline bytes/order");
        Check(WithoutFrames(source.Closure("group:aviation-rf-airspace").Content)==BaselineRanges((1,6),(58,75),(98,118),(131,141),(438,441)),"explicit dependency exact baseline bytes/order");
        var global=new[]{"document:92","constraint:processing","constraint:old-canon-quarantine","constraint:coverage"};
        foreach(var address in new[]{"group:user-resolution","group:civil-baseline","group:matriarch-saints-fresh","index:ml-post-creed","group:mc2-academy","group:rumor-ml-clash2"}) {
            var closure=source.Closure(address);
            Check(global.All(closure.Addresses.Contains) && closure.Addresses.Contains(address),address+" inherited closure");
            Check(source.Blocks[address].Own.All(closure.Content.Contains),address+" full source text");
        }
        var aviation=source.Closure("group:aviation-rf-airspace");
        Check(aviation.Addresses.Contains("group:rf-academy-mc4-cross-world"),"source explicit dependency");
        Check(source.Closure("group:user-resolution").Addresses.Length==5,"no semantic/domain expansion");
        for(int i=1;i<=10;i++) {
            var a=$"group:mc2-pathway-{i:000}";
            Check(source.Blocks[a].Parent=="group:mc2-pathway","existing MC2 mapping "+i);
            Reject(()=>source.Closure(a),"MC2 ancestor ambiguity -> FULL_FILE "+i);
        }
        Reject(()=>source.Closure("group:metafiction-narrators"),"metafiction preserved fallback");
        Reject(()=>source.Closure("group:missing"),"unknown address fallback");
        using var store=new SemanticStateStore(root,Path.Combine(temporary,"issue-evidence"));
        var delivery=new SemanticDelivery(root,store,"session","binding","thread",1);
        (int Chars,int Bytes,int Chunks,int Calls,int Serialized) AckAll(object first)
        {
            var a=Node(first);int chars=0,bytes=0,chunks=0,serialized=0;
            while(true){var content=(string)a["content"]!;chars+=content.Length;bytes+=Encoding.UTF8.GetByteCount(content);chunks++;serialized+=JsonSerializer.Serialize(a).Length;
                if((bool)a["is_last"]!)break;
                a=Node(delivery.Next(Node(new {delivery_id=(string)a["delivery_id"]!})));
            }
            var ack=delivery.Ack(Node(new {delivery_id=(string)a["delivery_id"]!,terminal_token=(string)a["terminal_token"]!}));serialized+=JsonSerializer.Serialize(ack).Length;
            return(chars,bytes,chunks,chunks+1,serialized);
        }
        var discovery=AckAll(delivery.IssueCatalog());
        var scoped=AckAll(delivery.IssueGroup("group:user-resolution","rev1"));
        Check(delivery.IssueSatisfied("group:user-resolution","rev1"),"matching scoped ACK");
        Check(!delivery.Satisfied(IssueSource.PathName),"scoped ACK never full-file ACK");
        Check(!delivery.IssueSatisfied("group:civil-baseline","rev1"),"A cannot satisfy B");
        Check(!delivery.IssueSatisfied("group:user-resolution","rev2"),"revision evidence distinct");
        Check((bool?)Node(delivery.IssueGroup("group:user-resolution","rev1"))["reused"]==true,"same continuity reuse");
        var reconnect=new SemanticDelivery(root,store,"session","binding","thread",2);
        Check(!reconnect.IssueSatisfied("group:user-resolution","rev1"),"new generation rejects prior ACK");
        var full=AckAll(delivery.Read(Node(new {relative_path=IssueSource.PathName,read_mode="FULL_FILE"})));
        Check(delivery.Satisfied(IssueSource.PathName),"92 FULL_FILE regression");
        log.AppendLine($"ISSUE_MEASUREMENT FULL_FILE chars={full.Chars} bytes={full.Bytes} chunks={full.Chunks} calls={full.Calls} serialized={full.Serialized}");
        log.AppendLine($"ISSUE_MEASUREMENT DISCOVERY+GROUP chars={discovery.Chars+scoped.Chars} bytes={discovery.Bytes+scoped.Bytes} chunks={discovery.Chunks+scoped.Chunks} calls={discovery.Calls+scoped.Calls} serialized={discovery.Serialized+scoped.Serialized}");
        log.AppendLine("ISSUE_MEASUREMENT serialized counts actual response JSON characters including ACK, excludes outer transport/request envelopes. No token measurement.");
        foreach(var mutate in new Func<string,string>[] {
            s=>s.Replace("GROUP_CLOSURE_V1","GROUP_CLOSURE_V2"),
            s=>s.Replace("BEGIN group:world-meta-giant","BEGIN group:user-resolution"),
            s=>s.Replace("END group:world-meta-giant","END group:missing"),
            s=>s.Replace(" constraint:coverage -->", " -->"),
            s=>s.Replace("CONTEXT constraint:processing", "CONTEXT constraint:missing")}) {
            File.WriteAllText(path92,mutate(Encoding.UTF8.GetString(original)),new UTF8Encoding(false));
            Reject(()=>new IssueSource(root),"invalid markers/context/contract fail closed");
            File.WriteAllBytes(path92,original);
        }
        File.AppendAllText(path92,"\n");
        Check(!delivery.IssueSatisfied("group:user-resolution","rev1"),"source changed after ACK");
        Reject(()=>delivery.IssueGroup("group:civil-baseline","rev1"),"stale catalog fallback");
        File.WriteAllBytes(path92,original);
        var pending=Node(delivery.IssueGroup("group:civil-baseline","rev1"));
        Reject(()=>delivery.Ack(Node(new {delivery_id=(string)pending["delivery_id"]!,terminal_token="wrong"})),"wrong terminal token");
        while(!(bool)pending["is_last"]!)pending=Node(delivery.Next(Node(new {delivery_id=(string)pending["delivery_id"]!})));
        File.AppendAllText(path92,"\n");
        Reject(()=>delivery.Ack(Node(new {delivery_id=(string)pending["delivery_id"]!,terminal_token=(string)pending["terminal_token"]!})),"source changed before ACK");
        File.WriteAllBytes(path92,original);
        // Oversize valid group exercises EOF/terminal-token gating without splitting its semantic unit.
        var expanded=Encoding.UTF8.GetString(original).Replace("<!-- FTH92 END group:user-resolution -->",new string('x',40000)+"\n<!-- FTH92 END group:user-resolution -->");
        File.WriteAllText(path92,expanded,new UTF8Encoding(false));
        AckAll(delivery.IssueCatalog());
        var longGroup=Node(delivery.IssueGroup("group:user-resolution","large"));
        Check((int)longGroup["chunk_count"]!>1 && longGroup["terminal_token"]==null,"large group chunk boundary");
        Reject(()=>delivery.Ack(Node(new {delivery_id=(string)longGroup["delivery_id"]!,terminal_token="wrong"})),"incomplete closure ACK rejected");
        File.WriteAllBytes(path92,original);
        Check(store.All("delivery").Any(n=>(string?)n["Kind"]=="ISSUE_GROUP" && n["closure_addresses"]!=null && n["content_identity"]!=null),"durable evidence only");

        // Actual runtime path through route -> discovery -> group -> ACK -> submit -> Complete.
        var model=new ProviderModel("test",["high"],"high",true);
        object Invoke(SemanticRuntime runtime,string tool,object args,bool success=true) {
            var response=Node(runtime.Dispatch(tool,Node(args)));
            Check((bool?)response["success"]==success,tool+(success?" accepted":" rejected"));
            return success?JsonNode.Parse((string)response["contentItems"]![0]!["text"]!)!:response;
        }
        JsonNode RuntimeAck(SemanticRuntime runtime,string tool,object args) {
            var a=(JsonNode)Invoke(runtime,tool,args);if((bool?)a["reused"]==true)return a;
            while(!(bool)a["is_last"]!)a=(JsonNode)Invoke(runtime,"fth_source_next",new {delivery_id=(string)a["delivery_id"]!});
            Invoke(runtime,"fth_source_ack",new {delivery_id=(string)a["delivery_id"]!,terminal_token=(string)a["terminal_token"]!});
            return a;
        }
        for(int scenario=0;scenario<12;scenario++) {
            var conversation=new Conversation("scope runtime",model);
            using var state=new SemanticStateStore(root,Path.Combine(temporary,"issue-runtime-"+scenario));conversation.StateStore=state;
            using var runtime=new SemanticRuntime(root,conversation,"binding","thread","deterministic",null);
            var coverage="narrow";
            Invoke(runtime,"fth_route_plan",new {direct=new[]{"AFM-003"},conditions=new {},basis="narrow fixture",issue_coverage=coverage,required_issue_scopes=new[]{"group:user-resolution"}});
            foreach(var path in Semantic.Controls.Take(3).Concat(new[]{"00_AETHERFIRE_CONSOLIDATION_INDEX.md","13_UNDIE_SYSTEM_CURRENT.md"}))RuntimeAck(runtime,"fth_read_source",new {relative_path=path,read_mode="FULL_FILE"});
            RuntimeAck(runtime,"fth_list_issue_groups",new {});
            var scopeAck=RuntimeAck(runtime,"fth_read_issue_group",new {address="group:user-resolution"});
            int revision=1;
            if(scenario==1)Invoke(runtime,"fth_route_plan",new {direct=Array.Empty<string>(),conditions=new {},basis="expanded",required_issue_scopes=new[]{"group:civil-baseline"}});
            if(scenario==2) {Invoke(runtime,"fth_route_plan",new {direct=new[]{"AFM-003"},conditions=new {},basis="cancel",cancel_revision=true,issue_coverage="narrow",required_issue_scopes=new[]{"group:user-resolution"}});revision=2;}
            if(scenario==3)File.AppendAllText(path92,"\n");
            if(scenario==4)Invoke(runtime,"fth_route_plan",new {direct=Array.Empty<string>(),conditions=new {},basis="broad audit",issue_coverage="full"});
            if(scenario==5)runtime.Invalidate();
            if(scenario==6)Invoke(runtime,"fth_route_plan",new {direct=Array.Empty<string>(),conditions=new {},basis="explicit full",required_sources=new[]{IssueSource.PathName}});
            if(scenario==7)Invoke(runtime,"fth_read_issue_group",new {address="group:unknown"},false);
            if(scenario==8){File.WriteAllText(path92,Encoding.UTF8.GetString(original).Replace("<!-- FTH92 END document:92 -->",""),new UTF8Encoding(false));Invoke(runtime,"fth_list_issue_groups",new {},false);}
            if(scenario==9){Invoke(runtime,"fth_route_plan",new {direct=new[]{"AFM-003"},conditions=new {},basis="cancel then ACK",cancel_revision=true,issue_coverage="narrow",required_issue_scopes=new[]{"group:user-resolution"}});revision=2;RuntimeAck(runtime,"fth_read_issue_group",new {address="group:user-resolution"});}
            if(scenario==11){Invoke(runtime,"fth_route_plan",new {direct=new[]{"AFM-003"},conditions=new {},basis="cancel rejects old ACK",cancel_revision=true,issue_coverage="narrow",required_issue_scopes=new[]{"group:user-resolution"}});revision=2;Invoke(runtime,"fth_source_ack",new {delivery_id=(string)scopeAck["delivery_id"]!,terminal_token=(string)scopeAck["terminal_token"]!},false);}
            if(scenario==10){Invoke(runtime,"fth_submit_answer",new {revision,answer="Pending"});File.AppendAllText(path92,"\n");Reject(()=>runtime.Complete("binding"),"source mutation after pending submit rejected at Complete");}
            if(scenario==0 || scenario==9){Invoke(runtime,"fth_submit_answer",new {revision,answer="Kết quả fixture"});Check(runtime.Complete("binding")=="Kết quả fixture","vertical slice completed without full 92 revision "+revision);}
            else {
                Invoke(runtime,"fth_submit_answer",new {revision,answer="Không được nghiệm thu"},false);
                if(scenario!=5){RuntimeAck(runtime,"fth_read_source",new {relative_path=IssueSource.PathName,read_mode="FULL_FILE"});Invoke(runtime,"fth_submit_answer",new {revision,answer="Fallback"});Check(runtime.Complete("binding")=="Fallback","explicit FULL_FILE fallback "+scenario);}
            }
            File.WriteAllBytes(path92,original);
        }
    }
}
