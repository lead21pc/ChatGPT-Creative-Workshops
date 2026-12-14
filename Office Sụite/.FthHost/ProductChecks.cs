static class ProductChecks
{
    public static void Run(Workspace w,StringBuilder log)
    {
        void Check(bool ok,string what){if(!ok)throw new InvalidOperationException(what);}
        string At(string name)=>Path.Combine(w.Root,name);
        var sample=new Preferences{Size=21,Theme="Tối",Roots=[w.Root],Bounds=new System.Windows.Rect(50,50,1024,700),Open=[At("guide.md")]};
        var path=At("settings.json");
        sample.Save(path);
        var read=Preferences.Read(path);
        Check(read.Theme=="Tối" && read.Size==21 && read.Bounds==sample.Bounds && read.Open.Single()==sample.Open.Single(),"Thiết lập");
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
        var diff=ChangeRow.Build("a\nb","a\nc",5);
        Check(diff.Length==3 && diff[1].Sign=="-" && diff[2].Sign=="+","Diff");
        var model=new Model("test",["low","high"],"high",true);
        Check(Model.Choose([model],"unknown")==model && model.Level("low")=="low" && model.Level("x")=="high","Model");
        log.AppendLine("Settings / containment / search / outline / diff / model PASS");
    }
}
