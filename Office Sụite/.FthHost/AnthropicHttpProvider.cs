using System.Net.Http;

sealed class AnthropicHttpProvider : IFthProvider
{
    const string ApiVersion = "2023-06-01";
    static readonly string[] EffortOrder = ["low", "medium", "high", "xhigh", "max"];

    readonly Uri baseUri;
    readonly Func<string?> getKey;
    readonly HttpClient http;
    readonly bool ownsHttp;
    readonly HashSet<string> sessions = new(StringComparer.Ordinal);
    bool disposed;

    public string Id => "anthropic";
    public string DisplayName => "Anthropic";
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

    public AnthropicHttpProvider()
        : this(
            HttpProviderSupport.ResolveBaseUri("https://api.anthropic.com/v1", "ANTHROPIC_BASE_URL"),
            () => ProviderCredentials.Read("anthropic", "ANTHROPIC_API_KEY"))
    {
    }

    internal AnthropicHttpProvider(Uri baseUri, Func<string?> getKey, HttpMessageHandler? handler = null, bool allowLoopback = true)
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

    static ProviderModel ParseModel(JsonObject item, bool isFirst)
    {
        var id = (string?)item["id"] ?? "";
        var displayName = (string?)item["display_name"];
        int? maxTokens = (int?)item["max_tokens"];
        var caps = item["capabilities"] as JsonObject;

        var levels = new List<string>();
        var effort = caps?["effort"] as JsonObject;
        if((bool?)effort?["supported"] == true) {
            foreach(var level in EffortOrder) {
                if((bool?)effort[level]?["supported"] == true) levels.Add(level);
            }
        }
        var defaultLevel = levels.Contains("medium") ? "medium"
            : levels.Contains("high") ? "high"
            : levels.FirstOrDefault() ?? "";
        bool structured = (bool?)caps?["structured_outputs"]?["supported"] == true;
        return new ProviderModel(id, levels.ToArray(), defaultLevel, Preferred: isFirst,
            SupportsStructuredOutput: structured, MaxOutputTokens: maxTokens, DisplayName: displayName);
    }

    public async Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var key = HttpProviderSupport.RequireKey(getKey, DisplayName, "ANTHROPIC_API_KEY");
        var models = new List<ProviderModel>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? afterId = null;

        for(int page = 0; page < 20; page++) {
            var rel = afterId == null ? "models?limit=100" : $"models?limit=100&after_id={Uri.EscapeDataString(afterId)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, HttpProviderSupport.Endpoint(baseUri, rel));
            req.Headers.Add("x-api-key", key);
            req.Headers.Add("anthropic-version", ApiVersion);
            var (status, body, raw) = await HttpProviderSupport.SendJsonAsync(http, req, DisplayName, key, ct);
            var root = HttpProviderSupport.EnsureSuccess(status, body, raw, DisplayName, key);
            var data = root["data"] as JsonArray ?? throw new IOException("Anthropic không trả danh sách model.");
            foreach(var item in data) {
                if(item is not JsonObject obj) continue;
                var id = (string?)obj["id"];
                if(string.IsNullOrWhiteSpace(id) || !seen.Add(id)) continue;
                if(string.Equals((string?)obj["lifecycle"], "retired", StringComparison.OrdinalIgnoreCase)) continue;
                models.Add(ParseModel(obj, models.Count == 0));
            }
            if((bool?)root["has_more"] != true) break;
            var lastId = (string?)root["last_id"];
            if(string.IsNullOrWhiteSpace(lastId) || lastId == afterId) break;
            afterId = lastId;
        }

        if(models.Count == 0) throw new IOException("Anthropic không trả về model khả dụng.");
        return models;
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
        var key = HttpProviderSupport.RequireKey(getKey, DisplayName, "ANTHROPIC_API_KEY");
        if(!request.Edit && (string.IsNullOrWhiteSpace(request.SessionId) || !sessions.Contains(request.SessionId)))
            throw new IOException("Phiên Anthropic chưa được khởi tạo.");

        var allowedTools = request.Tools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var messages = new JsonArray();
        foreach(var msg in HttpProviderSupport.NormalizeHistory(request.History, request.Prompt))
            messages.Add(new JsonObject { ["role"] = msg.Role, ["content"] = msg.Text });

        int maxTokens = Math.Clamp(request.MaxOutputTokens ?? 8192, 1024, 16384);

