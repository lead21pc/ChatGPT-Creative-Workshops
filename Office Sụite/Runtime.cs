enum Judgment { TRUE, FALSE, UNRESOLVED }
enum Gate
{
    RouterEntry, NeedSource, NeedJudgment, REVIEW_REQUIRED, SOURCE_LOAD_BLOCKED, SOURCE_LOAD_PARTIAL,
    FULL_FILE_REQUIRED, UNRESOLVED_JUDGMENT, UNAUTHORIZED, STALE_EVIDENCE,
    ReadyForGeneration, Generating, PreResponse, Released
}

record TaskState(string Root, string Operation, string? Transformation, string[] AuthorizedScopes,
    bool Accepted = false, bool WriteAuthorized = false);

// Reviewed fixture metadata keyed by pinned source revision, independent of model output.
record Module(Source File, string HeaderId, string Role = "CURRENT_SOURCE", string Domain = "local",
    bool Admitted = true, string[]? Requires = null);
sealed class Route
{
    public Dictionary<string, Module> Modules { get; } = [];
    public List<Source> Candidates { get; } = [];
    public Source? Pipeline, Record, Secondary;
    public bool Reconcile;
    public ArraySegment<byte>? NodeRange;
    public string Family = FthProjectModule.Actor;
}
record Source(string Id, string Revision, int Generation = 1);
record Evidence(Source Requested, string Path, string ActualId, string Revision,
    long ExpectedBytes, int BytesRead, bool Started, bool Complete);

sealed class SourceReader(string root, Action<FileStream, Stream>? transport = null)
{
    public List<Evidence> Reads { get; } = [];
    public static string Revision(byte[] data) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));

    // Router 6.0 policies.access: pinned flat fixture, FULL_FILE only.
    public Gate? Read(string binding, Source source, out Evidence? proof)
    {
        proof = null;
        if (binding != root || Path.GetFileName(source.Id) != source.Id)
            return Gate.SOURCE_LOAD_BLOCKED;
        var path = Path.Combine(root, source.Id);
        var index = Reads.Count;
        Reads.Add(new(source, path, "", "", 0, 0, false, false));
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.LinkTarget != null) return Gate.SOURCE_LOAD_BLOCKED;
            var modified = file.LastWriteTimeUtc;
            using var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long length = input.Length;
            Reads[index] = Reads[index] with { Started = true, ExpectedBytes = length };
            using var buffer = new MemoryStream();
            if (transport == null) input.CopyTo(buffer);
            else transport(input, buffer);
            var bytes = buffer.ToArray();
            var revision = Revision(bytes);
            var id = System.Text.Encoding.UTF8.GetString(bytes).Split('\n')[0];
            file.Refresh();
            var item = Reads[index] = Reads[index] with
            { ActualId = id, Revision = revision, BytesRead = bytes.Length };
            if (length == 0 || bytes.Length != length) return Gate.FULL_FILE_REQUIRED;
            if (id != source.Id) return Gate.REVIEW_REQUIRED;
            if (file.LastWriteTimeUtc != modified || file.Length != length ||
                revision != source.Revision || !Current(item)) return Gate.STALE_EVIDENCE;
            proof = Reads[index] = item with { Complete = true };
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return Gate.SOURCE_LOAD_BLOCKED; }
    }

    public static bool Current(Evidence item)
    {
        try
        {
            return new FileInfo(item.Path).LinkTarget == null &&
                Revision(File.ReadAllBytes(item.Path)) == item.Revision;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return false; }
    }
}

static class FthProjectModule
{
    // Router 6.0 control_selection: fixture candidates pre-filtered for eligible status.
    public static Source? Highest(string family, IEnumerable<Source> candidates)
    {
        var versions = new List<(Version Number, Source File)>();
        foreach (var source in candidates.Where(c => c.Id.StartsWith(family + "_v", StringComparison.Ordinal)))
        {
            if (!Version.TryParse(source.Id[(family.Length + 2)..], out var v) || v.Revision >= 0)
                return null;
            versions.Add((new Version(v.Major, v.Minor, Math.Max(v.Build, 0)), source));
        }
        var winners = versions.GroupBy(x => x.Number).OrderByDescending(g => g.Key).FirstOrDefault();
        return winners?.Count() == 1 ? winners.Single().File : null;
    }

