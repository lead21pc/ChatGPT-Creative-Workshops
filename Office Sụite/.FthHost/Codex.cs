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
    readonly Process process;
    int serial;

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
    }
    string lastError="";

    public bool Alive=>!process.HasExited;
    public void Dispose()
    {
        try { if (Alive) process.Kill(true); }
        catch(InvalidOperationException) {}
        catch(System.ComponentModel.Win32Exception) { process.StandardInput.Close(); }
        finally { process.Dispose(); }
    }
    Task Send(object message)=>process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message));
    async Task<JsonNode> Next()
    {
        while(true)
        {
            var line=await process.StandardOutput.ReadLineAsync() ?? throw new IOException("Codex đã dừng. "+lastError);
            if(string.IsNullOrWhiteSpace(line)) continue;
            JsonNode? msg;
            try { msg=JsonNode.Parse(line); }
            catch(JsonException ex) { throw new IOException("Codex trả JSON không hợp lệ. "+lastError,ex); }
            if(msg is not JsonObject) throw new IOException("Codex trả thông điệp không hợp lệ. "+lastError);
            if(msg["id"]!=null && msg["method"]!=null)
            {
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
            var reply=await Next();
            if ((int?)reply["id"]!=id) continue;
            if(reply["error"]!=null) throw new IOException(reply["error"]!.ToString());
            return reply["result"]!;
        }
    }
    public async Task<List<Model>> Connect()
    {
        await Call("initialize",new {clientInfo=new {name="fth_host",version="0.1.0"}});
        await Send(new {method="initialized"});
        var account=await Call("account/read",new {refreshToken=false});
        if((string?)account["account"]?["type"]!="chatgpt") throw new IOException("Cần đăng nhập Codex bằng ChatGPT.");
        List<Model> models=[];
        string? cursor=null;
        do
        {
            var page=await Call("model/list",new {cursor});
            models.AddRange(Model.ParseModels(page["data"] as JsonArray));
            cursor=(string?)page["nextCursor"];
        } while(cursor!=null);
        if(models.Count==0) throw new IOException("Không có model hỗ trợ chọn mức suy luận.");
        return models;
    }

    public async Task<string> Turn(string model,string effort,string prompt,bool edit,Conversation? session,Action<string>? stream)
    {
        string? thread=edit?null:session?.Thread;
        if(thread==null)
        {
            var t=await Call("thread/start",new {model, modelProvider="openai", cwd=root, ephemeral=true,
                sandbox="read-only",approvalPolicy="never",
                developerInstructions="Chỉ trả lời bằng văn bản, không dùng công cụ, không ghi tệp. Mọi đề xuất đều chờ tác giả duyệt."});
            if((string?)t["sandbox"]?["type"]!="readOnly" || (bool?)t["sandbox"]?["networkAccess"]!=false ||
               (string?)t["modelProvider"]!="openai" || (string?)t["approvalPolicy"]!="never")
                throw new IOException("Codex không xác nhận phiên OpenAI chỉ đọc, không mạng và không cấp quyền.");
            if((string?)t["model"]!=model) throw new IOException($"Model thực tế khác lựa chọn · {t["model"]}");
            thread=t["thread"]!["id"]!.ToString();
            if(!edit) session!.Thread=thread;
        }
        var field=new {type="string"};
        var schema=new {type="object",properties=new {target=field,basis=field,replacement=field},
            required=new[]{"target","basis","replacement"},additionalProperties=false};
        var start=await Call("turn/start",new {threadId=thread,model,effort,
            input=new[]{new {type="text",text=prompt}},outputSchema=edit?schema:null});
        var id=start["turn"]!["id"]!.ToString();
        string answer="", error="";
        var streamed=new StringBuilder();
        while(true)
        {
            var msg=await Next();
            var p=msg["params"];
            if ((string?)p?["threadId"]!=thread) continue;
            switch((string?)msg["method"])
            {
                case "item/agentMessage/delta" when !edit && ((string?)p?["turnId"])==id:
                    if((string?)p?["delta"] is string delta){streamed.Append(delta);stream?.Invoke(delta);}
                    break;
                case "error": error=p?["error"]?.ToString()??""; break;
                case "item/completed" when (((string?)p?["turnId"])==id && ((string?)p?["item"]?["type"])=="agentMessage"):
                    answer=(string?)p?["item"]?["text"]??answer; break;
                case "turn/completed" when (((string?)p?["turn"]?["id"])==id):
                    var turn=p!["turn"]!;
                    if(string.IsNullOrWhiteSpace(answer) && !edit && streamed.Length>0) answer=streamed.ToString();
                    if((string?)turn["status"]!="completed" || string.IsNullOrWhiteSpace(answer))
                        throw new IOException($"Codex {turn["status"]} {turn["error"]} {error}");
                    return answer;
            }
        }
    }
}
