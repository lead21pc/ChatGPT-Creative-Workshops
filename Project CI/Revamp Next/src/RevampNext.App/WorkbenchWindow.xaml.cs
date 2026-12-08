using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RevampNext.Core;

namespace RevampNext.App;

public partial class WorkbenchWindow : Window
{
    private readonly WorkbenchSession _session;
    private readonly IssueCoordinator _legacy;
    private readonly string _dataRoot;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private string? _id;
    private bool _changing;
    private bool _refreshing;
    private TaskCompletionSource? _refreshDone;
    private int _selection;
    private bool _closed;
    private bool _creating;
    private string? _projectedKey;
    private readonly Dictionary<string, bool> _grants = new();
    private readonly Dictionary<string, string> _terminalStatus = new();
    private sealed record StreamItem(string Id, string Label) { public override string ToString() => Label; }
    private sealed record HistoryItem(string Id, string Label, string Detail) { public override string ToString() => Label; }
    private static readonly JsonSerializerOptions Pretty = new(JsonDefaults.Options)
    { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public WorkbenchWindow(WorkbenchSession session, IssueCoordinator legacy, string dataRoot)
    {
        InitializeComponent(); _session = session; _legacy = legacy; _dataRoot = dataRoot;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Loaded += async (_, _) => { await RefreshListAsync(); _timer.Start(); };
        _timer.Tick += async (_, _) => await RefreshCurrentAsync(false);
        Closing += (_, _) => { SaveDraft(); _closed = true; _timer.Stop(); _session.CancelAll(); };
        NewWorkspace();
    }
    private void ShowError(Exception ex) => OperationStatus.Text = SecretSanitizer.Sanitize(ex.Message).SanitizedText;
    private void SaveDraft()
    {
        if (_id is null) return;
        var p = _session.Preferences(_id);
        p.Draft = Composer.Text; p.TargetPath = TargetBox.Text; p.CodexPath = ClientBox.Text;
        p.ScopePaths = ScopeBox.Text; p.DependencyPaths = DependenciesBox.Text;
        p.AllowInspection = InspectPermission.IsChecked == true;
        _grants[_id] = ExecutionPermission.IsChecked == true;
        try { _session.SavePreferences(_id); } catch (Exception ex) { ShowError(ex); }
    }
    private void NewWorkspace()
    {
        _selection++; _id = null; _projectedKey = null; _changing = true; Workstreams.SelectedItem = null; _changing = false;
        Composer.Clear(); Transcript.Clear(); CurrentProjection.Clear(); EvidenceProjection.Clear();
        HandoffProjection.Clear(); ExecutionProjection.Clear(); RawLogs.Clear(); HistoryList.ItemsSource = null;
        HistoricalProjection.Clear(); TargetBox.Text = _legacy.LoadConfig().WorkspaceRoot ?? "";
        ClientBox.Text = FindCodex(); ScopeBox.Clear(); DependenciesBox.Clear();
        InspectPermission.IsChecked = false; ExecutionPermission.IsChecked = false;
        RenderStatus();
    }
    private static string FindCodex()
    {
        var candidate = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@openai", "codex", "node_modules", "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe");
        return File.Exists(candidate) ? candidate : "";
    }
    private async Task RefreshListAsync()
    {
        var items = new List<StreamItem>();
        foreach (var id in _session.ListIds())
        {
            try
            {
                var stream = await _session.OpenAsync(id);
                var first = stream.Turns.FirstOrDefault(t => t.Role == "user")?.Text ?? id;
                items.Add(new(id, first.Length > 55 ? first[..55] + "…" : first));
            }
            catch (Exception ex) { items.Add(new(id, "Không đọc được: " + id)); _session.Errors[id] = SecretSanitizer.Sanitize(ex.Message).SanitizedText; }
        }
        _changing = true;
        Workstreams.ItemsSource = items; Workstreams.SelectedValue = _id;
        _changing = false;
    }
    private void NewClicked(object sender, RoutedEventArgs e) { SaveDraft(); NewWorkspace(); }
    private async void WorkstreamChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changing || Workstreams.SelectedItem is not StreamItem item) return;
        SaveDraft(); _id = item.Id; _selection++;
        try
        {
            var p = _session.Preferences(_id);
            Composer.Text = p.Draft; TargetBox.Text = p.TargetPath; ClientBox.Text = p.CodexPath;
            ScopeBox.Text = p.ScopePaths; DependenciesBox.Text = p.DependencyPaths;
            InspectPermission.IsChecked = p.AllowInspection;
            ExecutionPermission.IsChecked = _grants.GetValueOrDefault(_id);
            HistoryList.ItemsSource = null; HistoricalProjection.Clear(); RawLogs.Clear();
            await RefreshCurrentAsync();
        }
        catch (Exception ex) { ClearProjection(); ShowError(ex); }
    }
    private void ClearProjection()
    { _projectedKey = null; Transcript.Clear(); CurrentProjection.Clear(); EvidenceProjection.Clear(); HandoffProjection.Clear(); ExecutionProjection.Clear(); RawLogs.Clear(); }

    private async void SendClicked(object sender, RoutedEventArgs e) => await SendAsync();
    public async Task SendAsync()
    {
        if (_creating || string.IsNullOrWhiteSpace(Composer.Text) || _id is not null && _session.IsBusy(_id)) return;
        var text = Composer.Text;
        var allow = ExecutionPermission.IsChecked == true;
        var config = _legacy.LoadConfig();
        string? sendingId = _id;
        var creating = sendingId is null;
        var selection = _selection;
        var targetPath = TargetBox.Text; var clientPath = ClientBox.Text;
        var scope = ScopeBox.Text; var dependencies = DependenciesBox.Text;
        var inspection = InspectPermission.IsChecked == true;
        try
        {
            if (sendingId is null)
            {
                _creating = true; RenderStatus();
                var stream = await _session.CreateAsync(text);
                sendingId = stream.WorkstreamId;
                var p = _session.Preferences(sendingId);
                p.TargetPath = targetPath; p.CodexPath = clientPath; p.ScopePaths = scope;
                p.DependencyPaths = dependencies; p.AllowInspection = inspection;
                if (_selection == selection && !_closed) _id = sendingId;
                _creating = false;
            }
            else SaveDraft();
            if (_id == sendingId && _selection == selection && !_closed)
            { Composer.Clear(); ExecutionPermission.IsChecked = false; }
            _session.Preferences(sendingId).Draft = "";
            _session.SavePreferences(sendingId);
            _grants[sendingId] = false;
            if (_closed) return;
            var task = _session.SendAsync(sendingId, creating ? null : text, config, allow);
            RenderStatus(); await RefreshCurrentAsync();
            await task;
            if (!_closed && _id == sendingId) await RefreshCurrentAsync();
            if (!_closed) await RefreshListAsync();
        }
        catch (Exception ex)
        {
            _creating = false;
            if (!_closed) { RenderStatus(); if (sendingId == _id) ShowError(ex); }
        }
        finally { _creating = false; }
    }
    private void CancelClicked(object sender, RoutedEventArgs e)
    { if (_id is not null) { _session.Cancel(_id); OperationStatus.Text = "Đã gửi yêu cầu hủy; chờ backend xác nhận trạng thái."; } }

    public async Task RefreshCurrentAsync(bool ensureLatest = true)
    {
        while (_refreshing)
        {
            if (!ensureLatest) return;
            await _refreshDone!.Task;
        }
        if (_id is null || _closed) return;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _refreshDone = completion;
        _refreshing = true; var id = _id; var version = _selection;
        try
        {
            var stream = await _session.OpenAsync(id);
            if (_closed || id != _id || version != _selection) return;
            Project(stream); RenderStatus();
        }
        catch (Exception ex) { if (id == _id) { ClearProjection(); ShowError(ex); } }
        finally { _refreshing = false; completion.SetResult(); }
    }
    private static void SetText(TextBox box, string text)
    { if (box.Text != text) box.Text = text; }
    private void Project(ConversationWorkstream stream)
    {
        var key = stream.WorkstreamId + ":" + stream.Turns.Count + ":" + LogDrawer.IsExpanded
            + string.Join(";", stream.Calls.Select(c => c.CallId + c.Status))
            + string.Join(";", stream.Inspections.Select(r => r.RunId + r.Status))
            + string.Join(";", stream.Executions.Select(r => r.RunId + r.ProcessState + r.TaskOutcome + r.Verification));
        if (_projectedKey == key) return;
        _projectedKey = key;
        var followLatest = Transcript.VerticalOffset >= Transcript.ExtentHeight - Transcript.ViewportHeight - 4;
        SetText(Transcript, string.Join("\n\n", stream.Turns.Select(t =>
            $"#{t.Sequence} · {t.Role}{(t.Accepted ? "" : " · chỉ lịch sử / stale")}\n{t.Text}")));
        if (followLatest) Transcript.ScrollToEnd();
        var latest = stream.Turns.LastOrDefault(t => t.Sequence == stream.EffectiveSequence);
        var current = latest?.Role == "reasoner" ? latest.Output : null;
        SetText(CurrentProjection, current is null
            ? $"Chưa có formation cho input hiện hành.\nAPI gần nhất: {stream.Calls.LastOrDefault()?.Status} {stream.Calls.LastOrDefault()?.Error}\n\nBản gần nhất (lịch sử):\n" + stream.Snapshot?.State
            : $"Thao tác: {current.Action}\n\n{current.State}");
        SetText(EvidenceProjection, string.Join("\n\n", stream.Inspections.Select(r =>
            $"{r.RunId} · {r.Status}\nBasis: #{r.SourceSequence} · được Core nhận vào hội thoại: {stream.Turns.Any(t => t.InspectionRunId == r.RunId && t.Accepted)}\nTarget: {r.Target.RootPath}\nClient: {r.ClientIdentity}\nScope: {r.Request.Scope}\n{r.Error}\n{JsonSerializer.Serialize(r.Findings, Pretty)}")));
        var execution = stream.Executions.LastOrDefault();
        var userSequence = stream.Turns.LastOrDefault(t => t.Role == "user")?.Sequence;
        var boundRun = stream.Executions.LastOrDefault(r => r.Handoff.SourceUserSequence == userSequence);
        SetText(HandoffProjection, boundRun is null && current?.Handoff is null ? "Không có handoff cho input hiện hành. Xem các bản cũ ở Lịch sử."
            : $"Target/client/runtime/authority đã bind:\n{JsonSerializer.Serialize(boundRun?.Baseline.Binding, Pretty)}\nClient: {boundRun?.ClientIdentity}\n\n{boundRun?.CompiledHandoff ?? JsonSerializer.Serialize(current?.Handoff, Pretty)}");
        SetText(ExecutionProjection, execution is null ? "Chưa có execution."
            : $"Run gần nhất: {execution.RunId}\nBasis: #{execution.SourceSequence}\nProcess: {execution.ProcessState}\nTask: {execution.TaskOutcome}\nVerification: {execution.Verification}\nNguồn verification: {execution.VerificationSource}\n\n{execution.StopReason}\nThay đổi quan sát được:\n{string.Join("\n", execution.ObservedChanges)}\n\nDeviation:\n{string.Join("\n", execution.Deviations)}\n\nBáo cáo CLI (gồm checks / blockers / not verified):\n{JsonSerializer.Serialize(execution.Report, Pretty)}");
        var history = stream.Calls.Select(c => new HistoryItem(c.CallId, $"API · {c.Status} · {c.CallId}", JsonSerializer.Serialize(new { c.CallId, c.Status, c.Error, c.Outcome?.Kind, c.Outcome?.ErrorCode, c.Outcome?.SanitizedErrorMessage, c.Outcome?.Formation }, Pretty)))
            .Concat(stream.Inspections.Select(r => new HistoryItem(r.RunId, $"Evidence · {r.Status} · {r.RunId}", JsonSerializer.Serialize(r, Pretty))))
            .Concat(stream.Executions.Select(r => new HistoryItem(r.RunId, $"Execution / handoff · {r.ProcessState} · {r.RunId}", JsonSerializer.Serialize(r, Pretty)))).ToList();
        var selected = (HistoryList.SelectedItem as HistoryItem)?.Id;
        _changing = true; HistoryList.ItemsSource = history; HistoryList.SelectedItem = history.FirstOrDefault(h => h.Id == selected); _changing = false;
        if (selected is not null) HistoricalProjection.Text = history.FirstOrDefault(h => h.Id == selected)?.Detail ?? "";
        if (LogDrawer.IsExpanded) ProjectLogs(stream);
    }
    private void ProjectLogs(ConversationWorkstream stream)
    {
        var log = new StringBuilder();
        foreach (var call in stream.Calls) log.AppendLine($"API {call.CallId}: {call.Status} {call.Error}");
        foreach (var run in stream.Inspections)
            Append(run.RunId, run.Status.ToString(), run.Process, run.Error);
        foreach (var run in stream.Executions)
            Append(run.RunId, run.ProcessState.ToString(), run.Process, run.StopReason);
        SetText(RawLogs, log.ToString());
        void Append(string id, string state, InspectionProcessResult? process, string? error)
        {
            log.AppendLine($"\n{id} · {state} · exit={process?.ExitCode}\n{error}");
            if (process is null) log.AppendLine("Đang chờ kết quả; transport hiện tại trả stdout/stderr khi process kết thúc.");
            else log.AppendLine($"stdout:\n{process.Stdout}\nstderr:\n{process.Stderr}\ntimeout={process.TimedOut}; cancelled={process.Cancelled}; outputLimit={process.OutputLimitExceeded}");
        }
    }
    private void RenderStatus()
    {
        var config = _legacy.LoadConfig();
        ProviderStatus.Text = $"API: {config.ProviderId} / {config.ConfiguredModelId} · CLI: Codex · dữ liệu: {_dataRoot}";
        var busy = _id is not null && _session.IsBusy(_id);
        SendButton.IsEnabled = !busy && !_creating; CancelButton.IsEnabled = busy; ConfigurationPanel.IsEnabled = !busy;
        ExecutionPermission.IsEnabled = !busy;
        OperationStatus.Text = (_id is null ? "Hội thoại mới — gửi tin nhắn đầu tiên để tạo workstream."
            : (_session.Errors.GetValueOrDefault(_id) ?? (busy ? "Đang xử lý API / evidence / execution; trạng thái dưới đây đọc từ Core." : "Sẵn sàng.")))
            + (_id is not null && _terminalStatus.TryGetValue(_id, out var status) ? "\n" + status : "");
    }
    private void HistoryChanged(object sender, SelectionChangedEventArgs e)
    { if (!_changing) HistoricalProjection.Text = (HistoryList.SelectedItem as HistoryItem)?.Detail ?? ""; }
    private async void LogsExpanded(object sender, RoutedEventArgs e) => await RefreshCurrentAsync();
    private void SettingsClicked(object sender, RoutedEventArgs e)
    { new SettingsWindow(_legacy, _legacy.LoadConfig(), RenderStatus) { Owner = this }.ShowDialog(); }
    private void LegacyClicked(object sender, RoutedEventArgs e)
    { new MainWindow(_legacy, _dataRoot) { Owner = this }.Show(); }
    private async void TerminalClicked(object sender, RoutedEventArgs e)
    {
        if (_id is null) { OperationStatus.Text = "Gửi tin nhắn đầu tiên để gắn terminal với đúng workstream."; return; }
        var id = _id;
        try
        {
            SaveDraft();
            using var process = InteractiveTerminal.Start(_session.Preferences(id).TargetPath);
            _session.Preferences(id).ExternalTerminalOpened = true; _session.SavePreferences(id);
            _terminalStatus[id] = "Terminal trực tiếp đang mở ở cửa sổ riêng; mọi lệnh do bạn tự điều khiển, ngoài Revamp authority.";
            RenderStatus(); await process.WaitForExitAsync();
            _terminalStatus[id] = $"Terminal đã kết thúc (exit={process.ExitCode}); không nhập output làm evidence hoặc verification.";
        }
        catch (Exception ex) { _terminalStatus[id] = "Terminal không hoạt động: " + SecretSanitizer.Sanitize(ex.Message).SanitizedText; }
        if (!_closed && _id == id) RenderStatus();
    }
}
