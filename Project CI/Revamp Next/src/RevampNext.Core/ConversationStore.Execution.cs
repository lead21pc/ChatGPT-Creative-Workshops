using System.Text.Json;

namespace RevampNext.Core;

public sealed partial class ConversationStore
{
    private void ValidateExecutions(ConversationWorkstream stream, string id)
    {
        if (stream.Executions.Select(r => r.RunId).Distinct().Count() != stream.Executions.Count)
            throw new InvalidDataException("Execution run ID bị trùng.");
        foreach (var run in stream.Executions)
        {
            var source = stream.Turns.SingleOrDefault(t => t.Sequence == run.SourceSequence);
            var call = stream.Calls.SingleOrDefault(c => c.CallId == run.SourceCallId);
            if (source?.Output?.Handoff != run.Handoff || source?.CallId != run.SourceCallId || !source.Accepted
                || source.Output.Action is not (FormationAction.PREPARE_HANDOFF or FormationAction.REQUEST_EXECUTION)
                || (source.Output.Action == FormationAction.REQUEST_EXECUTION) != run.ExecutionRequested
                || call?.ExecutionBaseline is null
                || JsonSerializer.Serialize(call.ExecutionBaseline, JsonDefaults.Options) != JsonSerializer.Serialize(run.Baseline, JsonDefaults.Options)
                || run.CompiledHandoff != ExecutionContract.Compile(run.Handoff, run.Baseline)
                || !Enum.IsDefined(run.ProcessState) || !Enum.IsDefined(run.TaskOutcome) || !Enum.IsDefined(run.Verification))
                throw new InvalidDataException("Execution không khớp handoff, basis hoặc runtime binding.");
            if (run.ProcessState is not (ExecutionProcessState.Prepared or ExecutionProcessState.Running))
            {
                var artifact = AtomicFileStore.ReadJson<ExecutionRun>(ExecutionPath(id, run.RunId));
                if (JsonSerializer.Serialize(artifact, JsonDefaults.Options) != JsonSerializer.Serialize(run, JsonDefaults.Options))
                    throw new InvalidDataException("Execution artifact không khớp durable journal.");
            }
        }
        foreach (var turn in stream.Turns.Where(t => t.Role == "execution"))
        {
            var run = stream.Executions.SingleOrDefault(r => r.RunId == turn.ExecutionRunId);
            if (run is null || run.ProcessState is ExecutionProcessState.Prepared or ExecutionProcessState.Running
                || turn.Evidence.Count != 1 || turn.Evidence[0].Reference != "cli-execution:" + run.RunId
                || turn.Evidence[0].Content != ExecutionContract.ResultJson(run) || turn.Sequence <= run.SourceSequence
                || (turn.Accepted && stream.Turns.Where(t => t.Sequence < turn.Sequence)
                    .Last(t => t.Role == "user" || t.Accepted).Sequence != run.SourceSequence))
                throw new InvalidDataException("Execution result turn không khớp artifact hoặc basis.");
        }
    }
}
