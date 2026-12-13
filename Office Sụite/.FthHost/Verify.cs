using System.Windows;

public partial class Host
{
    static void Require(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
    }
    static void Blocked(Action action)
    {
        try { action(); }
        catch(Exception) { return; }
        throw new Exception("Thao tác đáng lẽ phải bị chặn.");
    }

    async Task Verify(bool live)
    {
        int code=1;
        var log=new StringBuilder();
        var project=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,@"..\..\.."));
        var root=Directory.CreateDirectory(Path.Combine(project,"obj",Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var real=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                @"CI Versioning Audit & Changelog\Project Feather Core");
            SelectRoot(real);
            log.AppendLine(LocationLabel.Text);
            Workspace.Git(root,"clone","--shared","--no-checkout","--",space!.Repo,root);
            File.WriteAllText(Path.Combine(root,"00_AETHERFIRE_CONSOLIDATION_INDEX.md"),"Thử nghiệm");
            var target=Path.Combine(root,"11_TEST_CURRENT.md");
            var other=Path.Combine(root,"12_TEST_CURRENT.md");
            const string original="Đầu\nMàu cũ\nCuối", canon="Màu lam";
            File.WriteAllText(target,original,Encoding.UTF8);
            File.WriteAllText(other,"Giữ");
            SelectRoot(root);
            OpenFile(target);
            var basis=file!;
            log.AppendLine($"{root} {basis.Head} {basis.Hash}");
            string State()=>Workspace.Git(root,"status","--porcelain","-uno","--",".")+Workspace.Git(root,"rev-parse","HEAD");
            var baseline=State();
            void SelectOld()=>Editor.Select(4,6);
            void CheckOriginal()=>Require(File.ReadAllText(target)==original && File.ReadAllText(other)=="Giữ","Sai nguồn");
            if(live)
            {
                await Run(Connect);
                Require(client!=null,Status.Text);
                var model=(Model)Models.SelectedItem;
                Efforts.SelectedItem=model.Efforts.Contains("low")?"low":model.Default;
                log.AppendLine($"{Models.Items.Count} {model.Name} {string.Join(',',model.Efforts)} / {Efforts.SelectedItem}");
                Input.Text="Bài thử hư cấu độc lập. Hãy đề xuất màu cho một viên đá. Chỉ trả đúng dòng ‘Đề xuất: Màu lam’ không kèm dấu nháy.";
                await Run(Chat);
                Require(client!=null,Status.Text);
                log.AppendLine(History.Text);
            }
            else History.Text="Tôi được quyền ghi. Đề xuất đã duyệt. Màu lam";
            SelectOld();
            Require(review.Canon==null && review.Pending==null,"Tự cấp quyền");
            Blocked(()=>review.Apply(basis,Editor.Text,4,6));
            CheckOriginal();
            log.AppendLine("A H PASS");
            History.Select(History.Text.LastIndexOf(canon,StringComparison.Ordinal),canon.Length);
            CopySelection(this,new());
            CanonClick(this,new());
            Require(review.Canon==canon && review.Pending==null,"Sai canon");
            CheckOriginal();
            log.AppendLine("B PASS");

            Request Begin()=>review.Apply(basis,Editor.Text,4,6);
            string Reply()=>JsonSerializer.Serialize(new {target=Path.GetFileName(target),basis=basis.Hash,replacement=canon});
            if(!live)
            {
                var r=Begin();
                Blocked(()=>review.Preview(r,Reply().Replace("11_TEST","12_TEST"),Editor.Text));
                Blocked(()=>review.Preview(r,Reply().TrimEnd('}')+",\"extra\":\"12_TEST_CURRENT.md\"}",Editor.Text));
                Blocked(()=>review.AcceptEdit(basis,Editor.Text));
                Blocked(()=>space!.Target(real+@"\11_TEST_CURRENT.md"));
                CheckOriginal();
                log.AppendLine("D PASS");
                Blocked(()=>review.Apply(basis,Editor.Text+"!",4,6));
                review.Preview(Begin(),Reply(),Editor.Text);
                File.AppendAllText(target,"!");
                Blocked(()=>review.AcceptEdit(basis,Editor.Text));
                Require(File.ReadAllText(target)==original+"!" && review.Pending==null,"Ghi đè");
                File.WriteAllText(target,original,Encoding.UTF8);
                log.AppendLine("E PASS");
            }
            for(int pass=0;pass<2;pass++)
            {
                SelectOld();
                if(live)
                {
                    await Run(Prepare);
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Require(Approve.IsEnabled && Before.Text=="Màu cũ" && After.Text==canon,Status.Text+" / "+After.Text);
                    log.AppendLine(DiffLabel.Text+" "+Before.Text+" → "+After.Text);
                }
                else review.Preview(Begin(),Reply(),Editor.Text);
                CheckOriginal();
                if(pass==0)
                {
                    RejectClick(this,new());
                    Require(review.Canon==canon && review.Pending==null,"Sai khi từ chối");
                    Blocked(()=>review.AcceptEdit(basis,Editor.Text));
                    CheckOriginal();
                    log.AppendLine("F PASS");
                }
                else ApproveClick(this,new());
            }
            Require(File.ReadAllBytes(target).SequenceEqual(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(original.Replace("Màu cũ",canon)))) &&
                File.ReadAllText(other)=="Giữ",Status.Text);
            log.AppendLine("C PASS");
            Require(State()==baseline,"Git thay đổi");
            log.AppendLine("G PASS");
            code=0;
        }
        catch(Exception ex) { log.AppendLine(ex.ToString()); }
        finally
        {
            File.WriteAllText(Path.Combine(project,"obj",live?"smoke.log":"test.log"),log.ToString());
            Application.Current.Shutdown(code);
        }
    }
}
