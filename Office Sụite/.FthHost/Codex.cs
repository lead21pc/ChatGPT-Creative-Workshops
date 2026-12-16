record Model(string Name,string[] Efforts,string Default,bool Preferred)
{
    public string Level(string preferred)=>Efforts.Contains(preferred)?preferred:Efforts.Contains(Default)?Default:Efforts[0];
    public static Model Choose(List<Model> models,string preferred)=>models.FirstOrDefault(m=>m.Name==preferred)??
        models.FirstOrDefault(m=>m.Name=="gpt-6.1-sol")??models.FirstOrDefault(m=>m.Preferred)??models[0];
    public static List<Model> ParseModels(JsonArray? data)
    {
        List<Model> models=[];
        if(data==null) return models;
        foreach(var item in data)
        {
            if(item is not JsonObject m) continue;
            if((bool?)m["hidden"]==true) continue;
            if(m["model"]?.ToString() is not string name || string.IsNullOrWhiteSpace(name)) continue;
            if(m["supportedReasoningEfforts"] is not JsonArray effortArray) continue;
            var efforts=effortArray.Select(e=>e?["reasoningEffort"]?.ToString()).Where(s=>!string.IsNullOrWhiteSpace(s)).Select(s=>s!).ToArray();
            if(efforts.Length==0) continue;
            string fallback=(string?)m["defaultReasoningEffort"]??efforts[0];
            models.Add(new(name,efforts,fallback,(bool?)m["isDefault"]==true));
        }
        return models;
    }
}

sealed class Codex : IDisposable
{
    readonly Process? process;
    readonly Func<Task<string?>> readLine;
    readonly Func<string,Task> writeLine;
    readonly Action killProcess;
    readonly Func<bool> isAlive;
    readonly Queue<JsonNode> pendingEvents=new();
    int serial;
    SemanticRuntime? broker;
    string? brokerThread,brokerTurn;

