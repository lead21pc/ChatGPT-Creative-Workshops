using System.Net.Http;
using System.Net.Http.Headers;

sealed class OpenAiResponsesProvider : IFthProvider
{
    readonly Uri baseUri;
    readonly Func<string?> getKey;
    readonly HttpClient http;
    readonly bool ownsHttp;
    readonly HashSet<string> sessions = new(StringComparer.Ordinal);
    bool disposed;

    public string Id => "openai";
    public string DisplayName => "OpenAI";
    public ProviderCapabilities Capabilities { get; } = new(
        StructuredToolLoop: true,
        ToolIsolation: true,
        ActualModelIdentity: true,
        Cancellation: true,
        ContextContinuity: false,
        StructuredOutput: true,
        ModelDiscovery: true,
        ReasoningControl: true);

    public bool Alive => !disposed;

    public OpenAiResponsesProvider()
        : this(
            HttpProviderSupport.ResolveBaseUri("https://api.openai.com/v1", "OPENAI_BASE_URL"),
            () => ProviderCredentials.Read("openai", "OPENAI_API_KEY"))
    {
    }

    internal OpenAiResponsesProvider(Uri baseUri, Func<string?> getKey, HttpMessageHandler? handler = null, bool allowLoopback = true)
    {
        this.baseUri = HttpProviderSupport.ResolveBaseUri(baseUri.AbsoluteUri, null, allowLoopback);
        this.getKey = getKey;
        http = HttpProviderSupport.CreateClient(handler);
        ownsHttp = true;
    }

    public void Dispose()
    {
        if(disposed) return;
        disposed = true;
        sessions.Clear();
        if(ownsHttp) http.Dispose();
    }

