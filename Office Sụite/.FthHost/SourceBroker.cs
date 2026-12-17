record SourceRead(string relative_path,string resource_class,string read_mode,bool complete,int length,string? sha256,string? failure);
sealed class SourceBroker(string root,List<string> trace)
{
    public const int MaxBytes=128000;
    public static object Tool=>new {type="function",name="fth_read_source",
        description="Đọc nguồn local chính xác FULL_FILE. Không tìm kiếm hoặc thay thế nguồn. Lỗi chặn phần suy luận phụ thuộc.",
        inputSchema=new {type="object",properties=new {relative_path=new {type="string"},read_mode=new {type="string",@enum=new[]{"FULL_FILE"}}},
            required=new[]{"relative_path","read_mode"},additionalProperties=false}};
    public object Read(JsonNode? args)
    {
        string relative="",mode="",kind="nguồn local"; int length=0;
        try {
            if(args is not JsonObject obj || obj.Count!=2) throw new IOException("Yêu cầu nguồn không hợp lệ.");
            relative=(string?)obj["relative_path"]??"";mode=(string?)obj["read_mode"]??"";
            if(mode!="FULL_FILE" || string.IsNullOrWhiteSpace(relative)) throw new IOException("Chỉ hỗ trợ FULL_FILE với đường dẫn cụ thể.");
            var file=Semantic.Source(root,relative);
            relative=Path.GetRelativePath(root,file).Replace('\\','/');
            var ext=Path.GetExtension(file).ToLowerInvariant();
            if(ext is not (".md" or ".yaml" or ".yml" or ".json" or ".txt")) throw new IOException("Không hỗ trợ lớp tệp này.");
            kind=relative==Semantic.Controls[0]?"AGENTS":relative==Semantic.Controls[1]?"CI":
                relative==Semantic.Controls[2]?"Router":relative==Semantic.Controls[3]?"Pipeline":
                relative.StartsWith("Anti-Drift Source/",StringComparison.OrdinalIgnoreCase)?"Anti-Drift":
                relative is "90_DESIGN_HISTORY_AND_RECONSIDERATIONS.md" or "93_SUPERSEDED_IDEAS.md"?"lịch sử 90/93":"nguồn local";
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length>MaxBytes) throw new IOException("Nguồn vượt giới hạn truyền toàn tệp; không trả nội dung cắt ngắn.");
            using var data=new MemoryStream(); stream.CopyTo(data);
            var bytes=data.ToArray();
            if(bytes.Length>MaxBytes || stream.Position!=stream.Length) throw new IOException("Chưa chứng minh EOF.");
            bool bom=bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
            var content=new UTF8Encoding(false,true).GetString(bytes,bom?3:0,bytes.Length-(bom?3:0));
            if(content.Contains('\0')) throw new IOException("Nguồn không phải văn bản UTF-8.");
            length=content.Length;
            var read=new SourceRead(relative,kind,mode,true,length,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),null);
            trace.Add(JsonSerializer.Serialize(read));
            return new {success=true,contentItems=new[]{new {type="inputText",text=JsonSerializer.Serialize(new {read,byte_length=bytes.Length,content})}}};
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) {
            var read=new SourceRead(relative,kind,mode,false,0,null,e.Message);
            trace.Add(JsonSerializer.Serialize(read));
            return new {success=false,contentItems=new[]{new {type="inputText",text=JsonSerializer.Serialize(new {read,error="SOURCE_LOAD_BLOCKED: không thay nguồn; chặn phần phụ thuộc."})}}};
        }
    }
}

