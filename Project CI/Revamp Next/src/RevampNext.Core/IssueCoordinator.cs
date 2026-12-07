using System.Collections.Concurrent;

namespace RevampNext.Core;

public sealed class ActiveCallExistsException : InvalidOperationException
{
    public ActiveCallExistsException(string issueId)
        : base($"Issue '{issueId}' đang có một yêu cầu Reasoner hoạt động.")
    {
    }
}

public sealed record CallExecutionReport(
    ReasonerCallRecord CallRecord,
    ReasonerResult? Result,
    bool WasPromotedToCurrent,
    bool WasStale);

/// <summary>
/// Application Core coordinator owning issue persistence, revision invariants,
/// single-active-call enforcement, stale-result safety, and credential status reporting.
/// </summary>
public sealed partial class IssueCoordinator : IDisposable
{
    private readonly IssueStore _store;
    private readonly SemanticPackageLoader _packageLoader;
    private readonly ICredentialStore _credentialStore;
    private readonly Func<string, IReasonerAdapter?> _resolveAdapter;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _issueLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ActiveCall> _activeCalls = new(StringComparer.Ordinal);

    private sealed class ActiveCall(string callId, CancellationTokenSource cts)
    {
        public string CallId { get; } = callId;
        public CancellationTokenSource Cts { get; } = cts;
        public object Sync { get; } = new();
        public bool TerminalCommitted { get; set; }
    }

    private readonly ConcurrentDictionary<(string Provider, string Target),
        (CredentialLastCallStatus Status, string? Detail)> _credentialCallStatuses = new();

    public IssueCoordinator(
        IssueStore store,
        SemanticPackageLoader packageLoader,
        ICredentialStore credentialStore,
        IReasonerAdapter adapter)
        : this(store, packageLoader, credentialStore, _ => adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
    }

