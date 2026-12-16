using YamlDotNet.RepresentationModel;
using System.Text.RegularExpressions;
record RouteNode(string Id,string Path,string[] Requires,Dictionary<string,string> Conditional);
sealed class RoutingCatalog
{
    public Dictionary<string,RouteNode> Nodes {get;}=new(StringComparer.Ordinal);
    public Dictionary<string,string> PathToId {get;}=new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,string> Basis {get;}=new();
    public static string Hash(string file)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
    public string? FindNodeIdByPath(string relativePath)=>PathToId.TryGetValue(relativePath.Replace('\\','/'),out var id)?id:null;
    static int[] ParseVersion(string value)=>value.Split('.').Select(int.Parse).ToArray();
    static int CompareVersion(int[] a,int[] b)
    {
        int len=Math.Max(a.Length,b.Length);
        for(int i=0;i<len;i++){
            int av=i<a.Length?a[i]:0;
            int bv=i<b.Length?b[i]:0;
            if(av!=bv)return av.CompareTo(bv);
        }
        return 0;
    }
    public RoutingCatalog(string root)
    {
        string Read(string path){var file=Semantic.Source(root,path);Basis[path]=Hash(file);return File.ReadAllText(file);}
        var yaml=new YamlStream();yaml.Load(new StringReader(Read(Semantic.Controls[2])));
        var map=(YamlMappingNode)yaml.Documents.Single().RootNode;
        string Scalar(YamlNode n)=>((YamlScalarNode)n).Value??throw new IOException("Scalar rỗng.");
        YamlNode Field(YamlMappingNode m,string k)=>m.Children[new YamlScalarNode(k)];
        string[] List(YamlNode n)=>((YamlSequenceNode)n).Children.Select(Scalar).ToArray();
        var selection=(YamlMappingNode)Field(map,"control_selection");
        var controlDir=Scalar(Field(selection,"directory"));
        if(string.IsNullOrWhiteSpace(controlDir) || controlDir.Contains(':') || controlDir.Contains('\0') || Path.IsPathRooted(controlDir) ||
            controlDir.Replace('\\','/').Split('/').Any(p=>p.Length==0 || p==".." || p.Equals("Source_Archive",StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Thư mục control_selection không hợp lệ.");
        var controlRoot=new Workspace(root,"").Target(Path.Combine(root,controlDir));
        if(!Directory.Exists(controlRoot))throw new IOException("Thiếu thư mục control_selection.");
        var excludedStatuses=List(Field(selection,"excluded_statuses"));
        if(excludedStatuses.Length==0 || excludedStatuses.Any(string.IsNullOrWhiteSpace))throw new IOException("excluded_statuses không hợp lệ.");
        var statusPattern=@"(?im)^>\s*Status:\s*(?:"+string.Join("|",excludedStatuses.Select(Regex.Escape))+@")\b";
        foreach(YamlMappingNode row in (YamlSequenceNode)Field(map,"controls")) {
            var id=Scalar(Field(row,"id"));var stem=Scalar(Field(row,"stem"));
            if(Path.GetFileName(stem)!=stem)throw new IOException("Stem không hợp lệ.");
            var candidates=Directory.GetFiles(controlRoot,stem+"_v*.md",SearchOption.TopDirectoryOnly)
                .Select(f=>(File:f,Match:Regex.Match(Path.GetFileName(f),"^"+Regex.Escape(stem)+@"_v(\d+(?:\.\d+)+)\.md$")))
                .Where(x=>x.Match.Success && !Regex.IsMatch(string.Join("\n",File.ReadLines(x.File).Take(15)),statusPattern))
                .Select(x=>(x.File,Version:ParseVersion(x.Match.Groups[1].Value)))
                .OrderByDescending(x=>x.Version,Comparer<int[]>.Create(CompareVersion)).ToArray();
            if(candidates.Length==0 || candidates.Count(x=>CompareVersion(x.Version,candidates[0].Version)==0)!=1)throw new IOException("Overlay thiếu hoặc mơ hồ: "+id);
            var path=Path.GetRelativePath(root,candidates[0].File).Replace('\\','/');Read(path);
            var conditions=new Dictionary<string,string>();
            foreach(YamlMappingNode edge in (YamlSequenceNode)Field(row,"conditional_requires"))conditions.Add(Scalar(Field(edge,"when")),Scalar(Field(edge,"target")));
            var node=new RouteNode(id,path,List(Field(row,"requires")),conditions);
            Nodes.Add(id,node);PathToId.Add(path,id);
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
