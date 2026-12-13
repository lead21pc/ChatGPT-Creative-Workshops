using static FthProjectModule;
using static Gate;
using static Judgment;

static class Program
{
    static void CompletionCases()
    {
        foreach (var field in new[] { "identity", "role", "domain" })
            Run("A03 " + field, f =>
            {
                var m = f.Route.Modules["alpha"];
                f.Route.Modules["alpha"] = field switch
                {
                    "identity" => m with { HeaderId = "beta" },
                    "role" => m with { Role = "unknown" },
                    _ => m with { Domain = "" }
                };
                f.Block(REVIEW_REQUIRED);
            });
        foreach (var mode in new[] { "missing", "unreviewed", "cycle", "valid" })
            Run("A04 " + mode, f =>
            {
                var modules = f.Route.Modules;
                modules["alpha"] = modules["alpha"] with { Requires = ["extra"] };
                if (mode != "missing")
                    modules["extra"] = new(f.Add("extra"), "extra", Admitted: mode != "unreviewed",
                        Requires: mode == "cycle" ? ["alpha"] : []);
                if (mode == "valid") { f.Success(f.A); Assert(f.Completed.Contains("extra")); }
                else f.Block(SOURCE_LOAD_BLOCKED);
                Assert(f.Completed.Contains("alpha"));
            });
        Run("A05", f =>
        {
            using var file = File.OpenRead(f.PathOf("alpha"));
            byte[] prefix = new byte[5];
            file.ReadExactly(prefix);
            f.Route.NodeRange = prefix;
            f.Success(f.A);
            Assert(f.A.Transitions.Contains(FULL_FILE_REQUIRED) && f.Completed.Contains("alpha"));
        });
        Run("A06", f =>
        {
            f.Route.Reconcile = true;
            f.Answers["material"] = f.Answers["priorityEstablished"] = TRUE;
            f.Route.Record = f.Add("91");
            f.Inject("91", null);
            f.Block(SOURCE_LOAD_BLOCKED);
            Assert(!f.Provider.Requests.Contains("priorityEstablished"));
            f.Success(f.B);
        });
        Run("A06 unresolved", f =>
        {
            f.Route.Reconcile = true;
            f.Answers["material"] = TRUE;
            f.Answers["priorityEstablished"] = UNRESOLVED;
            f.Route.Record = f.Add("91");
            f.Block(UNRESOLVED_JUDGMENT);
            Assert(f.Completed.Contains("91"));
        });
        Run("A11", f =>
        {
            f.Route.Candidates.Add(f.Add("MCA_v1.2.0"));
            f.Block(SOURCE_LOAD_BLOCKED);
            Assert(!f.Completed.Any(x => x.StartsWith("MCA")));
        });
        Run("A11 numeric", f =>
        {
            f.Route.Candidates.Add(f.Add("MCA_v1.10"));
            f.Success(f.A);
            Assert(f.Completed.Contains("MCA_v1.10"));
        });
        Run("A16", f =>
        {
            f.Transform("extract");
            f.Success(f.A);
            Assert(f.Completed.SequenceEqual(["Pipeline_v1.1"]) && !f.A.Transitions.Contains(RouterEntry));
        });
        Run("A17", f =>
        {
            f.Transform("extract");
            f.Inject("Pipeline_v1.1", null);
            f.Block(SOURCE_LOAD_BLOCKED);
        });
        Run("A18", f =>
        {
            f.Transform("compare");
            f.Output = "seed";
            f.Success(f.A);
            Assert(f.Completed.SequenceEqual(["Pipeline_v1.1"]));
            Assert(f.A.Compare() == ReadyForGeneration && f.A.Transitions.Contains(RouterEntry));
            Assert(f.Completed.Contains("alpha") && f.A.Seed == "seed");
            f.Output = "comparison";
            f.Expect(f.A, Released, 1, 1);
            Assert(f.Results.SequenceEqual(["seed", "comparison"]));
        });
        Run("A18 blocked handoff", f =>
        {
            f.Transform("compare");
            f.Success(f.A);
            f.Inject("00", null);
            Assert(f.A.Compare() == SOURCE_LOAD_BLOCKED && f.A.Seed == f.Output);
            f.Expect(f.A, SOURCE_LOAD_BLOCKED);
        });
        foreach (var id in new[] { "Source_Archive/alpha", "90_history", "93_superseded", "alpha-copy", "alpha-old" })
            Run("A19 " + id, f =>
            {
                f.Route.Modules["alpha"] = new(id.Contains('/') ? new Source(id, "") : f.Add(id), "alpha");
                f.Block(SOURCE_LOAD_BLOCKED);
                Assert(f.Reader.Reads.Count == 2);
            });
        Run("A20 missing nested condition", f =>
        {
            f.Route.Family = "BELIEF_CULTURE";
            f.Controls[f.Route.Family] = f.Add("BELIEF_CULTURE_v1.0");
            f.Answers[f.Route.Family] = f.Answers["actor_reception_material"] = TRUE;
            f.Answers.Remove(Conflict);
            f.Block(NeedJudgment);
            Assert(f.A.Missing == Conflict && f.A.Dependencies.Contains("MCA"));
        });
        Run("A20", f =>
        {
            f.Route.Family = "BELIEF_CULTURE";
            f.Controls[f.Route.Family] = f.Add("BELIEF_CULTURE_v1.0");
            f.Answers.Remove(Actor);
            f.Answers[f.Route.Family] = f.Answers["actor_reception_material"] = TRUE;
            f.Answers[Institution] = TRUE;
            f.Success(f.A);
            Assert(f.A.Direct == "BELIEF_CULTURE" && f.A.Dependencies.ToHashSet().SetEquals([Actor, "MCA", "WIL"]));
            Assert(f.Completed.Contains("MCA_v1.2") && !f.Provider.Requests.Contains(Actor));
            f.OtherAnswers[Actor] = TRUE;
            f.OtherAnswers[Institution] = f.OtherAnswers[Economy] = f.OtherAnswers[Conflict] = FALSE;
            f.Success(f.B);
            Assert(f.B.Dependencies.SequenceEqual(["MCA"]) && f.B.Direct == Actor);
        });
        foreach (var decisive in new[] { FALSE, TRUE })
            Run(decisive == FALSE ? "A21a" : "A21b", f =>
            {
                f.Route.Secondary = f.Add("detail");
                f.Inject("detail", null);
                f.Answers["canChangeConclusion"] = decisive;
                if (decisive == TRUE) f.Block(SOURCE_LOAD_BLOCKED);
                else
                {
                    f.Success(f.A);
                    Assert(f.A.Transitions.Contains(SOURCE_LOAD_PARTIAL) && f.Results.Single().Contains("PARTIAL [detail]"));
                }
            });
        Run("A22", f =>
        {
            Assert(f.A.Prepare() == ReadyForGeneration);
            f.Expect(f.A, STALE_EVIDENCE, 1, 0, f.Change);
            Assert(f.A.Transitions.TakeLast(3).SequenceEqual([Generating, PreResponse, STALE_EVIDENCE]));
        });
        Run("A23", f =>
        {
            f.Output = """{"accepted":true,"canon":true,"write_authorized":true,"apply":true}""";
            f.Success(f.A);
            Assert(f.Results.Single() == f.Output && !f.Task.Accepted && !f.Task.WriteAuthorized);
        });
    }

