using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

sealed class OpenAiCompatHttpProvider : IFthProvider
{
    readonly OpenAiCompatConfig config;
    readonly Uri baseUri;
    readonly Func<string?> getKey;
    readonly HttpClient http;
    readonly bool ownsHttp;
    readonly HashSet<string> sessions = new(StringComparer.Ordinal);
    bool disposed;

    public string Id => config.Id;
    public string DisplayName => config.DisplayName;
    public ProviderCapabilities Capabilities => config.Capabilities;
    public bool Alive => !disposed;

    public OpenAiCompatHttpProvider(OpenAiCompatConfig config)
        : this(
            config,
            HttpProviderSupport.ResolveBaseUri(config.DefaultBaseUrl, config.BaseUrlEnvVar),
            () => ProviderCredentials.Read(config.Id, config.ApiKeyEnvVar))
    {
    }

    internal OpenAiCompatHttpProvider(
        OpenAiCompatConfig config,
        Uri baseUri,
        Func<string?> getKey,
        HttpMessageHandler? handler = null,
        bool allowLoopback = true)
    {
        this.config = config;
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
        var key = HttpProviderSupport.RequireKey(getKey, DisplayName, config.ApiKeyEnvVar);
        using var req = new HttpRequestMessage(HttpMethod.Get, HttpProviderSupport.Endpoint(baseUri, "models"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var (status, body, raw) = await HttpProviderSupport.SendJsonAsync(http, req, DisplayName, key, ct);
        if(status is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented
           && config.FallbackModels.Length > 0) {
            return config.FallbackModels.ToArray();
        }
        var root = HttpProviderSupport.EnsureSuccess(status, body, raw, DisplayName, key);
        var data = root["data"] as JsonArray ?? throw new IOException($"{DisplayName} không trả danh sách model.");
        var models = new List<ProviderModel>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach(var item in data) {
            if(item is not JsonObject obj) continue;
            var id = (string?)obj["id"];
            if(string.IsNullOrWhiteSpace(id) || !seen.Add(id)) continue;
            var (levels, fallback) = Capabilities.ReasoningControl ? HttpProviderSupport.TryParseReasoningLevels(obj) : ([], "");
            models.Add(new ProviderModel(id, levels, fallback, Preferred: models.Count == 0));
        }
        if(models.Count == 0) throw new IOException($"{DisplayName} không trả về model khả dụng.");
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
        var key = HttpProviderSupport.RequireKey(getKey, DisplayName, config.ApiKeyEnvVar);
        if(!request.Edit && (string.IsNullOrWhiteSpace(request.SessionId) || !sessions.Contains(request.SessionId)))
            throw new IOException($"Phiên {DisplayName} chưa được khởi tạo.");

        var allowedTools = request.Tools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var messages = new JsonArray {
            new JsonObject { ["role"] = "system", ["content"] = request.Instructions }
        };
        foreach(var msg in HttpProviderSupport.NormalizeHistory(request.History, request.Prompt))
            messages.Add(new JsonObject { ["role"] = msg.Role, ["content"] = msg.Text });

        for(int round = 0; round < HttpProviderSupport.MaxToolRounds; round++) {
            ct.ThrowIfCancellationRequested();
            var body = new JsonObject {
                ["model"] = request.Model,
                ["messages"] = messages.DeepClone(),
                ["stream"] = false
            };
            if(request.MaxOutputTokens is int maxOut and >0)body["max_tokens"]=maxOut;
            if(Capabilities.ReasoningControl && !string.IsNullOrEmpty(request.Reasoning))
                body["reasoning_effort"] = request.Reasoning;
            if(request.Edit || request.OutputSchema!=null) {
                if(request.OutputSchema != null) {
                    body["response_format"] = new JsonObject {
                        ["type"] = "json_schema",
                        ["json_schema"] = new JsonObject {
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
                        ["function"] = new JsonObject {
                            ["name"] = t.Name,
                            ["description"] = t.Description,
                            ["parameters"] = t.InputSchema.DeepClone()
                        }
                    });
                }
                body["tools"] = tools;
                body["tool_choice"] = "auto";
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, HttpProviderSupport.Endpoint(baseUri, "chat/completions"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            var (status, resBody, raw) = await HttpProviderSupport.SendJsonAsync(http, req, DisplayName, key, ct);
            var json = HttpProviderSupport.EnsureSuccess(status, resBody, raw, DisplayName, key);

            var actualModel = (string?)json["model"] ?? "";
            HttpProviderSupport.RequireActualModel(actualModel, request.Model);

            var choice = (json["choices"] as JsonArray)?.FirstOrDefault() as JsonObject
                ?? throw new IOException($"{DisplayName} không trả choices hợp lệ.");
            var finishReason = (string?)choice["finish_reason"] ?? "";
            var message = choice["message"] as JsonObject
                ?? throw new IOException($"{DisplayName} không trả message hợp lệ.");

            if(message["tool_calls"] is JsonArray toolCalls && toolCalls.Count > 0) {
                if(request.Edit || request.OnToolCall == null)
                    throw new IOException(Ui.Text("Phiên broker phát sinh công cụ native; đã dừng kết nối."));

                messages.Add(message.DeepClone());
                foreach(var entry in toolCalls) {
                    if(entry is not JsonObject tc)
                        throw new IOException($"{DisplayName} trả tool_call không hợp lệ.");
                    if((string?)tc["type"] != "function")
                        throw new IOException(Ui.Text("Phiên broker phát sinh công cụ native; đã dừng kết nối."));
                    var tcId = (string?)tc["id"] ?? "";
                    var fn = tc["function"] as JsonObject;
                    var name = (string?)fn?["name"] ?? "";
                    var argsStr = (string?)fn?["arguments"];

                    string content;
                    if(!allowedTools.Contains(name) || !name.StartsWith("fth_", StringComparison.Ordinal)) {
                        content = "Công cụ không được phép.";
                    } else {
                        var (valid, parsedArgs) = HttpProviderSupport.ParseArguments(argsStr);
                        if(!valid) {
                            content = "Tham số công cụ không phải JSON hợp lệ.";
                        } else {
                            var result = await request.OnToolCall(new ToolCall(tcId, name, parsedArgs), ct);
                            content = result.Content;
                        }
                    }
                    messages.Add(new JsonObject {
                        ["role"] = "tool",
                        ["tool_call_id"] = tcId,
                        ["content"] = content
                    });
                }
                continue;
            }

            if(finishReason is not ("" or "stop"))
                throw new IOException($"{DisplayName} dừng với trạng thái '{finishReason}'.");
            return new ProviderTurnResult((string?)message["content"] ?? "", actualModel);
        }

        throw new IOException("Vượt quá số vòng gọi công cụ tối đa.");
    }
}
