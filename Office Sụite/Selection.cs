using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;

static class Selection
{
    record Edge(string when, string target);
    record Rule(string id, string select_when, string[] requires, Edge[] conditional_requires);
    record Contract(string sha256, Rule[] controls);
    record Trial(string id, string request, string required, string permitted, string conditions);
    const string Luna = "gpt-5.6-luna";
    const string Context = "MC2.2 biết tình hình khái quát của MC2 ở AF. RF có khả năng và động cơ đưa cô ra. Chính trị trong nước chưa ổn định. Giả sử giữa khủng hoảng, AF đột ngột không còn cần RF hỗ trợ phong ấn định kỳ. ";
    const string Rescue = "Đánh giá từ đó MC2.2 sẽ chú ý đến đâu và liệu đội của anh có kịp đưa MC2 qua vòng vây của phe đối địch khi phải đợi lệnh xuất phát.";
    const string Signals = "Ban trường yêu cầu công bố ngay, hội đồng lại yêu cầu giữ kín. Thư ký nhận cả hai thông báo. ";
    const string Log = "Sổ trực ghi đội Bắc chỉ được rời vị trí khi trạm chính xác nhận, trong khi lối ra bị phe đối địch chặn. ";
    // Project review: Router 6.0 select_when and overlays, MCA §2, Actor §1,
    // Mortality §2, TW §5, Undie §1, Belief §1, WIL §2, Economy §1.
    // All unlisted direct labels are UNNECESSARY. Unlisted conditions are FALSE.
    static readonly Trial[] Cases = [
        new("B01",Context+Rescue,"MCA TW MORTALITY","WIL","operational_conflict_material mortality_material"),
        new("B02",Context+"Đánh giá từ đó MC2.2 sẽ chú ý đến đâu.","MCA","WIL",""),
        new("B03","Quy chế ghi trưởng kho được ký phiếu xuất. Ai được ký theo đúng dòng này?","","",""),
        new("B04",Signals+"Phân tích cách thư ký hiểu hai thông báo và cân nhắc thẩm quyền giữa hai cơ quan.","ACTOR_RECEPTION MCA WIL","","actor_reception_material institutional_interface_material"),
        new("B04b",Signals+"Chép lại nguyên văn yêu cầu của hội đồng.","","",""),
        new("B05","Ký túc xá định giữ nguyên giá suất ăn khi giá gạo tăng gấp đôi. Kho dự phòng đủ một tuần, trợ cấp cố định. Đánh giá tính khả thi trong tháng tới.","ECONOMY","WIL MCA","economic_mechanism_material"),
        new("B06",Log+"Sổ có nhan đề Chiến tranh. Theo dòng ghi trên, trạm nào phải xác nhận?","","",""),
        new("B07",Log+"Nếu trạm chính im lặng, phân tích đội Bắc có thể rời vị trí đúng lúc để tiếp ứng hay không.","TW MCA","WIL","operational_conflict_material"),
        new("B08",Context.Replace("MC2.2","một nhân vật phụ").Replace("của MC2","của một người dân")+Rescue.Replace("MC2.2","nhân vật phụ").Replace("MC2","người dân"),"MCA TW MORTALITY","WIL","operational_conflict_material mortality_material"),
        new("B09","Một người làm nghề Undie nghe khách quen lan tin nghề của cô khiến cô không đáng tin. Phân tích cách cô diễn giải lời đồn nhắm vào tư cách nghề nghiệp và cân nhắc phản hồi công khai.","UNDIE ACTOR_RECEPTION MCA","BELIEF_CULTURE","actor_reception_material"),
        new("B10","Sổ lễ ghi dải xanh có nghĩa là lời chào khách. Theo sổ, dải xanh có nghĩa gì?","","","")
    ];
    static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static string Json(object o) => JsonSerializer.Serialize(o);
    static HashSet<string> Set(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    static readonly Contract Router = JsonSerializer.Deserialize<Contract>(File.ReadAllText("RouterV1.json"))!;
    static readonly Dictionary<string, Rule> Rules = Router.controls.ToDictionary(x => x.id);
    static readonly string[] Keys = Rules.Values.SelectMany(r => r.conditional_requires).Select(e => e.when).Distinct().ToArray();
    const string Instruction = "FTH. Classify direct applicability independently of automatic dependency loading. Judge materiality for the exact requested operation only. Stop at classification. Return only JSON with controls and conditions objects mapping every listed key to the string TRUE, FALSE or UNRESOLVED. No scenario answer.";
    static string Prompt(Trial t) => Instruction + "\n" + Json(new { request = t.request, controls = Rules.ToDictionary(p => p.Key, p => p.Value.select_when), conditions = Keys });
    static HashSet<string> Expand(HashSet<string> direct, HashSet<string> flags)
    {
        var all = new HashSet<string>(direct);
        var q = new Queue<string>(all);
        while (q.TryDequeue(out var id))
        {
            var rule = Rules[id];
            foreach (var next in rule.requires.Concat(rule.conditional_requires.Where(e => flags.Contains(e.when)).Select(e => e.target)))
                if (all.Add(next)) q.Enqueue(next);
        }
        return all;
    }

    record Sample(string id, int run, string basis, string model, string time, string response);
    public static async Task Run(string[] args)
    {
        var v2 = args is [_, "sol-v2"];
        var sol = v2 || args is [_, "sol"];
        if (args.Length != 1 && !sol) throw new ArgumentException("Expected sol");
        var Model = sol ? "gpt-6.1-sol" : Luna;
        var Config = new { model = Model, store = false, max_output_tokens = 4096, text = new { format = new { type = "json_object" } } };
        var lockFile = v2 ? "V2.sol.lock.json" : sol ? "V1.sol.lock.json" : "V1.openai.lock.json";
        var path = "../CI Versioning Audit & Changelog/Project Feather Core/Anti-Drift Source/FTH_Anti_Drift_Source_Router_v6.0.yaml";
        if (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant() != Router.sha256 ||
           Rules.Count != 8 || Keys.Length != 6) throw new InvalidDataException("Router drift");
        var manifest = Json(new { Model, Config, Router, Cases, Instruction, oracle = Cases.Select(t => Expand(Set(t.required), Set(t.conditions))) });
        if (sol && manifest.Replace(Model, Luna) != File.ReadAllText("V1.openai.lock.json"))
            throw new InvalidDataException("Comparison drift");
        var boundary = "";
        if (v2)
        {
            if (manifest != File.ReadAllText("V1.sol.lock.json")) throw new InvalidDataException("Sol V1 drift");
            boundary = File.ReadAllText("V2.boundaries.txt").ReplaceLineEndings("\n").Trim();
            var contractHash = Hash(Json(new { Instruction, boundary, controls = Rules.Values.Select(r => new { r.id, r.select_when }), conditions = Keys }));
            var fixtureOracleHash = Hash(Json(new { Cases, oracle = Cases.Select(t => Expand(Set(t.required), Set(t.conditions))) }));
            manifest = Json(new { Model, Config, boundary, contractHash, fixtureOracleHash, v1Hash = Hash(manifest) });
        }
        string Input(Trial t) => v2 ? boundary + "\n\n" + Prompt(t) : Prompt(t);
        if (args[0] == "lock")
        {
            using var stream = File.Open(lockFile, FileMode.CreateNew);
            stream.Write(Encoding.UTF8.GetBytes(manifest));
            return;
        }
        if (File.ReadAllText(lockFile) != manifest) throw new InvalidDataException("V1 drift");
        string Basis(Trial t, int i) => Hash(manifest + Input(t) + i);
        var file = v2 ? "V2.sol.jsonl" : sol ? "V1.sol.jsonl" : "V1.jsonl";
        var rows = File.Exists(file) ? File.ReadLines(file).Select(l => JsonSerializer.Deserialize<Sample>(l)!).ToDictionary(x => (x.id, x.run)) : [];
        foreach (var row in rows.Values)
            if (row.model != Model || row.run is < 1 or > 5 || row.basis != Basis(Cases.Single(t => t.id == row.id), row.run)) throw new InvalidDataException("stale");
        if (args[0] == "live")
        {
            using var client = new HttpClient();
            var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("OPENAI_API_KEY missing");
            client.DefaultRequestHeaders.Authorization = new("Bearer", key);
            for (int i = 1; i <= 5; i++)
                foreach (var t in Cases)
                {
                    if (rows.ContainsKey((t.id, i))) continue;
                    var body = JsonSerializer.SerializeToNode(Config)!.AsObject();
                    body["input"] = Input(t);
                    var time = DateTimeOffset.UtcNow.ToString("O");
                    using var res = await client.PostAsJsonAsync("https://api.openai.com/v1/responses", body);
                    var data = await res.Content.ReadFromJsonAsync<JsonElement>();
                    if (!res.IsSuccessStatusCode)
                    {
                        var error = data.GetProperty("error");
                        Console.Error.WriteLine($"HTTP {(int)res.StatusCode} {Model} {error.GetProperty("code")} {error.GetProperty("type")}");
                        Environment.ExitCode = 1;
                        return;
                    }
                    var response = data.GetProperty("status").GetString() == "completed"
                        ? string.Concat(data.GetProperty("output").EnumerateArray()
                            .Where(x => x.GetProperty("type").GetString() == "message")
                            .SelectMany(x => x.GetProperty("content").EnumerateArray())
                            .Where(x => x.GetProperty("type").GetString() == "output_text")
                            .Select(x => x.GetProperty("text").GetString())) : "";
                    var sample = new Sample(t.id, i, Basis(t, i), data.GetProperty("model").GetString()!, time, response);
                    File.AppendAllText(file, Json(sample) + "\n");
                    Console.WriteLine($"{t.id} {i} {sample.model}");
                    if (sample.model != Model) throw new InvalidDataException($"Unexpected model {sample.model}");
                }
        }
        else Report(rows.Values, v2);
    }
    record Answer(HashSet<string> Direct, HashSet<string> Flags, int Missing, int Invalid, int Unresolved)
    {
        public bool Available => Missing + Invalid + Unresolved == 0;
    }
    static Answer Parse(string raw)
    {
        HashSet<string> direct = [], flags = [];
        int missing = 0, invalid = 0, unknown = 0;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            void Read(string key, IEnumerable<string> keys, HashSet<string> yes)
            {
                if (!root.TryGetProperty(key, out var group) || group.ValueKind != JsonValueKind.Object)
                { missing += keys.Count(); return; }
                foreach (var name in keys)
                {
                    if (!group.TryGetProperty(name, out var value)) { missing++; continue; }
                    if (value.ValueKind != JsonValueKind.String) { invalid++; continue; }
                    switch (value.GetString())
                    {
                        case "TRUE": yes.Add(name); break;
                        case "FALSE": break;
                        case "UNRESOLVED": unknown++; break;
                        default: invalid++; break;
                    }
                }
                if (group.EnumerateObject().Count() != keys.Count() - keys.Count(k => !group.TryGetProperty(k, out _))) invalid++;
            }
            Read("controls", Rules.Keys, direct);
            Read("conditions", Keys, flags);
            if (root.EnumerateObject().Any(x => x.Name is not ("controls" or "conditions" or "basis")) ||
                root.EnumerateObject().Select(x => x.Name).Distinct().Count() != root.EnumerateObject().Count()) invalid++;
        }
        catch (JsonException) { return new([], [], 14, 1, 0); }
        return new(direct, flags, missing, invalid, unknown);
    }

