using System.Text.RegularExpressions;

// Structural lookup only. All relevance judgments remain with the model/Router.
sealed class IssueSource
{
    public const string PathName="92_OPEN_ISSUES_CURRENT.md", Contract="GROUP_CLOSURE_V1";
    public sealed class Block(string address,string? parent,int start)
    {
        public string Address=address;
        public string? Parent=parent;
        public int Start=start,End;
        public List<string> Own=[],Requires=[],Context=[];
        public bool Full;
        public string? Description;
    }
    public readonly Dictionary<string,Block> Blocks=new(StringComparer.Ordinal);
    public readonly string Hash;
    readonly string[] lines;
    readonly string?[] owners;
    static readonly Regex marker=new(@"^<!-- FTH92 (BEGIN|END) ((?:document|group|constraint|index):[a-z0-9]+(?:-[a-z0-9]+)*) -->\n$"),
        directive=new(@"^<!-- FTH92 (CONTRACT|CONTEXT|REQUIRE|FULL_FILE|DESCRIPTION)(?: ([^\r\n]+))? -->\n$");
    public IssueSource(string root)
    {
        var bytes=File.ReadAllBytes(Semantic.Source(root,PathName));
        Hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var text=new UTF8Encoding(false,true).GetString(bytes);
        if(text.Contains('\0') || !text.EndsWith('\n'))throw new IOException("92 không có EOF văn bản hợp lệ.");
        lines=Regex.Matches(text,@"[^\n]*\n").Select(m=>m.Value).ToArray();
        owners=new string?[lines.Length];
        var stack=new Stack<Block>();bool closed=false;int notes=0,contracts=0;
        for(int i=0;i<lines.Length;i++) {
            var line=lines[i];var m=marker.Match(line);
            if(m.Success) {
                var address=m.Groups[2].Value;
                if(m.Groups[1].Value=="BEGIN") {
                    if(closed || Blocks.ContainsKey(address) || (stack.Count==0 && (Blocks.Count>0 || address!="document:92")) || (stack.Count>0 && address.StartsWith("document:")))throw new IOException("92: địa chỉ trùng hoặc root sai.");
                    var block=new Block(address,stack.TryPeek(out var parent)?parent.Address:null,i);
                    Blocks.Add(address,block);stack.Push(block);
                } else {
                    if(!stack.TryPop(out var block) || block.Address!=address || i<=block.Start+1)throw new IOException("92: END không khớp hoặc khối rỗng.");
                    block.End=i;if(stack.Count==0)closed=true;
                }
            } else if(line.StartsWith("<!-- FTH92 NOTE ",StringComparison.Ordinal) && line.EndsWith(" -->\n",StringComparison.Ordinal)) {
                if(stack.Count!=1 || Blocks.Count!=1 || ++notes!=1)throw new IOException("92: NOTE sai.");
            } else if((m=directive.Match(line)).Success) {
                if(!stack.TryPeek(out var block))throw new IOException("92: metadata ngoài khối.");
                var value=m.Groups[2].Value;
                switch(m.Groups[1].Value) {
                    case "CONTRACT":if(block.Parent!=null || ++contracts!=1 || value!=Contract)throw new IOException("92: parser contract không khớp.");break;
                    case "CONTEXT":if(block.Context.Count!=0 || value.Length==0)throw new IOException("92: CONTEXT sai.");block.Context.AddRange(value.Split(' '));break;
                    case "REQUIRE":if(block.Requires.Count!=0 || value.Length==0)throw new IOException("92: REQUIRE sai.");block.Requires.AddRange(value.Split(' '));break;
                    case "FULL_FILE":if(block.Full || value.Length!=0)throw new IOException("92: FULL_FILE sai.");block.Full=true;break;
                    case "DESCRIPTION":if(block.Description!=null || string.IsNullOrWhiteSpace(value))throw new IOException("92: DESCRIPTION sai.");block.Description=value;break;
                }
            } else {
                if(line.Contains("FTH92",StringComparison.Ordinal) || !stack.TryPeek(out var block))throw new IOException("92: marker lỗi hoặc văn bản ngoài khối.");
                block.Own.Add(line);
                owners[i]=block.Address;
            }
        }
        if(!closed || stack.Count!=0 || contracts!=1 || notes!=1)throw new IOException("92: cấu trúc chưa hoàn tất.");
        var globals=Blocks.Values.Where(b=>b.Parent=="document:92" && b.Address.StartsWith("constraint:")).Select(b=>b.Address).ToHashSet();
        if(globals.Count==0 || !globals.SetEquals(Blocks["document:92"].Context))throw new IOException("92: thiếu khai báo đầy đủ constraint toàn cục.");
        foreach(var b in Blocks.Values)foreach(var target in b.Requires.Concat(b.Context))if(!Blocks.ContainsKey(target))throw new IOException("92: thiếu khối ngữ cảnh/phụ thuộc.");
        // A cycle never authorizes a partial closure.
        var visiting=new HashSet<string>();var done=new HashSet<string>();
        void Visit(string a){if(done.Contains(a))return;if(!visiting.Add(a))throw new IOException("92: chu trình ngữ cảnh.");var b=Blocks[a];foreach(var t in b.Requires.Concat(b.Context))Visit(t);visiting.Remove(a);done.Add(a);}
        foreach(var a in Blocks.Keys)Visit(a);
    }
    public string Discovery()=>JsonSerializer.Serialize(new {
        source=PathName,source_hash=Hash,parser_contract_version=Contract,
        notice="Catalog chỉ định vị. Không thấy mục không chứng minh đã giải quyết. 92 không chứa mọi UNKNOWN trong module. Model tự chọn phạm vi; không đủ coverage thì đọc FULL_FILE.",
        groups=Blocks.Values.Where(b=>b.Address.StartsWith("group:") || b.Address.StartsWith("index:")).Select(b=>new {
            address=b.Address,kind=b.Address.Split(':')[0],parent=b.Parent,
            full_file_required=Ancestors(b).Any(a=>a.Full),
            description=b.Description??b.Own.FirstOrDefault(l=>l.StartsWith('#'))?.TrimStart('#',' ').TrimEnd()??b.Address})});
    IEnumerable<Block> Ancestors(Block b)
    {
        while(true){yield return b;if(b.Parent==null)yield break;b=Blocks[b.Parent];}
    }
    public (string Content,string[] Addresses) Closure(string address)
    {
        if(!Blocks.TryGetValue(address,out var selected) || !(address.StartsWith("group:") || address.StartsWith("index:")))throw new IOException("92: địa chỉ không có trong discovery; dùng FULL_FILE.");
        var full=new HashSet<string>();var frames=new HashSet<string>();
        void Include(string a,bool whole) {
            var b=Blocks[a];
            if(b.Full)throw new IOException("92: khối yêu cầu FULL_FILE.");
            if(whole) {if(!full.Add(a))return;foreach(var child in Blocks.Values.Where(c=>c.Parent==a))Include(child.Address,true);}
            else if(!frames.Add(a))return;
            foreach(var t in b.Context.Concat(b.Requires))Include(t,true);
            if(b.Parent!=null)Include(b.Parent,false);
        }
        Include(selected.Address,true);
        var all=Blocks.Values.Where(b=>full.Contains(b.Address) || frames.Contains(b.Address)).OrderBy(b=>b.Start).ToArray();
        // Serialize each source line once, in source order, including complete selected subtrees.
        var content=new StringBuilder();
        string? previous=null;
        for(int i=0;i<lines.Length;i++) {
            var owner=owners[i];
            if(owner==null || !(full.Contains(owner) || frames.Contains(owner)))continue;
            if(owner!=previous)content.Append("<!-- context ").Append(owner).Append(full.Contains(owner)?" complete -->\n":" ancestor-frame -->\n");
            content.Append(lines[i]);previous=owner;
        }
        return(content.ToString(),all.Select(b=>b.Address).ToArray());
    }
}
