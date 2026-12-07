using System.Text.Json.Serialization;
using System.Text.Json;

namespace RevampNext.Core;

public enum IssueStatus
{
    Open,
    Closed
}

public enum ConclusionType
{
    NO_DESIGN_NEEDED,
    LOCAL_CORRECTION,
    UNKNOWN,
    PROPOSAL
}

public enum ClaimClassification
{
    OBSERVED,
    INFERRED,
    UNKNOWN,
    PROPOSED
}

public enum BasisStatus
{
    SUPPLIED_SOURCE,
    UNAVAILABLE_FOR_CHECK
}

public enum UserDecisionKind
{
    AcceptConclusion,
    RejectConclusion,
    ContinueInvestigation,
    ProvideCorrection
}

public enum CallStatus
{
    Pending,
    Completed,
    CompletedStale,
    Failed,
    TimedOut,
    Cancelled,
    Interrupted
}

public enum CaptureState
{
    None,
    Sanitized
}

public enum CredentialLastCallStatus
{
    NotTested,
    Accepted,
    Rejected,
    Error
}

/// <summary>
/// Non-secret application configuration persisted locally.
/// </summary>
public sealed class AppConfig
{
    public string? WorkspaceRoot { get; set; }
    public bool DataWasSanitized { get; set; }
    public string ProviderId { get; set; } = "openai";
    public string ConfiguredModelId { get; set; } = "gpt-6.1-sol";
    private string? _credentialTargetName;
    internal bool HasExplicitCredentialTarget => _credentialTargetName is not null;
    public string CredentialTargetName
    {
        get => _credentialTargetName ?? $"RevampNext:{ProviderId}";
        set => _credentialTargetName = value;
    }
    public Dictionary<string, string>? ProviderCredentialTargets { get; set; }
    public int MaxContextChars { get; set; } = 120_000;
    public int MaxOutputTokens { get; set; } = 16_384;
    public int TimeoutSeconds { get; set; } = 300;
}

public sealed record SemanticResourceRecord(
    string Key,
    string CanonicalPath,
    string PackagedPath,
    string Sha256,
    long ByteSize);

public sealed record SentPackageProvenance(
    string PackageRevision,
    string PackageVersion,
    SemanticResourceRecord CoreSent,
    List<SemanticResourceRecord> ConditionalReferencesSent,
    List<string> PackagedReferencesNotSent);

