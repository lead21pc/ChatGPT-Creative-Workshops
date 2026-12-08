using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevampNext.Core;

public enum FormationAction { RESPOND, NEED_USER_INPUT, UNSUPPORTED_FUTURE_ACTION, REQUEST_TARGET_EVIDENCE, PREPARE_HANDOFF, REQUEST_EXECUTION }

// State is a derived summary, including material conditions/authority, never canonical truth.
public sealed record FormationOutput(string Reply, string State, FormationAction Action, string? RequestedAction = null, TargetEvidenceRequest? EvidenceRequest = null, SemanticHandoff? Handoff = null);
public sealed record ConversationEvidence(string Reference, string Content);
public sealed record ConversationTurn(long Sequence, string Role, string Text,
    List<ConversationEvidence> Evidence, string? CallId = null, FormationOutput? Output = null,
    bool Accepted = true, string? InspectionRunId = null, string? ExecutionRunId = null);
public sealed record ConversationBasis(long Sequence, string ContextSha256);
public sealed record FormationSnapshot(ConversationBasis Basis, long ResponseSequence, string State);

public sealed class ConversationCall
{
    public string CallId { get; set; } = "";
    public ConversationBasis Basis { get; set; } = new(0, "");
    public ReasonerInvocationRequest Request { get; set; } = null!;
    public SentPackageProvenance Package { get; set; } = null!;
    public ExecutionBaseline? ExecutionBaseline { get; set; }
    public CallStatus Status { get; set; } = CallStatus.Pending;
    public string? Error { get; set; }
    public AdapterCallOutcome? Outcome { get; set; }
}

public sealed class ConversationWorkstream
{
    public int SchemaVersion { get; set; } = 1;
    public string WorkstreamId { get; set; } = "";
    public List<ConversationTurn> Turns { get; set; } = [];
    public List<ConversationCall> Calls { get; set; } = [];
    public List<InspectionRun> Inspections { get; set; } = [];
    public List<ExecutionRun> Executions { get; set; } = [];
    public FormationSnapshot? Snapshot { get; set; }
    public long EffectiveSequence => Turns.LastOrDefault(t => t.Role == "user" || t.Accepted)?.Sequence ?? 0;
}

public static class FormationContract
{
    public static JsonObject BuildStrictJsonSchema()
    {
        var schema = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"required":["reply","state","action","evidence_request"],
         "properties":{"reply":{"type":"string"},"state":{"type":"string"},"action":{"type":"string"},
         "evidence_request":{"anyOf":[{"type":"null"},{"type":"object","additionalProperties":false,
         "required":["question","target_id","scope","evidence_kind","authority"],"properties":{
         "question":{"type":"string"},"target_id":{"type":"string"},"scope":{"type":"string"},
         "evidence_kind":{"type":"string"},"authority":{"type":"string","enum":["READ_ONLY"]}}}]}}}
        """)!.AsObject();
        schema["required"]!.AsArray().Add("handoff");
        schema["properties"]!["handoff"] = ExecutionContract.HandoffSchema();
        return schema;
    }

    public static FormationOutput Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            WorkProductValidator.RejectDuplicateFields(root);
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Any(p => p.Name is not ("reply" or "state" or "action" or "evidence_request" or "handoff"))
                || !root.TryGetProperty("reply", out var reply) || reply.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(reply.GetString()) || string.IsNullOrWhiteSpace(state.GetString())
                || string.IsNullOrWhiteSpace(action.GetString()))
                throw new InvalidWorkProductException("Formation cần đúng reply, state và action không rỗng.");
            var requested = action.GetString()!;
            TargetEvidenceRequest? inspection = null;
            if (root.TryGetProperty("evidence_request", out var req) && req.ValueKind != JsonValueKind.Null)
                inspection = InspectionContract.ParseRequest(req);
            if (inspection is not null && requested != "REQUEST_TARGET_EVIDENCE")
                throw new InvalidWorkProductException("Evidence request không khớp action.");
            SemanticHandoff? handoff = null;
            if (root.TryGetProperty("handoff", out var handoffNode) && handoffNode.ValueKind != JsonValueKind.Null)
                handoff = ExecutionContract.ParseHandoff(handoffNode);
            if (handoff is not null && requested is not ("PREPARE_HANDOFF" or "REQUEST_EXECUTION"))
                throw new InvalidWorkProductException("Handoff không khớp action.");
            if (requested is "PREPARE_HANDOFF" or "REQUEST_EXECUTION")
            {
                if (handoff is null) throw new InvalidWorkProductException("Action cần handoff tự đủ.");
                return new(reply.GetString()!, state.GetString()!, Enum.Parse<FormationAction>(requested), Handoff: handoff);
            }
            if (requested == "REQUEST_TARGET_EVIDENCE" && inspection is not null)
                return new(reply.GetString()!, state.GetString()!, FormationAction.REQUEST_TARGET_EVIDENCE, EvidenceRequest: inspection);
            var supported = requested is "RESPOND" or "NEED_USER_INPUT";
            return new(reply.GetString()!, state.GetString()!, supported
                ? Enum.Parse<FormationAction>(requested) : FormationAction.UNSUPPORTED_FUTURE_ACTION,
                supported ? null : requested);
        }
        catch (JsonException ex) { throw new InvalidWorkProductException("Formation không phải JSON hợp lệ.", ex); }
    }

    internal static FormationOutput Normalize(FormationOutput output)
    {
        if (string.IsNullOrWhiteSpace(output.Reply) || string.IsNullOrWhiteSpace(output.State)
            || !Enum.IsDefined(output.Action))
            throw new InvalidWorkProductException("Formation không hợp lệ.");
        if (output.EvidenceRequest is not null && output.Action != FormationAction.REQUEST_TARGET_EVIDENCE
            || output.Handoff is not null && output.Action is not (FormationAction.PREPARE_HANDOFF or FormationAction.REQUEST_EXECUTION))
            throw new InvalidWorkProductException("Action và payload không khớp.");
        if (output.Action == FormationAction.REQUEST_TARGET_EVIDENCE)
            InspectionContract.ValidateRequest(output.EvidenceRequest
                ?? throw new InvalidWorkProductException("Thiếu yêu cầu evidence."));
        if (output.Action is FormationAction.PREPARE_HANDOFF or FormationAction.REQUEST_EXECUTION)
            ExecutionContract.ValidateHandoff(output.Handoff ?? throw new InvalidWorkProductException("Thiếu handoff."));
        return output.Action != FormationAction.UNSUPPORTED_FUTURE_ACTION ? output : output with
        {
            Reply = output.Reply + "\n\nM1 chưa hỗ trợ thao tác này; ứng dụng chưa inspect hoặc chạy target.",
        };
    }
}
