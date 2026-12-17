static class ProductChecks
{
    public static void Run(Workspace w,StringBuilder log)
    {
        void Check(bool ok,string what){if(!ok)throw new InvalidOperationException(what);}
        string At(string name)=>Path.Combine(w.Root,name);
        var sample=new Preferences{Language="en",Size=21,Theme="Tối",Roots=[w.Root],Bounds=new System.Windows.Rect(50,50,1024,700),Open=[At("guide.md")]};
        var path=At("settings.json");
        sample.Save(path);
        var read=Preferences.Read(path);
        Check(read.Language=="en" && read.Theme=="Tối" && read.Size==21 && read.Bounds==sample.Bounds && read.Open.Single()==sample.Open.Single(),"Thiết lập");
        File.WriteAllText(path,"{\"Theme\":\"Unknown\",\"Size\":18}");
        Check(Preferences.Read(path).Theme=="Hệ thống" && Preferences.Read(path).Size==18,"Chuẩn hóa theme");
        Check(Preferences.Read(path).Language=="vi","Legacy language defaults to Vietnamese");
        foreach(var invalid in new[]{"null","\"fr\""}) {
            File.WriteAllText(path,"{\"Language\":"+invalid+",\"Size\":18}");
            var normalized=Preferences.Read(path);
            Check(normalized.Language=="vi" && normalized.Size==18,"Invalid language preserves other settings");
        }
        File.WriteAllText(path,"{\"Size\":5}");
        Check(Preferences.Read(path).Size==16,"Cỡ chữ ngoài biên");
        File.WriteAllText(path,"{");
        Check(Preferences.Read(path).Size==16,"Cấu hình hỏng");
        var source="# **Một**\n\n## Hai\n\n> chữ thử\n\n~~~\n# code\n~~~";
        File.WriteAllText(At("notes.md"),source);
        File.WriteAllText(At("guide.md"),"# Mục\n\n**đậm**\n- *nghiêng*");
        Directory.CreateDirectory(At("Source_Archive"));
        File.WriteAllText(At("Source_Archive/notes.md"),source);
        var control=Directory.CreateDirectory(At("Project Feather Core CI")).FullName;
        var restricted=Path.Combine(control,"11_TEST_CURRENT.md");
        File.WriteAllText(restricted,"Chỉ đọc");
        Check(!w.Writable(w.Target(restricted)) && !w.Writable(At("92_TEST_CURRENT.md")),"Phạm vi");
        var offline=w with {GitError="fatal: detected dubious ownership"};
        var reference=Basis.Read(offline,At("11_TEST_CURRENT.md"));
        Check(!offline.Writable(reference.PathName) && reference.Text.Length>0,"Chỉ đọc khi thiếu Git");
        try {reference.Write("Không được ghi");throw new InvalidOperationException("Ghi khi thiếu Git");}
        catch(IOException){}
        var hits=Sources.Quick(w.Root,Sources.Files(w.Root,false,default),"notes");
        Check(hits.Single().PathName==At("notes.md"),"Tìm tệp");
        Check(Sources.Search(w,"chữ thử",false,default).Single().Line==5 && Sources.Search(w,"chữ thử",true,default).Count()==2,"Tìm chữ");
        var heads=Reading.Outline(source);
        Check(heads.Length==2 && heads[1].Line==3 && heads[0].Title=="Một","Mục lục "+string.Join(",",heads.Select(x=>x.Title)));
        var entityHeads=Reading.Outline("# A &amp; B <https://example.com>");
        Check(entityHeads.Single().Title=="A & B https://example.com","Mục lục entity/autolink");
        var mdBrush=System.Windows.Media.Brushes.Black;
        var renderedDoc=Reading.Render("Đoạn &amp; <https://example.com> <span>x</span>\n\n| Cột 1 | Cột 2 |\n| --- | --- |\n| Tiếng Việt | Giá trị |\n",mdBrush,mdBrush,mdBrush,14);
        var renderedText=new System.Windows.Documents.TextRange(renderedDoc.ContentStart,renderedDoc.ContentEnd).Text;
        Check(!renderedText.Contains("Markdig.Syntax") && renderedText.Contains("&") && renderedText.Contains("https://example.com") && renderedDoc.Blocks.OfType<System.Windows.Documents.Table>().Any(),"Markdown render/table");
        var diff=ChangeRow.Build("a\nb","a\nc",5);
        Check(diff.Length==3 && diff[1].Sign=="-" && diff[2].Sign=="+","Diff");
        var uniDiff=ChangeRow.Build("Dòng 1\r\nTiếng Việt cũ\r\n\r\nDòng 4","Dòng 1\r\nTiếng Việt mới\r\nThêm\r\nDòng 4",1);
        Check(uniDiff.Any(x=>x.Sign=="-" && x.Text.Contains("Tiếng Việt cũ")) && uniDiff.Any(x=>x.Sign=="+" && x.Text.Contains("Thêm")),"Diff unicode/CRLF");
        var model=new ProviderModel("test",["low","high"],"high",true);
        Check(ProviderModel.Choose([model],"unknown")==model && model.Level("low")=="low" && model.Level("x")=="high","Model");
        var noReasoning=new ProviderModel("plain",[],"",true);
        Check(!noReasoning.HasReasoning && noReasoning.Level("high")=="","Model không có suy luận");
        var parsedModels=CodexCliProvider.ParseModels(JsonNode.Parse("[{\"model\":\"m1\",\"supportedReasoningEfforts\":[{\"reasoningEffort\":\"low\"}]},{\"model\":\"m2\",\"hidden\":true,\"supportedReasoningEfforts\":[{\"reasoningEffort\":\"high\"}]},{\"model\":\"bad\"}]")!.AsArray());
        Check(parsedModels.Count==1 && parsedModels[0].Name=="m1" && parsedModels[0].DefaultReasoning=="low","ParseModels");
        File.WriteAllText(path,"{\"Theme\":\"Sáng\",\"Size\":16}");
        var legacyPref=Preferences.Read(path);
        Check(legacyPref.Provider=="" && legacyPref.Model=="","Legacy preferences do not hardcode provider/model");
        foreach(var relative in new[]{"../outside.md","Source_Archive/notes.md","a/sOuRcE_aRcHiVe/x.md","missing.md"}) {
            bool rejected=false;
            try {Semantic.Source(w.Root,relative);} catch(IOException){rejected=true;} catch(UnauthorizedAccessException){rejected=true;}
            Check(rejected,"Biên nguồn "+relative);
        }
        var semanticRoot=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(w.Root)!,"semantic-"+Guid.NewGuid().ToString("N"))).FullName;
        foreach(var file in new[]{"AGENTS.md"}) {
            var full=Path.Combine(semanticRoot,file);Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full,"Control thử");
        }
        var binding=Semantic.Binding(semanticRoot,"codex","m","low");
        Check(binding!=Semantic.Binding(semanticRoot,"codex","m","high") && binding!=Semantic.Binding(semanticRoot,"codex","n","low") && binding!=Semantic.Binding(semanticRoot,"openai","m","low"),"Ràng buộc provider/model/effort");
        File.AppendAllText(Path.Combine(semanticRoot,"AGENTS.md")," đổi");
        Check(binding==Semantic.Binding(semanticRoot,"codex","m","low"),"Retired workspace controls do not bind runtime");
        Semantic.Confirm(JsonNode.Parse(JsonSerializer.Serialize(new {cwd=w.Root,instructionSources=Array.Empty<string>(),runtimeWorkspaceRoots=Array.Empty<string>(),thread=new {environments=Array.Empty<object>()}}))!,w.Root);
        bool wrong=false;
        try {Semantic.Confirm(JsonNode.Parse("{}")!,w.Root);}catch(IOException){wrong=true;}
        Check(wrong,"Sai root/entry");
        log.AppendLine("A3: kiểm biên preflight, controls, model/effort, entry PASS; không chứng minh biên công cụ native hoặc ngữ nghĩa live");
        log.AppendLine("Settings / containment / search / outline / markdown / diff / model PASS");
    }
}
