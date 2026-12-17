static class BrokerChecks
{
    public static int Run()
    {
        var root=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"..","..","..","obj","broker-"+Guid.NewGuid().ToString("N"))).FullName;
        var log=new StringBuilder();
        try {
            void Check(bool ok,string label){if(!ok)throw new Exception(label);log.AppendLine(label+" PASS");}
            var trace=new List<string>();var broker=new SourceBroker(root,trace);
            JsonNode Read(string path,string mode="FULL_FILE")=>JsonSerializer.SerializeToNode(broker.Read(JsonSerializer.SerializeToNode(new {relative_path=path,read_mode=mode})))!;
            Check(trace.Count==0,"Không tự nạp nguồn khi khởi tạo/không có yêu cầu");
            var text=string.Concat(Enumerable.Repeat("Dòng tiếng Việt \r\n",1000))+"EOF cuối";
            File.WriteAllText(Path.Combine(root,"sample.md"),text,new UTF8Encoding(true));
            var result=Read("sample.md");var payload=JsonNode.Parse((string)result["contentItems"]![0]!["text"]!)!;
            Check((bool)result["success"]! && (string?)payload["content"]==text && (bool)payload["read"]!["complete"]! &&
                (int)payload["read"]!["length"]! ==text.Length,"FULL_FILE Unicode BOM CRLF tới EOF");
            Check(trace.Count==1 && (string?)JsonNode.Parse(trace[0])?["relative_path"]=="sample.md" && !trace[0].Contains("EOF cuối"),"Trace không lưu nội dung/suy luận");
            var before=File.ReadAllBytes(Path.Combine(root,"sample.md"));
            foreach(var path in new[]{"../sample.md",Path.Combine(Path.GetPathRoot(root)!,"outside.md"),"Source_Archive/test.md","a/sOuRcE_aRcHiVe/test.md","missing.md","Source_Archive./test.md","a/Source_Archive /x.md","sample.md:stream",".git/config"})
                Check((bool)Read(path)["success"]! ==false,"Từ chối "+path);
            File.WriteAllText(Path.Combine(root,"large.md"),new string('x',SourceBroker.MaxBytes+1));
            Check(!(bool)Read("large.md")["success"]!,"Quá lớn thất bại không cắt ngắn");
            Check(!(bool)Read("sample.md","NODE_OR_FULL")["success"]!,"Từ chối mode khác FULL_FILE");
            File.WriteAllBytes(Path.Combine(root,"invalid.md"),[255,255]);
            Check(!(bool)Read("invalid.md")["success"]!,"Từ chối UTF-8 lỗi");
            File.WriteAllText(Path.Combine(root,"code.cs"),"test");
            Check(!(bool)Read("code.cs")["success"]!,"Từ chối lớp tệp khác");
            Check(before.SequenceEqual(File.ReadAllBytes(Path.Combine(root,"sample.md"))),"Broker không đổi nguồn");
            var next=Directory.CreateDirectory(Path.Combine(root,"next")).FullName;
            File.WriteAllText(Path.Combine(next,"sample.md"),"Nguồn root mới");
            var junction=new ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"/c","mklink","/J",Path.Combine(root,"link"),next})junction.ArgumentList.Add(arg);
            using(var process=Process.Start(junction)!) {process.StandardOutput.ReadToEnd();process.StandardError.ReadToEnd();process.WaitForExit();Check(process.ExitCode==0,"Tạo junction thử cục bộ");}
            Check(!(bool)Read("link/sample.md")["success"]!,"Từ chối junction/reparse");
            var nextTrace=new List<string>();var nextBroker=new SourceBroker(next,nextTrace);
            Check((string?)JsonNode.Parse((string)JsonSerializer.SerializeToNode(nextBroker.Read(JsonSerializer.SerializeToNode(new {relative_path="sample.md",read_mode="FULL_FILE"})))!["contentItems"]![0]!["text"]!)?["content"]=="Nguồn root mới" && nextTrace.Count==1,"Broker mới gắn đúng root, trace riêng");
            foreach(var file in Semantic.Controls){var path=Path.Combine(root,file);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,"entry");}
            var session=new Conversation("thử",null);
            Semantic.Bind(session,root,"codex","m","low"); session.Thread="old";session.Trace.Add("old");
            foreach(var file in Semantic.Controls){var path=Path.Combine(next,file);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,"entry");}
            Semantic.Bind(session,next,"codex","m","low");
            Check(session.Thread==null && session.Trace.Count==0,"Đổi workspace vô hiệu thread và trace");
            var binding=Semantic.Binding(root,"codex","m","low");
            Check(binding!=Semantic.Binding(root,"codex","m","high"),"Effort đổi binding");
            File.AppendAllText(Path.Combine(root,"AGENTS.md")," đổi");
            Check(binding!=Semantic.Binding(root,"codex","m","low"),"Controls đổi binding");
            var reply=JsonSerializer.SerializeToNode(new {cwd=root,thread=new {environments=Array.Empty<object>()},runtimeWorkspaceRoots=Array.Empty<string>(),instructionSources=Array.Empty<string>()})!;
            Semantic.Confirm(reply,root);
            reply["runtimeWorkspaceRoots"]=new JsonArray(root);
            bool denied=false;try{Semantic.Confirm(reply,root);}catch(IOException){denied=true;}
            Check(denied,"Từ chối phản hồi còn workspace native");
            var real=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),@"CI Versioning Audit & Changelog\Project Feather Core");
            if(Directory.Exists(real)) {
                var actualTrace=new List<string>();var actualBroker=new SourceBroker(real,actualTrace);
                foreach(var file in new[]{"AGENTS.md",Semantic.Controls[1],Semantic.Controls[2],"00_AETHERFIRE_CONSOLIDATION_INDEX.md","92_OPEN_ISSUES_CURRENT.md"}) {
                    var actual=JsonSerializer.SerializeToNode(actualBroker.Read(JsonSerializer.SerializeToNode(new {relative_path=file,read_mode="FULL_FILE"})))!;
                    var content=JsonNode.Parse((string)actual["contentItems"]![0]!["text"]!)!;
                    Check((bool)actual["success"]! && (string?)content["content"]==File.ReadAllText(Path.Combine(real,file)),"Host FULL_FILE nguồn thật "+file);
                }
            }
            log.AppendLine("Không mô phỏng quyết định CI/Router; ngữ nghĩa live chưa kiểm chứng.");
            return 0;
        }catch(Exception e){log.AppendLine(e.ToString());return 1;}
        finally{File.WriteAllText(Path.Combine(root,"..","broker-test.log"),log.ToString());}
    }
}