        for(int round = 0; round < HttpProviderSupport.MaxToolRounds; round++) {
            ct.ThrowIfCancellationRequested();
            var body = new JsonObject {
                ["model"] = request.Model,
                ["max_tokens"] = maxTokens,
                ["system"] = request.Instructions,
                ["messages"] = messages.DeepClone()
            };

            var outputConfig = new JsonObject();
            if(!string.IsNullOrEmpty(request.Reasoning))
                outputConfig["effort"] = request.Reasoning;
            if(request.Edit && request.OutputSchema != null) {
                outputConfig["format"] = new JsonObject {
                    ["type"] = "json_schema",
                    ["schema"] = request.OutputSchema.DeepClone()
                };
            }
            if(outputConfig.Count > 0) body["output_config"] = outputConfig;

            if(!request.Edit) {
                var tools = new JsonArray();
                foreach(var t in request.Tools) {
                    tools.Add(new JsonObject {
                        ["name"] = t.Name,
                        ["description"] = t.Description,
                        ["input_schema"] = t.InputSchema.DeepClone()
                    });
                }
                body["tools"] = tools;
                body["tool_choice"] = new JsonObject { ["type"] = "auto" };
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, HttpProviderSupport.Endpoint(baseUri, "messages"));
            req.Headers.Add("x-api-key", key);
            req.Headers.Add("anthropic-version", ApiVersion);
            req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            var (status, resBody, raw) = await HttpProviderSupport.SendJsonAsync(http, req, DisplayName, key, ct);
            var json = HttpProviderSupport.EnsureSuccess(status, resBody, raw, DisplayName, key);

            var actualModel = (string?)json["model"] ?? "";
            HttpProviderSupport.RequireActualModel(actualModel, request.Model);

            var content = json["content"] as JsonArray ?? new JsonArray();
            var stopReason = (string?)json["stop_reason"] ?? "";
            var text = new StringBuilder();
            var toolUses = new List<(string Id, string Name, JsonNode? Input)>();

            foreach(var block in content) {
                if(block is not JsonObject b) continue;
                var type = (string?)b["type"] ?? "";
                if(type == "compaction") {
                    request.OnContextInvalidated?.Invoke();
                    throw new IOException("Ngữ cảnh đã mất liên tục; mở lượt mới.");
                }
                if(type is "server_tool_use" or "web_search_tool_result" or "code_execution_tool_result" or "mcp_tool_use" or "mcp_tool_result")
                    throw new IOException(Ui.Text("Phiên broker phát sinh công cụ native; đã dừng kết nối."));
                if(type == "text" && (string?)b["text"] is string s) text.Append(s);
                else if(type == "tool_use") toolUses.Add(((string?)b["id"] ?? "", (string?)b["name"] ?? "", b["input"]));
            }

            if(toolUses.Count > 0) {
                if(request.Edit || request.OnToolCall == null)
                    throw new IOException(Ui.Text("Phiên broker phát sinh công cụ native; đã dừng kết nối."));

                messages.Add(new JsonObject {
                    ["role"] = "assistant",
                    ["content"] = content.DeepClone()
                });

                var toolResults = new JsonArray();
                foreach(var (id, name, inputNode) in toolUses) {
                    if(!allowedTools.Contains(name) || !name.StartsWith("fth_", StringComparison.Ordinal)) {
                        toolResults.Add(new JsonObject {
                            ["type"] = "tool_result",
                            ["tool_use_id"] = id,
                            ["is_error"] = true,
                            ["content"] = "Công cụ không được phép."
                        });
                        continue;
                    }
                    var callArgs = inputNode ?? new JsonObject();
                    var result = await request.OnToolCall(new ToolCall(id, name, callArgs), ct);
                    toolResults.Add(new JsonObject {
                        ["type"] = "tool_result",
                        ["tool_use_id"] = id,
                        ["is_error"] = !result.Success,
                        ["content"] = result.Content
                    });
                }

                messages.Add(new JsonObject {
                    ["role"] = "user",
                    ["content"] = toolResults
                });
                continue;
            }

            if(stopReason is not ("end_turn" or "stop_sequence"))
                throw new IOException($"Anthropic dừng với trạng thái '{stopReason}'.");
            return new ProviderTurnResult(text.ToString(), actualModel);
        }

        throw new IOException("Vượt quá số vòng gọi công cụ tối đa.");
    }
}
