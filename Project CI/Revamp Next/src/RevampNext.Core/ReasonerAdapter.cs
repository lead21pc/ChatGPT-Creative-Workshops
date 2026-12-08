namespace RevampNext.Core;

public sealed record ReasonerInvocationRequest(
    string CallId,
    string ConfiguredModelId,
    string CredentialTargetName,
    string Instructions,
    string UserPayload,
    int MaxOutputTokens,
    int TimeoutSeconds,
    IReadOnlyList<string>? TextAttachments = null,
    bool Formation = false)
{
    public IReadOnlyList<string> TextAttachments { get; } =
        Array.AsReadOnly(TextAttachments?.ToArray() ?? []);
}

public enum AdapterOutcomeKind
{
    Success,
    CredentialMissing,
    CredentialRejected,
    InvalidResponse,
    TimedOut,
    Cancelled,
    TransportError
}

public sealed record AdapterCallOutcome(
    AdapterOutcomeKind Kind,
    SemanticWorkProduct? WorkProduct,
    string? ProviderReportedModelId,
    ProviderUsage? Usage,
    string? ErrorCode,
    string? SanitizedErrorMessage,
    string SanitizedRequestSummary,
    string SanitizedResponseSummary,
    FormationOutput? Formation = null);

public interface IReasonerAdapter
{
    string ProviderId { get; }
    (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request);
    Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken);
}
