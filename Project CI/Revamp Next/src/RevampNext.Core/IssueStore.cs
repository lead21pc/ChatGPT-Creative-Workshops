using System.Text.RegularExpressions;

namespace RevampNext.Core;

/// <summary>
/// Local JSON persistence for configuration, issues, calls, and results.
/// Guarantees artifact-before-pointer ordering and safe crash/restart recovery.
/// </summary>
public sealed partial class IssueStore
{
    public string DataRoot { get; }
    internal Action<string>? BeforeWrite { get; set; }
    private T Write<T>(string path, T value)
    {
        BeforeWrite?.Invoke(path);
        return AtomicFileStore.WriteJsonAtomic(path, value);
    }

    private string ConfigPath => Path.Combine(DataRoot, "config.json");
    private string IssuesRoot => Path.Combine(DataRoot, "issues");

    [GeneratedRegex(@"^[a-zA-Z0-9_\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeIdRegex();

    public IssueStore(string? dataRoot = null)
    {
        DataRoot = Path.GetFullPath(
            string.IsNullOrWhiteSpace(dataRoot)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RevampNext")
                : dataRoot);
        Directory.CreateDirectory(IssuesRoot);
    }

    public AppConfig LoadConfig()
    {
        if (!File.Exists(ConfigPath))
        {
            return new AppConfig();
        }

        return AtomicFileStore.ReadJson<AppConfig>(ConfigPath);
    }

    public void SaveConfig(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        Write(ConfigPath, config);
    }

    public List<IssueSummary> ListIssues()
    {
        if (!Directory.Exists(IssuesRoot))
        {
            return [];
        }

        var list = new List<IssueSummary>();
        foreach (var dir in Directory.EnumerateDirectories(IssuesRoot))
        {
            var issueFile = Path.Combine(dir, "issue.json");
            if (!File.Exists(issueFile))
            {
                continue;
            }

            try
            {
                var issue = AtomicFileStore.ReadJson<Issue>(issueFile);
                list.Add(new IssueSummary(
                    issue.IssueId,
                    issue.Title,
                    issue.Status,
                    issue.CurrentRevisionId,
                    issue.LastModifiedAtUtc,
                    HasCurrentResult: !string.IsNullOrWhiteSpace(issue.CurrentResultId),
                    HasHistoricalResult: !string.IsNullOrWhiteSpace(issue.LatestValidResultId)));
            }
            catch
            {
                // Skip unreadable/corrupted issue directory during listing rather than crashing startup.
            }
        }

        return list.OrderByDescending(i => i.LastModifiedAtUtc).ToList();
    }

    public Issue LoadIssue(string issueId)
    {
        ValidateSafeId(issueId, nameof(issueId));
        var path = GetIssueFilePath(issueId);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Không tìm thấy issue '{issueId}'.", path);
        }

        var issue = AtomicFileStore.ReadJson<Issue>(path);
        ValidateCurrentPointer(issue);
        ValidateAttachments(issue);
        HostPacketFormat.ValidateCollections(issue);
        return issue;
    }

    public Issue SaveIssue(Issue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        ValidateSafeId(issue.IssueId, nameof(issue.IssueId));
        issue = SecretSanitizer.Protect(issue);
        ValidateCurrentPointer(issue);
        ValidateAttachments(issue);
        HostPacketFormat.ValidateCollections(issue);
        var path = GetIssueFilePath(issue.IssueId);
        if (File.Exists(path))
        {
            var previous = AtomicFileStore.ReadJson<Issue>(path);
            foreach (var old in previous.Attachments)
                if (!issue.Attachments.Contains(old))
                    throw new InvalidDataException("Không được xóa/ghi đè thông tin của bản lưu tệp đã commit.");
            foreach (var old in previous.Revisions)
                if (!old.ActiveAttachmentIds.SequenceEqual(issue.Revisions.Single(r => r.RevisionId == old.RevisionId).ActiveAttachmentIds))
                    throw new InvalidDataException("Không được đổi lựa chọn tệp của bản đầu vào đã commit.");
            foreach (var old in previous.HostPackets)
                if (!issue.HostPackets.Any(p => p == old))
                    throw new InvalidDataException("Không được xóa/ghi đè packet đã có định danh.");
            foreach (var old in previous.HostResponses)
                if (!issue.HostResponses.Any(r => r == old))
                    throw new InvalidDataException("Không được xóa/ghi đè phản hồi Host đã lưu.");
        }

        return Write(GetIssueFilePath(issue.IssueId), issue);
    }

    private void ValidateCurrentPointer(Issue issue)
    {
        if (string.IsNullOrWhiteSpace(issue.CurrentResultId)) return;
        var target = TryLoadResult(issue.IssueId, issue.CurrentResultId);
        if (target is null || target.InputRevisionId != issue.CurrentRevisionId
            || target.InputRevisionNumber != issue.CurrentRevisionNumber)
            throw new InvalidOperationException("CurrentResultId không trỏ vào artifact hợp lệ của revision hiện tại.");
    }

    public void SaveCall(string issueId, ReasonerCallRecord call)
    {
        ArgumentNullException.ThrowIfNull(call);
        ValidateSafeId(issueId, nameof(issueId));
        ValidateSafeId(call.CallId, nameof(call.CallId));
        Write(GetCallFilePath(issueId, call.CallId), call);
    }

    public ReasonerCallRecord? TryLoadCall(string issueId, string callId)
    {
        ValidateSafeId(issueId, nameof(issueId));
        ValidateSafeId(callId, nameof(callId));
        var path = GetCallFilePath(issueId, callId);
        return File.Exists(path) ? AtomicFileStore.ReadJson<ReasonerCallRecord>(path) : null;
    }

    public void SaveResult(string issueId, ReasonerResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        ValidateSafeId(issueId, nameof(issueId));
        ValidateSafeId(result.ResultId, nameof(result.ResultId));
        WorkProductValidator.ValidateStoredResult(result);
        if (result.IssueId != issueId) throw new InvalidDataException("Issue ID của result không khớp.");
        Write(GetResultFilePath(issueId, result.ResultId), result);
    }

    public ReasonerResult? TryLoadResult(string issueId, string resultId)
    {
        ValidateSafeId(issueId, nameof(issueId));
        ValidateSafeId(resultId, nameof(resultId));
        var path = GetResultFilePath(issueId, resultId);
        if (!File.Exists(path)) return null;
        var result = AtomicFileStore.ReadJson<ReasonerResult>(path);
        WorkProductValidator.ValidateStoredResult(result);
        if (result.IssueId != issueId || result.ResultId != resultId)
            throw new InvalidDataException("Định danh artifact không khớp đường dẫn.");
        return result;
    }

    public bool ResultExists(string issueId, string resultId)
    {
        ValidateSafeId(issueId, nameof(issueId));
        ValidateSafeId(resultId, nameof(resultId));
        try { return TryLoadResult(issueId, resultId) is not null; }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException) { return false; }
    }

