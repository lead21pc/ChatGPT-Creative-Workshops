public partial class Host
{
    async void AuditCheckerClick(object sender,System.Windows.RoutedEventArgs args)
        =>await Run(AuditCurrentChecker);
    void CheckerToggleChanged(object sender,System.Windows.RoutedEventArgs args)
    {
        if(VerificationTrace!=null)VerificationTrace.Text=(chat?.Verification??new VerificationState()).Display(ExecutionChecker.IsChecked==true);
    }
    void RefreshVerificationClick(object sender,System.Windows.RoutedEventArgs args)=>Try(()=>{
        var owner=chat??throw new IOException("Chưa có evidence.");
        var state=owner.Verification;
        var original=state.Evidence??throw new IOException("Chưa có evidence.");
        var current=ExecutionVerifier.Verify(original,Current.Root);
        if(state.Deterministic!=null && state.Deterministic.Json!=current.Json)state.FreshnessStale=true;
        if(current.Status=="PASS")state.FreshnessStale=false;
        state.Deterministic=current;
        owner.StateStore??=new(Current.Root,stateDirectoryOverride);
        VerificationRunner.Persist(owner,"deterministic-refresh",current);
        VerificationTrace.Text=state.Display(ExecutionChecker.IsChecked==true);
    });
    async Task AuditCurrentChecker(CancellationToken ct)
    {
        var owner=chat??throw new IOException("Chưa có lượt để audit checker.");
        var state=owner.Verification;
        var original=state.Evidence??throw new IOException("Thiếu original evidence.");
            if(client==null || Models.SelectedItem is not ProviderModel model || state.Checker==null || state.Deterministic==null)throw new IOException("Cần checker report và kết nối model.");
            var current=ExecutionVerifier.Verify(original,Current.Root);
            if(current.Status!="PASS" || state.CheckerState(true)=="STALE" || state.FreshnessStale) {
                state.FreshnessStale=true;VerificationTrace.Text=state.Display(ExecutionChecker.IsChecked==true);
                throw new IOException("Evidence/report đã stale hoặc mechanical check chưa PASS.");
            }
            state.Meta=await IndependentVerification.Run(client,model,model.HasReasoning?(string?)Efforts.SelectedItem??"":"",Current.Root,original,state.Deterministic,"meta",ct,state.Checker,1);
            owner.StateStore??=new(Current.Root,stateDirectoryOverride);
            VerificationRunner.Persist(owner,"meta",state.Meta);
            state.FreshnessStale=ExecutionVerifier.Verify(original,Current.Root).Json!=current.Json;
            VerificationTrace.Text=state.Display(ExecutionChecker.IsChecked==true);
    }
}