    public async Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var key = HttpProviderSupport.RequireKey(getKey, DisplayName, "OPENAI_API_KEY");
        using var req = new HttpRequestMessage(HttpMethod.Get, HttpProviderSupport.Endpoint(baseUri, "models"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var (status, body, raw) = await HttpProviderSupport.SendJsonAsync(http, req, DisplayName, key, ct);
        var root = HttpProviderSupport.EnsureSuccess(status, body, raw, DisplayName, key);
        var data = root["data"] as JsonArray ?? throw new IOException("OpenAI không trả danh sách model.");

        var entries = new List<(string Id, long Created, ProviderModel Model)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach(var item in data) {
            if(item is not JsonObject obj) continue;
            var id = (string?)obj["id"];
            if(string.IsNullOrWhiteSpace(id) || !seen.Add(id)) continue;
            var (levels, fallback) = HttpProviderSupport.TryParseReasoningLevels(obj);
            long created = (long?)obj["created"] ?? 0;
            bool preferred = (bool?)obj["is_default"] == true || (bool?)obj["isDefault"] == true;
            entries.Add((id, created, new ProviderModel(id, levels, fallback, Preferred: preferred)));
        }

        var filtered = entries.Where(e => !HttpProviderSupport.IsNonTextOpenAiModel(e.Id)).ToList();
        var chosen = (filtered.Count > 0 ? filtered : entries)
            .OrderByDescending(e => e.Created)
            .ThenBy(e => e.Id, StringComparer.Ordinal)
            .Select(e => e.Model)
            .ToList();
        if(chosen.Count == 0) throw new IOException("OpenAI không trả về model khả dụng.");
        return chosen;
    }

    public Task<string> CreateSessionAsync(ProviderSessionRequest request, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ct.ThrowIfCancellationRequested();
        var id = Guid.NewGuid().ToString("N");
        sessions.Add(id);
        return Task.FromResult(id);
    }

    public Task CloseSessionAsync(string sessionId, CancellationToken ct = default)
    {
        sessions.Remove(sessionId);
        return Task.CompletedTask;
    }

    public async Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest request, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var key = HttpProviderSupport.RequireKey(getKey, DisplayName, "OPENAI_API_KEY");
        if(!request.Edit && (string.IsNullOrWhiteSpace(request.SessionId) || !sessions.Contains(request.SessionId)))
            throw new IOException("Phiên OpenAI chưa được khởi tạo.");

        var allowedTools = request.Tools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var input = new JsonArray();
        foreach(var msg in HttpProviderSupport.NormalizeHistory(request.History, request.Prompt))
            input.Add(new JsonObject { ["role"] = msg.Role, ["content"] = msg.Text });

        for(int round = 0; round < HttpProviderSupport.MaxToolRounds; round++) {
            ct.ThrowIfCancellationRequested();
            var body = new JsonObject {
                ["model"] = request.Model,
                ["instructions"] = request.Instructions,
                ["input"] = input.DeepClone(),
                ["store"] = false,
                ["stream"] = false
            };
            if(request.MaxOutputTokens is int maxOut and > 0)
                body["max_output_tokens"] = maxOut;
            if(!string.IsNullOrEmpty(request.Reasoning)) {
                body["reasoning"] = new JsonObject { ["effort"] = request.Reasoning };
                body["include"] = new JsonArray("reasoning.encrypted_content");
            }
            if(request.Edit || request.OutputSchema!=null) {
                body["tools"] = new JsonArray();
                body["tool_choice"] = "none";
                if(request.OutputSchema != null) {
                    body["text"] = new JsonObject {
                        ["format"] = new JsonObject {
                            ["type"] = "json_schema",
                            ["name"] = "fth_edit",
                            ["strict"] = true,
                            ["schema"] = request.OutputSchema.DeepClone()
                        }
                    };
                }
            } else {
                var tools = new JsonArray();
                foreach(var t in request.Tools) {
                    tools.Add(new JsonObject {
                        ["type"] = "function",
                        ["name"] = t.Name,
                        ["description"] = t.Description,
                        ["parameters"] = t.InputSchema.DeepClone(),
                        ["strict"] = false
                    });
                }
                body["tools"] = tools;
                body["tool_choice"] = "auto";
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, HttpProviderSupport.Endpoint(baseUri, "responses"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            var (status, resBody, raw) = await HttpProviderSupport.SendJsonAsync(http, req, DisplayName, key, ct);
            var json = HttpProviderSupport.EnsureSuccess(status, resBody, raw, DisplayName, key);

            var actualModel = (string?)json["model"] ?? "";
            HttpProviderSupport.RequireActualModel(actualModel, request.Model);

            var turnStatus = (string?)json["status"] ?? "";
            if(turnStatus != "completed")
                throw new IOException($"OpenAI dừng với trạng thái '{turnStatus}'.");

            var output = json["output"] as JsonArray ?? new JsonArray();
            var replayItems = new List<JsonNode>();
            var functionCalls = new List<(string CallId, string Name, string Args)>();
            var text = new StringBuilder();

            foreach(var node in output) {
                if(node is not JsonObject item) continue;
                var type = (string?)item["type"] ?? "";
                if((type.EndsWith("_call", StringComparison.Ordinal) && type != "function_call") ||
                   type is "mcp_list_tools" or "mcp_approval_request") {
                    throw new IOException(Ui.Text("Phiên broker phát sinh công cụ native; đã dừng kết nối."));
                }
                if(type == "reasoning") {
                    if(!string.IsNullOrWhiteSpace((string?)item["encrypted_content"]))
                        replayItems.Add(item.DeepClone());
                } else if(type == "message") {
                    if(item["content"] is JsonArray parts) {
                        foreach(var part in parts) {
                            if(part is JsonObject p && (string?)p["type"] == "output_text" && (string?)p["text"] is string s)
                                text.Append(s);
                        }
                    }
                    var clone = item.DeepClone().AsObject();
                    clone.Remove("id");
                    replayItems.Add(clone);
                } else if(type == "function_call") {
                    var callId = (string?)item["call_id"] ?? (string?)item["id"] ?? "";
                    var name = (string?)item["name"] ?? "";
                    var args = (string?)item["arguments"] ?? "{}";
                    functionCalls.Add((callId, name, args));
                    replayItems.Add(new JsonObject {
                        ["type"] = "function_call",
                        ["call_id"] = callId,
                        ["name"] = name,
                        ["arguments"] = args
                    });
                }
            }

            if(functionCalls.Count == 0) {
                var answer = text.Length > 0 ? text.ToString() : ((string?)json["output_text"] ?? "");
                return new ProviderTurnResult(answer, actualModel);
            }

            if(request.Edit || request.OnToolCall == null)
                throw new IOException(Ui.Text("Phiên broker phát sinh công cụ native; đã dừng kết nối."));

            foreach(var item in replayItems) input.Add(item);

            foreach(var (callId, name, argsStr) in functionCalls) {
                string toolOutput;
                if(!allowedTools.Contains(name) || !name.StartsWith("fth_", StringComparison.Ordinal)) {
                    toolOutput = "Công cụ không được phép.";
                } else {
                    var (valid, parsedArgs) = HttpProviderSupport.ParseArguments(argsStr);
                    if(!valid) {
                        toolOutput = "Tham số công cụ không phải JSON hợp lệ.";
                    } else {
                        var result = await request.OnToolCall(new ToolCall(callId, name, parsedArgs), ct);
                        toolOutput = result.Content;
                    }
                }
                input.Add(new JsonObject {
                    ["type"] = "function_call_output",
                    ["call_id"] = callId,
                    ["output"] = toolOutput
                });
            }
        }

        throw new IOException("Vượt quá số vòng gọi công cụ tối đa.");
    }
}