    public IssueCoordinator(
        IssueStore store,
        SemanticPackageLoader packageLoader,
        ICredentialStore credentialStore,
        Func<string, IReasonerAdapter?> resolveAdapter)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _packageLoader = packageLoader ?? throw new ArgumentNullException(nameof(packageLoader));
        _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
        _resolveAdapter = resolveAdapter ?? throw new ArgumentNullException(nameof(resolveAdapter));
    }

    public AppConfig LoadConfig() => NormalizeConfig(_store.LoadConfig(), useStoredBinding: true);

    // Single owner of legacy scalar ↔ per-provider target normalization. Never touches secrets.
    private AppConfig NormalizeConfig(AppConfig config, bool useStoredBinding = false)
    {
        var current = SecretSanitizer.Protect(config);
        var previous = _store.LoadConfig();
        current.ProviderId = (current.ProviderId ?? string.Empty).Trim();
        var targets = new Dictionary<string, string>(previous.ProviderCredentialTargets ?? new(), StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(previous.ProviderId))
            targets[previous.ProviderId] = previous.CredentialTargetName;
        if (current.ProviderCredentialTargets is not null)
            foreach (var pair in current.ProviderCredentialTargets) targets[pair.Key] = pair.Value;
        var providerChangedWithOldTarget = current.ProviderId != previous.ProviderId
            && current.CredentialTargetName == previous.CredentialTargetName;
        if (!config.HasExplicitCredentialTarget || providerChangedWithOldTarget
            || useStoredBinding && current.ProviderCredentialTargets is not null)
            current.CredentialTargetName = targets.TryGetValue(current.ProviderId, out var target)
                ? target : $"RevampNext:{current.ProviderId}";
        targets[current.ProviderId] = current.CredentialTargetName;
        current.ProviderCredentialTargets = targets;
        return current;
    }

    public void SaveConfig(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config = NormalizeConfig(config);
        config.WorkspaceRoot = string.IsNullOrWhiteSpace(config.WorkspaceRoot) ? null : SourceResolver.Normalize(config.WorkspaceRoot);
        _store.SaveConfig(config);
    }

    public CredentialStatus GetCredentialStatus(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config = NormalizeConfig(config);
        var last = _credentialCallStatuses.GetValueOrDefault((config.ProviderId, config.CredentialTargetName),
            (CredentialLastCallStatus.NotTested, null));
        var configured = !string.IsNullOrWhiteSpace(config.CredentialTargetName);
        var readable = configured && _credentialStore.IsReadable(config.CredentialTargetName);
        return new CredentialStatus(
            TargetName: config.CredentialTargetName,
            IsReferenceConfigured: configured,
            IsReadableFromStore: readable,
            LastCallStatus: last.Item1,
            LastCallDetail: last.Item2);
    }

    public List<IssueSummary> ListIssues() => _store.ListIssues();

    public bool HasActiveCall(string issueId) => _activeCalls.ContainsKey(issueId);
    public string? GetActiveCallId(string issueId) => _activeCalls.TryGetValue(issueId, out var call) ? call.CallId : null;

    public async Task<Issue> CreateIssueAsync(
        string title,
        string problemStatement,
        string suppliedContext,
        IEnumerable<string>? selectedReferenceKeys = null)
    {
        var issueId = $"ISS-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var refs = NormalizeReferenceKeys(selectedReferenceKeys);
            var rev1 = new InputRevision
            {
                RevisionId = "R1",
                RevisionNumber = 1,
                CreatedAtUtc = now,
                Reason = "IssueCreated",
                ProblemStatement = problemStatement ?? string.Empty,
                SuppliedContext = suppliedContext ?? string.Empty,
                SelectedReferenceKeys = [.. refs],
                ActiveCorrectionIds = [],
                ActiveDecisionIds = []
            };

            var issue = new Issue
            {
                IssueId = issueId,
                Title = string.IsNullOrWhiteSpace(title) ? "Issue chưa đặt tên" : title.Trim(),
                Status = IssueStatus.Open,
                CreatedAtUtc = now,
                LastModifiedAtUtc = now,
                CurrentRevisionNumber = 1,
                CurrentRevisionId = "R1",
                CurrentResultId = null,
                LatestValidResultId = null,
                ProblemStatement = rev1.ProblemStatement,
                SuppliedContext = rev1.SuppliedContext,
                SelectedReferenceKeys = refs,
                Revisions = [rev1]
            };

            issue = _store.SaveIssue(issue);
            return issue;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<HydratedIssueView> OpenIssueAsync(string issueId)
    {
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            if (!_activeCalls.ContainsKey(issueId))
            {
                _store.RecoverInterruptedCalls(issue);
            }

            return HydrateIssue(issue);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<HydratedIssueView> UpdateProblemAndContextAsync(
        string issueId,
        string title,
        string problemStatement,
        string suppliedContext,
        IEnumerable<string>? selectedReferenceKeys = null)
    {
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            var now = DateTimeOffset.UtcNow;
            var nextNumber = issue.CurrentRevisionNumber + 1;
            var nextRevId = $"R{nextNumber}";
            var refs = NormalizeReferenceKeys(selectedReferenceKeys);

            issue.Title = string.IsNullOrWhiteSpace(title) ? issue.Title : title.Trim();
            issue.ProblemStatement = problemStatement ?? string.Empty;
            issue.SuppliedContext = suppliedContext ?? string.Empty;
            issue.SelectedReferenceKeys = refs;
            issue.CurrentRevisionNumber = nextNumber;
            issue.CurrentRevisionId = nextRevId;
            issue.CurrentResultId = null; // New input revision has no promoted result yet; LatestValidResultId stays intact.
            issue.LastModifiedAtUtc = now;

            issue.Revisions.Add(BuildRevisionSnapshot(issue, nextNumber, nextRevId, now, "ProblemOrContextUpdated"));
            issue = _store.SaveIssue(issue);
            return HydrateIssue(issue);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<HydratedIssueView> AddCorrectionAsync(string issueId, string correctionText)
    {
        if (string.IsNullOrWhiteSpace(correctionText))
        {
            throw new ArgumentException("Nội dung chỉnh sửa (correction) không được rỗng.", nameof(correctionText));
        }

        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            var now = DateTimeOffset.UtcNow;
            var nextNumber = issue.CurrentRevisionNumber + 1;
            var nextRevId = $"R{nextNumber}";

            var correction = new UserCorrection
            {
                CorrectionId = $"COR-{issue.Corrections.Count + 1}",
                CreatedAtUtc = now,
                CreatedInRevisionId = nextRevId,
                Text = correctionText.Trim(),
                IsActive = true
            };

            issue.Corrections.Add(correction);
            issue.CurrentRevisionNumber = nextNumber;
            issue.CurrentRevisionId = nextRevId;
            issue.CurrentResultId = null;
            issue.LastModifiedAtUtc = now;

            issue.Revisions.Add(BuildRevisionSnapshot(issue, nextNumber, nextRevId, now, "CorrectionAdded"));
            issue = _store.SaveIssue(issue);
            return HydrateIssue(issue);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<HydratedIssueView> RecordDecisionAsync(
        string issueId,
        UserDecisionKind kind,
        string? note = null,
        string? targetResultId = null,
        string? targetRevisionId = null)
    {
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            var now = DateTimeOffset.UtcNow;
            targetRevisionId ??= issue.CurrentRevisionId;
            if (kind is UserDecisionKind.AcceptConclusion or UserDecisionKind.RejectConclusion)
            {
                if (targetResultId is null || targetResultId != issue.CurrentResultId
                    || targetRevisionId != issue.CurrentRevisionId)
                    throw new InvalidOperationException("Chỉ được chấp nhận/từ chối đúng kết quả hiện hành đang hiển thị.");
            }
            if (targetResultId is not null)
            {
                var target = _store.TryLoadResult(issueId, targetResultId);
                if (target is null || target.InputRevisionId != targetRevisionId
                    || !issue.Results.Any(r => r.ResultId == targetResultId))
                    throw new InvalidOperationException("Kết quả đích không khớp revision hoặc không thuộc issue.");
            }
            else if (!issue.Revisions.Any(r => r.RevisionId == targetRevisionId))
                throw new InvalidOperationException("Revision đích không tồn tại.");

            var nextNumber = issue.CurrentRevisionNumber + 1;
            var nextRevId = $"R{nextNumber}";

            var decision = new UserDecision
            {
                DecisionId = $"DEC-{issue.Decisions.Count + 1}",
                CreatedAtUtc = now,
                CreatedInRevisionId = nextRevId,
                TargetRevisionId = targetRevisionId,
                TargetResultId = targetResultId,
                Kind = kind,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                IsActive = true,
                AuthorityScope = UserDecision.SemanticOnlyAuthorityScope
            };

            issue.Decisions.Add(decision);
            issue.CurrentRevisionNumber = nextNumber;
            issue.CurrentRevisionId = nextRevId;
            issue.CurrentResultId = null;
            issue.LastModifiedAtUtc = now;

            issue.Revisions.Add(BuildRevisionSnapshot(issue, nextNumber, nextRevId, now, "DecisionRecorded"));
            issue = _store.SaveIssue(issue);
            return HydrateIssue(issue);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<HydratedIssueView> SetIssueStatusAsync(string issueId, IssueStatus status)
    {
        var gate = GetLock(issueId);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var issue = _store.LoadIssue(issueId);
            issue.Status = status;
            issue.LastModifiedAtUtc = DateTimeOffset.UtcNow;
            issue = _store.SaveIssue(issue);
            return HydrateIssue(issue);
        }
        finally
        {
            gate.Release();
        }
    }

    public bool CancelActiveCall(string issueId, string? expectedCallId = null)
    {
        if (_activeCalls.TryGetValue(issueId, out var entry))
        {
            lock (entry.Sync)
            {
                if (entry.TerminalCommitted || (expectedCallId is not null && entry.CallId != expectedCallId)) return false;
                entry.Cts.Cancel();
                return true;
            }
        }

        return false;
    }

    public async Task<CallExecutionReport> SubmitReasonerCallAsync(
        string issueId,
        AppConfig config,
        CancellationToken externalCancellationToken = default,
        RunSourceResolution? sourceResolution = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        config = NormalizeConfig(config); // Freeze configuration and credential binding for the entire call.
        var adapter = _resolveAdapter(config.ProviderId)
            ?? throw new InvalidOperationException($"PROVIDER_NOT_INSTALLED: Provider '{config.ProviderId}' chưa được hỗ trợ.");
        if (!string.Equals(adapter.ProviderId, config.ProviderId, StringComparison.Ordinal))
            throw new InvalidOperationException("ADAPTER_PROVIDER_MISMATCH: Adapter không khớp provider đã chọn.");
        if (string.IsNullOrWhiteSpace(config.ConfiguredModelId))
            throw new InvalidOperationException("MODEL_NOT_CONFIGURED: Model ID chưa được cấu hình.");

        var gate = GetLock(issueId);
        string callId;
        ReasonerCallRecord callRecord;
        AssembledContext assembled;
        CancellationTokenSource callCts;
        ActiveCall active;
        ReasonerInvocationRequest invocation;

        await gate.WaitAsync(externalCancellationToken).ConfigureAwait(false);
        try
        {
            if (_activeCalls.ContainsKey(issueId))
            {
                throw new ActiveCallExistsException(issueId);
            }

            var issue = _store.LoadIssue(issueId);
            _store.RecoverInterruptedCalls(issue);

            var sourceChanges = CheckSources(issue);
            var mentions = CheckMentions(issue, config);
            if ((sourceChanges.Count > 0 || mentions.Count > 0) && (sourceResolution is null
                || sourceResolution.RevisionId != issue.CurrentRevisionId
                || sourceChanges.Any(c => !sourceResolution.KeepStoredAttachmentIds.Contains(c.AttachmentId))
                || mentions.Any(m => !sourceResolution.ExplicitlySkippedSourceMentions.Contains(m.Mention))))
                throw new InvalidOperationException("Cần xử lý nguồn đã đổi hoặc tệp được nhắc trước khi chạy.");
            var package = _packageLoader.Load(issue.SelectedReferenceKeys);
            var latestResult = string.IsNullOrWhiteSpace(issue.LatestValidResultId)
                ? null
                : _store.TryLoadResult(issue.IssueId, issue.LatestValidResultId);

            // May throw ContextTooLargeException — stops cleanly before mutating issue or creating a call.
            var targets = new Dictionary<string, ReasonerResult>(StringComparer.Ordinal);
            foreach (var decision in issue.Decisions.Where(d => d.IsActive && d.TargetResultId is not null))
            {
                var target = _store.TryLoadResult(issueId, decision.TargetResultId!)
                    ?? throw new InvalidDataException($"Thiếu nội dung đích cho quyết định {decision.DecisionId}.");
                targets[target.ResultId] = target;
            }
            assembled = ContextAssembler.Build(issue, package, latestResult, config.MaxContextChars, targets);

            callId = $"CALL-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
            var now = DateTimeOffset.UtcNow;
            var attachmentParts = PrepareAttachments(issue, assembled.Snapshot);
            invocation = new ReasonerInvocationRequest(callId, config.ConfiguredModelId, config.CredentialTargetName,
                assembled.Instructions, assembled.UserPayload, config.MaxOutputTokens, config.TimeoutSeconds, attachmentParts);
            assembled.Snapshot.TotalCharCount = assembled.Instructions.Length + assembled.UserPayload.Length
                + attachmentParts.Where(p => p.Kind == RequestContentKind.Text).Sum(p => p.Content.Length);
            if (assembled.Snapshot.TotalCharCount > config.MaxContextChars)
                throw new ContextTooLargeException(assembled.Snapshot.TotalCharCount, config.MaxContextChars);
            assembled.Snapshot.ExplicitlySkippedSourceMentions = mentions.Select(m => m.Mention).ToList();
            var capture = adapter.PrepareAuditCapture(invocation);
            assembled.Snapshot.RequestBodyJson = capture.RequestBodyJson;
            assembled.Snapshot.Endpoint = capture.Endpoint;
            assembled.Snapshot.TimeoutSeconds = config.TimeoutSeconds;
            assembled.Snapshot.MaxContextChars = config.MaxContextChars;

            callRecord = new ReasonerCallRecord
            {
                CallId = callId,
                IssueId = issue.IssueId,
                InputRevisionId = issue.CurrentRevisionId,
                InputRevisionNumber = issue.CurrentRevisionNumber,
                StartedAtUtc = now,
                ProviderId = adapter.ProviderId,
                ConfiguredModelId = config.ConfiguredModelId,
                PackageRevision = package.Provenance.PackageRevision,
                Status = CallStatus.Pending,
                EffectiveInput = assembled.Snapshot,
                CaptureState = CaptureState.None
            };

            // Cover the entire capture/provenance, including non-pattern credentials echoed in input.
            // Lookup failure is reported by the adapter, never persisted as a raw store exception.
            string? captureSecret = null;
            try { captureSecret = _credentialStore.ReadSecret(config.CredentialTargetName); }
            catch { }
            callRecord.EffectiveInput = SecretSanitizer.Protect(callRecord.EffectiveInput, [captureSecret]);
            callRecord = SecretSanitizer.Protect(callRecord, [captureSecret]);
            _store.SaveCall(issue.IssueId, callRecord);
            issue.Calls.Add(ToSummary(callRecord));
            issue.LastModifiedAtUtc = now;
            issue = _store.SaveIssue(issue);

            callCts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellationToken);
            active = new ActiveCall(callId, callCts);
            if (!_activeCalls.TryAdd(issueId, active))
            {
                callCts.Dispose();
                throw new ActiveCallExistsException(issueId);
            }
        }
        finally
        {
            gate.Release();
        }

        AdapterCallOutcome outcome;
        try
        {
            outcome = await adapter.InvokeAsync(invocation, callCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            outcome = new AdapterCallOutcome(AdapterOutcomeKind.TransportError, null, null, null,
                "ADAPTER_ERROR", SecretSanitizer.Sanitize(ex.Message).SanitizedText, "", "");
        }

        UpdateCredentialStatusFromOutcome(outcome, config);

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (active.Sync)
            {
            if (callCts.IsCancellationRequested)
                outcome = outcome with { Kind = AdapterOutcomeKind.Cancelled, WorkProduct = null,
                    ErrorCode = "CALL_CANCELLED", SanitizedErrorMessage = "Yêu cầu đã bị hủy trước terminal commit." };
            var issue = _store.LoadIssue(issueId);
            var persistedCall = _store.TryLoadCall(issueId, callId) ?? callRecord;
            var endedAt = DateTimeOffset.UtcNow;

            persistedCall.EndedAtUtc = endedAt;
            persistedCall.ProviderReportedModelId = outcome.ProviderReportedModelId;
            persistedCall.Usage = outcome.Usage;
            persistedCall.SanitizedRequestSummary = outcome.SanitizedRequestSummary;
            persistedCall.CaptureState = CaptureState.Sanitized;

            // If call was already marked non-Pending (e.g. Interrupted or Cancelled externally), never revive it.
            if (persistedCall.Status != CallStatus.Pending)
            {
                _store.SaveCall(issueId, persistedCall);
                SyncCallSummary(issue, persistedCall);
                issue = _store.SaveIssue(issue);
                active.TerminalCommitted = true;
                return new CallExecutionReport(persistedCall, null, WasPromotedToCurrent: false, WasStale: true);
            }

            if (outcome.Kind != AdapterOutcomeKind.Success || outcome.WorkProduct is null)
            {
                persistedCall.Status = outcome.Kind switch
                {
                    AdapterOutcomeKind.TimedOut => CallStatus.TimedOut,
                    AdapterOutcomeKind.Cancelled => CallStatus.Cancelled,
                    _ => CallStatus.Failed
                };
                persistedCall.ErrorCode = outcome.ErrorCode ?? outcome.Kind.ToString();
                persistedCall.ErrorMessage = outcome.SanitizedErrorMessage;

                _store.SaveCall(issueId, persistedCall);
                SyncCallSummary(issue, persistedCall);
                issue.LastModifiedAtUtc = endedAt;
                issue = _store.SaveIssue(issue);

                active.TerminalCommitted = true;
                return new CallExecutionReport(persistedCall, null, WasPromotedToCurrent: false, WasStale: false);
            }

            // Valid structured response received: persist result artifact FIRST before touching issue pointers.
            var resultId = $"RES-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
            var result = new ReasonerResult
            {
                ResultId = resultId,
                IssueId = issue.IssueId,
                CallId = persistedCall.CallId,
                InputRevisionId = persistedCall.InputRevisionId,
                InputRevisionNumber = persistedCall.InputRevisionNumber,
                CreatedAtUtc = endedAt,
                ProviderId = persistedCall.ProviderId,
                ConfiguredModelId = persistedCall.ConfiguredModelId,
                ProviderReportedModelId = outcome.ProviderReportedModelId,
                Usage = outcome.Usage,
                PackageProvenance = persistedCall.EffectiveInput.PackageProvenance,
                WorkProduct = outcome.WorkProduct,
                SanitizedResponseSummary = outcome.SanitizedResponseSummary,
                CaptureState = CaptureState.Sanitized
            };

            _store.SaveResult(issue.IssueId, result);

            // Contract §6 promotion gate:
            // call still eligible AND result belongs to this call AND current revision matches call revision AND artifact persisted.
            var revisionStillMatches = string.Equals(issue.CurrentRevisionId, persistedCall.InputRevisionId, StringComparison.Ordinal)
                && issue.CurrentRevisionNumber == persistedCall.InputRevisionNumber;
            var artifactVerified = _store.ResultExists(issue.IssueId, result.ResultId);
            var canPromoteToCurrent = revisionStillMatches && artifactVerified;

            persistedCall.ResultId = result.ResultId;
            persistedCall.Status = canPromoteToCurrent ? CallStatus.Completed : CallStatus.CompletedStale;
            _store.SaveCall(issue.IssueId, persistedCall);

            issue.Results.Add(new ReasonerResultSummary
            {
                ResultId = result.ResultId,
                CallId = result.CallId,
                InputRevisionId = result.InputRevisionId,
                InputRevisionNumber = result.InputRevisionNumber,
                CreatedAtUtc = result.CreatedAtUtc,
                ProviderId = result.ProviderId,
                ConfiguredModelId = result.ConfiguredModelId,
                ProviderReportedModelId = result.ProviderReportedModelId,
                CurrentConclusion = result.WorkProduct.CurrentConclusion,
                IsStaleForCurrentRevision = !canPromoteToCurrent
            });

            if (canPromoteToCurrent)
            {
                issue.CurrentResultId = result.ResultId;
                issue.LatestValidResultId = result.ResultId;
            }
            else
            {
                // Keep CurrentResultId unchanged (e.g., null for newer revision R18).
                // Update LatestValidResultId only if this historical result is at least as recent in revision number.
                var existingLatest = string.IsNullOrWhiteSpace(issue.LatestValidResultId)
                    ? null
                    : _store.TryLoadResult(issue.IssueId, issue.LatestValidResultId);
                if (existingLatest is null || result.InputRevisionNumber >= existingLatest.InputRevisionNumber)
                {
                    issue.LatestValidResultId = result.ResultId;
                }
            }

            SyncCallSummary(issue, persistedCall);
            issue.LastModifiedAtUtc = endedAt;
            issue = _store.SaveIssue(issue);

            active.TerminalCommitted = true;
            return new CallExecutionReport(
                persistedCall,
                result,
                WasPromotedToCurrent: canPromoteToCurrent,
                WasStale: !canPromoteToCurrent);
            }
        }
        finally
        {
            if (active.TerminalCommitted)
            {
                _activeCalls.TryRemove(issueId, out _);
                callCts.Dispose();
            }
            gate.Release();
        }
    }

    private HydratedIssueView HydrateIssue(Issue issue)
    {
        var results = new List<ReasonerResult>();
        foreach (var summary in issue.Results)
        {
            var r = _store.TryLoadResult(issue.IssueId, summary.ResultId);
            if (r is not null)
            {
                results.Add(r);
            }
        }

        var calls = new List<ReasonerCallRecord>();
        foreach (var summary in issue.Calls)
        {
            var c = _store.TryLoadCall(issue.IssueId, summary.CallId);
            if (c is not null)
            {
                calls.Add(c);
            }
        }

        var currentResult = string.IsNullOrWhiteSpace(issue.CurrentResultId)
            ? null
            : results.FirstOrDefault(r => r.ResultId == issue.CurrentResultId)
                ?? _store.TryLoadResult(issue.IssueId, issue.CurrentResultId);

        var latestValidResult = string.IsNullOrWhiteSpace(issue.LatestValidResultId)
            ? null
            : results.FirstOrDefault(r => r.ResultId == issue.LatestValidResultId)
                ?? _store.TryLoadResult(issue.IssueId, issue.LatestValidResultId);

        return new HydratedIssueView(issue, currentResult, latestValidResult, calls, results);
    }

    private void UpdateCredentialStatusFromOutcome(AdapterCallOutcome outcome, AppConfig config)
    {
        var status = outcome.Kind switch
        {
            AdapterOutcomeKind.Success or AdapterOutcomeKind.InvalidResponse =>
                (CredentialLastCallStatus.Accepted, "Provider đã chấp nhận credential ở lần gọi gần nhất."),
            AdapterOutcomeKind.CredentialRejected =>
                (CredentialLastCallStatus.Rejected, "Provider từ chối credential (HTTP 401/403)."),
            AdapterOutcomeKind.CredentialMissing =>
                (CredentialLastCallStatus.Error, outcome.SanitizedErrorMessage),
            _ => ((CredentialLastCallStatus, string?)?)null
        };
        if (status is { } value)
            _credentialCallStatuses[(config.ProviderId, config.CredentialTargetName)] = value;
    }

    private SemaphoreSlim GetLock(string issueId) =>
        _issueLocks.GetOrAdd(issueId, _ => new SemaphoreSlim(1, 1));

    private static List<string> NormalizeReferenceKeys(IEnumerable<string>? keys)
    {
        if (keys is null)
        {
            return [];
        }

        return keys
            .Where(k => SemanticPackageLoader.ConditionalReferenceKeys.Contains(k, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();
    }

    private static InputRevision BuildRevisionSnapshot(Issue issue, int number, string revId, DateTimeOffset timestamp, string reason)
    {
        return new InputRevision
        {
            RevisionId = revId,
            RevisionNumber = number,
            CreatedAtUtc = timestamp,
            Reason = reason,
            ProblemStatement = issue.ProblemStatement,
            SuppliedContext = issue.SuppliedContext,
            SelectedReferenceKeys = [.. issue.SelectedReferenceKeys],
            ActiveAttachmentIds = issue.Revisions.LastOrDefault()?.ActiveAttachmentIds.ToList() ?? [],
            ActiveCorrectionIds = issue.Corrections.Where(c => c.IsActive).Select(c => c.CorrectionId).ToList(),
            ActiveDecisionIds = issue.Decisions.Where(d => d.IsActive).Select(d => d.DecisionId).ToList()
        };
    }

    private static ReasonerCallSummary ToSummary(ReasonerCallRecord call) => new()
    {
        CallId = call.CallId,
        InputRevisionId = call.InputRevisionId,
        InputRevisionNumber = call.InputRevisionNumber,
        StartedAtUtc = call.StartedAtUtc,
        EndedAtUtc = call.EndedAtUtc,
        ProviderId = call.ProviderId,
        ConfiguredModelId = call.ConfiguredModelId,
        ProviderReportedModelId = call.ProviderReportedModelId,
        Status = call.Status,
        ResultId = call.ResultId,
        ErrorCode = call.ErrorCode,
        ErrorMessage = call.ErrorMessage,
        Usage = call.Usage
    };

    private static void SyncCallSummary(Issue issue, ReasonerCallRecord call)
    {
        var idx = issue.Calls.FindIndex(c => c.CallId == call.CallId);
        var summary = ToSummary(call);
        if (idx >= 0)
        {
            issue.Calls[idx] = summary;
        }
        else
        {
            issue.Calls.Add(summary);
        }
    }

    public void Dispose()
    {
        foreach (var entry in _activeCalls.Values)
        {
            entry.Cts.Dispose();
        }

        foreach (var gate in _issueLocks.Values)
        {
            gate.Dispose();
        }
    }
}