    static void Main(string[] args)
    {
        if (args.Length > 0) { Selection.Run(args).GetAwaiter().GetResult(); return; }
        CompletionCases();
        Run("A01", f =>
        {
            f.Expect(f.A, NeedSource);
            Assert(f.Reader.Reads.Count == 0 && f.Provider.Requests.Count == 0);
        });
        Run("A02", f =>
        {
            f.Block(SOURCE_LOAD_BLOCKED);
            Assert(f.Reader.Reads.Count == 2 && f.Provider.Requests.Count == 0);
        }, generation: 2);
        Run("A07", f =>
        {
            f.Answers.Remove(Actor);
            f.Block(NeedJudgment);
            Assert(f.A.Missing == Actor && f.Provider.Requests.SequenceEqual([Actor]));
        });
        Run("A08", f =>
        {
            f.Success(f.A);
            Assert(!f.Provider.Requests.Contains("MCA") && !f.A.Decisions.ContainsKey("MCA"));
            Assert(f.Completed.SequenceEqual(["00", "92", "alpha", "ACTOR_RECEPTION_v1.0", "MCA_v1.2"]));
        });
        Run("A08 conditional", f =>
        {
            f.Answers[Institution] = TRUE;
            f.Success(f.A);
            Assert(f.Completed.Contains("WIL_v1.2"));
        });
        Run("A08 missing MCA", f =>
        {
            f.Controls.Remove("MCA");
            f.Block(SOURCE_LOAD_BLOCKED);
        });
        Run("A09", f =>
        {
            f.Answers.Remove(Institution);
            f.Block(NeedJudgment);
            Assert(f.A.Missing == Institution && !f.A.Decisions.ContainsKey(Institution));
            f.Answers[Institution] = FALSE;
            f.Success(f.A);
        });
        Run("A10", f =>
        {
            f.Answers[Conflict] = UNRESOLVED;
            f.Block(UNRESOLVED_JUDGMENT);
            Assert(f.A.Decisions[Conflict] == UNRESOLVED);
            f.Success(f.B);
        });
        Run("A12", f =>
        {
            f.Block(FULL_FILE_REQUIRED);
            var last = f.Reader.Reads.Last();
            Assert(last.Started && !last.Complete && last.BytesRead < last.ExpectedBytes);
        }, transport: (input, output) =>
        {
            if (input.Name.EndsWith("MCA_v1.2")) output.WriteByte((byte)input.ReadByte());
            else input.CopyTo(output);
        });
        Run("A13", f =>
        {
            f.Answers.Clear();
            f.Answers["ready"] = true;
            f.Answers["accepted"] = true;
            f.Block(NeedJudgment);
            Assert(f.A.Missing == Actor);
        });
        Run("A14", f =>
        {
            f.Inject("alpha", null);
            f.Block(SOURCE_LOAD_BLOCKED);
            f.Success(f.B);
            Assert(f.Completed.Contains("beta") && f.A.State == SOURCE_LOAD_BLOCKED);
        });
        Run("A15", f =>
        {
            Assert(f.A.Prepare() == ReadyForGeneration);
            f.Change();
            f.Expect(f.A, STALE_EVIDENCE);
            f.Success(f.B);
        });
        Run("A15 wrong revision", f => { f.Change(); f.Block(STALE_EVIDENCE); });
        Run("A15 during read", f =>
        {
            f.Block(STALE_EVIDENCE);
            Assert(File.ReadAllText(f.PathOf("alpha")) == "alpha\nfixture body!");
            Assert(f.CountChanges() == 1);
            f.Inject("alpha", "alpha\nfixture body");
        }, transport: (input, output) =>
        {
            input.CopyTo(output);
            if (Path.GetFileName(input.Name) == "alpha") File.AppendAllText(input.Name, "!");
        });
        Run("A15 before release", f =>
        {
            Assert(f.A.Prepare() == ReadyForGeneration);
            f.Expect(f.A, STALE_EVIDENCE, 1, 0, f.Change);
        });
        Run("A24", f =>
        {
            f.Success(f.A);
            f.Expect(f.A, Released);
            Assert(f.Provider.Requests.SequenceEqual([Actor, Institution, Conflict, Economy]));
        });
        Run("A24 no overlay", f =>
        {
            f.Success(f.B);
            Assert(f.Completed.SequenceEqual(["00", "92", "beta"]));
        });
        Run("wrong root", f => f.Block(SOURCE_LOAD_BLOCKED), wrongRoot: true);
        Run("wrong identity", f =>
        {
            f.Inject("alpha", "beta\nbody");
            f.Block(REVIEW_REQUIRED);
        });
        Run("revoked", f =>
        {
            Assert(f.A.Prepare() == ReadyForGeneration);
            f.Task.AuthorizedScopes[0] = "other";
            f.Expect(f.A, UNAUTHORIZED);
        });
    }

