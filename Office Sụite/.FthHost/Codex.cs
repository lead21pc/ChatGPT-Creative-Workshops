sealed class Codex : IDisposable
{
    readonly Process? process;
    readonly Func<Task<string?>> readLine;
    readonly Func<string,Task> writeLine;
    readonly Action killProcess;
    readonly Func<bool> isAlive;
    readonly Queue<JsonNode> pendingEvents=new();
    readonly Dictionary<string,string> threadModels=new(StringComparer.Ordinal);
    int serial;
    bool killed;
    Func<ToolCall,CancellationToken,Task<ToolResult>>? onToolCall;
    Action? onContextInvalidated;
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
        killProcess=()=>{ killed=true; try{ if(!process.HasExited) process.Kill(true); }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){} };
        isAlive=()=>!process.HasExited;
    }
    internal Codex(string root,Func<Task<string?>> readLine,Func<string,Task> writeLine,Action? kill=null,Func<bool>? alive=null)
    {
        this.root=root;this.readLine=readLine;this.writeLine=writeLine;
        killProcess=()=>{ killed=true; kill?.Invoke(); };
        isAlive=alive??(()=>true);
    }
    string lastError="";

    public bool Alive=>!killed && isAlive();
    public void Dispose()
    {
        if(process==null)return;
        try { if (isAlive()) process.Kill(true); }
        catch(InvalidOperationException) {}
        catch(System.ComponentModel.Win32Exception) { process.StandardInput.Close(); }
        finally { killed=true; process.Dispose(); }
    }
    Task Send(object message,CancellationToken ct=default)=>writeLine(JsonSerializer.Serialize(message)).WaitAsync(ct);

    async Task SendToolOutcome(JsonNode? rpcId,ToolCall call,CancellationToken ct)
    {
        if(onToolCall==null) {
            await Send(new {id=rpcId,error=new {code=-32601,message="Không cho phép công cụ hoặc cấp quyền."}},ct);
            return;
        }
        var outcome=await onToolCall(call,ct);
        await Send(new {
            id=rpcId,
            result=new {
                success=outcome.Success,
                contentItems=new[]{new {type="inputText",text=outcome.Content}}
            }
        },ct);
    }

    async Task<JsonNode> ReadIncoming(CancellationToken ct=default)
    {
        while(true)
        {
            ct.ThrowIfCancellationRequested();
            var line=await readLine().WaitAsync(ct) ?? throw new IOException(Ui.Text("Codex đã dừng. ")+lastError);
            if(string.IsNullOrWhiteSpace(line)) continue;
            JsonNode? msg;
            try { msg=JsonNode.Parse(line); }
            catch(JsonException ex) { throw new IOException(Ui.Text("Codex trả JSON không hợp lệ. ")+lastError,ex); }
            if(msg is not JsonObject) throw new IOException(Ui.Text("Codex trả thông điệp không hợp lệ. ")+lastError);
            var msgThread=(string?)msg["params"]?["threadId"];
            if(((string?)msg["method"] is "thread/compacted" or "thread/contextCompacted" || ((string?)msg["params"]?["item"]?["type"])=="contextCompaction") &&
               onContextInvalidated!=null && (msgThread==null || msgThread==brokerThread))
                onContextInvalidated();
            if(msg["id"]!=null && msg["method"]!=null)
            {
                if((string?)msg["method"]=="item/tool/call" && onToolCall!=null &&
                   msgThread==brokerThread &&
                   ((string?)msg["params"]?["tool"])?.StartsWith("fth_",StringComparison.Ordinal)==true && msg["params"]?["namespace"]==null)
                {
                    if(brokerTurn==null) return msg;
                    if((string?)msg["params"]?["turnId"]==brokerTurn) {
                        var call=new ToolCall(msg["id"]!.ToString(),(string)msg["params"]!["tool"]!,msg["params"]?["arguments"]??new JsonObject());
                        await SendToolOutcome(msg["id"],call,ct);
                        continue;
                    }
                }
                await Send(new {id=msg["id"],error=new {code=-32601,message="Không cho phép công cụ hoặc cấp quyền."}},ct);
                continue;
            }
            return msg;
        }
    }
    async Task<JsonNode> NextEvent(CancellationToken ct=default)
    {
        while(true)
        {
            ct.ThrowIfCancellationRequested();
            var msg=pendingEvents.Count>0?pendingEvents.Dequeue():await ReadIncoming(ct);
            if(msg["id"]!=null && msg["method"]!=null)
            {
                if((string?)msg["method"]=="item/tool/call" && onToolCall!=null &&
                   (string?)msg["params"]?["threadId"]==brokerThread &&
                   brokerTurn!=null && (string?)msg["params"]?["turnId"]==brokerTurn &&
                   ((string?)msg["params"]?["tool"])?.StartsWith("fth_",StringComparison.Ordinal)==true && msg["params"]?["namespace"]==null)
                {
                    var call=new ToolCall(msg["id"]!.ToString(),(string)msg["params"]!["tool"]!,msg["params"]?["arguments"]??new JsonObject());
                    await SendToolOutcome(msg["id"],call,ct);
                    continue;
                }
                await Send(new {id=msg["id"],error=new {code=-32601,message="Không cho phép công cụ hoặc cấp quyền."}},ct);
                continue;
            }
            return msg;
        }
    }
    async Task<JsonNode> Call(string method,object args,CancellationToken ct=default)
    {
        int id=++serial;
        try {
            await Send(new {method,id,@params=args},ct);
            while(true)
            {
                var reply=await ReadIncoming(ct);
                if(reply["method"]!=null || (int?)reply["id"]!=id){pendingEvents.Enqueue(reply);continue;}
                if(reply["error"]!=null) throw new IOException(reply["error"]!.ToString());
                return reply["result"]!;
            }
        } catch(OperationCanceledException) {
            killProcess();
            throw;
        }
    }

    public async Task<IReadOnlyList<ProviderModel>> Connect(CancellationToken ct=default)
    {
        await Call("initialize",new {clientInfo=new {name="fth_host",version="0.1.0"},capabilities=new {experimentalApi=true}},ct);
        await Send(new {method="initialized"},ct);
        var account=await Call("account/read",new {refreshToken=false},ct);
        if((string?)account["account"]?["type"]!="chatgpt") throw new IOException(Ui.Text("Cần đăng nhập Codex bằng ChatGPT."));
        List<ProviderModel> models=[];
        string? cursor=null;
        do
        {
            var page=await Call("model/list",new {cursor},ct);
            models.AddRange(CodexCliProvider.ParseModels(page["data"] as JsonArray));
            cursor=(string?)page["nextCursor"];
        } while(cursor!=null);
        if(models.Count==0) throw new IOException(Ui.Text("Không có model hỗ trợ chọn mức suy luận."));
        return models;
    }

    public async Task<string> CreateSessionAsync(ProviderSessionRequest request,CancellationToken ct=default)
    {
        object[]? dynamicTools=request.Edit?null:request.Tools.Select(t=>(object)new {
            type="function",name=t.Name,description=t.Description,inputSchema=t.InputSchema
        }).ToArray();
        var t=await Call("thread/start",new {
            model=request.Model,
            modelProvider="openai",
            cwd=request.Root,
            ephemeral=true,
            sandbox="read-only",
            approvalPolicy="never",
            environments=request.Edit?null:Array.Empty<object>(),
            dynamicTools,
            config=request.Edit?null:new Dictionary<string,object>{["tool_output_token_limit"]=1000000,["web_search"]="disabled"},
            developerInstructions=request.Instructions
        },ct);
        if((string?)t["sandbox"]?["type"]!="readOnly" || (bool?)t["sandbox"]?["networkAccess"]!=false ||
           (string?)t["modelProvider"]!="openai" || (string?)t["approvalPolicy"]!="never")
            throw new IOException(Ui.Text("Codex không xác nhận phiên OpenAI chỉ đọc, không mạng và không cấp quyền."));
        var actualModel=(string?)t["model"]??"";
        if(actualModel!=request.Model) throw new IOException(Ui.Format("Model thực tế khác lựa chọn · {0}",actualModel));
        if(!request.Edit) Semantic.Confirm(t,request.Root);
        var thread=t["thread"]!["id"]!.ToString();
        threadModels[thread]=actualModel;
        return thread;
    }

    public Task CloseSessionAsync(string sessionId,CancellationToken ct=default)
    {
        threadModels.Remove(sessionId);
        return Task.CompletedTask;
    }

    public async Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest request,CancellationToken ct=default)
    {
        var thread=request.Edit
            ?await CreateSessionAsync(new ProviderSessionRequest(request.Root,request.Model,true,request.Instructions,[]),ct)
            :request.SessionId??throw new IOException("Phiên Codex chưa được khởi tạo.");
        var actualModel=threadModels.GetValueOrDefault(thread,request.Model);

        onToolCall=request.Edit?null:request.OnToolCall;
        onContextInvalidated=request.Edit?null:request.OnContextInvalidated;
        brokerThread=request.Edit?null:thread;
        brokerTurn=null;
        try {
            var start=await Call("turn/start",new {
                threadId=thread,
                model=request.Model,
                effort=request.Reasoning,
                environments=request.Edit?null:Array.Empty<object>(),
                input=new[]{new {type="text",text=request.Prompt}},
                outputSchema=request.Edit?request.OutputSchema:null
            },ct);
            var id=start["turn"]!["id"]!.ToString();
            brokerTurn=request.Edit?null:id;
            string answer="", error="";
            var streamed=new StringBuilder();
            while(true)
            {
                var msg=await NextEvent(ct);
                var p=msg["params"];
                if ((string?)p?["threadId"]!=thread) continue;
                if(!request.Edit && (string?)msg["method"]=="item/started" &&
                   (string?)p?["item"]?["type"] is "commandExecution" or "fileChange") {
                    killProcess();
                    throw new IOException(Ui.Text("Phiên broker phát sinh công cụ native; đã dừng kết nối."));
                }
                switch((string?)msg["method"])
                {
                    case "item/agentMessage/delta" when !request.Edit && ((string?)p?["turnId"])==id:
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
                        return new ProviderTurnResult(answer,actualModel);
                }
            }
        } catch(OperationCanceledException) {
            killProcess();
            throw;
        } finally {
            onToolCall=null;onContextInvalidated=null;brokerThread=brokerTurn=null;
        }
    }

    public async Task<string> Turn(string model,string effort,string prompt,bool edit,Conversation? session,Action<string>? stream,string? stateDirectory=null,CancellationToken ct=default)
    {
        using var adapter=new CodexCliProvider(this,ownsClient:false);
        var modelInfo=new ProviderModel(model,string.IsNullOrEmpty(effort)?[]:[effort],effort);
        return await Semantic.RunTurnAsync(adapter,root,modelInfo,effort,prompt,edit,session,ct,stream,stateDirectory);
    }
}