sealed class SemanticDelivery(string root,SemanticStateStore store,string session,string epoch,string thread,int generation)
{
    sealed class Delivery
    {
        public required string Id,Path,Hash,Token;
        public required string[] Chunks;
        public int Next;
        public bool Ack;
        public object? AckReceipt;
        public int Bytes;
        public string Kind="FULL_FILE", Scope="", Contract="", Identity="", RevisionKey="";
        public string[] Closure=[];
    }
    readonly Dictionary<string,Delivery> deliveries=new();
    public object Read(JsonNode args)
    {
        var path=(string?)args["relative_path"]??throw new IOException("Thiếu đường dẫn.");
        if((string?)args["read_mode"]!="FULL_FILE")throw new IOException("Chỉ FULL_FILE.");
        var file=Semantic.Source(root,path);path=Path.GetRelativePath(root,file).Replace('\\','/');
        if(Path.GetExtension(file).ToLowerInvariant() is not (".md" or ".yaml" or ".yml" or ".txt" or ".json"))throw new IOException("Lớp nguồn không hợp lệ.");
        var currentHash=RoutingCatalog.Hash(file);
        var acked=deliveries.Values.LastOrDefault(d=>d.Kind=="FULL_FILE" && d.Path==path && d.Hash==currentHash && d.Ack);
        if(acked!=null)return new {reused=true,source_hash=acked.Hash,state="ACKED_IN_CONTEXT_GENERATION"};
        var inFlight=deliveries.Values.LastOrDefault(d=>d.Kind=="FULL_FILE" && d.Path==path && d.Hash==currentHash && !d.Ack && d.Next<d.Chunks.Length);
        if(inFlight!=null)return Chunk(inFlight);
        foreach(var oldId in deliveries.Where(kv=>kv.Value.Kind=="FULL_FILE" && kv.Value.Path==path && !kv.Value.Ack).Select(kv=>kv.Key).ToArray())deliveries.Remove(oldId);
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);using var data=new MemoryStream();stream.CopyTo(data);
        var bytes=data.ToArray();if(stream.Position!=stream.Length)throw new IOException("Chưa tới EOF.");
        var bom=bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);var text=new UTF8Encoding(false,true).GetString(bytes,bom?3:0,bytes.Length-(bom?3:0));
        if(text.Contains('\0'))throw new IOException("UTF-8 không hợp lệ.");
        return Start(path,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),text,"FULL_FILE","","",[],"",bytes.Length);
    }
    object Start(string path,string hash,string text,string kind,string scope,string contract,string[] closure,string revisionKey,int? byteLength=null)
    {
        var identity=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        var prior=deliveries.Values.LastOrDefault(d=>d.Path==path && d.Hash==hash && d.Kind==kind && d.Scope==scope && d.Contract==contract && d.Identity==identity && d.RevisionKey==revisionKey && d.Ack);
        if(prior!=null)return new {reused=true,source_hash=hash,kind,scope,content_identity=identity,state="ACKED_IN_CONTEXT_GENERATION"};
        var chunks=new List<string>();for(int i=0;i<text.Length;){int count=Math.Min(16000,text.Length-i);if(i+count<text.Length && char.IsHighSurrogate(text[i+count-1]))count--;chunks.Add(text.Substring(i,count));i+=count;}if(chunks.Count==0)chunks.Add("");
        var fresh=new Delivery{Id=Guid.NewGuid().ToString("N"),Path=path,Hash=hash,Token=Guid.NewGuid().ToString("N"),Chunks=chunks.ToArray(),Bytes=byteLength??Encoding.UTF8.GetByteCount(text),Kind=kind,Scope=scope,Contract=contract,Closure=closure,Identity=identity,RevisionKey=revisionKey};
        deliveries.Add(fresh.Id,fresh);
        return Chunk(fresh);
    }
    public object IssueCatalog()
    {
        var source=new IssueSource(root);
        return Start(IssueSource.PathName,source.Hash,source.Discovery(),"ISSUE_DISCOVERY","",IssueSource.Contract,[],"");
    }
    public object IssueGroup(string address,string revisionKey)
    {
        var source=new IssueSource(root);
        if(!IssueSatisfied("", "",true))throw new IOException("92 discovery chưa ACK hoặc đã stale; dùng FULL_FILE.");
        var closure=source.Closure(address);
        return Start(IssueSource.PathName,source.Hash,closure.Content,"ISSUE_GROUP",address,IssueSource.Contract,closure.Addresses,revisionKey);
    }
    bool Current(Delivery d)=>FrozenContentCurrent(JsonSerializer.SerializeToNode(new {d.Path,d.Hash,d.Kind,d.Scope,d.Contract,d.Identity,d.Closure,d.Bytes,content=string.Concat(d.Chunks)})!,root);
    internal static bool FrozenContentCurrent(JsonNode d,string root)
    {
        try {
            var path=(string)d["Path"]!;var content=(string)d["content"]!;
            if(RoutingCatalog.Hash(Semantic.Source(root,path))!=(string?)d["Hash"])return false;
            if((string?)d["Kind"]=="FULL_FILE") {
                var bytes=Encoding.UTF8.GetBytes(content);
                if((int?)d["Bytes"]==bytes.Length+3)bytes=Encoding.UTF8.Preamble.ToArray().Concat(bytes).ToArray();
                return (int?)d["Bytes"]==bytes.Length && Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))==(string?)d["Hash"];
            }
            var source=new IssueSource(root);var kind=(string?)d["Kind"];
            var expected=kind=="ISSUE_DISCOVERY"?source.Discovery():source.Closure((string)d["Scope"]!).Content;
            var closure=kind=="ISSUE_DISCOVERY"?Array.Empty<string>():source.Closure((string)d["Scope"]!).Addresses;
            return kind is "ISSUE_DISCOVERY" or "ISSUE_GROUP" && content==expected && (string?)d["Contract"]==IssueSource.Contract && (string?)d["Identity"]==AntiDriftCatalog.Digest(content) && JsonNode.DeepEquals(JsonSerializer.SerializeToNode(closure),d["Closure"]);
        }catch{return false;}
    }
    public bool IssueSatisfied(string address,string revisionKey,bool discovery=false)=>deliveries.Values.Any(d=>
        d.Kind==(discovery?"ISSUE_DISCOVERY":"ISSUE_GROUP") && d.Scope==address && (discovery || d.RevisionKey==revisionKey) && d.Ack && d.Next==d.Chunks.Length && Current(d));
    object Chunk(Delivery d)
    {
        if(d.Next>=d.Chunks.Length)throw new IOException("Đã truyền hết; cần ACK.");
        var index=d.Next;var next=index+1;var last=next==d.Chunks.Length;
        store.Save("delivery",d.Id,Evidence(d,next,false),"SOURCE_DELIVER");
        d.Next=next;
        return new {delivery_id=d.Id,source_id=d.Path,source_hash=d.Hash,total_bytes=d.Bytes,chunk_index=index,chunk_count=d.Chunks.Length,is_last=last,content=d.Chunks[index],terminal_token=last?d.Token:null,kind=d.Kind,scope=d.Scope,parser_contract_version=d.Contract,closure_addresses=d.Closure,content_identity=d.Identity,revision_key=d.RevisionKey};
    }
    object Evidence(Delivery d,int next,bool ack)=>new {session,epoch,thread,generation,d.Path,d.Hash,d.Bytes,d.Kind,d.Scope,parser_contract_version=d.Contract,closure_addresses=d.Closure,content_identity=d.Identity,revision_key=d.RevisionKey,next,count=d.Chunks.Length,ack};
    public object Next(JsonNode a,string? issueRevisionKey=null){var id=(string?)a["delivery_id"]??"";if(!deliveries.TryGetValue(id,out var d) || (issueRevisionKey!=null && d.Kind=="ISSUE_GROUP" && d.RevisionKey!=issueRevisionKey))throw new IOException("Delivery không rõ hoặc sai revision.");return Chunk(d);}
    public object Ack(JsonNode a,string? issueRevisionKey=null)
    {
        if(!deliveries.TryGetValue((string?)a["delivery_id"]??"",out var d) || (string?)a["terminal_token"]!=d.Token || d.Next!=d.Chunks.Length || (issueRevisionKey!=null && d.Kind=="ISSUE_GROUP" && d.RevisionKey!=issueRevisionKey) || !Current(d))throw new IOException("ACK không hợp lệ.");
        var receipt=new {delivery_id=d.Id,terminal_token=d.Token,source_hash=d.Hash,next=d.Next,count=d.Chunks.Length,thread,generation,epoch,session};
        store.Save("delivery",d.Id,Evidence(d,d.Next,true),"SOURCE_ACK");d.AckReceipt=receipt;d.Ack=true;return new {acked=true};
    }
    public string ControlStatus(string path)
    {
        try {if(Satisfied(path))return "ACK";}catch(IOException){return "pending";}
        return deliveries.Values.Any(d=>d.Kind=="FULL_FILE" && d.Path==path && d.Next>0)?"loaded":"pending";
    }
    public object FrozenEvidence()=>deliveries.Values.OrderBy(d=>d.Id).Select(d=>new {d.Id,d.Path,d.Hash,d.Token,d.Bytes,content=string.Concat(d.Chunks),chunks=d.Chunks.ToArray(),d.Next,d.Ack,d.AckReceipt,d.Kind,d.Scope,d.Contract,d.Identity,d.Closure,d.RevisionKey,session,epoch,thread,generation}).ToArray();
    public bool Satisfied(string path)=>deliveries.Values.Any(d=>d.Kind=="FULL_FILE" && d.Path==path && d.Ack && d.Next==d.Chunks.Length && RoutingCatalog.Hash(Semantic.Source(root,path))==d.Hash);
}
