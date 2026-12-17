using System.Text.RegularExpressions;
record RouteNode(string Id,string Path,string[] Requires,Dictionary<string,string> Conditional);
sealed class RoutingCatalog
{
    public Dictionary<string,RouteNode> Nodes {get;}=new(StringComparer.Ordinal);
    public Dictionary<string,string> PathToId {get;}=new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,string> Basis {get;}=new();
    public static string Hash(string file)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
    public string? FindNodeIdByPath(string relativePath)=>PathToId.TryGetValue(relativePath.Replace('\\','/'),out var id)?id:null;
    public RoutingCatalog(string root)
    {
        string Read(string path){var file=Semantic.Source(root,path);Basis[path]=Hash(file);return File.ReadAllText(file);}
        Read(Semantic.Controls[2]);
        // Anti-Drift metadata thuộc catalog embedded; Router chỉ còn runtime/source planning chuyển tiếp.
        var controls=new AntiDriftCatalog();
        foreach(var entry in controls.Controls) {
            var path=controls.Resource(entry.Key);Read(path);
            var node=new RouteNode(entry.Key,path,AntiDriftCatalog.Hard(entry.Value),AntiDriftCatalog.Edges(entry.Value).ToDictionary(e=>e.Condition,e=>e.Target));
            Nodes.Add(entry.Key,node);PathToId.Add(path,entry.Key);
        }
        var index=Read("00_AETHERFIRE_CONSOLIDATION_INDEX.md");
        const string beginMarker="<!-- BEGIN GENERATED MODULE CATALOG -->";
        const string endMarker="<!-- END GENERATED MODULE CATALOG -->";
        int beginIdx=index.IndexOf(beginMarker,StringComparison.Ordinal);
        int endIdx=index.IndexOf(endMarker,StringComparison.Ordinal);
        if(beginIdx<0 || endIdx<=beginIdx)throw new IOException("Thiếu vùng catalog trong 00_AETHERFIRE_CONSOLIDATION_INDEX.md.");
        var catalogSection=index.Substring(beginIdx+beginMarker.Length,endIdx-(beginIdx+beginMarker.Length));
        foreach(Match row in Regex.Matches(catalogSection,@"(?m)^\| `(?<id>AFM-[^`]+)` \| `(?<path>[^`]+)` \|")) {
            var id=row.Groups["id"].Value;var path=row.Groups["path"].Value;var text=Read(path);
            var header=string.Join("\n",text.Split('\n').TakeWhile((line,i)=>i==0 || !line.StartsWith("## ")));
            Basis[path]=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(header)));
            if(!header.Contains("Module ID: `"+id+"`") || !header.Contains("Runtime role: `CURRENT_SOURCE`") || !header.Contains("Domain / Scope:"))throw new IOException("Header không khớp: "+id);
            var dependencies=new List<string>();
            foreach(Match dep in Regex.Matches(header,@"(?m)^>\s*(?:MODULE_REQUIRES|NODE_REQUIRES):\s*(.+)$")) {
                var value=dep.Groups[1].Value.Trim();
                if(value is "[]" or "none" or "NONE")continue;
                if(value.StartsWith('[') && value.EndsWith(']'))value=value[1..^1].Trim();
                if(string.IsNullOrWhiteSpace(value))continue;
                foreach(var rawToken in value.Split(',')) {
                    var token=rawToken.Trim().Trim('`');
                    if(!Regex.IsMatch(token,@"^AFM-\d+$"))throw new IOException("Dependency không hợp lệ: "+token);
                    dependencies.Add(token);
                }
            }
            var normPath=path.Replace('\\','/');
            var node=new RouteNode(id,normPath,dependencies.Distinct().ToArray(),new());
            Nodes.Add(id,node);PathToId.Add(normPath,id);
        }
        foreach(var node in Nodes.Values)foreach(var target in node.Requires.Concat(node.Conditional.Values))if(!Nodes.ContainsKey(target))throw new IOException("Target không rõ: "+target);
        ValidateGraph();
    }
    public void ValidateGraph()
    {
        var visiting=new HashSet<string>();var done=new HashSet<string>();
        void Visit(string id){if(done.Contains(id))return;if(!visiting.Add(id))throw new IOException("Chu trình hard dependency: "+id);foreach(var dep in Nodes[id].Requires)Visit(dep);visiting.Remove(id);done.Add(id);}
        foreach(var id in Nodes.Keys)Visit(id);
    }
    public void Validate(string root){var now=new RoutingCatalog(root);if(!Basis.OrderBy(x=>x.Key).SequenceEqual(now.Basis.OrderBy(x=>x.Key)))throw new IOException("Catalog/source đã đổi; cần route mới.");}
}