public sealed class InputRevision
{
    public List<string> ActiveAttachmentIds { get; set; } = [];
    public string RevisionId { get; set; } = string.Empty;
    public int RevisionNumber { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string ProblemStatement { get; set; } = string.Empty;
    public string SuppliedContext { get; set; } = string.Empty;
    public List<string> SelectedReferenceKeys { get; set; } = [];
    public List<string> ActiveCorrectionIds { get; set; } = [];
    public List<string> ActiveDecisionIds { get; set; } = [];
}

public sealed class UserCorrection
{
    public string CorrectionId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string CreatedInRevisionId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public sealed class UserDecision
{
    public const string SemanticOnlyAuthorityScope = "SEMANTIC_ONLY_NO_EXECUTION_AUTHORITY";

    public string DecisionId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string CreatedInRevisionId { get; set; } = string.Empty;
    public string TargetRevisionId { get; set; } = string.Empty;
    public string? TargetResultId { get; set; }
    public UserDecisionKind Kind { get; set; }
    public string? Note { get; set; }
    public bool IsActive { get; set; } = true;
    public string AuthorityScope { get; set; } = SemanticOnlyAuthorityScope;
}

public sealed class ClaimRecord
{
    public string ClaimText { get; set; } = string.Empty;
    public ClaimClassification Classification { get; set; }
    public string ClassificationSource { get; set; } = string.Empty;
    public BasisStatus BasisStatus { get; set; }
    public string? BasisReference { get; set; }
}

public sealed class SemanticWorkProduct
{
    public bool DataWasSanitized { get; set; }
    public string CurrentUnderstanding { get; set; } = string.Empty;
    public List<ClaimRecord> MaterialClaims { get; set; } = [];
    public List<string> Unknowns { get; set; } = [];
    public string Diagnosis { get; set; } = string.Empty;
    public ConclusionType CurrentConclusion { get; set; }
    public string ConclusionExplanation { get; set; } = string.Empty;
    public string? LocalCorrection { get; set; }
    public string? Proposal { get; set; }
    public string? EvidenceNeededNext { get; set; }
}

public sealed record ProviderUsage(
    int? InputTokens,
    int? OutputTokens,
    int? TotalTokens,
    int? CachedInputTokens = null)
{
    [JsonIgnore]
    public int? NonCachedInputTokens => InputTokens - CachedInputTokens;
}

// Counts describe the exact sent text, including headings/placeholders. Present describes source content.
// CharacterCount uses .NET UTF-16 code units; hashes cover UTF-8 without a BOM.
public sealed record ContextSegmentMeasurement(
    string Key, bool Present, int CharacterCount, int Utf8ByteCount, string Sha256);

public sealed record ContextSegmentComparison(
    string Key, string State, ContextSegmentMeasurement? Previous, ContextSegmentMeasurement? Current);

public sealed class ReasonerResult
{
    public bool DataWasSanitized { get; set; }
    public string ResultId { get; set; } = string.Empty;
    public string IssueId { get; set; } = string.Empty;
    public string CallId { get; set; } = string.Empty;
    public string InputRevisionId { get; set; } = string.Empty;
    public int InputRevisionNumber { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string ConfiguredModelId { get; set; } = string.Empty;
    public string? ProviderReportedModelId { get; set; }
    public ProviderUsage? Usage { get; set; }
    public SentPackageProvenance PackageProvenance { get; set; } = null!;
    public SemanticWorkProduct WorkProduct { get; set; } = null!;
    public string SanitizedResponseSummary { get; set; } = string.Empty;
    public CaptureState CaptureState { get; set; } = CaptureState.Sanitized;
}

public sealed class EffectiveInputSnapshot
{
    public List<IncludedAttachment>? IncludedAttachments { get; set; }
    public List<string> ExplicitlySkippedSourceMentions { get; set; } = [];
    // Null means legacy snapshot: attribution was not measured, not an empty input.
    public List<ContextSegmentMeasurement>? ContextSegments { get; set; }
    public bool DataWasSanitized { get; set; }
    public string IssueId { get; set; } = string.Empty;
    public string InputRevisionId { get; set; } = string.Empty;
    public SentPackageProvenance PackageProvenance { get; set; } = null!;
    public string InstructionsText { get; set; } = string.Empty;
    // Sanitized provider-specific audit capture; not a universal invocation format. Legacy bodies stay unchanged.
    public string RequestBodyJson { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; }
    public int MaxContextChars { get; set; }
    public int InstructionsCharCount { get; set; }
    public string UserPayloadText { get; set; } = string.Empty;
    public int TotalCharCount { get; set; }
    public List<string> IncludedCorrectionIds { get; set; } = [];
    public List<string> IncludedDecisionIds { get; set; } = [];
    public string? IncludedHistoricalResultId { get; set; }
    public string? IncludedHistoricalResultRevisionId { get; set; }
}

public sealed class ReasonerCallRecord
{
    public bool DataWasSanitized { get; set; }
    public string CallId { get; set; } = string.Empty;
    public string IssueId { get; set; } = string.Empty;
    public string InputRevisionId { get; set; } = string.Empty;
    public int InputRevisionNumber { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? EndedAtUtc { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string ConfiguredModelId { get; set; } = string.Empty;
    public string? ProviderReportedModelId { get; set; }
    public string PackageRevision { get; set; } = string.Empty;
    public CallStatus Status { get; set; }
    public string? ResultId { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public ProviderUsage? Usage { get; set; }
    public EffectiveInputSnapshot EffectiveInput { get; set; } = null!;
    public string? SanitizedRequestSummary { get; set; }
    public CaptureState CaptureState { get; set; } = CaptureState.None;
}

public sealed class ReasonerCallSummary
{
    public string CallId { get; set; } = string.Empty;
    public string InputRevisionId { get; set; } = string.Empty;
    public int InputRevisionNumber { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? EndedAtUtc { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string ConfiguredModelId { get; set; } = string.Empty;
    public string? ProviderReportedModelId { get; set; }
    public CallStatus Status { get; set; }
    public string? ResultId { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public ProviderUsage? Usage { get; set; }
}

public sealed class ReasonerResultSummary
{
    public string ResultId { get; set; } = string.Empty;
    public string CallId { get; set; } = string.Empty;
    public string InputRevisionId { get; set; } = string.Empty;
    public int InputRevisionNumber { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string ConfiguredModelId { get; set; } = string.Empty;
    public string? ProviderReportedModelId { get; set; }
    public ConclusionType CurrentConclusion { get; set; }
    public bool IsStaleForCurrentRevision { get; set; }
}

public sealed class Issue
{
    public string? ActiveScopePath { get; set; }
    public List<AttachmentRecord> Attachments { get; set; } = [];
    public bool DataWasSanitized { get; set; }
    public string IssueId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public IssueStatus Status { get; set; } = IssueStatus.Open;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset LastModifiedAtUtc { get; set; }
    public int CurrentRevisionNumber { get; set; }
    public string CurrentRevisionId { get; set; } = string.Empty;

    /// <summary>
    /// Non-null ONLY when a structurally valid, persisted ReasonerResult has been promoted for CurrentRevisionId.
    /// </summary>
    public string? CurrentResultId { get; set; }

    /// <summary>
    /// Latest structurally valid persisted ReasonerResult on this issue; may belong to an older revision.
    /// </summary>
    public string? LatestValidResultId { get; set; }

    public string ProblemStatement { get; set; } = string.Empty;
    public string SuppliedContext { get; set; } = string.Empty;
    public List<string> SelectedReferenceKeys { get; set; } = [];
    public List<InputRevision> Revisions { get; set; } = [];
    public List<UserCorrection> Corrections { get; set; } = [];
    public List<UserDecision> Decisions { get; set; } = [];
    public List<ReasonerCallSummary> Calls { get; set; } = [];
    public List<ReasonerResultSummary> Results { get; set; } = [];
    public List<HostPacketRecord> HostPackets { get; set; } = [];
    public List<HostResponseRecord> HostResponses { get; set; } = [];
}

public enum HostPacketType { AUDIT, IMPLEMENTATION }
public enum HostResponseType { AUDIT_RESPONSE, EXECUTION_RESULT }
public enum HostMaterialDriftState { UNKNOWN, FALSE, TRUE }

// Scoped compatibility for the former JSON boolean field; new writes use one canonical string.
public sealed class HostMaterialDriftStateConverter : JsonConverter<HostMaterialDriftState>
{
    public override HostMaterialDriftState Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.False => HostMaterialDriftState.FALSE,
        JsonTokenType.True => HostMaterialDriftState.TRUE,
        JsonTokenType.String => HostPacketFormat.ParseMaterialDrift(reader.GetString()!),
        _ => throw new JsonException("MaterialDrift phải là false, true hoặc unknown.") };
    public override void Write(Utf8JsonWriter writer, HostMaterialDriftState value, JsonSerializerOptions options)
    {
        if (!Enum.IsDefined(value)) throw new JsonException("MaterialDrift không hợp lệ.");
        writer.WriteStringValue(value.ToString().ToLowerInvariant());
    }
}

// An identified snapshot is append-only. Authorization creates a NEW snapshot/ID.
public sealed record HostPacketRecord
{
    public string? AttachmentManifestDigest { get; init; }
    // Missing on old packets: retain their exact boolean response template and digest.
    public bool UsesThreeStateDriftTemplate { get; init; }
    public bool DataWasSanitized { get; init; }
    public string PacketId { get; init; } = "";
    public HostPacketType PacketType { get; init; }
    public string IssueId { get; init; } = "";
    public string PreparedRevisionId { get; init; } = "";
    public string SourceRevisionId { get; init; } = "";
    public string? SourceResultId { get; init; }
    public string SourceStateDigest { get; init; } = "";
    public DateTimeOffset CreatedAtUtc { get; init; }
    public string Target { get; init; } = "";
    public string Scope { get; init; } = "";
    public string Baseline { get; init; } = "";
    public string Plan { get; init; } = "";
    public string BasisAndUnknowns { get; init; } = "";
    public string AcceptanceCriteria { get; init; } = "";
    public string VerificationRequirements { get; init; } = "";
    public string Constraints { get; init; } = "";
    public string ReturnRequirements { get; init; } = "";
    public string? AuditResponseId { get; init; }
    public string ChallengeDisposition { get; init; } = "";
    public string AllowedOperations { get; init; } = "";
    public string ForbiddenOperations { get; init; } = "";
    public string SourceEditPermission { get; init; } = "NOT AUTHORIZED";
    public string TestPermission { get; init; } = "NOT AUTHORIZED";
    public string StagePermission { get; init; } = "NOT AUTHORIZED";
    public string CommitPermission { get; init; } = "NOT AUTHORIZED";
    public string PushPermission { get; init; } = "NOT AUTHORIZED";
    public string DeployPermission { get; init; } = "NOT AUTHORIZED";
    public string AuthoritySource { get; init; } = "";
    public DateTimeOffset? AuthorizedAtUtc { get; init; }
    public string Digest { get; init; } = "";
}

public sealed record HostResponseRecord
{
    public bool DataWasSanitized { get; init; }
    public string ResponseId { get; init; } = "";
    public string PacketId { get; init; } = "";
    public string PacketDigest { get; init; } = "";
    public string IssueId { get; init; } = "";
    public HostResponseType ResponseType { get; init; }
    public string HostLabel { get; init; } = "";
    public string Status { get; init; } = "";
    public string StartingBaseline { get; init; } = "";
    public string EndingState { get; init; } = "";
    [JsonConverter(typeof(HostMaterialDriftStateConverter))]
    public HostMaterialDriftState MaterialDrift { get; init; } = HostMaterialDriftState.UNKNOWN;
    public bool Deviation { get; init; }
    public DateTimeOffset ImportedAtUtc { get; init; }
    public DateTimeOffset? HostReportedAtUtc { get; init; }
    public string Markdown { get; init; } = "";
}

public sealed record IssueSummary(
    string IssueId,
    string Title,
    IssueStatus Status,
    string CurrentRevisionId,
    DateTimeOffset LastModifiedAtUtc,
    bool HasCurrentResult,
    bool HasHistoricalResult);

public sealed record HydratedIssueView(
    Issue Issue,
    ReasonerResult? CurrentResult,
    ReasonerResult? LatestValidResult,
    List<ReasonerCallRecord> CallRecords,
    List<ReasonerResult> ResultRecords);

public static class JsonDefaults
{
    public static readonly System.Text.Json.JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };
}