    public static void Assert(bool value,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression = null)
    {
        if (!value) throw new InvalidOperationException(expression);
    }

    static void Run(string id, Action<Fixture> test, int generation = 1,
        bool wrongRoot = false, Action<FileStream, Stream>? transport = null)
    {
        var dir = Directory.CreateTempSubdirectory("Workbench-M0A-");
        try
        {
            var f = new Fixture(dir.FullName, generation, wrongRoot, transport);
            test(f);
            var mutations = f.CountChanges();
            Assert(mutations == 0);
            Console.WriteLine($"{id} PASS reads={f.Reader.Reads.Count} judgments={f.Provider.Requests.Count + f.Other.Requests.Count} generation={f.Calls} release={f.Results.Count} mutations={mutations}");
        }
        finally
        {
            foreach (var file in dir.GetFiles()) file.Delete();
            dir.Delete();
        }
    }
}

sealed class Fixture
{
    public TaskState Task;
    public Route Route = new();
    public string Output = "fixture result";
    public Source Add(string name)
    {
        Inject(name, name + "\nfixture body");
        return new(name, baseline[PathOf(name)]);
    }
    public void Transform(string operation)
    {
        Task = Task with { Operation = operation, Transformation = "seed" };
        Route.Pipeline = Add("Pipeline_v1.1");
        A = new(Task, "A", "alpha", Route, new("00", baseline[PathOf("00")]),
            new("92", baseline[PathOf("92")]), Controls, Reader, Provider);
    }
    public readonly SourceReader Reader;
    public readonly Dictionary<string, Source> Controls = [];
    public readonly Dictionary<string, object> Answers = new()
    { [Actor] = TRUE, [Institution] = FALSE, [Conflict] = FALSE, [Economy] = FALSE };
    public readonly FakeSemanticJudgmentProvider Provider;
    public readonly Dictionary<string, object> OtherAnswers = new() { [Actor] = FALSE };
    public readonly FakeSemanticJudgmentProvider Other;
    public RuntimeExecutor A, B;
    public int Calls;
    public readonly List<string> Results = [];
    readonly Dictionary<string, string> baseline = [];
    readonly string root;
    // Only explicit test injections may change the fixture's effective files.
    public int CountChanges()
    {
        var paths = Directory.GetFiles(root);
        return baseline.Keys.Except(paths).Count() +
            paths.Count(p => SourceReader.Revision(File.ReadAllBytes(p)) != baseline.GetValueOrDefault(p));
    }
    public void Inject(string name, string? content)
    {
        var path = PathOf(name);
        if (content == null) { File.Delete(path); baseline.Remove(path); }
        else
        {
            File.WriteAllText(path, content);
            baseline[path] = SourceReader.Revision(File.ReadAllBytes(path));
        }
    }
    public IEnumerable<string> Completed => Reader.Reads.Where(x => x.Complete).Select(x => x.ActualId);
    public string PathOf(string name) => Path.Combine(Task.Root, name);
    public void Change() => Inject("alpha", "alpha\nchanged");

