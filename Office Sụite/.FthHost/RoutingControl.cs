record SourcePlanInput(string[] ModuleIds,string[] RequiredSources);
sealed class RoutingControl(RoutingCatalog catalog,TurnControlState? controls=null)
{
    public SourcePlanInput? SourcePlan {get;private set;}
    public int Revision {get;private set;}=1;
    public bool Declared {get;private set;}
    public string LastEvent {get;private set;}="ROUTE_DECLARE";
    public HashSet<string> Direct {get;}=[];
    public HashSet<string> Active {get;}=[];
    public HashSet<string> Required {get;}=[];
    public HashSet<string> IssueScopes {get;}=[];
    public string IssueCoverage {get;private set;}="full";
    public Dictionary<string,bool> Judgments {get;}=new();
    public string[] Missing=>Active.SelectMany(id=>catalog.Nodes[id].Conditional.Keys).Distinct().Where(k=>!Judgments.ContainsKey(k)).ToArray();
    public object Declare(JsonNode args)
    {
        var ids=(args["direct"] as JsonArray??throw new IOException("Thiếu direct.")).Select(x=>x!.GetValue<string>()).ToArray();
        var values=args["conditions"] as JsonObject??throw new IOException("Thiếu conditions.");
        if(string.IsNullOrWhiteSpace((string?)args["basis"]))throw new IOException("Thiếu basis.");
        foreach(var id in ids)if(!catalog.Nodes.ContainsKey(id))throw new IOException("Module không rõ: "+id);
        foreach(var v in values)if(!catalog.Nodes.Values.Any(n=>n.Conditional.ContainsKey(v.Key)) || v.Value is not JsonValue j || !j.TryGetValue<bool>(out _))throw new IOException("Condition không rõ hoặc không phải boolean.");
        if(controls!=null) {
            if(controls.Enabled && controls.Classifier!="ACCEPTED")throw new IOException("Classifier chưa ACCEPTED.");
            if(ids.Any(id=>controls.Catalog.Controls.ContainsKey(id)) || values.Count!=0)
                throw new IOException("Control activation thuộc Host; primary chỉ khai module/source, conditions phải rỗng.");
            // Source planner không sở hữu control graph hay applicability.
        }
        var sources=((args["required_sources"] as JsonArray)?.Select(x=>x!.GetValue<string>()).ToArray()??[]).Select(s=>s.Replace('\\','/')).ToArray();
        foreach(var source in sources){
            if(catalog.FindNodeIdByPath(source) is string nodeId)throw new IOException($"Nguồn {source} thuộc catalog node {nodeId}; phải khai báo trong direct để chạy bao đóng phụ thuộc.");
            if(!Semantic.Controls.Contains(source) && source is not ("00_AETHERFIRE_CONSOLIDATION_INDEX.md" or "92_OPEN_ISSUES_CURRENT.md" or "91_RECONCILIATION_RECORD.md" or "90_DESIGN_HISTORY_AND_RECONSIDERATIONS.md" or "93_SUPERSEDED_IDEAS.md"))throw new IOException("Required source không rõ: "+source);
        }
        var coverage=(string?)args["issue_coverage"]??(Declared?IssueCoverage:"full");
        if(coverage is not ("narrow" or "full" or "uncertain"))throw new IOException("issue_coverage không hợp lệ.");
        var scopes=(args["required_issue_scopes"] as JsonArray)?.Select(x=>x!.GetValue<string>()).ToArray()??[];
        if(coverage=="narrow" && scopes.Length==0 && IssueScopes.Count==0)throw new IOException("Narrow cần required_issue_scopes.");
        bool cancel=(bool?)args["cancel_revision"]==true;
        if(cancel && !Declared)throw new IOException("Chưa có route để hủy revision.");
        if(!cancel && Declared && IssueCoverage!="narrow" && coverage=="narrow")throw new IOException("Thu hẹp full/uncertain cần hủy revision.");
        if(cancel && coverage=="narrow" && scopes.Length==0)throw new IOException("Revision narrow mới cần scope mới.");
        if(!cancel)foreach(var v in values)if(Judgments.TryGetValue(v.Key,out var prior) && prior!=v.Value!.GetValue<bool>())throw new IOException("Đổi judgment cần hủy revision.");
        LastEvent=cancel?"ROUTE_CANCEL":(Declared?"ROUTE_EXPAND":"ROUTE_DECLARE");
        if(cancel){Revision++;Direct.Clear();Active.Clear();Required.Clear();Judgments.Clear();IssueScopes.Clear();}
        IssueCoverage=coverage;
        foreach(var scope in scopes)IssueScopes.Add(scope);
        foreach(var source in sources)Required.Add(source);
        foreach(var id in ids)Direct.Add(id);
        foreach(var v in values){var value=v.Value!.GetValue<bool>();if(Judgments.TryGetValue(v.Key,out var old) && old!=value)throw new IOException("Đổi judgment cần hủy revision.");Judgments[v.Key]=value;}
        var pending=new Queue<string>(Direct);
        while(pending.TryDequeue(out var id)) {
            if(!Active.Add(id))continue;
            var n=catalog.Nodes[id];Required.Add(n.Path);
            foreach(var target in n.Requires)pending.Enqueue(target);
        }
        bool grew;
        do {grew=false;foreach(var id in Active.ToArray())foreach(var edge in catalog.Nodes[id].Conditional)if(Judgments.GetValueOrDefault(edge.Key) && !Active.Contains(edge.Value)) {
            var q=new Queue<string>();q.Enqueue(edge.Value);
            while(q.TryDequeue(out var target)){if(!Active.Add(target))continue;grew=true;Required.Add(catalog.Nodes[target].Path);foreach(var dep in catalog.Nodes[target].Requires)q.Enqueue(dep);}
        }}while(grew);
        if(controls!=null)foreach(var id in controls.Decision?.Expanded??[])Required.Add(controls.Catalog.Resource(id));
        SourcePlan=new(Direct.Where(id=>id.StartsWith("AFM-",StringComparison.Ordinal)).Order().ToArray(),sources);
        Declared=true;
        return new {revision=Revision,active=Active,required=Required,issue_coverage=IssueCoverage,required_issue_scopes=IssueScopes,missing_judgments=Missing};
    }
}
