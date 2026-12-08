using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RevampNext.Core;

// Separate namespace on disk: never interprets or overwrites issues/.
public sealed partial class ConversationStore
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _root;
    internal SemaphoreSlim Gate { get; }
    internal Action<string>? BeforeWrite { get; set; }

    public ConversationStore(string dataRoot)
    {
        _root = Path.Combine(Path.GetFullPath(dataRoot), "conversations");
        Gate = Gates.GetOrAdd(_root, _ => new(1, 1));
    }

    internal string PathFor(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new ArgumentException("Workstream ID không hợp lệ.");
        return Path.Combine(_root, id, "conversation.json");
    }

    internal string CallPath(string id, string callId)
    {
        if (!Guid.TryParseExact(callId, "N", out _)) throw new ArgumentException("Call ID không hợp lệ.");
        return Path.Combine(Path.GetDirectoryName(PathFor(id))!, "calls", callId + ".json");
    }

    internal string InspectionPath(string id, string runId)
    {
        if (!Guid.TryParseExact(runId, "N", out _)) throw new ArgumentException("Run ID không hợp lệ.");
        return Path.Combine(Path.GetDirectoryName(PathFor(id))!, "inspections", runId + ".json");
    }

    internal string ExecutionPath(string id, string runId)
    {
        if (!Guid.TryParseExact(runId, "N", out _)) throw new ArgumentException("Run ID không hợp lệ.");
        return Path.Combine(Path.GetDirectoryName(PathFor(id))!, "executions", runId + ".json");
    }

    internal T Write<T>(string path, T value)
    {
        BeforeWrite?.Invoke(path);
        return AtomicFileStore.WriteJsonAtomic(path, value);
    }

    internal ConversationWorkstream Load(string id)
    {
        var stream = AtomicFileStore.ReadJson<ConversationWorkstream>(PathFor(id));
        Validate(stream, id);
        // The cache is never authoritative, even if its basis happens to look current.
        stream.Snapshot = RebuildSnapshot(stream);
        return stream;
    }

    internal ConversationWorkstream Save(ConversationWorkstream stream)
    {
        stream = SecretSanitizer.Protect(stream);
        Validate(stream, stream.WorkstreamId);
        stream.Snapshot = RebuildSnapshot(stream);
        return Write(PathFor(stream.WorkstreamId), stream);
    }

    public static FormationSnapshot? RebuildSnapshot(ConversationWorkstream stream)
    {
        var turn = stream.Turns.LastOrDefault(t => t.Role == "reasoner" && t.Accepted);
        if (turn is null) return null;
        var call = stream.Calls.Single(c => c.CallId == turn.CallId);
        return new(call.Basis, turn.Sequence, turn.Output!.State);
    }

    internal static string Hash(ReasonerInvocationRequest request) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new { request.Instructions, request.UserPayload, request.TextAttachments }, JsonDefaults.Options))));

    private void Validate(ConversationWorkstream stream, string id)
    {
        if (stream.SchemaVersion != 1 || stream.WorkstreamId != id)
            throw new InvalidDataException("Schema hoặc định danh conversation không khớp.");
        if (!stream.Turns.Select(t => t.Sequence).SequenceEqual(Enumerable.Range(1, stream.Turns.Count).Select(i => (long)i))
            || stream.Turns.Any(t => t.Role is not ("user" or "reasoner" or "evidence" or "execution") || string.IsNullOrWhiteSpace(t.Text))
            || stream.Calls.Select(c => c.CallId).Distinct().Count() != stream.Calls.Count)
            throw new InvalidDataException("Thứ tự hoặc định danh conversation không hợp lệ.");
        foreach (var call in stream.Calls)
        {
            if (call.Request is null || !call.Request.Formation || call.Request.CallId != call.CallId
                || call.Basis.ContextSha256 != Hash(call.Request)
                || !stream.Turns.Any(t => t.Sequence == call.Basis.Sequence && t.Role is "user" or "evidence" or "execution"))
                throw new InvalidDataException("Basis của call không hợp lệ.");
        }
        ValidateInspections(stream, id);
        ValidateExecutions(stream, id);
        foreach (var turn in stream.Turns.Where(t => t.Role == "reasoner"))
        {
            var call = stream.Calls.SingleOrDefault(c => c.CallId == turn.CallId);
            if (call is null || turn.Output is null || turn.Text != turn.Output.Reply
                || call.Basis.Sequence >= turn.Sequence
                || call.Status != (turn.Accepted ? CallStatus.Completed : CallStatus.CompletedStale)
                || (turn.Accepted && stream.Turns.Where(t => t.Sequence < turn.Sequence)
                    .Last(t => t.Role == "user" || t.Accepted).Sequence != call.Basis.Sequence))
                throw new InvalidDataException("Response không khớp basis hoặc trạng thái durable.");
            var artifact = AtomicFileStore.ReadJson<ConversationCall>(CallPath(id, call!.CallId));
            if (artifact.CallId != call.CallId || artifact.Basis != call.Basis
                || artifact.Status != call.Status || artifact.Outcome?.Formation != turn.Output)
                throw new InvalidDataException("Thiếu artifact response đã commit hoặc artifact không khớp.");
        }
    }
}
