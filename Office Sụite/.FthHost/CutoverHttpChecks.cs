static class CutoverHttpChecks
{
    sealed class Handler : System.Net.Http.HttpMessageHandler
    {
        public int Calls;public readonly List<JsonNode> Bodies=[];
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;var body=JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;Bodies.Add(body.DeepClone());var model=(string)body["model"]!;
            object output;
            var properties=body["text"]?["format"]?["schema"]?["properties"];
            object Message(string text)=>new[]{new {type="message",content=new[]{new {type="output_text",text}}}};
            if(properties?["selected_ids"]!=null)output=Message(JsonSerializer.Serialize(new {selected_ids=new[]{"MCA"},conditional_flags=new AntiDriftCatalog().Conditions.ToDictionary(k=>k,k=>"no"),short_reason="HTTP fixture"}));
            else if(properties?["modules"]!=null)output=Message(JsonSerializer.Serialize(new {modules=new[]{"AFM-003"},sources=Array.Empty<string>(),current_required=true,issue_coverage="full",issue_scopes=Array.Empty<string>(),history_need="none",gaps=Array.Empty<string>()}));
            else if(properties?["findings"]!=null)output=Message("{\"status\":\"PASS\",\"findings\":[]}");
            else {
                var input=body["input"]!.AsArray();var user=input.First(n=>(string?)n?["role"]=="user")!;
                var package=JsonNode.Parse((string)user["content"]!)!;
                int done=input.Count(n=>(string?)n?["type"]=="function_call_output");
                if(done==0)output=new[]{new {type="function_call",call_id="package-ack",name="fth_package_ack",arguments=JsonSerializer.Serialize(new {package_id=(string)package["package_id"]!,revision=(int)package["revision"]!,terminal_token=(string)package["terminal_token"]!})}};
                else if(done==1)output=new[]{new {type="function_call",call_id="submit",name="fth_submit_answer",arguments=JsonSerializer.Serialize(new {revision=(int)package["revision"]!,answer="HTTP cutover fixture"})}};
                else output=Message("raw final ignored by Host");
            }
            return new(System.Net.HttpStatusCode.OK){Content=new System.Net.Http.StringContent(JsonSerializer.Serialize(new {model,status="completed",output}),Encoding.UTF8,"application/json")};
        }
    }
    public static async Task Run(string root,string state,StringBuilder log)
    {
        var handler=new Handler();using var provider=new OpenAiResponsesProvider(new Uri("http://127.0.0.1:9999/v1"),()=>"fixture-key",handler);
        var model=new ProviderModel("fixture",[],"");var conversation=new Conversation("HTTP cutover",model,providerId:provider.Id);
        var answer=await Semantic.RunTurnAsync(provider,root,model,"","Kiểm tra nguồn hiện hành.",false,conversation,stateDirectory:state,controlOptions:new(false,FthOperation.VerifiedCurrentLore,[]),verificationOptions:new(true));
        if(answer!="HTTP cutover fixture" || handler.Calls!=6 || conversation.Verification.Deterministic?.Status!="PASS" || conversation.Verification.Checker?.Status!="PASS")throw new Exception("HTTP control-plane integration: "+conversation.Verification.Display(true));
        foreach(var body in handler.Bodies.Where(b=>b["tools"] is JsonArray))if(body["tools"]!.AsArray().Any(t=>(string?)t?["name"] is not ("fth_package_ack" or "fth_information_need" or "fth_submit_answer")))throw new Exception("Retired tool exposed over HTTP");
        log.AppendLine("M1 OpenAI HTTP adapter + actual M3 orchestration + M2.5 checker contract PASS (mock HTTP, not live API)");conversation.StateStore?.Dispose();
    }
}
