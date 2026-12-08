using System.IO;
using RevampNext.Core;

namespace RevampNext.App;

// App configuration and unsent drafts only. Domain truth is always reloaded through Core.
public sealed class WorkbenchPreferences
{
    public string Draft { get; set; } = "";
    public string TargetPath { get; set; } = "";
    public string CodexPath { get; set; } = "";
    public string ScopePaths { get; set; } = "";
    public string DependencyPaths { get; set; } = "";
    public bool AllowInspection { get; set; }
    public bool ExternalTerminalOpened { get; set; }
}

public sealed class WorkbenchSession
{
    private readonly string _root;
    private readonly Func<WorkbenchPreferences, ConversationCoordinator> _factory;
    private readonly Dictionary<string, ConversationCoordinator> _coordinators = new();
    private readonly Dictionary<string, WorkbenchPreferences> _preferences = new();
    private readonly Dictionary<string, CancellationTokenSource> _active = new();
    public Dictionary<string, string> Errors { get; } = new();

    public WorkbenchSession(string root, Func<WorkbenchPreferences, ConversationCoordinator> factory)
    { _root = root; _factory = factory; }

    private string PreferencesPath(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new ArgumentException("Workstream ID không hợp lệ.");
        return Path.Combine(_root, "workbench-preferences", id + ".json");
    }
    public IEnumerable<string> ListIds()
    {
        var path = Path.Combine(_root, "conversations");
        return !Directory.Exists(path) ? [] : Directory.EnumerateDirectories(path)
            .Where(p => File.Exists(Path.Combine(p, "conversation.json")))
            .OrderByDescending(p => File.GetLastWriteTimeUtc(Path.Combine(p, "conversation.json")))
            .Select(Path.GetFileName).Where(id => Guid.TryParseExact(id, "N", out _)).Cast<string>().ToArray();
    }
    public WorkbenchPreferences Preferences(string id)
    {
        if (!_preferences.TryGetValue(id, out var preferences))
        {
            var path = PreferencesPath(id);
            _preferences[id] = preferences = File.Exists(path)
                ? AtomicFileStore.ReadJson<WorkbenchPreferences>(path) : new();
        }
        return preferences;
    }
    public void SavePreferences(string id) => AtomicFileStore.WriteJsonAtomic(PreferencesPath(id), Preferences(id));
    private ConversationCoordinator Coordinator(string id)
    {
        if (!_coordinators.TryGetValue(id, out var coordinator))
            _coordinators[id] = coordinator = _factory(Preferences(id));
        return coordinator;
    }
    public bool IsBusy(string id) => _active.ContainsKey(id);
    public void Cancel(string id) { if (_active.TryGetValue(id, out var cts)) cts.Cancel(); }
    public void CancelAll() { foreach (var cts in _active.Values) cts.Cancel(); }
    public Task<ConversationWorkstream> OpenAsync(string id)
    {
        var coordinator = Coordinator(id);
        return Task.Run(() => coordinator.OpenAsync(id));
    }

    public async Task<ConversationWorkstream> CreateAsync(string text)
    {
        var coordinator = _factory(new());
        var stream = await Task.Run(() => coordinator.CreateAsync(text));
        _coordinators[stream.WorkstreamId] = coordinator;
        return stream;
    }

    // Refresh configuration only between operations; never replace an active coordinator.
    public async Task SendAsync(string id, string? text, AppConfig config, bool allowLocalExecution)
    {
        if (IsBusy(id)) throw new InvalidOperationException("Workstream đang chạy.");
        using var cts = new CancellationTokenSource();
        _active.Add(id, cts);
        Errors.Remove(id);
        try
        {
            SavePreferences(id);
            var preferences = Preferences(id);
            var coordinator = _coordinators[id] = _factory(preferences);
            var notice = preferences.ExternalTerminalOpened ? new[] { new ConversationEvidence(
                "app:external-terminal-notice", "Một terminal trực tiếp đã được mở trên target này. Không biết các lệnh hoặc thay đổi bên trong; output không được nhập làm evidence. Khi phụ thuộc source hiện tại, cần reinspection; không dùng evidence lịch sử như bằng chứng freshness.") } : null;
            var stream = text is null ? await coordinator.OpenAsync(id)
                : await coordinator.AppendUserAsync(id, text, notice);
            var user = stream.Turns.Last(t => t.Role == "user");
            var hasTarget = !string.IsNullOrWhiteSpace(preferences.TargetPath);
            var paths = SplitPaths(preferences.ScopePaths);
            var dependencies = SplitPaths(preferences.DependencyPaths);
            var target = hasTarget ? new InspectionTarget("local", Path.GetFullPath(preferences.TargetPath), preferences.AllowInspection) : null;
            if (target is not null && paths.Count > 0 && dependencies.Count > 0)
            {
                var grant = allowLocalExecution ? ExecutionAuthority.Bind(user,
                    ExecutionPermission.Inspect | ExecutionPermission.Edit | ExecutionPermission.Test) : null;
                var report = await Task.Run(() => coordinator.RespondWithExecutionAsync(id, config,
                    new(target, paths, dependencies, grant), cts.Token));
                if (report.Blocker is not null) Errors[id] = report.Blocker;
            }
            else if (target is not null && preferences.AllowInspection)
            {
                var report = await Task.Run(() => coordinator.RespondWithEvidenceAsync(id, config, target, cts.Token));
                if (report.Blocker is not null) Errors[id] = report.Blocker;
            }
            else
            {
                var report = await Task.Run(() => coordinator.RespondAsync(id, config, cts.Token));
                if (!report.WasPromotedToCurrent) Errors[id] = report.Call.Error ?? report.Call.Status.ToString();
            }
        }
        catch (Exception ex) { Errors[id] = SecretSanitizer.Sanitize(ex.Message).SanitizedText; }
        finally { _active.Remove(id); }
    }
    private static List<string> SplitPaths(string value) => value.Split(['\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
