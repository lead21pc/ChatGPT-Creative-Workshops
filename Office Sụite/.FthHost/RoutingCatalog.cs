sealed record ModuleNode(string Id,string Path,string Domain,string[] Requires);
sealed class RoutingCatalog
{
    public Dictionary<string,ModuleNode> Nodes {get;}=new(StringComparer.Ordinal);
    public Dictionary<string,string> Unavailable {get;}=new(StringComparer.Ordinal);
    public Dictionary<string,string[]> NodeDependencies {get;}=new(StringComparer.Ordinal);
    public Dictionary<string,string> Basis {get;}=new(StringComparer.Ordinal);
    public static string Hash(string file)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
    public string? FindNodeIdByPath(string path)=>Nodes.Values.FirstOrDefault(n=>n.Path==path.Replace('\\','/'))?.Id;
    public bool Available {get;private set;}
    public string? ProjectionError {get;private set;}
    public RoutingCatalog(string root)
    {
        try {Load(root);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {
            Available=false;ProjectionError=ex.Message;Nodes.Clear();NodeDependencies.Clear();Unavailable.Clear();Basis.Clear();
        }
    }
    void Load(string root)
    {
        const string indexPath="00_AETHERFIRE_CONSOLIDATION_INDEX.md";
        var absolute=Path.Combine(root,indexPath);if(!File.Exists(absolute))return;
        var index=File.ReadAllText(Semantic.Source(root,indexPath));Basis[indexPath]=Hash(absolute);
        const string start="<!-- BEGIN GENERATED MODULE CATALOG -->",end="<!-- END GENERATED MODULE CATALOG -->";
        int a=index.IndexOf(start,StringComparison.Ordinal),b=index.IndexOf(end,StringComparison.Ordinal);
        if(a<0 || b<=a)return;
        Available=true;
        var region=index[(a+start.Length)..b];
        foreach(System.Text.RegularExpressions.Match row in System.Text.RegularExpressions.Regex.Matches(region,@"(?m)^\| `(?<id>AFM-[^`]+)` \| `(?<path>[^`]+)` \|")) {
            var id=row.Groups["id"].Value;var path=row.Groups["path"].Value.Replace('\\','/');
            string text;
            try {var file=Semantic.Source(root,path);path=Path.GetRelativePath(root,file).Replace('\\','/');text=File.ReadAllText(file);}
            catch(IOException ex) {Nodes.Add(id,new(id,path,"UNAVAILABLE",[]));NodeDependencies.Add(id,[]);Unavailable.Add(id,ex.Message);continue;}
            if(Nodes.Values.Any(n=>n.Path.Equals(path,StringComparison.OrdinalIgnoreCase)))throw new IOException("Module path binding mơ hồ: "+path);
            var header=string.Join("\n",text.Split('\n').TakeWhile((line,i)=>i==0 || !line.StartsWith("## ")));
            var identity=System.Text.RegularExpressions.Regex.Matches(header,@"(?m)^>\s*Module ID:\s*`([^`]+)`\s*$");
            var role=System.Text.RegularExpressions.Regex.Matches(header,@"(?m)^>\s*Runtime role:\s*`([^`]+)`\s*$");
            var domains=System.Text.RegularExpressions.Regex.Matches(header,@"(?m)^>\s*Domain / Scope:\s*(.+)$");
            if(identity.Count!=1 || identity[0].Groups[1].Value!=id || role.Count!=1 || role[0].Groups[1].Value!="CURRENT_SOURCE" || domains.Count!=1)throw new IOException("Module identity/role/scope mơ hồ: "+id);
            var domain=domains[0];
            string[] Tokens(string field)=>System.Text.RegularExpressions.Regex.Matches(header,@"(?m)^>\s*"+field+@":\s*(.+)$").SelectMany(m=>m.Groups[1].Value.Trim().Trim('[',']').Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)).Select(t=>t.Trim('`')).Where(t=>t is not ("none" or "NONE")).Distinct().ToArray();
            var hard=Tokens("MODULE_REQUIRES");
            if(hard.Any(t=>!System.Text.RegularExpressions.Regex.IsMatch(t,@"^AFM-\d+$")))throw new IOException("Module dependency không hợp lệ: "+id);
            Nodes.Add(id,new(id,path,domain.Groups[1].Value.Trim(),hard));NodeDependencies.Add(id,Tokens("NODE_REQUIRES"));
            Basis[path]=AntiDriftCatalog.Digest(header);
        }
        ValidateGraph();
    }
    public void ValidateGraph()
    {
        var active=new HashSet<string>();var done=new HashSet<string>();
        void Visit(string id){if(done.Contains(id))return;if(!Nodes.ContainsKey(id))throw new IOException("Dependency module không rõ: "+id);if(!active.Add(id))throw new IOException("Chu trình module: "+id);foreach(var target in Nodes[id].Requires)Visit(target);active.Remove(id);done.Add(id);}
        foreach(var id in Nodes.Keys)Visit(id);
    }
    public string[] Expand(IEnumerable<string> selected)
    {
        var result=new HashSet<string>();var q=new Queue<string>(selected);
        while(q.TryDequeue(out var id)) {
            if(Unavailable.ContainsKey(id))throw new IOException("Module source unavailable: "+id);
            if(!Nodes.TryGetValue(id,out var node))throw new IOException("Module không được admission: "+id);
            if(!result.Add(id))continue;foreach(var target in node.Requires)q.Enqueue(target);
            // Node closure chưa được chứng minh: FULL_FILE owner, không biến node edge thành MODULE_REQUIRES.
            foreach(var address in NodeDependencies[id]) {
                var owner=address.Split('#')[0];
                if(!Nodes.ContainsKey(owner))throw new IOException("Node owner không rõ: "+address);
                q.Enqueue(owner);
            }
        }
        return result.Order().ToArray();
    }
    public void Validate(string root){var now=new RoutingCatalog(root);if(!Basis.OrderBy(p=>p.Key).SequenceEqual(now.Basis.OrderBy(p=>p.Key)))throw new IOException("Module package đã đổi.");}
}
static class RuntimeResource
{
    public static byte[] Bytes(string root,string path)
    {
        if(path.StartsWith("@control/",StringComparison.Ordinal)) {
            var catalog=new AntiDriftCatalog();var id=path[9..];
            if(!catalog.Controls.ContainsKey(id))throw new IOException("Payload không được admission.");
            return Encoding.UTF8.GetBytes(catalog.Payload(id));
        }
        if(Path.GetExtension(path).ToLowerInvariant() is not (".md" or ".yaml" or ".yml" or ".json" or ".txt"))throw new IOException("Resource class không hợp lệ.");
        using var stream=new FileStream(Semantic.Source(root,path),FileMode.Open,FileAccess.Read,FileShare.Read);
        using var data=new MemoryStream();stream.CopyTo(data);
        if(stream.Position!=stream.Length)throw new IOException("Chưa chứng minh EOF.");return data.ToArray();
    }
    public static string Hash(string root,string path)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Bytes(root,path)));
}
