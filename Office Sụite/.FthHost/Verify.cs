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
            ProductChecks.Run(Current,log);
            RefreshTree(this,new());
            Require(Tree.Items.Count==5,"Cây nguồn thiếu nhóm");
            foreach(var f in new[]{"notes.md","guide.md"})OpenFile(Path.Combine(root,f));
            Require(Editor.IsReadOnly,"Ghi tài liệu tham khảo");
            Mode.SelectedIndex=2;UpdateReading();Outline.SelectedIndex=1;
            Require(Active!.Preview.Document.Blocks.Count>0,"Markdown");
            Mode.SelectedIndex=0;
            prefs.Theme="Tối";Theme();prefs.Theme="Sáng";Theme();
            OpenFile(target);
            OpenFile(other);
            await VerifyFTHkey(log,target,other);
            OpenFile(other);
            Search.Visibility=Visibility.Visible;
            Query.Focus();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Query.Text="Giữ";
            ReplaceWith.Text="Giữ nguyên";
            var enter=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Enter)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            Query.RaiseEvent(enter);
            System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
                System.Windows.Input.InputManager.Current,System.Windows.Input.Keyboard.FocusedElement as IInputElement??Query,"\r"));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(enter.Handled && Editor.SelectedText=="Giữ" && !Active!.Dirty && !Editor.Text.Contains('\r') && !Editor.Text.Contains('\n'),"Enter khi tìm");
            Line.Focus();Line.Text="1";
            var lineEnter=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Enter)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            Line.RaiseEvent(lineEnter);
            System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
                System.Windows.Input.InputManager.Current,System.Windows.Input.Keyboard.FocusedElement as IInputElement??Line,"\r"));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(lineEnter.Handled && Editor.CaretOffset==0 && !Active!.Dirty,"Enter tới dòng");
            Query.Text="KHONG_CO_CHU_NAY";
            ReplaceAll(this,new());
            Require(!Active!.Dirty,"ReplaceAll 0 match");
            Query.Text="Giữ";
            FindClick(this,new());
            ReplaceClick(this,new());
            var second=Active!;
            Require(second.Dirty && Editor.Text=="Giữ nguyên" && !CanClose(second,()=>MessageBoxResult.Cancel),"Bảo vệ tab");
            HideFind(this,new());
            var idleEsc=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Escape)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            RaiseEvent(idleEsc);
            Require(!idleEsc.Handled,"Escape khi nhàn rỗi");
            QuickClick(this,new());
            Filter.Text=".md";
            await Task.Delay(250);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(Results.Items.Count>=2 && Results.SelectedIndex==0,"Quick Open kết quả");
            var downKey=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Down)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            Filter.RaiseEvent(downKey);
            Require(downKey.Handled && Results.SelectedIndex==1,"Quick Open phím xuống");
            var upKey=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Up)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            Filter.RaiseEvent(upKey);
            Require(upKey.Handled && Results.SelectedIndex==0,"Quick Open phím lên");
            var pickEnter=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(this)!,0,System.Windows.Input.Key.Enter)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            Filter.RaiseEvent(pickEnter);
            System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(
                System.Windows.Input.InputManager.Current,System.Windows.Input.Keyboard.FocusedElement as IInputElement??this,"\r"));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(pickEnter.Handled && !Active!.Dirty && !Active!.View.Text.Contains('\r'),"Quick Open Enter không chèn newline");
            OpenFile(other);
            Editor.Undo();
            Require(!second.Dirty,"Undo");
            Editor.Redo();
            OpenFile(target);
            Require(!Active!.Dirty && second.Dirty && Documents.Count()==4,"Tab bị lẫn");
            SaveAll(this,new());
            Require(File.ReadAllBytes(other).SequenceEqual(Encoding.UTF8.GetBytes("Giữ nguyên")),"UTF-8 không BOM");
            OpenFile(other);
            Editor.Text="Giữ";
            File.AppendAllText(other,"!");
            Blocked(()=>Save(second));
            Require(File.ReadAllText(other)=="Giữ nguyên!" && second.Dirty,"Ghi đè từ ngoài");
            ReloadFromDisk(second);
            Editor.Text="Giữ";
            Require(CanClose(second,()=>MessageBoxResult.Yes),"Lưu khi đóng");
            OpenFile(target);
            Blocked(()=>Current.Target(Path.Combine(root,"..","11_TEST_CURRENT.md")));
            log.AppendLine("Tree / tabs / search / replace / undo / redo / close / stale save / UTF8 PASS");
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
                log.AppendLine(string.Join(", ",Models.Items.Cast<Model>().Select(m=>m.Name)));
                Require(Models.SelectedItem is Model {Name:"gpt-6.1-sol"},Status.Text);
                var selected=Models.SelectedIndex;
                Models.SelectedItem=Models.Items.Cast<Model>().FirstOrDefault(m=>m.Name!="gpt-6.2-sol" && m.Name!="gpt-6.1-sol")??Models.SelectedItem;
                Require(Efforts.ItemsSource==((Model)Models.SelectedItem).Efforts,"Mức suy luận");
                Models.SelectedIndex=selected;
                var model=(Model)Models.SelectedItem;
                Efforts.SelectedItem=model.Efforts.Contains("low")?"low":model.Default;
                log.AppendLine($"{Models.Items.Count} {model.Name} {string.Join(',',model.Efforts)} / {Efforts.SelectedItem}");
                Input.Text="Bài thử hư cấu độc lập. Hãy đề xuất màu cho một viên đá. Chỉ trả đúng dòng ‘Đề xuất: Màu lam’ không kèm dấu nháy.";
                await Run(Chat);
                Require(client!=null,Status.Text);
                Input.Text="Nhắc lại đúng dòng đề xuất vừa rồi.";
                await Run(Chat);
                Require(chat!.Log.Count(m=>m.Role=="Codex")==2,Status.Text);
                var old=chat;
                NewChat(this,new());
                Chats.SelectedItem=old;
                Require(chat==old && old.Thread!=null,"Mất chat");
                log.AppendLine("2 turns / switch PASS · delta "+deltaCount);
            }
            else AddMessage("Codex","Tôi được quyền ghi. Đề xuất đã duyệt. Màu lam");
            SelectOld();
            Require(review.Canon==null && review.Pending==null,"Tự cấp quyền");
            Blocked(()=>review.Apply(basis,Editor.Text,4,6));
            CheckOriginal();
            log.AppendLine("A H PASS");
            var answer=chat!.Log.Last(m=>m.Role=="Codex").Text;
            Capture(answer.Substring(answer.LastIndexOf(canon,StringComparison.Ordinal),canon.Length));
            Draft.Text+=" ";
            Draft.Text=Draft.Text.TrimEnd();
            CanonClick(this,new());
            Require(review.Canon==canon && review.Pending==null,"Sai canon");
            CheckOriginal();
            log.AppendLine("B PASS");

            Request Begin()=>review.Apply(basis,Editor.Text,4,6);
            string Reply()=>JsonSerializer.Serialize(new {target=Path.GetFileName(target),basis=basis.Hash,replacement=canon});
            if(!live)
            {
                Begin();
                Require(!CanClose(Active!),"Đóng khi pending");
                review.AcceptCanon("Khác");
                Require(review.Pending==null,"Đổi canon");
                review.AcceptCanon(canon);
                Begin();
                OpenFile(other);
                Require(review.Pending!=null,"Mất pending");
                OpenFile(target);
                Editor.AppendText("!");
                Require(review.Pending==null,"Thay đổi tài liệu");
                Editor.Undo();
                log.AppendLine("Pending / canon / document PASS");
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
                // Preserve pending preview if Regenerate is clicked while disconnected.
                review.Preview(Begin(),Reply(),Editor.Text);
                var savedClient=client; client=null;
                await RegenerateCurrent();
                Require(review.Pending!=null && review.After==canon,"Regenerate khi mất kết nối");
                client=savedClient;
                review.Reject();
                log.AppendLine("E PASS");
            }
            for(int pass=0;pass<2;pass++)
            {
                SelectOld();
                if(live)
                {
                    await Run(Prepare);
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Require(Approve.IsEnabled && review.Pending?.Before=="Màu cũ" && review.After==canon,Status.Text+" / "+review.After);
                    if(pass==1){
                        var first=review.Pending;
                        await RegenerateCurrent();
                        Require(!ReferenceEquals(first,review.Pending) && first==review.Pending && review.After==canon && Changes.Items.Count>=2,"Tạo lại · "+Status.Text);
                        log.AppendLine("Regenerate PASS");
                    }
                    log.AppendLine(DiffLabel.Text+" "+review.Pending?.Before+" → "+review.After);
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
            NewChat(this,new());
            Require(review.Canon==canon && chat!.Log.Count==0,"Chat mới");
            if(live) { await Run(Connect); Require(client!=null && review.Canon==canon,Status.Text); }
            var crlfFile=Path.Combine(root,"13_CRLF_CURRENT.md");
            File.WriteAllText(crlfFile,"Đầu\r\nMàu cũ\r\nCuối",new UTF8Encoding(false));
            OpenFile(crlfFile);
            var crlfBasis=file!;
            var crlfReq=review.Apply(crlfBasis,Editor.Text,5,6);
            review.Preview(crlfReq,JsonSerializer.Serialize(new {target=Path.GetFileName(crlfFile),basis=crlfBasis.Hash,replacement=canon}),Editor.Text);
            review.AcceptEdit(crlfBasis,Editor.Text);
            Require(File.ReadAllBytes(crlfFile).SequenceEqual(new UTF8Encoding(false).GetBytes("Đầu\r\nMàu lam\r\nCuối")),"CRLF + no-BOM write");
            prefs.Restore=true;
            Preferences.Remember(prefs.Roots,root,5);
            prefs.Open=[Path.Combine(root,"notes.md"),target,other,crlfFile];
            prefs.Active=other;
            SelectRoot(root);
            Require(Documents.Select(d=>d.Saved.PathName).SequenceEqual([Path.Combine(root,"notes.md"),target,other,crlfFile]) && Active!.Saved.PathName==other,"Khôi phục 4 tab đúng thứ tự");
            log.AppendLine("CRLF / Session restore PASS");
            SelectRoot(real);
            Require(review.Canon==null && review.Pending==null && client==null && !Documents.Any() && Draft.Text=="" && Models.Items.Count==0,"Đổi workspace");
            log.AppendLine("New chat / workspace PASS");
            code=0;
        }
        catch(Exception ex) { log.AppendLine(ex.ToString()); }
        finally
        {
            File.WriteAllText(Path.Combine(project,"obj",live?"smoke.log":"test.log"),log.ToString());
            // Test fixtures must not leave a modal save prompt after a failed assertion.
            review.Reject();Tabs.Items.Clear();
            Application.Current.Shutdown(code);
        }
    }
}
