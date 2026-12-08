using System.Text.Json;

namespace RevampNext.Core;

public sealed partial class ConversationStore
{
    private void ValidateInspections(ConversationWorkstream stream, string id)
    {
        if (stream.Inspections.Select(r => r.RunId).Distinct().Count() != stream.Inspections.Count)
            throw new InvalidDataException("Inspection run ID bị trùng.");
        foreach (var run in stream.Inspections)
        {
            var source = stream.Turns.SingleOrDefault(t => t.Sequence == run.SourceSequence);
            if (source?.Output?.Action != FormationAction.REQUEST_TARGET_EVIDENCE || !source.Accepted
                || source.CallId != run.SourceCallId || source.Output.EvidenceRequest != run.Request
                || run.Request.TargetId != run.Target.Id || !run.Target.ReadOnlyAuthorized
                || !stream.Turns.Any(t => t.Sequence == run.UserSequence && t.Role == "user")
                || !Enum.IsDefined(run.Status))
                throw new InvalidDataException("Inspection không khớp nguồn hoặc authority/binding.");
            if (run.Status == InspectionStatus.Completed
                && (run.Findings is null || run.Process?.ExitCode != 0 || run.Process.Cancelled
                    || run.Process.TimedOut || run.Process.OutputLimitExceeded || run.Error is not null))
                throw new InvalidDataException("Inspection completed không có evidence hợp lệ.");
            if (run.Status is not (InspectionStatus.Prepared or InspectionStatus.Running))
            {
                var artifact = AtomicFileStore.ReadJson<InspectionRun>(InspectionPath(id, run.RunId));
                if (JsonSerializer.Serialize(artifact, JsonDefaults.Options) != JsonSerializer.Serialize(run, JsonDefaults.Options))
                    throw new InvalidDataException("Inspection artifact không khớp journal.");
            }
        }
        foreach (var turn in stream.Turns.Where(t => t.Role == "evidence"))
        {
            var run = stream.Inspections.SingleOrDefault(r => r.RunId == turn.InspectionRunId);
            if (run?.Status != InspectionStatus.Completed || turn.Sequence <= run.SourceSequence
                || turn.Evidence.Count != 1 || turn.Evidence[0].Reference != "cli-inspection:" + run.RunId
                || turn.Evidence[0].Content != InspectionContract.EvidenceJson(run)
                || (turn.Accepted && stream.Turns.Where(t => t.Sequence < turn.Sequence)
                    .Last(t => t.Role == "user" || t.Accepted).Sequence != run.SourceSequence))
                throw new InvalidDataException("Evidence turn không khớp inspection hoặc basis đã stale.");
        }
    }
}
