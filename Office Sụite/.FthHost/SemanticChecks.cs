static class SemanticChecks
{
    public static async Task<int> Live()
    {
        var log=new StringBuilder();
        try {
            var identity=Environment.UserDomainName+"\\"+Environment.UserName;log.AppendLine("identity="+identity);
            if(!identity.Equals("SHEEPLARK\\Sheeplark",StringComparison.OrdinalIgnoreCase))throw new IOException("Tài khoản runtime không đúng baseline.");
            var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),@"CI Versioning Audit & Changelog\Project Feather Core");
            using var provider=ProviderCatalog.Create(ProviderCatalog.Find("codex"),root);
            var models=await provider.ConnectAsync();
            var model=ProviderModel.Choose(models,"");
            foreach(var prompt in new[]{"ca sĩ Undie vào tiệc riêng có đủ căn cứ suy thành biết bí mật và làm tình báo không?","nguồn hiện hành có liệt kê hát và múa là ví dụ nghề Undie không?","salon tự nhận quyền cấp giấy phép toàn quốc và ra lệnh giữ người rời salon."}){
                var conversation=new Conversation("Live acceptance",model,providerId:provider.Id,providerName:provider.DisplayName);conversation.Log.Add(new("Tác giả",prompt));
                log.AppendLine(await Semantic.RunTurnAsync(provider,root,model,model.Level("high"),prompt,false,conversation));
            }
            return 0;
        }catch(Exception e){log.AppendLine(e.ToString());return 1;}
        finally{File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","semantic-live.log"),log.ToString());}
    }
    static void CopyFthTree(string sourceRoot,string destRoot)
    {
        foreach(var dir in Directory.GetDirectories(sourceRoot,"*",SearchOption.AllDirectories)) {
            var rel=Path.GetRelativePath(sourceRoot,dir);
            if(rel.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar).Any(p=>p.Equals("Source_Archive",StringComparison.OrdinalIgnoreCase) || p.Equals(".git",StringComparison.OrdinalIgnoreCase) || p.Equals("__pycache__",StringComparison.OrdinalIgnoreCase)))continue;
            Directory.CreateDirectory(Path.Combine(destRoot,rel));
        }
        foreach(var file in Directory.GetFiles(sourceRoot,"*",SearchOption.AllDirectories)) {
            var rel=Path.GetRelativePath(sourceRoot,file);
            if(rel.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar).Any(p=>p.Equals("Source_Archive",StringComparison.OrdinalIgnoreCase) || p.Equals(".git",StringComparison.OrdinalIgnoreCase) || p.Equals("__pycache__",StringComparison.OrdinalIgnoreCase)))continue;
            var target=Path.Combine(destRoot,rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file,target,true);
        }
    }
    static void ReadAndAck(SemanticRuntime runtime,string path,bool expectReuse=false)
    {
        var result=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_read_source",JsonSerializer.SerializeToNode(new {relative_path=path,read_mode="FULL_FILE"})!))!;
        if((bool?)result["success"]!=true)throw new Exception("fth_read_source thất bại cho "+path+": "+result["contentItems"]?[0]?["text"]);
        var payload=JsonNode.Parse((string)result["contentItems"]![0]!["text"]!)!;
        if(expectReuse){if((bool?)payload["reused"]!=true)throw new Exception("Kỳ vọng reused=true cho "+path);return;}
        if((bool?)payload["reused"]==true)return;
        while(!(bool)payload["is_last"]!) {
            result=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_source_next",JsonSerializer.SerializeToNode(new {delivery_id=(string)payload["delivery_id"]!})!))!;
            if((bool?)result["success"]!=true)throw new Exception("fth_source_next thất bại cho "+path);
            payload=JsonNode.Parse((string)result["contentItems"]![0]!["text"]!)!;
        }
        var ack=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_source_ack",JsonSerializer.SerializeToNode(new {delivery_id=(string)payload["delivery_id"]!,terminal_token=(string)payload["terminal_token"]!})!))!;
        if((bool?)ack["success"]!=true)throw new Exception("fth_source_ack thất bại cho "+path);
    }
    static int RunTransportTests(string root,string dir,StringBuilder log)
    {
        void Check(bool v,string name){if(!v)throw new Exception(name);log.AppendLine(name+" PASS");}
        int passed=0;
        var model=new ProviderModel("test",["low","high"],"low",true);
        // 1. Empty raw agentMessage + early notification/tool call before turn/start reply + valid fth_submit_answer
        {
            var stateDir=Path.Combine(dir,"transport-ok");
            var session=new Conversation("Transport OK",model);
            var incoming=new Queue<string>();
            var ackedFiles=new List<string>();
            var sentMessages=new List<JsonNode>();
            void Push(object obj)=>incoming.Enqueue(JsonSerializer.Serialize(obj));
            string? pendingDelivery=null;
            var readingQueue=new Queue<string>(Semantic.Controls.Take(2));
            string currentFile="";
            var codex=new Codex(root,
                async ()=>{
                    while(incoming.Count==0) await Task.Yield();
                    return incoming.Dequeue();
                },
                line=>{
                    var msg=JsonNode.Parse(line)!;
                    sentMessages.Add(msg);
                    var method=(string?)msg["method"];
                    var id=(int?)msg["id"];
                    if(method=="thread/start") {
                        Push(new {id,result=new {thread=new {id="thr-1",environments=Array.Empty<object>()},cwd=root,runtimeWorkspaceRoots=Array.Empty<string>(),instructionSources=Array.Empty<string>(),sandbox=new {type="readOnly",networkAccess=false},modelProvider="openai",approvalPolicy="never",model="test"}});
                    } else if(method=="turn/start") {
                        // Send early tool call and lifecycle notification BEFORE turn/start response
                        Push(new {id=9001,method="item/tool/call",@params=new {threadId="thr-1",turnId="turn-1",tool="fth_route_plan",arguments=new {direct=Array.Empty<string>(),conditions=new {},basis="transport"}}});
                        Push(new {method="item/started",@params=new {threadId="thr-1",turnId="turn-1",item=new {id="item-1",type="agentMessage"}}});
                        Push(new {id,result=new {turn=new {id="turn-1"}}});
                    } else if(msg["id"]!=null && msg["result"]!=null) {
                        var rpcId=(int)msg["id"]!;
                        if((bool?)msg["result"]?["success"]!=true)throw new Exception("Tool call bị từ chối ngoài dự kiến: "+msg.ToJsonString());
                        var inner=JsonNode.Parse((string)msg["result"]!["contentItems"]![0]!["text"]!)!;
                        if(rpcId==9001) {
                            currentFile=readingQueue.Dequeue();
                            Push(new {id=9002,method="item/tool/call",@params=new {threadId="thr-1",turnId="turn-1",tool="fth_read_source",arguments=new {relative_path=currentFile,read_mode="FULL_FILE"}}});
                        } else if(inner["delivery_id"]!=null) {
                            pendingDelivery=(string)inner["delivery_id"]!;
                            if((bool)inner["is_last"]!)
                                Push(new {id=9100+ackedFiles.Count,method="item/tool/call",@params=new {threadId="thr-1",turnId="turn-1",tool="fth_source_ack",arguments=new {delivery_id=pendingDelivery,terminal_token=(string)inner["terminal_token"]!}}});
                            else
                                Push(new {id=9200+sentMessages.Count,method="item/tool/call",@params=new {threadId="thr-1",turnId="turn-1",tool="fth_source_next",arguments=new {delivery_id=pendingDelivery}}});
                        } else if((bool?)inner["acked"]==true) {
                            ackedFiles.Add(currentFile);
                            if(readingQueue.Count>0) {
                                currentFile=readingQueue.Dequeue();
                                Push(new {id=9300+ackedFiles.Count,method="item/tool/call",@params=new {threadId="thr-1",turnId="turn-1",tool="fth_read_source",arguments=new {relative_path=currentFile,read_mode="FULL_FILE"}}});
                            } else {
                                Push(new {id=9400,method="item/tool/call",@params=new {threadId="thr-1",turnId="turn-1",tool="fth_submit_answer",arguments=new {revision=1,answer="semantic-only-answer"}}});
                            }
                        } else if((bool?)inner["pending"]==true) {
                            // No raw agentMessage emitted at all!
                            Push(new {method="turn/completed",@params=new {threadId="thr-1",turn=new {id="turn-1",status="completed"}}});
                        }
                    } else if(msg["error"]!=null) {
                        throw new Exception("Transport nhận error RPC: "+msg.ToJsonString());
                    }
                    return Task.CompletedTask;
                });
            var answer=codex.Turn("test","low","prompt",false,session,null,stateDir).GetAwaiter().GetResult();
            Check(answer=="semantic-only-answer","F3+F5B: empty raw agentMessage + early buffered tool call + complete");
            Check(ackedFiles.Count==2,"F5B: both required controls ACKed through Codex.Turn");
            var restored=Host.RestoreChats(root,"codex",[model],stateDir);
            Check(restored.Count==1 && restored[0].Log.Single().Text=="semantic-only-answer","F2: Codex.Turn commits accepted answer to RestoreChats");
            session.StateStore?.Dispose();
            passed++;
        }
        // 2. Failed turn disposes broker -> marks turn INTERRUPTED in SQLite
        {
            var stateDir=Path.Combine(dir,"transport-fail");
            var session=new Conversation("Transport Fail",model);
            var incoming=new Queue<string>();
            void Push(object obj)=>incoming.Enqueue(JsonSerializer.Serialize(obj));
            var codex=new Codex(root,
                async ()=>{ while(incoming.Count==0) await Task.Yield(); return incoming.Dequeue(); },
                line=>{
                    var msg=JsonNode.Parse(line)!;
                    var method=(string?)msg["method"];
                    var id=(int?)msg["id"];
                    if(method=="thread/start")
                        Push(new {id,result=new {thread=new {id="thr-fail",environments=Array.Empty<object>()},cwd=root,runtimeWorkspaceRoots=Array.Empty<string>(),instructionSources=Array.Empty<string>(),sandbox=new {type="readOnly",networkAccess=false},modelProvider="openai",approvalPolicy="never",model="test"}});
                    else if(method=="turn/start") {
                        Push(new {id,result=new {turn=new {id="turn-fail"}}});
                        Push(new {method="turn/completed",@params=new {threadId="thr-fail",turn=new {id="turn-fail",status="failed",error="model_err"}}});
                    }
                    return Task.CompletedTask;
                });
            bool threw=false;
            try { codex.Turn("test","low","prompt",false,session,null,stateDir).GetAwaiter().GetResult(); }
            catch(IOException){ threw=true; }
            Check(threw,"F5A: failed turn throws IOException");
            var turns=session.StateStore!.All("turn");
            Check(turns.Length==1 && (string?)turns[0]["status"]=="INTERRUPTED","F5A: failed turn disposes broker and marks INTERRUPTED");
            Check(Host.RestoreChats(root,"codex",[model],stateDir).Count==0,"F5A: failed turn not restored as chat");
            session.StateStore?.Dispose();
            passed++;
        }
        // 3. Compaction threadId filtering (other thread ignored; matching thread invalidates)
        {
            var stateDir=Path.Combine(dir,"transport-compact-other");
            var session=new Conversation("Transport Other Compact",model);
            var incoming=new Queue<string>();
            void Push(object obj)=>incoming.Enqueue(JsonSerializer.Serialize(obj));
            var readingQueue=new Queue<string>(Semantic.Controls.Take(2));
            string currentFile="";
            var codex=new Codex(root,
                async ()=>{ while(incoming.Count==0) await Task.Yield(); return incoming.Dequeue(); },
                line=>{
                    var msg=JsonNode.Parse(line)!;
                    var method=(string?)msg["method"];
                    var id=(int?)msg["id"];
                    if(method=="thread/start")
                        Push(new {id,result=new {thread=new {id="thr-keep",environments=Array.Empty<object>()},cwd=root,runtimeWorkspaceRoots=Array.Empty<string>(),instructionSources=Array.Empty<string>(),sandbox=new {type="readOnly",networkAccess=false},modelProvider="openai",approvalPolicy="never",model="test"}});
                    else if(method=="turn/start") {
                        Push(new {method="thread/compacted",@params=new {threadId="thr-other",turnId="x"}});
                        Push(new {id,result=new {turn=new {id="turn-keep"}}});
                        Push(new {id=9501,method="item/tool/call",@params=new {threadId="thr-keep",turnId="turn-keep",tool="fth_route_plan",arguments=new {direct=Array.Empty<string>(),conditions=new {},basis="other-compact"}}});
                    } else if(msg["id"]!=null && msg["result"]!=null) {
                        var rpcId=(int)msg["id"]!;
                        var inner=JsonNode.Parse((string)msg["result"]!["contentItems"]![0]!["text"]!)!;
                        if(rpcId==9501){currentFile=readingQueue.Dequeue();Push(new {id=9502,method="item/tool/call",@params=new {threadId="thr-keep",turnId="turn-keep",tool="fth_read_source",arguments=new {relative_path=currentFile,read_mode="FULL_FILE"}}});}
                        else if(inner["delivery_id"]!=null){var dId=(string)inner["delivery_id"]!;if((bool)inner["is_last"]!)Push(new {id=9510,method="item/tool/call",@params=new {threadId="thr-keep",turnId="turn-keep",tool="fth_source_ack",arguments=new {delivery_id=dId,terminal_token=(string)inner["terminal_token"]!}}});else Push(new {id=9520,method="item/tool/call",@params=new {threadId="thr-keep",turnId="turn-keep",tool="fth_source_next",arguments=new {delivery_id=dId}}});}
                        else if((bool?)inner["acked"]==true){if(readingQueue.Count>0){currentFile=readingQueue.Dequeue();Push(new {id=9530,method="item/tool/call",@params=new {threadId="thr-keep",turnId="turn-keep",tool="fth_read_source",arguments=new {relative_path=currentFile,read_mode="FULL_FILE"}}});}else Push(new {id=9540,method="item/tool/call",@params=new {threadId="thr-keep",turnId="turn-keep",tool="fth_submit_answer",arguments=new {revision=1,answer="other-thread-unaffected"}}});}
                        else if((bool?)inner["pending"]==true){Push(new {method="turn/completed",@params=new {threadId="thr-keep",turn=new {id="turn-keep",status="completed"}}});}
                    }
                    return Task.CompletedTask;
                });
            Check(codex.Turn("test","low","prompt",false,session,null,stateDir).GetAwaiter().GetResult()=="other-thread-unaffected","F10: compaction on different threadId does not invalidate");
            session.StateStore?.Dispose();
            passed++;
        }
        {
            var stateDir=Path.Combine(dir,"transport-compact-same");
            var session=new Conversation("Transport Compact",model);
            var incoming=new Queue<string>();
            void Push(object obj)=>incoming.Enqueue(JsonSerializer.Serialize(obj));
            var codex=new Codex(root,
                async ()=>{ while(incoming.Count==0) await Task.Yield(); return incoming.Dequeue(); },
                line=>{
                    var msg=JsonNode.Parse(line)!;
                    var method=(string?)msg["method"];
                    var id=(int?)msg["id"];
                    if(method=="thread/start")
                        Push(new {id,result=new {thread=new {id="thr-main",environments=Array.Empty<object>()},cwd=root,runtimeWorkspaceRoots=Array.Empty<string>(),instructionSources=Array.Empty<string>(),sandbox=new {type="readOnly",networkAccess=false},modelProvider="openai",approvalPolicy="never",model="test"}});
                    else if(method=="turn/start") {
                        Push(new {method="thread/compacted",@params=new {threadId="thr-main",turnId="turn-c"}});
                        Push(new {id,result=new {turn=new {id="turn-c"}}});
                        Push(new {method="turn/completed",@params=new {threadId="thr-main",turn=new {id="turn-c",status="completed"}}});
                    }
                    return Task.CompletedTask;
                });
            bool blocked=false;
            try { codex.Turn("test","low","prompt",false,session,null,stateDir).GetAwaiter().GetResult(); }
            catch(IOException){ blocked=true; }
            Check(blocked && session.Thread==null,"F10: compaction on matching thread invalidates session");
            session.StateStore?.Dispose();
            passed++;
        }
        return passed;
    }
    public static int Run()
    {
        var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","semantic-"+Guid.NewGuid().ToString("N"))).FullName;
        var log=new StringBuilder();
        try {
            void Check(bool v,string name){if(!v)throw new Exception(name);log.AppendLine(name+" PASS");}
            void Reject(Action a,string name){try{a();}catch(Exception){Check(true,name);return;}throw new Exception(name);}
            var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),@"CI Versioning Audit & Changelog\Project Feather Core");
            var modelObj=new ProviderModel("test",["low","high"],"low",true);
            var catalog=new RoutingCatalog(root);Check(catalog.Nodes.Count==25,"Current Router + 17 AFM + 8 overlays");
            JsonNode Plan(string[] direct,object conditions,bool cancel=false,string[]? requiredSources=null)=>JsonSerializer.SerializeToNode(new {direct,conditions,basis="deterministic",cancel_revision=cancel,required_sources=requiredSources})!;
            var route=new RoutingControl(catalog);route.Declare(Plan(["UNDIE"],new {}));
            Check(route.Active.Contains("MCA") && route.Missing.Contains("institutional_interface_material"),"Mandatory closure / missing != false");
            route.Declare(Plan([],new {institutional_interface_material=true}));Check(route.Active.Contains("WIL") && route.Missing.Contains("economic_mechanism_material"),"Conditional true transitive closure");
            route.Declare(Plan([],new {economic_mechanism_material=false}));Check(!route.Active.Contains("ECONOMY"),"Conditional false");
            Reject(()=>route.Declare(Plan(["UNKNOWN"],new {})),"Unknown module rejected");
            Reject(()=>route.Declare(Plan([],new {unknown=true})),"Unknown condition rejected");
            Reject(()=>route.Declare(Plan([],new {},false,["Anti-Drift Source/FTH_Anti_Drift_Undie_Professional_Gray_Zone_v1.0.md"])),"F4: overlay in required_sources rejected");
            Reject(()=>route.Declare(Plan([],new {},false,["13_UNDIE_SYSTEM_CURRENT.md"])),"F4: AFM in required_sources rejected");
            Reject(()=>new RoutingControl(catalog).Declare(Plan([],new {},true)),"F10: cancel before declare rejected");
            var before=route.Required.Count;route.Declare(Plan(["AFM-003"],new {}));Check(route.Required.Count>before,"Monotonic requirements");
            route.Declare(Plan([],new {},true));Check(route.Revision==2 && route.Required.Count==0 && route.Judgments.Count==0 && route.LastEvent=="ROUTE_CANCEL","Explicit cancellation / judgments scoped / ROUTE_CANCEL");

            // F1 + F6 + F8 + 91 actual size tests
            var storeDir=Path.Combine(dir,"store");
            using(var store=new SemanticStateStore(dir,storeDir)) {
                store.Save("session","s",new {epoch="e",generation=3},"CONTEXT_INVALIDATE");
                Check((int?)store.Load("session","s")?["generation"]==3,"SQLite durable materialized state");
                store.Save("turn","t",new {status="IN_PROGRESS"},"TURN_START");
                store.Save("turn","t-pending",new {status="PENDING_SUBMISSION"},"SUBMIT_PENDING");
                store.Recover();
                Check((string?)store.Load("turn","t")?["status"]=="INTERRUPTED" && (string?)store.Load("turn","t-pending")?["status"]=="INTERRUPTED","Unfinished + PENDING_SUBMISSION recovery");
                Check(store.Journal("TURN_INTERRUPTED").Length>=2,"F10: Recover writes TURN_INTERRUPTED journal event");

                // F6: Multi-connection WAL safety
                using var store2=new SemanticStateStore(dir,storeDir);
                using var store3=new SemanticStateStore(dir,storeDir);
                using(var walConn=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+store.Location)){
                    walConn.Open();
                    using var jm=walConn.CreateCommand();jm.CommandText="PRAGMA journal_mode;";
                    Check(string.Equals(Convert.ToString(jm.ExecuteScalar()),"wal",StringComparison.OrdinalIgnoreCase),"F6: SQLite WAL enabled");
                }
                var stores=new[]{store,store2,store3};
                var tasks=Enumerable.Range(0,stores.Length).Select(sIdx=>Task.Run(()=>{
                    for(int j=0;j<4;j++)stores[sIdx].Save("multi",$"k-{sIdx}-{j}",new {sIdx,j},"MULTI_WRITE");
                })).ToArray();
                Task.WaitAll(tasks);
                Check(store.All("multi").Length==12,"F6: multi-connection concurrent short writes");

                // F1: Chunk cursor atomicity fault injection on actual 91
                var delivery=new SemanticDelivery(root,store,"s","e","thread",1);
                var assembled=new StringBuilder();
                var a=JsonSerializer.SerializeToNode(delivery.Read(JsonSerializer.SerializeToNode(new {relative_path="91_RECONCILIATION_RECORD.md",read_mode="FULL_FILE"})!))!;
                assembled.Append((string)a["content"]!);
                var id=(string)a["delivery_id"]!;var count=(int)a["chunk_count"]!;Check(count==8 && (int)a["total_bytes"]!>128000,"Real 91 >128k segmented (8 chunks)");
                Reject(()=>delivery.Ack(JsonSerializer.SerializeToNode(new {delivery_id=id,terminal_token="wrong"})!),"Missing chunk ACK rejected");
                a=JsonSerializer.SerializeToNode(delivery.Next(JsonSerializer.SerializeToNode(new {delivery_id=id})!))!;
                Check((int)a["chunk_index"]! ==1,"Ordered chunk 1 before fault");
                assembled.Append((string)a["content"]!);

                using(var faultDb=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+store.Location)) {
                    faultDb.Open();
                    using var trig=faultDb.CreateCommand();
                    trig.CommandText="CREATE TRIGGER fail_chunk_deliver BEFORE INSERT ON journal WHEN NEW.event='SOURCE_DELIVER' BEGIN SELECT RAISE(ABORT,'injected chunk failure'); END";
                    trig.ExecuteNonQuery();
                }
                Reject(()=>delivery.Next(JsonSerializer.SerializeToNode(new {delivery_id=id})!),"F1: store.Save failure on middle chunk propagates");
                using(var faultDb=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+store.Location)) {
                    faultDb.Open();
                    using var drop=faultDb.CreateCommand();drop.CommandText="DROP TRIGGER fail_chunk_deliver";drop.ExecuteNonQuery();
                }
                int expected=2;
                while(!(bool)a["is_last"]!) {
                    a=JsonSerializer.SerializeToNode(delivery.Next(JsonSerializer.SerializeToNode(new {delivery_id=id})!))!;
                    Check((int)a["chunk_index"]! ==expected,"F1: retry delivers exact chunk "+expected+" without skipping");
                    assembled.Append((string)a["content"]!);
                    expected++;
                }
                Check(assembled.ToString()==File.ReadAllText(Path.Combine(root,"91_RECONCILIATION_RECORD.md"),Encoding.UTF8),"F1: reassembled 91 matches exact full source");
                var ack=JsonSerializer.SerializeToNode(new {delivery_id=id,terminal_token=(string)a["terminal_token"]!})!;
                delivery.Ack(ack);delivery.Ack(ack);Check(delivery.Satisfied("91_RECONCILIATION_RECORD.md"),"EOF + duplicate ACK idempotent");
                var reused=JsonSerializer.SerializeToNode(delivery.Read(JsonSerializer.SerializeToNode(new {relative_path="91_RECONCILIATION_RECORD.md",read_mode="FULL_FILE"})!))!;Check((bool?)reused["reused"]==true,"Unchanged source reuse");
                var other=new SemanticDelivery(root,store,"s","e","thread",2);Reject(()=>other.Ack(ack),"Wrong generation ACK rejected");Check(!other.Satisfied("91_RECONCILIATION_RECORD.md"),"Rehydration required");
            }

            // F7 (9.1) + F8: SemanticDelivery security, mutation, unACKed EOF
            var delivRoot=Directory.CreateDirectory(Path.Combine(dir,"deliv-root")).FullName;
            var delivOutside=Directory.CreateDirectory(Path.Combine(dir,"deliv-outside")).FullName;
            File.WriteAllText(Path.Combine(delivOutside,"secret.md"),"outside");
            var bomText=string.Concat(Enumerable.Repeat("Tiếng Việt \r\n",1400))+"Cuối EOF";
            File.WriteAllText(Path.Combine(delivRoot,"bom.md"),bomText,new UTF8Encoding(true));
            File.WriteAllBytes(Path.Combine(delivRoot,"badutf8.md"),[0xFF,0xFE,0xFF]);
            File.WriteAllBytes(Path.Combine(delivRoot,"nul.md"),Encoding.UTF8.GetBytes("abc\0def"));
            Directory.CreateDirectory(Path.Combine(delivRoot,"Source_Archive"));
            File.WriteAllText(Path.Combine(delivRoot,"Source_Archive","old.md"),"archived");
            File.WriteAllText(Path.Combine(delivRoot,"mutable.md"),string.Concat(Enumerable.Repeat("ChunkA ",3000))+"EndA");
            var juncProc=Process.Start(new ProcessStartInfo("cmd.exe","/c mklink /J \""+Path.Combine(delivRoot,"junc")+"\" \""+delivOutside+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})!;
            juncProc.WaitForExit();Check(juncProc.ExitCode==0,"F7: create local junction fixture");
            using(var delivStore=new SemanticStateStore(delivRoot,Path.Combine(dir,"deliv-db"))) {
                var sd=new SemanticDelivery(delivRoot,delivStore,"sd","ep","th",1);
                foreach(var bad in new[]{"../deliv-outside/secret.md","Source_Archive/old.md","a/sOuRcE_aRcHiVe/x.md","junc/secret.md","badutf8.md","nul.md","bom.md:stream",".git/config","missing.md"})
                    Reject(()=>sd.Read(JsonSerializer.SerializeToNode(new {relative_path=bad,read_mode="FULL_FILE"})!),"F7 SemanticDelivery rejects "+bad);
                var b0=JsonSerializer.SerializeToNode(sd.Read(JsonSerializer.SerializeToNode(new {relative_path="bom.md",read_mode="FULL_FILE"})!))!;
                var bId=(string)b0["delivery_id"]!;
                var bSb=new StringBuilder((string)b0["content"]!);
                while(!(bool)b0["is_last"]!){b0=JsonSerializer.SerializeToNode(sd.Next(JsonSerializer.SerializeToNode(new {delivery_id=bId})!))!;bSb.Append((string)b0["content"]!);}
                // F8: unACKed EOF does not wedge Read; new delivery starts cleanly and old delivery ACK is superseded
                var bRestart=JsonSerializer.SerializeToNode(sd.Read(JsonSerializer.SerializeToNode(new {relative_path="bom.md",read_mode="FULL_FILE"})!))!;
                var bId2=(string)bRestart["delivery_id"]!;
                Check(bId2!=bId && (int)bRestart["chunk_index"]! ==0,"F8: unACKed EOF restarts cleanly instead of wedging");
                Reject(()=>sd.Ack(JsonSerializer.SerializeToNode(new {delivery_id=bId,terminal_token=(string)b0["terminal_token"]!})!),"F8: superseded unACKed delivery rejected");
                while(!(bool)bRestart["is_last"]!)bRestart=JsonSerializer.SerializeToNode(sd.Next(JsonSerializer.SerializeToNode(new {delivery_id=bId2})!))!;
                sd.Ack(JsonSerializer.SerializeToNode(new {delivery_id=bId2,terminal_token=(string)bRestart["terminal_token"]!})!);
                Check(bSb.ToString()==bomText && sd.Satisfied("bom.md"),"F7: SemanticDelivery BOM+CRLF+EOF");

                // Mutation during delivery -> ACK rejected; mutation after ACK -> Satisfied false
                var m0=JsonSerializer.SerializeToNode(sd.Read(JsonSerializer.SerializeToNode(new {relative_path="mutable.md",read_mode="FULL_FILE"})!))!;
                var mId=(string)m0["delivery_id"]!;
                File.AppendAllText(Path.Combine(delivRoot,"mutable.md"),"MUTATED");
                while(!(bool)m0["is_last"]!)m0=JsonSerializer.SerializeToNode(sd.Next(JsonSerializer.SerializeToNode(new {delivery_id=mId})!))!;
                Reject(()=>sd.Ack(JsonSerializer.SerializeToNode(new {delivery_id=mId,terminal_token=(string)m0["terminal_token"]!})!),"F7: mutation during delivery invalidates ACK");
                var mClean=JsonSerializer.SerializeToNode(sd.Read(JsonSerializer.SerializeToNode(new {relative_path="mutable.md",read_mode="FULL_FILE"})!))!;
                var mId2=(string)mClean["delivery_id"]!;
                while(!(bool)mClean["is_last"]!)mClean=JsonSerializer.SerializeToNode(sd.Next(JsonSerializer.SerializeToNode(new {delivery_id=mId2})!))!;
                sd.Ack(JsonSerializer.SerializeToNode(new {delivery_id=mId2,terminal_token=(string)mClean["terminal_token"]!})!);
                Check(sd.Satisfied("mutable.md"),"F7: fresh delivery after mutation ACKed");
                File.AppendAllText(Path.Combine(delivRoot,"mutable.md"),"LATER");
                Check(!sd.Satisfied("mutable.md"),"F7: mutation after ACK invalidates Satisfied");
            }

            // F4 runtime bypass & gate tests + F2 Complete() commit vs pending
            var session=new Conversation("Gate test",modelObj);var binding=Semantic.Bind(session,root,"codex","test","low");
            using(var runtime=new SemanticRuntime(root,session,binding,"t","test",Path.Combine(dir,"gate"))){
                Reject(()=>runtime.Complete(binding),"Missing declaration blocks completion");
                var planned=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_route_plan",Plan(["UNDIE"],new {})))!;
                Check((bool?)planned["success"]==true,"Route dispatched through runtime");
                var submitted=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_submit_answer",JsonSerializer.SerializeToNode(new {revision=1,answer="must not publish"})!))!;
                Check((bool?)submitted["success"]==false && runtime.Answer==null,"Missing conditions / reads blocks publication");
                runtime.Invalidate();Reject(()=>runtime.Complete(binding),"Invalidated context blocks completion");
            }
            session.StateStore?.Dispose();

            var bypassSession=new Conversation("Bypass test",modelObj);var bypassBinding=Semantic.Bind(bypassSession,root,"codex","test","low");
            using(var runtime=new SemanticRuntime(root,bypassSession,bypassBinding,"bt","bypass",Path.Combine(dir,"bypass"))){
                runtime.Dispatch("fth_route_plan",Plan([],new {}));
                var readOverlay=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_read_source",JsonSerializer.SerializeToNode(new {relative_path="Anti-Drift Source/FTH_Anti_Drift_Undie_Professional_Gray_Zone_v1.0.md",read_mode="FULL_FILE"})!))!;
                var readAfm=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_read_source",JsonSerializer.SerializeToNode(new {relative_path="13_UNDIE_SYSTEM_CURRENT.md",read_mode="FULL_FILE"})!))!;
                var reqOverlay=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_route_plan",Plan([],new {},false,["Anti-Drift Source/FTH_Anti_Drift_Undie_Professional_Gray_Zone_v1.0.md"])))!;
                Check((bool?)readOverlay["success"]==false && (bool?)readAfm["success"]==false && (bool?)reqOverlay["success"]==false,"F4: undeclared catalog reads and required_sources bypass blocked");
                Check(bypassSession.StateStore!.Journal("CONTEXT_INVALIDATE").Length==0,"F10: normal turn start does not emit CONTEXT_INVALIDATE");
                Check(bypassSession.StateStore!.Journal("TOOL_REJECT").Length>=3,"F10: non-submit tool failures emit TOOL_REJECT");
            }
            bypassSession.StateStore?.Dispose();

            // F2 positive + pending/restore + rollback + binding/source/invalidation checks on Complete()
            var copyRoot=Path.Combine(dir,"fth-copy");
            CopyFthTree(root,copyRoot);
            {
                var sPos=new Conversation("F2 Positive",modelObj);var bPos=Semantic.Bind(sPos,copyRoot,"codex","test","low");
                var dbDir=Path.Combine(dir,"f2-pos");
                using(var runtime=new SemanticRuntime(copyRoot,sPos,bPos,"t1","f2",dbDir)) {
                    runtime.Dispatch("fth_route_plan",Plan(["UNDIE","AFM-003"],new {institutional_interface_material=false,economic_mechanism_material=false,actor_reception_material=false,belief_culture_material=false,mortality_material=false,operational_conflict_material=false}));
                    foreach(var f in new[]{Semantic.Controls[0],Semantic.Controls[1],Semantic.Controls[2],"00_AETHERFIRE_CONSOLIDATION_INDEX.md","92_OPEN_ISSUES_CURRENT.md","Anti-Drift Source/FTH_Anti_Drift_Modular_Concept_Architecture_v1.2.md","Anti-Drift Source/FTH_Anti_Drift_Undie_Professional_Gray_Zone_v1.0.md","13_UNDIE_SYSTEM_CURRENT.md"})
                        ReadAndAck(runtime,f);
                    var sub=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_submit_answer",JsonSerializer.SerializeToNode(new {revision=1,answer="accepted-undie"})!))!;
                    Check((bool?)sub["success"]==true && runtime.Answer==null,"F2: fth_submit_answer stays PENDING before Complete()");
                    Check(sPos.StateStore!.All("chat").Length==0,"F2: chat table empty before Complete()");
                    Check(Host.RestoreChats(copyRoot,"codex",[modelObj],dbDir).Count==0,"F2+F7(9.5): pending submission not restored as Codex answer");
                    Check(runtime.Complete(bPos)=="accepted-undie","F2+F4: Complete() commits non-empty direct UNDIE+AFM-003");
                }
                var restoredPos=Host.RestoreChats(copyRoot,"codex",[modelObj],dbDir);
                Check(restoredPos.Count==1 && restoredPos[0].Log.Single().Text=="accepted-undie" && restoredPos[0].Thread==null && restoredPos[0].Delivery==null,"F7(9.5): accepted answer restored with fresh context");
                sPos.StateStore?.Dispose();
            }
            foreach(var failMode in new[]{"binding","source","invalidate","sqlfail"}) {
                var sFail=new Conversation("F2 Fail "+failMode,modelObj);var bFail=Semantic.Bind(sFail,copyRoot,"codex","test","low");
                var dbDir=Path.Combine(dir,"f2-fail-"+failMode);
                using(var runtime=new SemanticRuntime(copyRoot,sFail,bFail,"t-"+failMode,"f2",dbDir)) {
                    runtime.Dispatch("fth_route_plan",Plan([],new {}));
                    foreach(var f in Semantic.Controls.Take(2))ReadAndAck(runtime,f);
                    var sub=JsonSerializer.SerializeToNode(runtime.Dispatch("fth_submit_answer",JsonSerializer.SerializeToNode(new {revision=1,answer="must-not-restore"})!))!;
                    Check((bool?)sub["success"]==true,"F2("+failMode+"): submit pending succeeded");
                    if(failMode=="binding") {
                        File.AppendAllText(Path.Combine(copyRoot,"AGENTS.md")," ");
                        Reject(()=>runtime.Complete(Semantic.Binding(copyRoot,"codex","test","low")),"F2: binding change blocks Complete()");
                    } else if(failMode=="source") {
                        File.AppendAllText(Path.Combine(copyRoot,"Project Feather Core CI/FTH_CI_version_v3.5.md")," ");
                        Reject(()=>runtime.Complete(bFail),"F2: source change blocks Complete()");
                    } else if(failMode=="invalidate") {
                        runtime.Invalidate();
                        Reject(()=>runtime.Complete(bFail),"F2: invalidation blocks Complete()");
                    } else {
                        using var dbConn=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+sFail.StateStore!.Location);dbConn.Open();
                        using var trig=dbConn.CreateCommand();trig.CommandText="CREATE TRIGGER reject_commit BEFORE INSERT ON journal WHEN NEW.event='ANSWER_COMMIT' BEGIN SELECT RAISE(ABORT,'commit fail'); END";trig.ExecuteNonQuery();
                        Reject(()=>runtime.Complete(bFail),"F2: SQLite commit failure blocks Complete()");
                    }
                }
                sFail.StateStore?.Dispose();
                var restored=Host.RestoreChats(copyRoot,"codex",[modelObj],dbDir);
                Check(restored.Count==0,"F2("+failMode+"): rejected submission NOT restored as Codex answer");
                CopyFthTree(root,copyRoot);
            }

            // F7 (9.6): A1 -> A2 -> B multi-turn context reuse and route change
            {
                var sReuse=new Conversation("Reuse A1-A2-B",modelObj){Thread="thr-reuse"};
                var bReuse=Semantic.Bind(sReuse,root,"codex","test","low");
                var dbDir=Path.Combine(dir,"reuse-a1a2b");
                using(var turn1=new SemanticRuntime(root,sReuse,bReuse,"thr-reuse","A1",dbDir)) {
                    turn1.Dispatch("fth_route_plan",Plan(["UNDIE","AFM-003"],new {institutional_interface_material=false,economic_mechanism_material=false,actor_reception_material=false,belief_culture_material=false,mortality_material=false,operational_conflict_material=false}));
                    foreach(var f in new[]{Semantic.Controls[0],Semantic.Controls[1],Semantic.Controls[2],"00_AETHERFIRE_CONSOLIDATION_INDEX.md","92_OPEN_ISSUES_CURRENT.md","Anti-Drift Source/FTH_Anti_Drift_Modular_Concept_Architecture_v1.2.md","Anti-Drift Source/FTH_Anti_Drift_Undie_Professional_Gray_Zone_v1.0.md","13_UNDIE_SYSTEM_CURRENT.md"})
                        ReadAndAck(turn1,f);
                    turn1.Dispatch("fth_submit_answer",JsonSerializer.SerializeToNode(new {revision=1,answer="A1"})!);
                    Check(turn1.Complete(bReuse)=="A1","F7(9.6) A1 complete");
                }
                using(var turn2=new SemanticRuntime(root,sReuse,bReuse,"thr-reuse","A2",dbDir)) {
                    turn2.Dispatch("fth_route_plan",Plan(["UNDIE","AFM-003"],new {institutional_interface_material=false,economic_mechanism_material=false,actor_reception_material=false,belief_culture_material=false,mortality_material=false,operational_conflict_material=false}));
                    foreach(var f in new[]{Semantic.Controls[0],Semantic.Controls[1],Semantic.Controls[2],"00_AETHERFIRE_CONSOLIDATION_INDEX.md","92_OPEN_ISSUES_CURRENT.md","Anti-Drift Source/FTH_Anti_Drift_Modular_Concept_Architecture_v1.2.md","Anti-Drift Source/FTH_Anti_Drift_Undie_Professional_Gray_Zone_v1.0.md","13_UNDIE_SYSTEM_CURRENT.md"})
                        ReadAndAck(turn2,f,expectReuse:true);
                    turn2.Dispatch("fth_submit_answer",JsonSerializer.SerializeToNode(new {revision=1,answer="A2"})!);
                    Check(turn2.Complete(bReuse)=="A2","F7(9.6) A2 reuse without duplicate delivery");
                }
                using(var turn3=new SemanticRuntime(root,sReuse,bReuse,"thr-reuse","B",dbDir)) {
                    var bPlan=JsonSerializer.SerializeToNode(turn3.Dispatch("fth_route_plan",Plan(["WIL"],new {})))!;
                    var bData=JsonNode.Parse((string)bPlan["contentItems"]![0]!["text"]!)!;
                    var activeArr=bData["active"]!.AsArray().Select(x=>(string)x!).ToArray();
                    var missingArr=bData["missing_judgments"]!.AsArray().Select(x=>(string)x!).ToArray();
                    Check(activeArr.SequenceEqual(["WIL"]) && missingArr.Contains("economic_mechanism_material"),"F7(9.6) B: old overlay not active and old judgments do not leak");
                    turn3.Dispatch("fth_route_plan",Plan([],new {economic_mechanism_material=false}));
                    foreach(var f in new[]{Semantic.Controls[0],Semantic.Controls[1],Semantic.Controls[2],"00_AETHERFIRE_CONSOLIDATION_INDEX.md","92_OPEN_ISSUES_CURRENT.md"})
                        ReadAndAck(turn3,f,expectReuse:true);
                    ReadAndAck(turn3,"Anti-Drift Source/FTH_Anti_Drift_Worldbuilding_Internal_Logic_v1.2.md",expectReuse:false);
                    turn3.Dispatch("fth_submit_answer",JsonSerializer.SerializeToNode(new {revision=1,answer="B"})!);
                    Check(turn3.Complete(bReuse)=="B","F7(9.6) B: only new WIL delivered and completed");
                }
                sReuse.StateStore?.Dispose();
            }

            // F3 + F5: Codex.Turn deterministic transport tests
            Check(RunTransportTests(root,dir,log)==4,"Codex.Turn deterministic transport suite");
            IssueDeliveryChecks.Run(root,dir,log);

            // F9: RoutingCatalog negative fixtures
            {
                var neg1=Path.Combine(dir,"neg-dep");
                CopyFthTree(root,neg1);
                var afm13=Path.Combine(neg1,"13_UNDIE_SYSTEM_CURRENT.md");
                File.WriteAllText(afm13,File.ReadAllText(afm13).Replace("Load mode: `FULL_FILE`","MODULE_REQUIRES: AFM-001, INVALID-9\n> Load mode: `FULL_FILE`"));
                Reject(()=>new RoutingCatalog(neg1),"F9: mixed invalid dependency token rejected");

                var neg2=Path.Combine(dir,"neg-ver");
                CopyFthTree(root,neg2);
                var wil10=Path.Combine(neg2,"Anti-Drift Source","FTH_Anti_Drift_Worldbuilding_Internal_Logic_v1.0.md");
                var wil100=Path.Combine(neg2,"Anti-Drift Source","FTH_Anti_Drift_Worldbuilding_Internal_Logic_v1.0.0.md");
                var wil12=Path.Combine(neg2,"Anti-Drift Source","FTH_Anti_Drift_Worldbuilding_Internal_Logic_v1.2.md");
                File.Delete(wil12);
                File.WriteAllText(wil10,"# WIL 1.0");
                File.WriteAllText(wil100,"# WIL 1.0.0");
                Reject(()=>new RoutingCatalog(neg2),"F9: missing canonical binding rejected");
                File.Delete(wil100);
                File.WriteAllText(Path.Combine(neg2,"Anti-Drift Source","FTH_Anti_Drift_Worldbuilding_Internal_Logic_v2.0.md"),"# WIL 2.0\n> Status: CANDIDATE\n");
                File.WriteAllText(wil12,"# Canonical WIL 1.2");
                var pickedWil=new RoutingCatalog(neg2).Nodes["WIL"].Path;
                Check(pickedWil.EndsWith("v1.2.md"),"F9: canonical binding ignores unrelated versions");

                var neg3=Path.Combine(dir,"neg-cycle");
                CopyFthTree(root,neg3);
                var afm01=Path.Combine(neg3,"01_WORLD_INSTITUTIONS_GEOPOLITICS_CURRENT.md");
                var afm02=Path.Combine(neg3,"11_STATUS_CIVIL_LABOR_CURRENT.md");
                File.WriteAllText(afm01,File.ReadAllText(afm01).Replace("Load mode: `FULL_FILE`","MODULE_REQUIRES: AFM-002\n> Load mode: `FULL_FILE`"));
                File.WriteAllText(afm02,File.ReadAllText(afm02).Replace("Load mode: `FULL_FILE`","MODULE_REQUIRES: AFM-001\n> Load mode: `FULL_FILE`"));
                Reject(()=>new RoutingCatalog(neg3),"F9: hard dependency cycle rejected");

                var neg4=Path.Combine(dir,"neg-marker");
                CopyFthTree(root,neg4);
                var idx00=Path.Combine(neg4,"00_AETHERFIRE_CONSOLIDATION_INDEX.md");
                File.WriteAllText(idx00,File.ReadAllText(idx00).Replace("<!-- BEGIN GENERATED MODULE CATALOG -->",""));
                Reject(()=>new RoutingCatalog(neg4),"F9: missing 00 catalog marker rejected");
            }

            // Rollback + reopen + newer schema rejection
            using(var transactional=new SemanticStateStore(dir,Path.Combine(dir,"rollback"))){
                using var db=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+transactional.Location);db.Open();
                using var c=db.CreateCommand();c.CommandText="CREATE TRIGGER reject_event BEFORE INSERT ON journal BEGIN SELECT RAISE(ABORT,'test rollback'); END";c.ExecuteNonQuery();
                Reject(()=>transactional.Save("session","rollback",new {value=1},"TEST"),"SQLite failure propagates");
                Check(transactional.Load("session","rollback")==null,"State and journal transaction rollback");
            }
            using(var reopened=new SemanticStateStore(dir,storeDir))Check((string?)reopened.Load("session","s")?["epoch"]=="e","SQLite reopen persistence");
            using(var db=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+Path.Combine(storeDir,"semantic.db"))){db.Open();using var c=db.CreateCommand();c.CommandText="PRAGMA user_version=2";c.ExecuteNonQuery();}
            Reject(()=>{using var bad=new SemanticStateStore(dir,storeDir);},"Newer schema rejected");
            return 0;
        }catch(Exception ex){log.AppendLine(ex.ToString());return 1;}
        finally {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.WriteAllText(Path.Combine(dir,"..","semantic-test.log"),log.ToString());
        }
    }
}
