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
    static void CopyFthTree(string source,string target)
    {
        Directory.CreateDirectory(target);
        foreach(var path in new RoutingCatalog(source).Nodes.Values.Select(n=>n.Path).Concat(new[]{"00_AETHERFIRE_CONSOLIDATION_INDEX.md",IssueSource.PathName,"91_RECONCILIATION_RECORD.md"})) {
            var file=Path.Combine(target,path);Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.Copy(Semantic.Source(source,path),file);
        }
    }
    public static int Run()
    {
        var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","semantic-"+Guid.NewGuid().ToString("N"))).FullName;
        var log=new StringBuilder();
        try {
            void Check(bool v,string name){if(!v)throw new Exception(name);log.AppendLine(name+" PASS");}
            void Reject(Action a,string name){try{a();}catch{Check(true,name);return;}throw new Exception(name);}
            var root=M3Checks.Fixture(dir);var catalog=new RoutingCatalog(root);
            Check(catalog.Nodes.Count==17 && new AntiDriftCatalog().Controls.Count==8,"separate 17-module and 8-control graphs");
            var operation=new OperationState(FthOperation.Discussion,"fixture",false,false,false);
            string Plan(string[] modules,string[]? sources=null)=>JsonSerializer.Serialize(new {modules,sources=sources??[],current_required=true,issue_coverage="full",issue_scopes=Array.Empty<string>(),history_need="none",gaps=Array.Empty<string>()});
            Reject(()=>SourcePlanner.Validate(Plan(["UNKNOWN"]),catalog,operation),"unknown module rejected");
            Reject(()=>SourcePlanner.Validate(Plan(["UNDIE"]),catalog,operation),"control cannot enter module graph");
            Reject(()=>SourcePlanner.Validate(Plan([],new[]{"13_UNDIE_SYSTEM_CURRENT.md"}),catalog,operation),"AFM path cannot bypass module expansion");
            Reject(()=>SourcePlanner.Validate(Plan([],new[]{"@control/UNDIE"}),catalog,operation),"control cannot enter source planner");
            Reject(()=>new RoutingControl(catalog).Declare(new JsonObject()),"public route declaration retired");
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

            // Scope delivery primitive and Host package vertical slices retain full/scoped negative coverage.
            IssueDeliveryChecks.Run(root,dir,log);
            CodexTransportChecks.Run(root,log).GetAwaiter().GetResult();
                var neg1=Path.Combine(dir,"neg-dep");
                CopyFthTree(root,neg1);
                var afm13=Path.Combine(neg1,"13_UNDIE_SYSTEM_CURRENT.md");
                File.WriteAllText(afm13,File.ReadAllText(afm13).Replace("Load mode: `FULL_FILE`","MODULE_REQUIRES: AFM-001, INVALID-9\n> Load mode: `FULL_FILE`"));
                Reject(()=>SourcePlanner.Validate(Plan(["AFM-003"]),new RoutingCatalog(neg1),operation),"F9: invalid dependency metadata blocks dependent current work");

                var altered=new AntiDriftCatalog();altered.Controls["WIL"]["payload_sha256"]="wrong";
                Reject(()=>altered.Payload("WIL"),"canonical catalog/payload mismatch rejected");
                var neg3=Path.Combine(dir,"neg-cycle");
                CopyFthTree(root,neg3);
                var afm01=Path.Combine(neg3,"01_WORLD_INSTITUTIONS_GEOPOLITICS_CURRENT.md");
                var afm02=Path.Combine(neg3,"11_STATUS_CIVIL_LABOR_CURRENT.md");
                File.WriteAllText(afm01,File.ReadAllText(afm01).Replace("Load mode: `FULL_FILE`","MODULE_REQUIRES: AFM-002\n> Load mode: `FULL_FILE`"));
                File.WriteAllText(afm02,File.ReadAllText(afm02).Replace("Load mode: `FULL_FILE`","MODULE_REQUIRES: AFM-001\n> Load mode: `FULL_FILE`"));
                Reject(()=>SourcePlanner.Validate(Plan(["AFM-001"]),new RoutingCatalog(neg3),operation),"F9: hard dependency cycle blocks dependent current work");

                var neg4=Path.Combine(dir,"neg-marker");
                CopyFthTree(root,neg4);
                var idx00=Path.Combine(neg4,"00_AETHERFIRE_CONSOLIDATION_INDEX.md");
                File.WriteAllText(idx00,File.ReadAllText(idx00).Replace("<!-- BEGIN GENERATED MODULE CATALOG -->",""));
                Reject(()=>SourcePlanner.Validate(Plan(["AFM-003"]),new RoutingCatalog(neg4),operation),"F9: missing 00 catalog marker blocks dependent current work");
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
