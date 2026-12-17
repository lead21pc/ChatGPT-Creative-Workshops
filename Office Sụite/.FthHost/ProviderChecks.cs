using System.Net;
using System.Net.Http;

static class ProviderChecks
{
    sealed class MockHttpHandler(Func<HttpRequestMessage,string,CancellationToken,Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            var body=request.Content!=null?await request.Content.ReadAsStringAsync(cancellationToken):"";
            return await handle(request,body,cancellationToken);
        }
    }

    sealed class FakeProvider(
        string id,
        string displayName,
        ProviderCapabilities capabilities,
        Func<CancellationToken,Task<IReadOnlyList<ProviderModel>>> connect,
        Func<ProviderTurnRequest,CancellationToken,Task<ProviderTurnResult>> runTurn) : IFthProvider
    {
        public string Id=>id;
        public string DisplayName=>displayName;
        public ProviderCapabilities Capabilities=>capabilities;
        public bool Alive {get;set;}=true;
        public bool Disposed {get;private set;}
        public int CreateSessionCalls {get;private set;}
        public int RunTurnCalls {get;private set;}
        public Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct=default)=>connect(ct);
        public Task<string> CreateSessionAsync(ProviderSessionRequest request,CancellationToken ct=default)
        {
            CreateSessionCalls++;
            return Task.FromResult("sess-"+CreateSessionCalls);
        }
        public Task CloseSessionAsync(string sessionId,CancellationToken ct=default)=>Task.CompletedTask;
        public Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest request,CancellationToken ct=default)
        {
            RunTurnCalls++;
            return runTurn(request,ct);
        }
        public void Dispose(){Disposed=true;Alive=false;}
    }

    static HttpResponseMessage JsonResponse(HttpStatusCode code,object payload)=>
        new(code){Content=new StringContent(JsonSerializer.Serialize(payload),Encoding.UTF8,"application/json")};

    static string? RealFthRoot()
    {
        var real=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),@"CI Versioning Audit & Changelog\Project Feather Core");
        return Directory.Exists(real)?real:null;
    }

    static string PrepareFthFixture(string dir)
    {
        var real=RealFthRoot();
        if(real!=null) return real;
        var root=Directory.CreateDirectory(Path.Combine(dir,"fth-fixture")).FullName;
        foreach(var file in new[]{"AGENTS.md"}) {
            var full=Path.Combine(root,file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full,"# Control "+file);
        }
        File.WriteAllText(Path.Combine(root,"00_AETHERFIRE_CONSOLIDATION_INDEX.md"),"# Index\n<!-- BEGIN GENERATED MODULE CATALOG -->\n<!-- END GENERATED MODULE CATALOG -->");
        File.WriteAllText(Path.Combine(root,"92_OPEN_ISSUES_CURRENT.md"),"# Open Issues\n");
        return root;
    }

    public static int Run()
    {
        var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","provider-"+Guid.NewGuid().ToString("N"))).FullName;
        var log=new StringBuilder();
        try {
            RunAsync(dir,log).GetAwaiter().GetResult();
            return 0;
        } catch(Exception ex) {
            log.AppendLine(ex.ToString());
            return 1;
        } finally {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.WriteAllText(Path.Combine(dir,"..","provider-test.log"),log.ToString());
        }
    }

    static async Task RunAsync(string dir,StringBuilder log)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);log.AppendLine(name+" PASS");}
        async Task RejectAsync(Func<Task> action,string name)
        {
            try { await action(); }
            catch(Exception) { Check(true,name); return; }
            throw new Exception(name);
        }

        var root=PrepareFthFixture(dir);
        var controlsDir=Directory.CreateDirectory(Path.Combine(dir,"controls-copy")).FullName;
        foreach(var file in new[]{"AGENTS.md"}) {
            var full=Path.Combine(controlsDir,file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full,"control");
        }

        // 1. Provider/Model/Reasoning binding & no hardcoded authority & RestoreChats isolation
        {
            var bCodex=Semantic.Binding(controlsDir,"codex","m1","low");
            var bOpenAi=Semantic.Binding(controlsDir,"openai","m1","low");
            var bModel=Semantic.Binding(controlsDir,"openai","m2","low");
            var bReason=Semantic.Binding(controlsDir,"openai","m1","");
            Check(bCodex!=bOpenAi && bOpenAi!=bModel && bOpenAi!=bReason,"Provider/Model/Reasoning change binding");
            await RejectAsync(()=>{ _=Semantic.Binding(controlsDir,"","m1",""); return Task.CompletedTask; },"Empty provider rejected from Binding");

            var conv=new Conversation("Bind",new ProviderModel("m1",["low"],"low")){ProviderId="codex",Thread="thr-1"};
            conv.Trace.Add("trace-1");
            Semantic.Bind(conv,controlsDir,"openai","m1","low");
            Check(conv.Thread==null && conv.Trace.Count==0 && conv.ProviderId=="openai","Switching provider clears Thread and Trace");

            var list=new List<ProviderModel>{new("other",[],""),new("gpt-6.1-sol",[],"")};
            Check(ProviderModel.Choose(list,"missing").Name=="other","ProviderModel.Choose does not hardcode gpt-6.1-sol");

            var restoreRoot=Directory.CreateDirectory(Path.Combine(dir,"restore-root")).FullName;
            var restoreDb=Path.Combine(dir,"restore-db");
            using(var store=new SemanticStateStore(restoreRoot,restoreDb)) {
                store.Save("chat","legacy-1",new {id="legacy-1",title="Legacy",model="m-codex",log=new[]{new Message("Codex","legacy-ok")}},"ANSWER_COMMIT");
                store.Save("chat","openai-1",new {id="openai-1",title="OpenAI",provider="openai",model="m-openai",log=new[]{new Message(Message.Assistant,"openai-ok")}},"ANSWER_COMMIT");
            }
            var codexRestored=Host.RestoreChats(restoreRoot,"codex",[new ProviderModel("m-codex",[],""),new ProviderModel("m-openai",[],"")],restoreDb);
            var openAiRestored=Host.RestoreChats(restoreRoot,"openai",[new ProviderModel("m-codex",[],""),new ProviderModel("m-openai",[],"")],restoreDb);
            Check(codexRestored.Count==1 && codexRestored[0].SemanticId=="legacy-1","RestoreChats maps legacy no-provider chat to codex");
            Check(openAiRestored.Count==1 && openAiRestored[0].SemanticId=="openai-1","RestoreChats isolates provider chats");
        }

        // 2. Fail-closed capability gates
        {
            var capsBase=new ProviderCapabilities(true,true,true,true,true,true,true,true);
            var model=new ProviderModel("m1",["low"],"low",SupportsStructuredOutput:true);
            foreach(var (label,caps) in new[]{
                ("StructuredToolLoop",capsBase with {StructuredToolLoop=false}),
                ("ToolIsolation",capsBase with {ToolIsolation=false}),
                ("ActualModelIdentity",capsBase with {ActualModelIdentity=false}),
                ("Cancellation",capsBase with {Cancellation=false})
            }) {
                var fake=new FakeProvider("fake","Fake",caps,
                    _=>Task.FromResult<IReadOnlyList<ProviderModel>>([model]),
                    (_, _)=>Task.FromResult(new ProviderTurnResult("x","m1")));
                var sess=new Conversation("Gate",model,providerId:"fake");
                await RejectAsync(()=>Semantic.RunTurnAsync(fake,root,model,"low","hi",false,sess,stateDirectory:Path.Combine(dir,"gate-"+label)),
                    "Fail-closed semantic blocks missing "+label);
                Check(fake.CreateSessionCalls==0 && fake.RunTurnCalls==0,"Blocked semantic never calls provider "+label);
            }
            var noStruct=new FakeProvider("fake-nostruct","FakeNoStruct",capsBase with {StructuredOutput=false},
                _=>Task.FromResult<IReadOnlyList<ProviderModel>>([model]),
                (_, _)=>Task.FromResult(new ProviderTurnResult("x","m1")));
            await RejectAsync(()=>TransportTurn(noStruct,root,model,"low","edit",true,null),"Fail-closed edit blocks missing StructuredOutput");
            var modelNoStruct=new ProviderModel("m-ns",[],"",SupportsStructuredOutput:false);
            var capOk=new FakeProvider("fake-mns","FakeMNS",capsBase,
                _=>Task.FromResult<IReadOnlyList<ProviderModel>>([modelNoStruct]),
                (_, _)=>Task.FromResult(new ProviderTurnResult("x","m-ns")));
            await RejectAsync(()=>TransportTurn(capOk,root,modelNoStruct,"","edit",true,null),"Fail-closed edit blocks model SupportsStructuredOutput=false");
        }

        // 3. OpenAI Responses HTTP adapter round trip, isolation, mismatch, cancellation, no cross-turn reuse
        {
            int round=0;
            var capturedBodies=new List<JsonObject>();
            var deliveries=new List<string>();
            var handler=new MockHttpHandler(async (req,body,ct)=>{
                if(req.Method==HttpMethod.Get && req.RequestUri!.AbsolutePath=="/v1/models") {
                    return JsonResponse(HttpStatusCode.OK,new {
                        data=new object[]{
                            new {id="whisper-1",created=10},
                            new {id="gpt-6.1-sol",created=20},
                            new {id="gpt-reason",created=30,supported_reasoning_efforts=new[]{"low","high"},default_reasoning_effort="low"}
                        }
                    });
                }
                if(req.Method==HttpMethod.Post && req.RequestUri!.AbsolutePath=="/v1/responses") {
                    var parsed=JsonNode.Parse(body)!.AsObject();
                    capturedBodies.Add(parsed);
                    var modelName=(string?)parsed["model"]??"";
                    if(modelName=="mismatch-model")
                        return JsonResponse(HttpStatusCode.OK,new {model="other-model",status="completed",output=new[]{new {type="message",content=new[]{new {type="output_text",text="ok"}}}}});
                    if(modelName=="native-tool-model")
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,status="completed",output=new[]{new {type="web_search_call",id="ws_1"}}});
                    if(modelName=="slow-model") {
                        await Task.Delay(TimeSpan.FromSeconds(5),ct);
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,status="completed",output=Array.Empty<object>()});
                    }
                    if(parsed["tool_choice"]?.ToString()=="none") {
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,status="completed",output=new[]{new {type="message",content=new[]{new {type="output_text",text="{\"target\":\"a.md\",\"basis\":\"h\",\"replacement\":\"r\"}"}}}}});
                    }
                    round++;
                    var inputArr=parsed["input"]!.AsArray();
                    // Verify bare rs_bare is NOT replayed, while encrypted rs_enc IS replayed
                    Check(!inputArr.Any(x=>(string?)x?["id"]=="rs_bare"),"OpenAI strips bare reasoning item");
                    if(round==1) {
                        return JsonResponse(HttpStatusCode.OK,new {
                            model=modelName,status="completed",
                            output=new object[]{
                                new {id="rs_bare",type="reasoning",summary=Array.Empty<object>()},
                                new {id="rs_enc",type="reasoning",summary=Array.Empty<object>(),encrypted_content="enc-blob"},
                                new {type="function_call",call_id="c1",name="fth_fixture_plan",arguments="{\"direct\":[],\"conditions\":{},\"basis\":\"ok\"}"}
                            }
                        });
                    }
                    if(round==2) {
                        Check(inputArr.Any(x=>(string?)x?["id"]=="rs_enc"),"OpenAI replays encrypted reasoning item");
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,status="completed",output=new[]{new {type="function_call",call_id="c2",name="fth_fixture_read",arguments="{\"relative_path\":\"AGENTS.md\",\"read_mode\":\"FULL_FILE\"}"}}});
                    }
                    if(round==3) {
                        var outNode=JsonNode.Parse((string)inputArr.Last(x=>(string?)x?["type"]=="function_call_output")!["output"]!)!;
                        Check((bool?)outNode["reused"]!=true,"OpenAI turn checks fresh delivery");
                        deliveries.Add((string)outNode["delivery_id"]!);
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,status="completed",output=new[]{new {type="function_call",call_id="c3",name="fth_fixture_ack",arguments=JsonSerializer.Serialize(new {delivery_id=outNode["delivery_id"],terminal_token=outNode["terminal_token"]})}}});
                    }
                    if(round==4) {
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,status="completed",output=new[]{new {type="function_call",call_id="c4",name="fth_fixture_read",arguments="{\"relative_path\":\"00_AETHERFIRE_CONSOLIDATION_INDEX.md\",\"read_mode\":\"FULL_FILE\"}"}}});
                    }
                    if(round==5) {
                        var outNode=JsonNode.Parse((string)inputArr.Last(x=>(string?)x?["type"]=="function_call_output")!["output"]!)!;
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,status="completed",output=new[]{new {type="function_call",call_id="c5",name="fth_fixture_ack",arguments=JsonSerializer.Serialize(new {delivery_id=outNode["delivery_id"],terminal_token=outNode["terminal_token"]})}}});
                    }
                    if(round==6) {
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,status="completed",output=new[]{new {type="function_call",call_id="c6",name="fth_fixture_submit",arguments="{\"revision\":1,\"answer\":\"openai-fth-ok\"}"}}});
                    }
                    return JsonResponse(HttpStatusCode.OK,new {model=modelName,status="completed",output=new[]{new {type="message",content=new[]{new {type="output_text",text="openai-fth-ok"}}}}});
                }
                return JsonResponse(HttpStatusCode.NotFound,new {});
            });

            using var provider=new OpenAiResponsesProvider(new Uri("http://127.0.0.1:9999/v1"),()=>"sk-test-openai-1234567890",handler);
            var models=await provider.ConnectAsync();
            Check(models.Count==2 && models.All(m=>m.Name!="whisper-1"),"OpenAI filters non-text models");
            var plainModel=models.Single(m=>m.Name=="gpt-6.1-sol");
            var reasonModel=models.Single(m=>m.Name=="gpt-reason");
            Check(!plainModel.HasReasoning && reasonModel.HasReasoning && reasonModel.ReasoningLevels.SequenceEqual(["low","high"]),"OpenAI does not fake reasoning capability");

            var stateDir=Path.Combine(dir,"openai-state");
            var conv=new Conversation("OpenAI FTH",plainModel,providerId:"openai");
            var ans=await TransportTurn(provider,root,plainModel,"","prompt 1",false,conv,stateDirectory:stateDir);
            Check(ans=="openai-fth-ok","OpenAI Responses adapter tool loop completes");
            Check((bool)capturedBodies[0]["store"]! ==false && (bool)capturedBodies[0]["stream"]! ==false && capturedBodies[0]["reasoning"]==null,"OpenAI stateless store=false and omits reasoning when unsupported");
            Check(capturedBodies[0]["tools"]!.AsArray().All(t=>(bool?)t!["strict"]==false),"OpenAI sets tools[].strict=false");
            Check(conv.Delivery==null,"OpenAI ContextContinuity=false disables cross-turn reuse");

            round=0;
            await TransportTurn(provider,root,plainModel,"","prompt 2",false,conv,stateDirectory:stateDir);
            Check(deliveries.Count==2 && deliveries[0]!=deliveries[1],"OpenAI 2nd turn delivers fresh source without cross-turn ACK reuse");

            var editAns=await TransportTurn(provider,root,plainModel,"","edit",true,null);
            Check(editAns.Contains("\"replacement\"") && capturedBodies[^1]["text"]?["format"]?["strict"]?.GetValue<bool>()==true,"OpenAI Edit mode uses strict json_schema");

            await RejectAsync(()=>TransportTurn(provider,root,new ProviderModel("mismatch-model",[],""),"","p",false,new Conversation("M",plainModel),stateDirectory:stateDir),"OpenAI rejects actual model mismatch");
            await RejectAsync(()=>TransportTurn(provider,root,new ProviderModel("native-tool-model",[],""),"","p",false,new Conversation("N",plainModel),stateDirectory:stateDir),"OpenAI rejects native web_search_call");

            using var cts=new CancellationTokenSource(50);
            var slowConv=new Conversation("Slow",plainModel,providerId:"openai");
            await RejectAsync(()=>TransportTurn(provider,root,new ProviderModel("slow-model",[],""),"","p",false,slowConv,cts.Token,stateDirectory:stateDir),"OpenAI cancellation aborts in-flight HTTP call");
            Check(slowConv.StateStore!.All("turn").Any(t=>(string?)t["status"]=="INTERRUPTED"),"OpenAI canceled turn marks INTERRUPTED");
            slowConv.StateStore?.Dispose();
            conv.StateStore?.Dispose();
        }

        // 4. Anthropic HTTP adapter round trip, isolation, compaction, mismatch, cancellation, history coalescing
        {
            int round=0;
            var capturedBodies=new List<JsonObject>();
            var handler=new MockHttpHandler(async (req,body,ct)=>{
                Check(req.Headers.Contains("x-api-key") && req.Headers.GetValues("anthropic-version").Single()=="2023-06-01","Anthropic headers present");
                if(req.Method==HttpMethod.Get && req.RequestUri!.PathAndQuery.StartsWith("/v1/models",StringComparison.Ordinal)) {
                    if(!req.RequestUri.Query.Contains("after_id",StringComparison.Ordinal)) {
                        return JsonResponse(HttpStatusCode.OK,new {
                            data=new object[]{
                                new {id="claude-retired",lifecycle="retired",capabilities=new {effort=new {supported=false},structured_outputs=new {supported=false}}},
                                new {id="claude-sonnet-5-5",display_name="Claude Sonnet 5.5",max_tokens=128000,lifecycle="active",capabilities=new {effort=new {supported=true,low=new {supported=true},medium=new {supported=true},high=new {supported=true}},structured_outputs=new {supported=true}}}
                            },
                            has_more=true,last_id="claude-sonnet-5-5"
                        });
                    }
                    return JsonResponse(HttpStatusCode.OK,new {
                        data=new object[]{
                            new {id="claude-plain",display_name="Claude Plain",max_tokens=16384,lifecycle="active",capabilities=new {effort=new {supported=false},structured_outputs=new {supported=false}}}
                        },
                        has_more=false,last_id="claude-plain"
                    });
                }
                if(req.Method==HttpMethod.Post && req.RequestUri!.AbsolutePath=="/v1/messages") {
                    var parsed=JsonNode.Parse(body)!.AsObject();
                    capturedBodies.Add(parsed);
                    Check(parsed["thinking"]==null && parsed["server_tools"]==null && parsed["mcp_servers"]==null,"Anthropic never disables thinking or sends server_tools");
                    var modelName=(string?)parsed["model"]??"";
                    if(modelName=="mismatch-model")
                        return JsonResponse(HttpStatusCode.OK,new {model="claude-other",stop_reason="end_turn",content=new[]{new {type="text",text="ok"}}});
                    if(modelName=="server-tool-model")
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="end_turn",content=new[]{new {type="server_tool_use",id="srv_1",name="web_search"}}});
                    if(modelName=="compact-model")
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="end_turn",content=new[]{new {type="compaction",content="summary"}}});
                    if(modelName=="no-submit-model")
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="end_turn",content=new[]{new {type="text",text="free text without submit"}}});
                    if(modelName=="slow-model") {
                        await Task.Delay(TimeSpan.FromSeconds(5),ct);
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="end_turn",content=Array.Empty<object>()});
                    }
                    if(parsed["tools"]==null) {
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="end_turn",content=new[]{new {type="text",text="{\"target\":\"a.md\",\"basis\":\"h\",\"replacement\":\"r\"}"}}});
                    }
                    round++;
                    var msgs=parsed["messages"]!.AsArray();
                    if(round==1) {
                        // History had leading assistant + consecutive users -> coalesced to single user
                        Check(msgs.Count==1 && (string?)msgs[0]!["role"]=="user","Anthropic normalizes alternating user/assistant history");
                        return JsonResponse(HttpStatusCode.OK,new {
                            model=modelName,stop_reason="tool_use",
                            content=new object[]{
                                new {type="thinking",thinking="reason",signature="sig-1"},
                                new {type="tool_use",id="tu_1",name="fth_fixture_plan",input=new {direct=Array.Empty<string>(),conditions=new {},basis="ok"}}
                            }
                        });
                    }
                    if(round==2) {
                        var echoed=msgs[1]!["content"]!.AsArray();
                        Check((string?)echoed[0]!["type"]=="thinking" && (string?)echoed[0]!["signature"]=="sig-1","Anthropic echoes thinking block verbatim");
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="tool_use",content=new[]{new {type="tool_use",id="tu_2",name="fth_fixture_read",input=new {relative_path="AGENTS.md",read_mode="FULL_FILE"}}}});
                    }
                    if(round==3) {
                        var outNode=JsonNode.Parse((string)msgs[^1]!["content"]![0]!["content"]!)!;
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="tool_use",content=new[]{new {type="tool_use",id="tu_3",name="fth_fixture_ack",input=new {delivery_id=outNode["delivery_id"],terminal_token=outNode["terminal_token"]}}}});
                    }
                    if(round==4) {
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="tool_use",content=new[]{new {type="tool_use",id="tu_4",name="fth_fixture_read",input=new {relative_path="00_AETHERFIRE_CONSOLIDATION_INDEX.md",read_mode="FULL_FILE"}}}});
                    }
                    if(round==5) {
                        var outNode=JsonNode.Parse((string)msgs[^1]!["content"]![0]!["content"]!)!;
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="tool_use",content=new[]{new {type="tool_use",id="tu_5",name="fth_fixture_ack",input=new {delivery_id=outNode["delivery_id"],terminal_token=outNode["terminal_token"]}}}});
                    }
                    if(round==6) {
                        return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="tool_use",content=new[]{new {type="tool_use",id="tu_6",name="fth_fixture_submit",input=new {revision=1,answer="anthropic-fth-ok"}}}});
                    }
                    return JsonResponse(HttpStatusCode.OK,new {model=modelName,stop_reason="end_turn",content=new[]{new {type="text",text="anthropic-fth-ok"}}});
                }
                return JsonResponse(HttpStatusCode.NotFound,new {});
            });

            using var provider=new AnthropicHttpProvider(new Uri("http://127.0.0.1:9998/v1"),()=>"sk-ant-test-12345678",handler);
            var models=await provider.ConnectAsync();
            Check(models.Count==2 && models.All(m=>m.Name!="claude-retired"),"Anthropic paginates models and skips retired");
            var sonnet=models.Single(m=>m.Name=="claude-sonnet-5-5");
            var plain=models.Single(m=>m.Name=="claude-plain");
            Check(sonnet.HasReasoning && sonnet.SupportsStructuredOutput==true && !plain.HasReasoning && plain.SupportsStructuredOutput==false,"Anthropic parses effort and structured_outputs capabilities");

            var stateDir=Path.Combine(dir,"anthropic-state");
            var conv=new Conversation("Anthropic FTH",sonnet,providerId:"anthropic");
            conv.Log.Add(new(Message.Assistant,"leading-stale"));
            conv.Log.Add(new("Tác giả","prior failed prompt"));
            var ans=await TransportTurn(provider,root,sonnet,"high","current prompt",false,conv,stateDirectory:stateDir);
            Check(ans=="anthropic-fth-ok" && (string?)capturedBodies[0]["output_config"]?["effort"]=="high","Anthropic adapter tool loop and effort work");
            Check(conv.Delivery==null,"Anthropic disables cross-turn ACK reuse");

            var editAns=await TransportTurn(provider,root,sonnet,"low","edit",true,null);
            Check(editAns.Contains("\"replacement\"") && capturedBodies[^1]["output_config"]?["format"]?["type"]?.ToString()=="json_schema","Anthropic Edit mode sets output_config.format");
            await RejectAsync(()=>TransportTurn(provider,root,plain,"","edit",true,null),"Anthropic blocks Edit on model without structured_outputs");

            await RejectAsync(()=>TransportTurn(provider,root,new ProviderModel("mismatch-model",[],""),"","p",false,new Conversation("M",sonnet),stateDirectory:stateDir),"Anthropic rejects model mismatch");
            await RejectAsync(()=>TransportTurn(provider,root,new ProviderModel("server-tool-model",[],""),"","p",false,new Conversation("S",sonnet),stateDirectory:stateDir),"Anthropic rejects server_tool_use");
            await RejectAsync(()=>TransportTurn(provider,root,new ProviderModel("no-submit-model",[],""),"","p",false,new Conversation("N",sonnet),stateDirectory:stateDir),"Anthropic blocks plain text without fth_fixture_submit");

            var compactConv=new Conversation("Compact",sonnet,providerId:"anthropic"){DeliveryThread="x"};
            await RejectAsync(()=>TransportTurn(provider,root,new ProviderModel("compact-model",[],""),"","p",false,compactConv,stateDirectory:stateDir),"Anthropic invalidates on compaction block");
            Check(compactConv.StateStore!.Journal("CONTEXT_INVALIDATE").Length==1,"Anthropic compaction emits CONTEXT_INVALIDATE");
            compactConv.StateStore?.Dispose();

            using var cts=new CancellationTokenSource(50);
            await RejectAsync(()=>TransportTurn(provider,root,new ProviderModel("slow-model",[],""),"","p",false,new Conversation("Slow",sonnet),cts.Token,stateDirectory:stateDir),"Anthropic cancellation works");
            conv.StateStore?.Dispose();
        }

        // 5. OpenAiCompatHttpProvider (Moonshot & Alibaba separate config, fallback, fail-closed 401, tool round trip)
        {
            Check(ProviderCatalog.Moonshot.Id=="moonshot" && ProviderCatalog.Alibaba.Id=="alibaba"
                && ProviderCatalog.Moonshot.DefaultBaseUrl!=ProviderCatalog.Alibaba.DefaultBaseUrl
                && ProviderCatalog.Moonshot.ApiKeyEnvVar!=ProviderCatalog.Alibaba.ApiKeyEnvVar
                && !ProviderCatalog.Moonshot.FallbackModels.Select(m=>m.Name).Intersect(ProviderCatalog.Alibaba.FallbackModels.Select(m=>m.Name)).Any(),
                "Moonshot and Alibaba keep separate configs and fallback models");

            int mode=0;
            int round=0;
            var handler=new MockHttpHandler((req,body,ct)=>{
                if(req.Method==HttpMethod.Get && req.RequestUri!.AbsolutePath.EndsWith("/models",StringComparison.Ordinal)) {
                    if(mode==0) return Task.FromResult(JsonResponse(HttpStatusCode.NotFound,new {error=new {message="no models endpoint"}}));
                    if(mode==1) return Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized,new {error=new {message="invalid key sk-leak-secret-123456789"}}));
                    return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {data=new[]{new {id="qwen3.5-plus"}}}));
                }
                if(req.Method==HttpMethod.Post && req.RequestUri!.AbsolutePath.EndsWith("/chat/completions",StringComparison.Ordinal)) {
                    var parsed=JsonNode.Parse(body)!.AsObject();
                    var modelName=(string?)parsed["model"]??"";
                    var msgs=parsed["messages"]!.AsArray();
                    if(modelName=="mismatch-model")
                        return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {model="other",choices=new[]{new {finish_reason="stop",message=new {role="assistant",content="ok"}}}}));
                    if(modelName=="non-fn-tool")
                        return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {model=modelName,choices=new[]{new {finish_reason="tool_calls",message=new {role="assistant",tool_calls=new[]{new {id="tc1",type="code_interpreter",function=new {name="x",arguments="{}"}}}}}}}));

                    round++;
                    if(round==1) {
                        return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {
                            model=modelName,
                            choices=new[]{new {finish_reason="tool_calls",message=new {
                                role="assistant",content=(string?)null,reasoning_content="thinking trace",
                                tool_calls=new object[]{
                                    new {id="tc_bad_tool",type="function",function=new {name="bash",arguments="{}"}},
                                    new {id="tc_bad_json",type="function",function=new {name="fth_fixture_plan",arguments="{bad-json"}},
                                    new {id="tc_1",type="function",function=new {name="fth_fixture_plan",arguments="{\"direct\":[],\"conditions\":{},\"basis\":\"ok\"}"}}
                                }
                            }}}
                        }));
                    }
                    if(round==2) {
                        var echoed=msgs.First(m=>(string?)m!["role"]=="assistant")!;
                        Check((string?)echoed["reasoning_content"]=="thinking trace","Compat echoes reasoning_content verbatim");
                        var toolMsgs=msgs.Where(m=>(string?)m!["role"]=="tool").ToArray();
                        Check(toolMsgs.Length==3 && ((string?)toolMsgs[0]!["content"])!.Contains("không được phép") && ((string?)toolMsgs[1]!["content"])!.Contains("JSON"),"Compat blocks disallowed tool and invalid JSON args cleanly");
                        return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {model=modelName,choices=new[]{new {finish_reason="tool_calls",message=new {role="assistant",tool_calls=new[]{new {id="tc_2",type="function",function=new {name="fth_fixture_read",arguments="{\"relative_path\":\"AGENTS.md\",\"read_mode\":\"FULL_FILE\"}"}}}}}}}));
                    }
                    if(round==3) {
                        var outNode=JsonNode.Parse((string)msgs[^1]!["content"]!)!;
                        return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {model=modelName,choices=new[]{new {finish_reason="tool_calls",message=new {role="assistant",tool_calls=new[]{new {id="tc_3",type="function",function=new {name="fth_fixture_ack",arguments=JsonSerializer.Serialize(new {delivery_id=outNode["delivery_id"],terminal_token=outNode["terminal_token"]})}}}}}}}));
                    }
                    if(round==4) {
                        return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {model=modelName,choices=new[]{new {finish_reason="tool_calls",message=new {role="assistant",tool_calls=new[]{new {id="tc_4",type="function",function=new {name="fth_fixture_read",arguments="{\"relative_path\":\"00_AETHERFIRE_CONSOLIDATION_INDEX.md\",\"read_mode\":\"FULL_FILE\"}"}}}}}}}));
                    }
                    if(round==5) {
                        var outNode=JsonNode.Parse((string)msgs[^1]!["content"]!)!;
                        return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {model=modelName,choices=new[]{new {finish_reason="tool_calls",message=new {role="assistant",tool_calls=new[]{new {id="tc_5",type="function",function=new {name="fth_fixture_ack",arguments=JsonSerializer.Serialize(new {delivery_id=outNode["delivery_id"],terminal_token=outNode["terminal_token"]})}}}}}}}));
                    }
                    if(round==6) {
                        return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {model=modelName,choices=new[]{new {finish_reason="tool_calls",message=new {role="assistant",tool_calls=new[]{new {id="tc_6",type="function",function=new {name="fth_fixture_submit",arguments="{\"revision\":1,\"answer\":\"compat-fth-ok\"}"}}}}}}}));
                    }
                    return Task.FromResult(JsonResponse(HttpStatusCode.OK,new {model=modelName,choices=new[]{new {finish_reason="stop",message=new {role="assistant",content="compat-fth-ok"}}}}));
                }
                return Task.FromResult(JsonResponse(HttpStatusCode.BadRequest,new {}));
            });

            using var moonshot=new OpenAiCompatHttpProvider(ProviderCatalog.Moonshot,new Uri("http://127.0.0.1:9997/v1"),()=>"sk-leak-secret-123456789",handler);
            var fallbackModels=await moonshot.ConnectAsync();
            Check(fallbackModels.Select(m=>m.Name).SequenceEqual(["kimi-k3","kimi-k3.1-pro"]),"Compat uses Moonshot fallback only on 404/405/501");

            mode=1;
            string? authErr=null;
            try { await moonshot.ConnectAsync(); }
            catch(Exception ex){ authErr=ex.Message; }
            Check(authErr!=null && !authErr.Contains("sk-leak-secret") && authErr.Contains("[REDACTED]"),"Compat 401 fails closed and redacts API key");

            mode=2;
            using var alibaba=new OpenAiCompatHttpProvider(ProviderCatalog.Alibaba,new Uri("http://127.0.0.1:9997/compatible-mode/v1"),()=>"sk-ali-test",handler);
            var aliModels=await alibaba.ConnectAsync();
            Check(aliModels.Single().Name=="qwen3.5-plus" && !alibaba.Capabilities.ReasoningControl,"Alibaba parses models and keeps ReasoningControl=false");

            var stateDir=Path.Combine(dir,"compat-state");
            var conv=new Conversation("Alibaba FTH",aliModels[0],providerId:"alibaba");
            var ans=await TransportTurn(alibaba,root,aliModels[0],"high","p",false,conv,stateDirectory:stateDir);
            Check(ans=="compat-fth-ok" && conv.Delivery==null,"Compat adapter tool loop completes without cross-turn reuse");

            await RejectAsync(()=>TransportTurn(alibaba,root,new ProviderModel("mismatch-model",[],""),"","p",false,new Conversation("M",aliModels[0]),stateDirectory:stateDir),"Compat rejects model mismatch");
            await RejectAsync(()=>TransportTurn(alibaba,root,new ProviderModel("non-fn-tool",[],""),"","p",false,new Conversation("NF",aliModels[0]),stateDirectory:stateDir),"Compat rejects non-function tool call");
            conv.StateStore?.Dispose();
        }

        // 6. CodexCliProvider cancellation + no-reasoning fake provider execution
        {
            var incoming=new Queue<string>();
            void Push(object obj)=>incoming.Enqueue(JsonSerializer.Serialize(obj));
            bool killCalled=false;
            using var codex=new CodexCliProvider(
                root,
                async ()=>{
                    while(incoming.Count==0) await Task.Delay(10);
                    return incoming.Dequeue();
                },
                line=>{
                    var msg=JsonNode.Parse(line)!;
                    var method=(string?)msg["method"];
                    var id=(int?)msg["id"];
                    if(method=="thread/start")
                        Push(new {id,result=new {thread=new {id="thr-cancel",environments=Array.Empty<object>()},cwd=root,runtimeWorkspaceRoots=Array.Empty<string>(),instructionSources=Array.Empty<string>(),sandbox=new {type="readOnly",networkAccess=false},modelProvider="openai",approvalPolicy="never",model="test"}});
                    return Task.CompletedTask;
                },
                kill:()=>killCalled=true);
            var conv=new Conversation("CodexCancel",new ProviderModel("test",["low"],"low"),providerId:"codex");
            using var cts=new CancellationTokenSource(80);
            await RejectAsync(()=>TransportTurn(codex,root,conv.Model!,"low","p",false,conv,cts.Token,stateDirectory:Path.Combine(dir,"codex-cancel")),
                "CodexCliProvider cancellation aborts turn");
            Check(killCalled && !codex.Alive,"CodexCliProvider cancellation kills transport and marks Alive=false");
            Check(conv.StateStore!.All("turn").Any(t=>(string?)t["status"]=="INTERRUPTED"),"CodexCliProvider canceled turn marks INTERRUPTED");
            conv.StateStore?.Dispose();
        }

        // 7. Base URL HTTPS enforcement & actual model mismatch on fake provider
        {
            await RejectAsync(()=>{ _=HttpProviderSupport.ResolveBaseUri("http://api.openai.com/v1",null,allowLoopback:false); return Task.CompletedTask; },"Non-loopback HTTP base URL rejected");
            Check(HttpProviderSupport.ResolveBaseUri("https://api.openai.com/v1/",null).AbsoluteUri=="https://api.openai.com/v1","HTTPS base URL normalized");

            var noReasonCaps=new ProviderCapabilities(true,true,true,true,false,false,true,false);
            var m=new ProviderModel("m-nr",[],"");
            var fakeMismatch=new FakeProvider("fake-mm","FakeMM",noReasonCaps,
                _=>Task.FromResult<IReadOnlyList<ProviderModel>>([m]),
                (_, _)=>Task.FromResult(new ProviderTurnResult("ok","different-model")));
            var mmConv=new Conversation("MM",m,providerId:"fake-mm");
            await RejectAsync(()=>Semantic.RunTurnAsync(fakeMismatch,root,m,"high","p",false,mmConv,stateDirectory:Path.Combine(dir,"mm-state")),"Actual model mismatch blocked at Semantic boundary");
            Check(mmConv.StateStore!.All("turn").All(t=>(string?)t["status"]!="ACCEPTED"),"Mismatch never commits answer");
            mmConv.StateStore?.Dispose();
        }
    }

    // M1 adapter contract fixtures use neutral tool names; production control-plane eligibility is tested by M3Checks.
    static async Task<string> TransportTurn(IFthProvider provider,string root,ProviderModel model,string reasoning,string prompt,bool edit,Conversation? session,CancellationToken ct=default,string? stateDirectory=null)
    {
        if(edit) {
            if(provider.Capabilities.MissingForEdit(model).Length>0)throw new IOException("Structured edit capability missing.");
            var response=await provider.RunTurnAsync(new(null,root,model.Name,reasoning,Semantic.EditInstructions,prompt,[],true,[],Semantic.EditSchema(),null,null,MaxOutputTokens:model.MaxOutputTokens),ct);
            HttpProviderSupport.RequireActualModel(response.ActualModel,model.Name);return response.Text;
        }
        if(provider.Capabilities.MissingForSemantic().Length>0)throw new IOException("Semantic transport capability missing.");
        if(!provider.Capabilities.ReasoningControl || !model.HasReasoning)reasoning="";
        session??=new Conversation("transport",model,providerId:provider.Id);session.StateStore??=new(root,stateDirectory);
        var id=Guid.NewGuid().ToString("N");session.StateStore.Save("turn",id,new {status="IN_PROGRESS"},"TURN_START");
        var delivery=new SemanticDelivery(root,session.StateStore,"fixture","fixture","fixture",1);string? pending=null;
        ToolSpec[] tools=[new("fth_fixture_plan","Fixture",new JsonObject{["type"]="object"}),new("fth_fixture_read","Fixture",new JsonObject{["type"]="object"}),new("fth_fixture_ack","Fixture",new JsonObject{["type"]="object"}),new("fth_fixture_submit","Fixture",new JsonObject{["type"]="object"})];
        try {
            session.Thread=await provider.CreateSessionAsync(new(root,model.Name,false,"Adapter fixture only",tools),ct);
            var history=session.Log.Where(m=>m.Role=="Tác giả" || Message.IsAssistant(m.Role)).Select(m=>new ProviderMessage(m.Role=="Tác giả"?"user":"assistant",m.Text)).ToArray();
            var response=await provider.RunTurnAsync(new(session.Thread,root,model.Name,reasoning,"Adapter fixture only",prompt,history,false,tools,null,
                (call,_)=>{
                    try {
                        object value;
                        switch(call.Name) {
                            case "fth_fixture_plan":value=new {revision=1};break;
                            case "fth_fixture_read":value=delivery.Read(call.Arguments);break;
                            case "fth_fixture_ack":value=delivery.Ack(call.Arguments);break;
                            case "fth_fixture_submit":
                                if(!delivery.Satisfied("AGENTS.md") || !delivery.Satisfied("00_AETHERFIRE_CONSOLIDATION_INDEX.md"))throw new IOException("Missing fixture ACK.");
                                pending=(string?)call.Arguments["answer"];value=new {pending=true};break;
                            default:throw new IOException("Công cụ không được phép.");
                        }
                        return Task.FromResult(new ToolResult(call.Id,true,JsonSerializer.Serialize(value)));
                    }catch(Exception ex){return Task.FromResult(new ToolResult(call.Id,false,ex.Message));}
                },()=>{session.StateStore.Save("session","fixture",new {status="NEEDS_REHYDRATION"},"CONTEXT_INVALIDATE");throw new IOException("Context invalidated");}),ct);
            HttpProviderSupport.RequireActualModel(response.ActualModel,model.Name);if(pending==null)throw new IOException("Missing accepted fixture submission.");
            session.StateStore.Save("turn",id,new {status="ACCEPTED"},"SUBMIT_ACCEPT");return pending;
        }catch {
            session.StateStore.Save("turn",id,new {status="INTERRUPTED"},"TURN_INTERRUPTED");throw;
        }
    }

    public static async Task<int> Live(string[] args)
    {
        var providerId=args.Length>0 && !string.IsNullOrWhiteSpace(args[0])?args[0]:"anthropic";
        var requestedModel=args.Length>1?args[1]:"";
        var log=new StringBuilder();
        var objDir=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj"));
        Directory.CreateDirectory(objDir);
        var stateDir=Path.Combine(objDir,"provider-live-"+Guid.NewGuid().ToString("N"));
        try {
            var root=RealFthRoot()??throw new IOException("Thiếu root Project Feather Core để chạy live.");
            var desc=ProviderCatalog.Find(providerId);
            using var provider=ProviderCatalog.Create(desc,root);
            log.AppendLine($"provider={provider.Id} ({provider.DisplayName})");
            var models=await provider.ConnectAsync();
            var model=ProviderModel.Choose(models,requestedModel);
            var effort=provider.Capabilities.ReasoningControl && model.HasReasoning
                ?(model.ReasoningLevels.Contains("low")?"low":model.DefaultReasoning)
                :"";
            log.AppendLine($"models_count={models.Count} selected_model={model.Name} effort={effort}");

            var conv=new Conversation("Provider Live",model,providerId:provider.Id,providerName:provider.DisplayName);
            const string prompt="Chỉ đổi đoạn sau sang chữ hoa: một ngày yên tĩnh";
            var answer=await Semantic.RunTurnAsync(provider,root,model,effort,prompt,false,conv,stateDirectory:stateDir);
            log.AppendLine("answer="+answer);

            var journal=conv.StateStore!.Journal();
            var events=journal.Select(j=>(string)j["eventName"]!).ToArray();
            log.AppendLine("journal_events="+string.Join(",",events));
            if(!events.Contains("ROUTE_DECLARE") || !events.Contains("SOURCE_DELIVER") || !events.Contains("SOURCE_ACK")
               || !events.Contains("SUBMIT_ACCEPT") || !events.Contains("ANSWER_COMMIT"))
                throw new IOException("Thiếu sự kiện FTH protocol trong journal live.");
            if(!answer.Contains("MỘT NGÀY YÊN TĨNH",StringComparison.Ordinal))
                throw new IOException("Kết quả live không chứa chuỗi mong đợi.");
            if(!provider.Capabilities.ContextContinuity && conv.Delivery!=null)
                throw new IOException("Cross-turn delivery đáng lẽ phải bị vô hiệu.");
            conv.StateStore?.Dispose();

            var restored=Host.RestoreChats(root,provider.Id,[model],stateDir);
            if(restored.Count!=1) throw new IOException($"RestoreChats trả về {restored.Count} phiên.");
            log.AppendLine("LIVE PASS");
            return 0;
        } catch(Exception ex) {
            log.AppendLine("LIVE FAIL: "+ProviderCredentials.Redact(ex.ToString()));
            return 1;
        } finally {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.WriteAllText(Path.Combine(objDir,"provider-live.log"),log.ToString());
        }
    }
}