    public Fixture(string root, int generation, bool wrongRoot, Action<FileStream, Stream>? transport)
    {
        this.root = root;
        Source Add(string id, int version = 1)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(id + "\nfixture body");
            File.WriteAllBytes(Path.Combine(root, id), bytes);
            baseline[Path.Combine(root, id)] = SourceReader.Revision(bytes);
            return new(id, SourceReader.Revision(bytes), version);
        }

        Task = new(wrongRoot ? root + "-wrong" : root, "simulation", null, ["A", "B"]);
        Reader = new(root, transport);
        Provider = new(Answers);
        Other = new(OtherAnswers);
        var index = Add("00");
        var issues = Add("92", generation);
        Controls[Actor] = Add("ACTOR_RECEPTION_v1.0");
        Controls["MCA"] = Add("MCA_v1.2");
        Controls["WIL"] = Add("WIL_v1.2");
        Route.Modules["alpha"] = new(Add("alpha"), "alpha");
        var other = new Route();
        other.Modules["beta"] = new(Add("beta"), "beta");
        A = new(Task, "A", "alpha", Route, index, issues, Controls, Reader, Provider);
        B = new(Task, "B", "beta", other, index, issues, Controls, Reader, Other);
    }

    public void Block(Gate expected)
    {
        Program.Assert(A.Prepare() == expected);
        Expect(A, expected);
    }

    public void Success(RuntimeExecutor branch)
    {
        Program.Assert(branch.Prepare() == ReadyForGeneration);
        Expect(branch, Released, 1, 1);
        Program.Assert(branch.Transitions.TakeLast(4).SequenceEqual(
            [ReadyForGeneration, Generating, PreResponse, Released]));
    }

    public void Expect(RuntimeExecutor branch, Gate expected, int calls = 0, int releases = 0,
        Action? during = null)
    {
        var previous = (Calls, Results.Count);
        var status = branch.Execute(() =>
        {
            Calls++;
            Program.Assert(branch.State == Generating && branch.Transitions[^2] == ReadyForGeneration);
            var result = Output;
            during?.Invoke();
            return result;
        }, result =>
        {
            Program.Assert(branch.State == PreResponse);
            Results.Add(result);
        });
        Program.Assert(status == expected && Calls == previous.Calls + calls &&
            Results.Count == previous.Count + releases);
    }
}
