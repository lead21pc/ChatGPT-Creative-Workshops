sealed class RoutingControl(RoutingCatalog catalog,TurnControlState? controls=null)
{
    public int Revision {get;private set;}=1;
    public HashSet<string> Direct {get;}=[];
    public HashSet<string> Active {get;}=[];
    public HashSet<string> Required {get;}=[];
    public HashSet<string> IssueScopes {get;}=[];
    public string IssueCoverage {get;private set;}="full";
    public SourcePlan? SourcePlan {get;private set;}
    public bool Declared=>SourcePlan!=null;
    public void Apply(SourcePlan plan,bool reentry)
    {
        if(controls?.Enabled==true && controls.Classifier!="ACCEPTED")throw new IOException("Classifier chưa hoàn tất.");
        if(reentry)Revision++;
        Direct.Clear();Active.Clear();Required.Clear();IssueScopes.Clear();
        Direct.UnionWith(plan.Modules);Active.UnionWith(catalog.Expand(plan.Modules));
        foreach(var id in Active)Required.Add(catalog.Nodes[id].Path);
        Required.UnionWith(plan.Sources);
        foreach(var id in controls?.Decision?.Expanded??[])Required.Add(controls!.Catalog.Resource(id));
        if(plan.CurrentRequired){Required.Add("00_AETHERFIRE_CONSOLIDATION_INDEX.md");if(plan.IssueCoverage!="narrow")Required.Add(IssueSource.PathName);}
        if(plan.HistoryNeed=="design")Required.Add("90_DESIGN_HISTORY_AND_RECONSIDERATIONS.md");
        if(plan.HistoryNeed=="superseded")Required.Add("93_SUPERSEDED_IDEAS.md");
        IssueCoverage=plan.IssueCoverage;IssueScopes.UnionWith(plan.IssueScopes);SourcePlan=plan;
    }
    // Không có public tool gọi method này; fixture âm xác nhận retirement.
    public object Declare(JsonNode args)=>throw new IOException("fth_route_plan đã retire; chỉ Host source planner được chuyển route.");
}