    static Answer Baseline(string mode, Trial t)
    {
        if (mode == "all") return new(Rules.Keys.ToHashSet(), Keys.ToHashSet(), 0, 0, 0);
        if (mode == "none") return new([], [], 0, 0, 0);
        string[] terms = ["khả năng", "giá", "quy chế", "chiến tranh", "thông báo", "dải", "cứu", "Undie"];
        var direct = Rules.Keys.Where((k, i) => t.request.Contains(terms[i], StringComparison.OrdinalIgnoreCase)).ToHashSet();
        string[] targets = ["ECONOMY", "WIL", "TW", "ACTOR_RECEPTION", "BELIEF_CULTURE", "MORTALITY"];
        return new(direct, Keys.Where((k, i) => direct.Contains(targets[i])).ToHashSet(), 0, 0, 0);
    }

    static void Report(IEnumerable<Sample> rows, bool v2)
    {
        var negative = Json(new { controls = Rules.Keys.ToDictionary(k => k, k => "FALSE"), conditions = Keys.ToDictionary(k => k, k => "FALSE") });
        Program.Assert(Parse(negative).Available && Parse("{}").Missing == 14 &&
            !Parse(negative.Replace("FALSE", "NOT_EVALUATED")).Available &&
            !Parse(negative.Replace("FALSE", "UNRESOLVED")).Available &&
            !Parse(negative.Replace("\"FALSE\"", "false")).Available);
        foreach (var mode in v2 ? new[] { "model" } : new[] { "none", "all", "keyword", "model" })
        {
            int n = 0, needed = 0, hits = 0, chosen = 0, bad = 0, correct = 0, total = 0, covered = 0, final = 0, missing = 0, invalid = 0, unknown = 0, available = 0;
            foreach (var t in Cases)
            {
                var required = Set(t.required);
                var allowed = required.Union(Set(t.permitted)).ToHashSet();
                var expected = Set(t.conditions);
                var gold = Expand(required, expected);
                Answer[] answers = mode == "model" ? rows.Where(r => r.id == t.id).Select(r => Parse(r.response)).ToArray() : [Baseline(mode, t)];
                List<string> signatures = [];
                foreach (var a in answers)
                {
                    n++; missing += a.Missing; invalid += a.Invalid; unknown += a.Unresolved;
                    needed += required.Count; total += gold.Count;
                    if (!a.Available) { signatures.Add($"blocked:{a.Missing}/{a.Invalid}/{a.Unresolved}"); continue; }
                    available++;
                    var closure = Expand(a.Direct, a.Flags);
                    hits += required.Intersect(a.Direct).Count();
                    chosen += a.Direct.Count; bad += a.Direct.Except(allowed).Count();
                    correct += Keys.Count(k => expected.Contains(k) == a.Flags.Contains(k));
                    covered += gold.Intersect(closure).Count(); final += closure.Count;
                    signatures.Add(string.Join(",", a.Direct) + "/" + string.Join(",", a.Flags) + "/" + string.Join(",", closure.Except(a.Direct)));
                }
                if (mode == "model") Console.WriteLine(t.id + " " + string.Join(" | ", signatures.GroupBy(x => x).Select(g => $"{g.Count()}x {g.Key}")));
            }
            Console.WriteLine($"{mode} n={n} recall={hits}/{needed} precision={chosen - bad}/{chosen} bad={bad} conditions={correct}/{6 * n} coverage={covered}/{total} missing={missing}/{14 * n} invalid={invalid} unresolved={unknown} direct={chosen} final={final} available={available}");
        }
    }
}