    /// <summary>
    /// Marks any Pending call left on disk after a restart as Interrupted without replaying it.
    /// Does NOT promote any uncommitted result files in results/.
    /// </summary>
    public bool RecoverInterruptedCalls(Issue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        var changed = false;
        var now = DateTimeOffset.UtcNow;

        foreach (var callSummary in issue.Calls)
        {
            if (callSummary.Status != CallStatus.Pending)
            {
                continue;
            }

            callSummary.Status = CallStatus.Interrupted;
            callSummary.EndedAtUtc ??= now;
            callSummary.ErrorCode = "CALL_INTERRUPTED_BY_RESTART";
            callSummary.ErrorMessage = "Ứng dụng đã khởi động lại khi yêu cầu đang chờ; không tự động gửi lại.";
            changed = true;

            var fullCall = TryLoadCall(issue.IssueId, callSummary.CallId);
            // The issue commit is the transaction boundary. A terminal call artifact may
            // already exist when that commit failed; it must agree with recovery too.
            if (fullCall is not null)
            {
                fullCall.Status = CallStatus.Interrupted;
                fullCall.EndedAtUtc ??= now;
                fullCall.ErrorCode = callSummary.ErrorCode;
                fullCall.ErrorMessage = callSummary.ErrorMessage;
                SaveCall(issue.IssueId, fullCall);
            }
        }

        if (changed)
        {
            issue.LastModifiedAtUtc = now;
            SaveIssue(issue);
        }

        return changed;
    }

    private string GetIssueDir(string issueId) => Path.Combine(IssuesRoot, issueId);
    private string GetIssueFilePath(string issueId) => Path.Combine(GetIssueDir(issueId), "issue.json");
    private string GetCallFilePath(string issueId, string callId) => Path.Combine(GetIssueDir(issueId), "calls", $"{callId}.json");
    private string GetResultFilePath(string issueId, string resultId) => Path.Combine(GetIssueDir(issueId), "results", $"{resultId}.json");

    private static void ValidateSafeId(string id, string paramName)
    {
        if (string.IsNullOrWhiteSpace(id) || !SafeIdRegex().IsMatch(id))
        {
            throw new ArgumentException($"Định danh không hợp lệ: '{id}'.", paramName);
        }
    }
}