    readonly string root;
    public Codex(string root)
    {
        this.root=root;
        var exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"npm\node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\bin\codex.exe");
        var start=new ProcessStartInfo(File.Exists(exe)?exe:"codex.exe",
            "app-server --stdio --disable apps -c mcp_servers={} -c model_provider=\"openai\"") {
            WorkingDirectory=root, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false), StandardOutputEncoding=Encoding.UTF8
        };
        process=Process.Start(start)!;
        process.ErrorDataReceived+=(_,e)=>{ if (e.Data!=null) lastError=e.Data; };
        process.BeginErrorReadLine();
        readLine=()=>process.StandardOutput.ReadLineAsync();
        writeLine=line=>process.StandardInput.WriteLineAsync(line);
        killProcess=()=>{ try{ if(!process.HasExited) process.Kill(true); }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){} };
        isAlive=()=>!process.HasExited;
    }
    internal Codex(string root,Func<Task<string?>> readLine,Func<string,Task> writeLine,Action? kill=null,Func<bool>? alive=null)
    {
        this.root=root;this.readLine=readLine;this.writeLine=writeLine;
        killProcess=kill??(()=>{});isAlive=alive??(()=>true);
    }
    string lastError="";

    public bool Alive=>isAlive();
    public void Dispose()
    {
        if(process==null)return;
        try { if (Alive) process.Kill(true); }
        catch(InvalidOperationException) {}
        catch(System.ComponentModel.Win32Exception) { process.StandardInput.Close(); }
        finally { process.Dispose(); }
    }
    Task Send(object message)=>writeLine(JsonSerializer.Serialize(message));
    async Task<JsonNode> ReadIncoming()
    {
        while(true)
        {
            var line=await readLine() ?? throw new IOException(Ui.Text("Codex đã dừng. ")+lastError);
            if(string.IsNullOrWhiteSpace(line)) continue;
            JsonNode? msg;
            try { msg=JsonNode.Parse(line); }
            catch(JsonException ex) { throw new IOException(Ui.Text("Codex trả JSON không hợp lệ. ")+lastError,ex); }
            if(msg is not JsonObject) throw new IOException(Ui.Text("Codex trả thông điệp không hợp lệ. ")+lastError);
            var msgThread=(string?)msg["params"]?["threadId"];
            if(((string?)msg["method"] is "thread/compacted" or "thread/contextCompacted" || ((string?)msg["params"]?["item"]?["type"])=="contextCompaction") &&
               broker!=null && (msgThread==null || msgThread==brokerThread))
                broker.Invalidate();
            if(msg["id"]!=null && msg["method"]!=null)
            {
                if((string?)msg["method"]=="item/tool/call" && broker!=null &&
                   msgThread==brokerThread &&
                   ((string?)msg["params"]?["tool"])?.StartsWith("fth_")==true && msg["params"]?["namespace"]==null)
                {
                    if(brokerTurn==null) return msg;
                    if((string?)msg["params"]?["turnId"]==brokerTurn) {
                        await Send(new {id=msg["id"],result=broker.Dispatch((string)msg["params"]!["tool"]!,msg["params"]?["arguments"]??new JsonObject())});
                        continue;
                    }
                }
                await Send(new {id=msg["id"],error=new {code=-32601,message="Không cho phép công cụ hoặc cấp quyền."}});
                continue;
            }
            return msg;
        }
    }
    async Task<JsonNode> NextEvent()
    {
        while(true)
        {
            var msg=pendingEvents.Count>0?pendingEvents.Dequeue():await ReadIncoming();
            if(msg["id"]!=null && msg["method"]!=null)
            {
                if((string?)msg["method"]=="item/tool/call" && broker!=null &&
                   (string?)msg["params"]?["threadId"]==brokerThread &&
                   brokerTurn!=null && (string?)msg["params"]?["turnId"]==brokerTurn &&
                   ((string?)msg["params"]?["tool"])?.StartsWith("fth_")==true && msg["params"]?["namespace"]==null)
                {
                    await Send(new {id=msg["id"],result=broker.Dispatch((string)msg["params"]!["tool"]!,msg["params"]?["arguments"]??new JsonObject())});
                    continue;
                }
                await Send(new {id=msg["id"],error=new {code=-32601,message="Không cho phép công cụ hoặc cấp quyền."}});
                continue;
            }
            return msg;
        }
    }
    async Task<JsonNode> Call(string method,object args)
    {
        int id=++serial;
        await Send(new {method,id,@params=args});
        while(true)
        {
            var reply=await ReadIncoming();
            if(reply["method"]!=null || (int?)reply["id"]!=id){pendingEvents.Enqueue(reply);continue;}
            if(reply["error"]!=null) throw new IOException(reply["error"]!.ToString());
            return reply["result"]!;
        }
    }
    public async Task<List<Model>> Connect()
    {
        await Call("initialize",new {clientInfo=new {name="fth_host",version="0.1.0"},capabilities=new {experimentalApi=true}});
        await Send(new {method="initialized"});
        var account=await Call("account/read",new {refreshToken=false});
        if((string?)account["account"]?["type"]!="chatgpt") throw new IOException(Ui.Text("Cần đăng nhập Codex bằng ChatGPT."));
        List<Model> models=[];
        string? cursor=null;
        do
        {
            var page=await Call("model/list",new {cursor});
            models.AddRange(Model.ParseModels(page["data"] as JsonArray));
            cursor=(string?)page["nextCursor"];
        } while(cursor!=null);
        if(models.Count==0) throw new IOException(Ui.Text("Không có model hỗ trợ chọn mức suy luận."));
        return models;
    }

    public async Task<string> Turn(string model,string effort,string prompt,bool edit,Conversation? session,Action<string>? stream,string? stateDirectory=null)
    {
        string? binding=edit?null:Semantic.Bind(session!,root,model,effort);
        string? thread=edit?null:session?.Thread;
        if(thread==null)
        {
            var t=await Call("thread/start",new {model, modelProvider="openai", cwd=root, ephemeral=true,
                sandbox="read-only",approvalPolicy="never",
                environments=edit?null:Array.Empty<object>(),dynamicTools=edit?null:SemanticRuntime.Tools,
                config=edit?null:new Dictionary<string,object>{["tool_output_token_limit"]=1000000,["web_search"]="disabled"},
                developerInstructions=edit?"Chỉ trả lời bằng văn bản, không dùng công cụ, không ghi tệp. Mọi đề xuất đều chờ tác giả duyệt.":Semantic.Instructions(root)});
            if((string?)t["sandbox"]?["type"]!="readOnly" || (bool?)t["sandbox"]?["networkAccess"]!=false ||
               (string?)t["modelProvider"]!="openai" || (string?)t["approvalPolicy"]!="never")
                throw new IOException(Ui.Text("Codex không xác nhận phiên OpenAI chỉ đọc, không mạng và không cấp quyền."));
            if((string?)t["model"]!=model) throw new IOException(Ui.Format("Model thực tế khác lựa chọn · {0}",(string?)t["model"]??""));
            if(!edit) Semantic.Confirm(t,root);
            thread=t["thread"]!["id"]!.ToString();
            if(!edit) session!.Thread=thread;
        }
        broker=edit?null:new SemanticRuntime(root,session!,binding!,thread,prompt,stateDirectory);
        brokerThread=edit?null:thread;brokerTurn=null;
        try {
            var field=new {type="string"};
            var schema=new {type="object",properties=new {target=field,basis=field,replacement=field},
                required=new[]{"target","basis","replacement"},additionalProperties=false};
            var start=await Call("turn/start",new {threadId=thread,model,effort,environments=edit?null:Array.Empty<object>(),
                input=new[]{new {type="text",text=prompt}},outputSchema=edit?schema:null});
            var id=start["turn"]!["id"]!.ToString();
            brokerTurn=edit?null:id;
            string answer="", error="";
            var streamed=new StringBuilder();
            while(true)
            {
                var msg=await NextEvent();
                var p=msg["params"];
                if ((string?)p?["threadId"]!=thread) continue;
                if(!edit && (string?)msg["method"]=="item/started" &&
                   (string?)p?["item"]?["type"] is "commandExecution" or "fileChange") {
                    session!.Thread=null;killProcess();
                    throw new IOException(Ui.Text("Phiên broker phát sinh công cụ native; đã dừng kết nối."));
                }
                switch((string?)msg["method"])
                {
                    case "item/agentMessage/delta" when !edit && ((string?)p?["turnId"])==id:
                        if((string?)p?["delta"] is string delta){streamed.Append(delta);}
                        break;
                    case "error": error=p?["error"]?.ToString()??""; break;
                    case "item/completed" when (((string?)p?["turnId"])==id && ((string?)p?["item"]?["type"])=="agentMessage"):
                        answer=(string?)p?["item"]?["text"]??answer; break;
                    case "turn/completed" when (((string?)p?["turn"]?["id"])==id):
                        var turn=p!["turn"]!;
                        if(string.IsNullOrWhiteSpace(answer) && streamed.Length>0) answer=streamed.ToString();
                        if((string?)turn["status"]!="completed")
                            throw new IOException($"Codex {turn["status"]} {turn["error"]} {error}");
                        if(edit) {
                            if(string.IsNullOrWhiteSpace(answer))
                                throw new IOException($"Codex {turn["status"]} {turn["error"]} {error}");
                            return answer;
                        }
                        var currentBinding=Semantic.Binding(root,model,effort);
                        if(currentBinding!=binding) {
                            session!.Thread=null;
                            throw new IOException(Ui.Text("Bộ điều khiển FTH đã đổi trong lượt; mở lượt mới để đọc lại căn cứ."));
                        }
                        return broker!.Complete(currentBinding);
                }
            }
        }
        finally {
            broker?.Dispose();broker=null;brokerThread=brokerTurn=null;
        }
    }
}
