static class CodexTransportChecks
{
    public static async Task Run(string root,StringBuilder log)
    {
        for(int scenario=0;scenario<4;scenario++) {
            var queue=new Queue<string>();bool killed=false;int toolCalls=0,invalidations=0;
            void Push(object obj)=>queue.Enqueue(JsonSerializer.Serialize(obj));
            using var provider=new CodexCliProvider(root,async ()=>{while(queue.Count==0)await Task.Yield();return queue.Dequeue();},line=>{
                var message=JsonNode.Parse(line)!;var method=(string?)message["method"];var id=(int?)message["id"];
                if(method=="thread/start")Push(new {id,result=new {thread=new {id="primary",environments=Array.Empty<object>()},cwd=root,runtimeWorkspaceRoots=Array.Empty<string>(),instructionSources=Array.Empty<string>(),sandbox=new {type="readOnly",networkAccess=false},modelProvider="openai",approvalPolicy="never",model="test"}});
                if(method=="turn/start") {
                    if(scenario==0)Push(new {id=9001,method="item/tool/call",@params=new {threadId="primary",turnId="turn",tool="fth_fixture_submit",arguments=new {}}});
                    Push(new {id,result=new {turn=new {id="turn"}}});
                    if(scenario==1)Push(new {method="turn/completed",@params=new {threadId="primary",turn=new {id="turn",status="failed",error="fixture failure"}}});
                    if(scenario==2) {
                        Push(new {method="thread/contextCompacted",@params=new {threadId="other"}});
                        Push(new {method="thread/contextCompacted",@params=new {threadId="primary"}});
                        Push(new {method="turn/completed",@params=new {threadId="primary",turn=new {id="turn",status="completed"}}});
                    }
                    if(scenario==3)Push(new {method="item/started",@params=new {threadId="primary",turnId="turn",item=new {id="native",type="commandExecution"}}});
                }
                if(id==9001 && message["result"]!=null) {
                    Push(new {method="item/completed",@params=new {threadId="primary",turnId="turn",item=new {type="agentMessage",text=""}}});
                    Push(new {method="turn/completed",@params=new {threadId="primary",turn=new {id="turn",status="completed"}}});
                }
                return Task.CompletedTask;
            },kill:()=>killed=true);
            ToolSpec[] tools=[new("fth_fixture_submit","fixture",new JsonObject{["type"]="object",["properties"]=new JsonObject(),["required"]=new JsonArray(),["additionalProperties"]=false})];
            var thread=await provider.CreateSessionAsync(new(root,"test",false,"transport fixture",tools));
            bool rejected=false;ProviderTurnResult? result=null;
            try {using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(5));result=await provider.RunTurnAsync(new(thread,root,"test","low","transport fixture","fixture",[],false,tools,null,(call,_)=>{toolCalls++;return Task.FromResult(new ToolResult(call.Id,true,"{}"));},()=>invalidations++),cancel.Token);}
            catch(IOException){rejected=true;}
            var ok=scenario switch {0=>toolCalls==1 && result?.Text=="",1=>rejected,2=>invalidations==1 && result!=null,3=>rejected && killed,_=>false};
            if(!ok)throw new Exception("Codex transport fixture "+scenario);
            log.AppendLine("Codex transport early-call/empty-raw, failed-turn, compaction-thread-filter, native-tool-rejection scenario "+scenario+" PASS");
        }
    }
}
