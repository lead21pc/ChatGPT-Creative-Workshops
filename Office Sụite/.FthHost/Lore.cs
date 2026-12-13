global using System.IO;
global using System.Diagnostics;
global using System.Text;
global using System.Text.Json;
global using System.Text.Json.Nodes;

record Workspace(string Root, string Repo)
{
    public static Workspace Select(string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!File.Exists(Path.Combine(root, "00_AETHERFIRE_CONSOLIDATION_INDEX.md")))
            throw new IOException("Thiếu chỉ mục FTH.");
        return new(root, Git(root, "rev-parse", "--show-toplevel"));
    }

    public static string Git(string root, params string[] args)
    {
        var info = new ProcessStartInfo("git.exe") {
            WorkingDirectory=root, CreateNoWindow=true, UseShellExecute=false,
            RedirectStandardOutput=true, RedirectStandardError=true, StandardOutputEncoding=Encoding.UTF8
        };
        foreach (var arg in new[]{"--no-optional-locks","--literal-pathspecs","-c","core.fsmonitor=false"}.Concat(args))
            info.ArgumentList.Add(arg);
        using var p = Process.Start(info)!;
        var error = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd().TrimEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new IOException(error.Result);
        return output;
    }

    public string Target(string path)
    {
        path = Path.GetFullPath(path);
        if (Path.GetDirectoryName(path) != Root || path[2..].Contains(':') ||
            !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path), @"^[0-8]\d_.+_CURRENT\.md$"))
            throw new IOException("Chọn tệp lore NN_…_CURRENT.md trực tiếp tại root FTH (00–89).");
        for (string? part=path; part!=null; part=Path.GetDirectoryName(part))
            if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Không hỗ trợ liên kết hoặc junction.");
        return path;
    }
}

record Basis(Workspace Space, string PathName, string Head, string Branch, string Status,
             string Index, string Hash, string Text, bool Bom)
{
    static readonly UTF8Encoding Utf = new(false,true);
    public static Basis Read(Workspace w, string file)
    {
        file = w.Target(file);
        string Git(params string[] args) => Workspace.Git(w.Root,args);
        if (Git("rev-parse","--show-toplevel") != w.Repo) throw new IOException("Kho Git đã đổi.");
        string name = Path.GetFileName(file);
        var head = Git("rev-parse","HEAD");
        var branch = Git("branch","--show-current");
        var status = Git("status","--porcelain=v1","--",name);
        var index = Git("ls-files","--stage","--",name);
        if (Git("ls-files","-u","--",name).Length>0) throw new IOException("Tệp đang xung đột Git.");
        var bytes = File.ReadAllBytes(file);
        var bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        var text = Utf.GetString(bytes,bom?3:0,bytes.Length-(bom?3:0));
        if (text.Contains('\0')) throw new IOException("Cần văn bản UTF-8.");
        return new(w,file,head,branch,status,index,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),text,bom);
    }

    public void Check(string editor)
    {
        if (editor != Text || Read(Space,PathName)!=this)
            throw new IOException("Căn cứ đã cũ hoặc có sửa chưa lưu. Kiểm tra, mở lại và chuẩn bị lại.");
    }

    public void Write(string content)
    {
        string tmp = System.IO.Path.Combine(Space.Root, System.IO.Path.GetRandomFileName());
        using (var stream = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write)) {}
        try
        {
            File.WriteAllText(tmp,content,new UTF8Encoding(Bom,true));
            Check(Text);
            File.Replace(tmp,PathName,null);
        }
        finally { File.Delete(tmp); }
    }
}

record Request(Basis Source,int Start,int Count,string Canon)
{
    public string Before => Source.Text.Substring(Start,Count);
    public string Name => Path.GetFileName(Source.PathName);
    public string Prompt => "Chỉ soạn phần thay thế, không dùng công cụ. Trả JSON theo schema.\n" +
        JsonSerializer.Serialize(new {
            accepted_canon=Canon, target_files=new[]{Name},
            allowed_scope=new {start_utf16=Start,length_utf16=Count,original=Before},
            preserve_constraints="Giữ nguyên mọi nội dung ngoài vùng chọn và các chi tiết không liên quan.",
            forbidden_changes="Không ghi tệp, không đổi tệp khác, không thêm quyết định canon.",
            basis=Source.Hash, verification_required="Đối chiếu vùng chọn và canon, trả đúng target, basis và replacement."
        });
}

sealed class Review
{
    public string? Canon {get;private set;}
    public Request? Pending {get;private set;}
    public string? After {get;private set;}
    public void Reject() { Pending=null; After=null; }
    public void AcceptCanon(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new Exception("Chọn hoặc nhập phần muốn nhận.");
        Reject();
        Canon=text;
    }
    public Request Apply(Basis source,string editor,int start,int count)
    {
        Reject();
        if (Canon==null || count<=0 || start<0 || start>editor.Length-count)
            throw new Exception("Cần canon đã nhận và vùng chọn trong tệp đích.");
        source.Check(editor);
        return Pending=new(source,start,count,Canon);
    }
    public void Preview(Request r,string json,string editor)
    {
        if (!ReferenceEquals(Pending,r) || After!=null) throw new Exception("Yêu cầu đã hết hiệu lực.");
        var obj = JsonNode.Parse(json)!.AsObject();
        if (obj.Count!=3 || (string?)obj["target"]!=r.Name || (string?)obj["basis"]!=r.Source.Hash ||
            (string?)obj["replacement"] is not string value || value.Contains('\0'))
            throw new Exception("Sai tệp, căn cứ hoặc phạm vi phản hồi.");
        r.Source.Check(editor);
        After=value.ReplaceLineEndings(r.Source.Text.Contains("\r\n")?"\r\n":"\n");
        if (After==r.Before) { Reject(); throw new Exception("Không có thay đổi."); }
    }
    public void AcceptEdit(Basis current,string editor)
    {
        var r=Pending;
        var after=After;
        Reject();
        if (r==null || r.Canon!=Canon || current!=r.Source || after==null)
            throw new Exception("Không có bản sửa hợp lệ.");
        current.Check(editor);
        current.Write(editor.Remove(r.Start,r.Count).Insert(r.Start,after));
    }
}