    // Router 6.0 controls: fixture uses BELIEF_CULTURE -> ACTOR_RECEPTION -> MCA.
    public const string Actor = "ACTOR_RECEPTION";
    public const string Institution = "institutional_interface_material";
    public const string Conflict = "operational_conflict_material";
    public const string Economy = "economic_mechanism_material";
    public static IEnumerable<(string? Condition, string Target)> Dependencies(string control) =>
        control switch
        {
            "BELIEF_CULTURE" => [("actor_reception_material", Actor), (Institution, "WIL"), (Economy, "ECONOMY"), (Conflict, "TW")],
            Actor => [(null, "MCA"), (Institution, "WIL"), (Conflict, "TW"), (Economy, "ECONOMY")],
            "WIL" => [(Economy, "ECONOMY")],
            _ => []
        };
}

sealed class FakeSemanticJudgmentProvider(Dictionary<string, object> answers)
{
    public List<string> Requests { get; } = [];
    public IReadOnlyDictionary<string, object> Ask(string key)
    {
        Requests.Add(key);
        return answers.AsReadOnly();
    }
}

// One executor per independent scope.
sealed class RuntimeExecutor(TaskState task, string scope, string owner, Route route,
    Source index, Source issues, IReadOnlyDictionary<string, Source> controls,
    SourceReader reader, FakeSemanticJudgmentProvider provider)
{
    readonly List<Evidence> proofs = [];
    readonly Dictionary<string, Judgment> decisions = [];
    readonly HashSet<string> required = [];
    readonly List<Gate> transitions = [Gate.NeedSource];
    public IReadOnlyList<Gate> Transitions => transitions.AsReadOnly();
    public Gate State => transitions[^1];
    public string? Missing { get; private set; }
    public IReadOnlyDictionary<string, Judgment> Decisions => decisions.AsReadOnly();
    Gate Enter(Gate next) { transitions.Add(next); return next; }

    public string? Seed { get; private set; }
    public string? PartialGap { get; private set; }
    public IEnumerable<string> Dependencies => required.Where(x => x != route.Family);
    public string? Direct => required.Contains(route.Family) ? route.Family : null;
    bool Authorized => task.AuthorizedScopes.Contains(scope) &&
        (task.Operation, task.Transformation) is ("simulation", null) or ("extract", "seed") or ("compare", "seed");

    // Pipeline 1.1 §§1,5: keep completed seed while entering current comparison.
    public Gate Compare()
    {
        if (State != Gate.Released || task.Operation != "compare" || Seed == null || routed)
            return Gate.UNAUTHORIZED;
        Enter(Gate.NeedSource);
        return Prepare();
    }
    bool routed;

    // Router 6.0 policies.module_gate, dependencies, access. Catalog pins exact flat paths.
    Gate? Modules(string id, HashSet<string> visiting, HashSet<string> done)
    {
        if (done.Contains(id)) return null;
        if (!visiting.Add(id) || !route.Modules.TryGetValue(id, out var m) ||
            !m.Admitted || m.File.Id != id || m.File.Generation != index.Generation ||
            id.StartsWith("90") || id.StartsWith("93") || id.Contains("Source_Archive", StringComparison.OrdinalIgnoreCase))
            return Gate.SOURCE_LOAD_BLOCKED;
        if (m.HeaderId != id || m.Role != "CURRENT_SOURCE" || string.IsNullOrWhiteSpace(m.Domain))
            return Gate.REVIEW_REQUIRED;
        if (Load(m.File) is Gate failure) return failure;
        foreach (var dep in m.Requires ?? [])
            if (Modules(dep, visiting, done) != null) return Gate.SOURCE_LOAD_BLOCKED;
        visiting.Remove(id);
        done.Add(id);
        return null;
    }
    Gate? Load(Source source)
    {
        var error = reader.Read(task.Root, source, out var evidence);
        if (error == null) proofs.Add(evidence!);
        return error;
    }

    Gate? Resolve(string key)
    {
        if (decisions.ContainsKey(key)) return null;
        var reply = provider.Ask(key);
        Judgment? answer = reply.GetValueOrDefault(key) is Judgment value && Enum.IsDefined(value) ? value : null;
        if (answer == null) { Missing = key; return Gate.NeedJudgment; }
        decisions.Add(key, answer.Value);
        return answer == Judgment.UNRESOLVED ? Gate.UNRESOLVED_JUDGMENT : null;
    }

    public Gate Prepare()
    {
        if (State is not (Gate.NeedSource or Gate.NeedJudgment)) return State;
        PartialGap = null;
        proofs.Clear();
        decisions.Clear();
        required.Clear();
        Missing = null;
        if (!Authorized) return Enter(Gate.UNAUTHORIZED);
        Enter(Gate.NeedSource);
        // CI 3.5 Source gate and Pipeline 1.1 §5
        if (task.Transformation == "seed")
        {
            if (route.Pipeline is not { Id: "Pipeline_v1.1" } pipeline) return Enter(Gate.SOURCE_LOAD_BLOCKED);
            if (Load(pipeline) is Gate fail) return Enter(fail);
            if (Seed == null) return Enter(Check() ?? Gate.ReadyForGeneration);
        }
        routed = true;
        Enter(Gate.RouterEntry);
        if ((Load(index) ?? Load(issues)) is Gate bootstrap) return Enter(bootstrap);
        if (index.Generation != issues.Generation)
            return Enter(Gate.SOURCE_LOAD_BLOCKED);
        // Router 6.0 loading: even a supplied range lacks verified closure.
        if (route.NodeRange.HasValue) Enter(Gate.FULL_FILE_REQUIRED);
        if (Modules(owner, [], []) is Gate error) return Enter(error);

        // Router 6.0 bootstrap.record_read_when and policies.coverage
        if (route.Reconcile)
        {
            if (Resolve("material") is Gate missing) return Enter(missing);
            if (decisions["material"] == Judgment.TRUE)
            {
                if (route.Record is not { Id: "91" } record || record.Generation != index.Generation)
                    return Enter(Gate.SOURCE_LOAD_BLOCKED);
                if (Load(record) is Gate problem) return Enter(problem);
                if (Resolve("priorityEstablished") is Gate need) return Enter(need);
                if (decisions["priorityEstablished"] != Judgment.TRUE) return Enter(Gate.UNRESOLVED_JUDGMENT);
            }
        }
        if (route.Secondary is Source candidate && (candidate.Generation != index.Generation ||
            candidate.Id.StartsWith("90") || candidate.Id.StartsWith("93") || candidate.Id.Contains("Source_Archive", StringComparison.OrdinalIgnoreCase)))
            return Enter(Gate.SOURCE_LOAD_BLOCKED);
        if (route.Secondary is Source secondary && Load(secondary) is Gate gap)
        {
            if (gap != Gate.SOURCE_LOAD_BLOCKED) return Enter(gap);
            if (Resolve("canChangeConclusion") is Gate need) return Enter(need);
            if (decisions["canChangeConclusion"] != Judgment.FALSE) return Enter(gap);
            PartialGap = secondary.Id;
            Enter(Gate.SOURCE_LOAD_PARTIAL);
        }

        Enter(Gate.NeedJudgment);
        if (route.Family is not (FthProjectModule.Actor or "BELIEF_CULTURE"))
            return Enter(Gate.REVIEW_REQUIRED);
        if (Resolve(route.Family) is Gate pending) return Enter(pending);
        Gate? Expand(string control)
        {
            if (!required.Add(control)) return null;
            foreach (var (key, target) in FthProjectModule.Dependencies(control))
            {
                if (key != null && Resolve(key) is Gate missing) return missing;
                if ((key == null || decisions[key] == Judgment.TRUE) && Expand(target) is Gate failure)
                    return failure;
            }
            return null;
        }
        if (decisions[route.Family] == Judgment.TRUE && Expand(route.Family) is Gate dependency)
            return Enter(dependency);
        Enter(Gate.NeedSource);
        foreach (var name in required)
        {
            var source = FthProjectModule.Highest(name, controls.Values.Concat(route.Candidates));
            if (source == null) return Enter(Gate.SOURCE_LOAD_BLOCKED);
            if (Load(source) is Gate failure) return Enter(failure);
        }
        return Enter(Check() ?? Gate.ReadyForGeneration);
    }

    // Router 6.0 policies.coverage: both before invocation and before release.
    Gate? Check()
    {
        if (!Authorized) return Gate.UNAUTHORIZED;
        if (proofs.Count == 0 || proofs.Any(p => !p.Complete))
            return Gate.FULL_FILE_REQUIRED;
        return proofs.All(SourceReader.Current) ? null : Gate.STALE_EVIDENCE;
    }

    public Gate Execute(Func<string> generate, Action<string> release)
    {
        if (State != Gate.ReadyForGeneration) return State;
        if (Check() is Gate failure) return Enter(failure);
        Enter(Gate.Generating);
        var result = generate();
        Enter(Gate.PreResponse);
        if (Check() is Gate stale) return Enter(stale);
        // CI 3.5 Turn and canon: generated text has no authority.
        if (!routed) Seed = result;
        else if (PartialGap != null) result = $"PARTIAL [{PartialGap}] {result}";
        release(result);
        return Enter(Gate.Released);
    }
}