sealed class CodexCliProvider : IFthProvider
{
    readonly Codex codex;
    readonly bool ownsClient;

    public string Id => "codex";
    public string DisplayName => "Codex";
    public ProviderCapabilities Capabilities { get; } = new(
        StructuredToolLoop: true,
        ToolIsolation: true,
        ActualModelIdentity: true,
        Cancellation: true,
        ContextContinuity: true,
        StructuredOutput: true,
        ModelDiscovery: true,
        ReasoningControl: true);

    public bool Alive => codex.Alive;

    public CodexCliProvider(string root) : this(new Codex(root), ownsClient: true) { }

    internal CodexCliProvider(Codex codex, bool ownsClient = true)
    {
        this.codex = codex;
        this.ownsClient = ownsClient;
    }

    internal CodexCliProvider(string root, Func<Task<string?>> readLine, Func<string, Task> writeLine, Action? kill = null, Func<bool>? alive = null)
        : this(new Codex(root, readLine, writeLine, kill, alive), ownsClient: true)
    {
    }

    public Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct = default) => codex.Connect(ct);

    public Task<string> CreateSessionAsync(ProviderSessionRequest request, CancellationToken ct = default) =>
        codex.CreateSessionAsync(request, ct);

    public Task CloseSessionAsync(string sessionId, CancellationToken ct = default) =>
        codex.CloseSessionAsync(sessionId, ct);

    public Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest request, CancellationToken ct = default) =>
        codex.RunTurnAsync(request, ct);

    public void Dispose()
    {
        if(ownsClient) codex.Dispose();
    }

    public static List<ProviderModel> ParseModels(JsonArray? data)
    {
        List<ProviderModel> models=[];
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
