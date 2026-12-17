using System.ComponentModel;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

record ProviderCapabilities(
    bool StructuredToolLoop,
    bool ToolIsolation,
    bool ActualModelIdentity,
    bool Cancellation,
    bool ContextContinuity,
    bool StructuredOutput,
    bool ModelDiscovery,
    bool ReasoningControl)
{
    public string[] MissingForSemantic()
    {
        List<string> missing = [];
        if(!StructuredToolLoop) missing.Add(nameof(StructuredToolLoop));
        if(!ToolIsolation) missing.Add(nameof(ToolIsolation));
        if(!ActualModelIdentity) missing.Add(nameof(ActualModelIdentity));
        if(!Cancellation) missing.Add(nameof(Cancellation));
        return missing.ToArray();
    }

    public string[] MissingForEdit(ProviderModel model)
    {
        List<string> missing = [];
        if(!ActualModelIdentity) missing.Add(nameof(ActualModelIdentity));
        if(!Cancellation) missing.Add(nameof(Cancellation));
        if(!StructuredOutput || model.SupportsStructuredOutput == false) missing.Add(nameof(StructuredOutput));
        return missing.ToArray();
    }
}

record ProviderModel(
    string Name,
    string[] ReasoningLevels,
    string DefaultReasoning,
    bool Preferred = false,
    bool? SupportsStructuredOutput = null,
    int? MaxOutputTokens = null,
    string? DisplayName = null)
{
    public bool HasReasoning => ReasoningLevels.Length > 0;

    public string Level(string preferred) => !HasReasoning
        ? ""
        : ReasoningLevels.Contains(preferred)
            ? preferred
            : ReasoningLevels.Contains(DefaultReasoning)
                ? DefaultReasoning
                : ReasoningLevels[0];

    public static ProviderModel Choose(IReadOnlyList<ProviderModel> models, string preferred) =>
        models.FirstOrDefault(m => m.Name == preferred)
        ?? models.FirstOrDefault(m => m.Preferred)
        ?? models[0];
}

record ToolSpec(string Name, string Description, JsonObject InputSchema);
record ToolCall(string Id, string Name, JsonNode Arguments);
record ToolResult(string CallId, bool Success, string Content);
record ProviderMessage(string Role, string Text);

record ProviderSessionRequest(
    string Root,
    string Model,
    bool Edit,
    string Instructions,
    IReadOnlyList<ToolSpec> Tools);

record ProviderTurnRequest(
    string? SessionId,
    string Root,
    string Model,
    string Reasoning,
    string Instructions,
    string Prompt,
    IReadOnlyList<ProviderMessage> History,
    bool Edit,
    IReadOnlyList<ToolSpec> Tools,
    JsonObject? OutputSchema,
    Func<ToolCall, CancellationToken, Task<ToolResult>>? OnToolCall,
    Action? OnContextInvalidated,
    Action<string>? OnTextDelta = null,
    int? MaxOutputTokens = null);

record ProviderTurnResult(string Text, string ActualModel);

interface IFthProvider : IDisposable
{
    string Id { get; }
    string DisplayName { get; }
    ProviderCapabilities Capabilities { get; }
    bool Alive { get; }
    Task<IReadOnlyList<ProviderModel>> ConnectAsync(CancellationToken ct = default);
    Task<string> CreateSessionAsync(ProviderSessionRequest request, CancellationToken ct = default);
    Task CloseSessionAsync(string sessionId, CancellationToken ct = default);
    Task<ProviderTurnResult> RunTurnAsync(ProviderTurnRequest request, CancellationToken ct = default);
}

record ProviderDescriptor(
    string Id,
    string DisplayName,
    bool RequiresApiKey,
    string? ApiKeyEnvVar,
    string? BaseUrlEnvVar,
    string? DefaultBaseUrl);

record OpenAiCompatConfig(
    string Id,
    string DisplayName,
    string DefaultBaseUrl,
    string ApiKeyEnvVar,
    string BaseUrlEnvVar,
    ProviderCapabilities Capabilities,
    ProviderModel[] FallbackModels);

static class ProviderCatalog
{
    public static readonly OpenAiCompatConfig Moonshot = new(
        Id: "moonshot",
        DisplayName: "Moonshot",
        DefaultBaseUrl: "https://api.moonshot.ai/v1",
        ApiKeyEnvVar: "MOONSHOT_API_KEY",
        BaseUrlEnvVar: "MOONSHOT_BASE_URL",
        Capabilities: new(
            StructuredToolLoop: true,
            ToolIsolation: true,
            ActualModelIdentity: true,
            Cancellation: true,
            ContextContinuity: false,
            StructuredOutput: false,
            ModelDiscovery: true,
            ReasoningControl: false),
        FallbackModels: [
            new("kimi-k3", [], "", Preferred: true),
            new("kimi-k3.1-pro", [], "")
        ]);

    public static readonly OpenAiCompatConfig Alibaba = new(
        Id: "alibaba",
        DisplayName: "Alibaba",
        DefaultBaseUrl: "https://dashscope-intl.aliyuncs.com/compatible-mode/v1",
        ApiKeyEnvVar: "DASHSCOPE_API_KEY",
        BaseUrlEnvVar: "DASHSCOPE_BASE_URL",
        Capabilities: new(
            StructuredToolLoop: true,
            ToolIsolation: true,
            ActualModelIdentity: true,
            Cancellation: true,
            ContextContinuity: false,
            StructuredOutput: false,
            ModelDiscovery: true,
            ReasoningControl: false),
        FallbackModels: [
            new("qwen3.5-plus", [], "", Preferred: true),
            new("qwen-plus", [], ""),
            new("qwen-max", [], "")
        ]);

    public static readonly ProviderDescriptor[] All = [
        new("codex", "Codex", false, null, null, null),
        new("openai", "OpenAI", true, "OPENAI_API_KEY", "OPENAI_BASE_URL", "https://api.openai.com/v1"),
        new("anthropic", "Anthropic", true, "ANTHROPIC_API_KEY", "ANTHROPIC_BASE_URL", "https://api.anthropic.com/v1"),
        new(Moonshot.Id, Moonshot.DisplayName, true, Moonshot.ApiKeyEnvVar, Moonshot.BaseUrlEnvVar, Moonshot.DefaultBaseUrl),
        new(Alibaba.Id, Alibaba.DisplayName, true, Alibaba.ApiKeyEnvVar, Alibaba.BaseUrlEnvVar, Alibaba.DefaultBaseUrl)
    ];

    public static ProviderDescriptor Find(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    public static IFthProvider Create(ProviderDescriptor descriptor, string root) => descriptor.Id switch
    {
        "codex" => new CodexCliProvider(root),
        "openai" => new OpenAiResponsesProvider(),
        "anthropic" => new AnthropicHttpProvider(),
        "moonshot" => new OpenAiCompatHttpProvider(Moonshot),
        "alibaba" => new OpenAiCompatHttpProvider(Alibaba),
        _ => throw new IOException($"Provider không được hỗ trợ: {descriptor.Id}")
    };
}

static partial class ProviderCredentials
{
    const int CredTypeGeneric = 1;
    const uint CredPersistLocalMachine = 2;
    const int ErrorNotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NativeCredential
    {
        public uint Flags;
        public int Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredRead(string target, int type, int reservedFlag, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredWrite([In] ref NativeCredential userCredential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree", SetLastError = false)]
    static extern void CredFree([In] IntPtr buffer);

    static string TargetOf(string providerId) => "FthHost:" + providerId;

    public static bool HasStored(string providerId)
    {
        if(string.IsNullOrWhiteSpace(providerId)) return false;
        if(!CredRead(TargetOf(providerId), CredTypeGeneric, 0, out var ptr)) return false;
        try {
            var cred = Marshal.PtrToStructure<NativeCredential>(ptr);
            return cred.CredentialBlobSize > 0 && cred.CredentialBlob != IntPtr.Zero;
        } finally { CredFree(ptr); }
    }

    public static string? Read(string providerId, string? envVar)
    {
        var target = TargetOf(providerId);
        if(CredRead(target, CredTypeGeneric, 0, out var ptr)) {
            byte[]? blob = null;
            try {
                var cred = Marshal.PtrToStructure<NativeCredential>(ptr);
                if(cred.CredentialBlobSize > 0 && cred.CredentialBlob != IntPtr.Zero) {
                    blob = new byte[cred.CredentialBlobSize];
                    Marshal.Copy(cred.CredentialBlob, blob, 0, blob.Length);
                    var value = DecodeBlob(blob).Trim();
                    if(!string.IsNullOrWhiteSpace(value)) return value;
                }
            } finally {
                if(blob != null) Array.Clear(blob, 0, blob.Length);
                CredFree(ptr);
            }
        } else {
            var err = Marshal.GetLastWin32Error();
            if(err != ErrorNotFound) throw new Win32Exception(err, $"Không đọc được Windows Credential Manager cho '{target}'.");
        }

        if(!string.IsNullOrWhiteSpace(envVar)) {
            var fromEnv = Environment.GetEnvironmentVariable(envVar)?.Trim();
            if(!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;
        }
        return null;
    }

    public static void Write(string providerId, string secret)
    {
        if(string.IsNullOrWhiteSpace(providerId) || string.IsNullOrWhiteSpace(secret))
            throw new ArgumentException("API key không được rỗng.");
        var target = TargetOf(providerId);
        var bytes = Encoding.Unicode.GetBytes(secret.Trim());
        var blobPtr = Marshal.AllocHGlobal(bytes.Length);
        var targetPtr = Marshal.StringToCoTaskMemUni(target);
        var userPtr = Marshal.StringToCoTaskMemUni(providerId);
        try {
            Marshal.Copy(bytes, 0, blobPtr, bytes.Length);
            var cred = new NativeCredential {
                Flags = 0, Type = CredTypeGeneric, TargetName = targetPtr,
                CredentialBlobSize = (uint)bytes.Length, CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine, UserName = userPtr
            };
            if(!CredWrite(ref cred, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Không lưu được API key cho '{providerId}'.");
        } finally {
            Array.Clear(bytes, 0, bytes.Length);
            Marshal.FreeHGlobal(blobPtr);
            Marshal.FreeCoTaskMem(targetPtr);
            Marshal.FreeCoTaskMem(userPtr);
        }
    }

    public static bool Delete(string providerId)
    {
        if(string.IsNullOrWhiteSpace(providerId)) return false;
        if(CredDelete(TargetOf(providerId), CredTypeGeneric, 0)) return true;
        var err = Marshal.GetLastWin32Error();
        if(err == ErrorNotFound) return false;
        throw new Win32Exception(err, $"Không xóa được API key cho '{providerId}'.");
    }

    static string DecodeBlob(byte[] blob)
    {
        if(blob.Length >= 2 && blob.Length % 2 == 0) {
            for(int i = 1; i < blob.Length; i += 2)
                if(blob[i] == 0) return Encoding.Unicode.GetString(blob).TrimEnd('\0');
        }
        return Encoding.UTF8.GetString(blob).TrimEnd('\0');
    }

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._~+/=-]{6,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex SkKeyPattern();

    public static string Redact(string text, string? secret = null)
    {
        if(string.IsNullOrEmpty(text)) return "";
        var cleaned = text;
        if(!string.IsNullOrEmpty(secret)) cleaned = cleaned.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
        cleaned = BearerPattern().Replace(cleaned, "Bearer [REDACTED]");
        cleaned = SkKeyPattern().Replace(cleaned, "[REDACTED]");
        return cleaned;
    }
}

static class HttpProviderSupport
{
    public const int MaxToolRounds = 128;

    static readonly string[] NonTextOpenAiTokens = [
        "text-embedding", "embedding", "whisper", "tts-", "-tts", "dall-e", "gpt-image",
        "omni-moderation", "text-moderation", "babbage", "davinci", "sora", "-audio",
        "gpt-audio", "-realtime", "-transcribe"
    ];

    public static bool IsNonTextOpenAiModel(string id) =>
        NonTextOpenAiTokens.Any(tok => id.Contains(tok, StringComparison.OrdinalIgnoreCase));

    public static Uri ResolveBaseUri(string defaultUrl, string? envVar, bool allowLoopback = false)
    {
        var raw = !string.IsNullOrWhiteSpace(envVar) ? Environment.GetEnvironmentVariable(envVar)?.Trim() : null;
        var candidate = string.IsNullOrWhiteSpace(raw) ? defaultUrl : raw;
        if(!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
            throw new IOException($"Base URL không hợp lệ: {candidate}");
        bool validHttps = uri.Scheme == Uri.UriSchemeHttps;
        bool validLoopback = allowLoopback && uri.Scheme == Uri.UriSchemeHttp && uri.Host == "127.0.0.1";
        if(!validHttps && !validLoopback)
            throw new IOException($"Base URL phải dùng HTTPS: {uri.GetLeftPart(UriPartial.Authority)}");
        var normalized = uri.AbsoluteUri.TrimEnd('/');
        return new Uri(normalized, UriKind.Absolute);
    }

    public static Uri Endpoint(Uri baseUri, string relativePath) =>
        new(baseUri.AbsoluteUri.TrimEnd('/') + "/" + relativePath.TrimStart('/'), UriKind.Absolute);

    public static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        var client = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        client.Timeout = Timeout.InfiniteTimeSpan;
        return client;
    }

    public static string RequireKey(Func<string?> getKey, string displayName, string? envVar)
    {
        var key = getKey()?.Trim();
        if(!string.IsNullOrWhiteSpace(key)) return key;
        var hint = string.IsNullOrWhiteSpace(envVar) ? "" : $" ({envVar})";
        throw new IOException($"Thiếu API key cho {displayName}{hint}. Hãy đặt qua nút Key hoặc biến môi trường.");
    }

    public static async Task<(HttpStatusCode Status, JsonObject? Body, string RawText)> SendJsonAsync(
        HttpClient http,
        HttpRequestMessage req,
        string displayName,
        string? secret,
        CancellationToken ct)
    {
        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        var raw = await res.Content.ReadAsStringAsync(ct);
        JsonObject? body = null;
        if(!string.IsNullOrWhiteSpace(raw)) {
            try { body = JsonNode.Parse(raw) as JsonObject; }
            catch(JsonException ex) {
                if(res.IsSuccessStatusCode) throw new IOException($"{displayName} trả JSON không hợp lệ.", ex);
            }
        }
        return (res.StatusCode, body, raw);
    }

    public static JsonObject EnsureSuccess(
        HttpStatusCode status,
        JsonObject? body,
        string rawText,
        string displayName,
        string? secret)
    {
        if((int)status is >= 200 and < 300)
            return body ?? throw new IOException($"{displayName} trả phản hồi JSON rỗng.");
        var errMsg = (string?)body?["error"]?["message"]
            ?? (string?)body?["message"]
            ?? rawText.Trim();
        if(errMsg.Length > 300) errMsg = errMsg[..300];
        var safe = ProviderCredentials.Redact(errMsg, secret);
        throw new IOException($"{displayName} HTTP {(int)status}: {safe}");
    }

    public static void RequireActualModel(string? actual, string expected)
    {
        if(string.IsNullOrWhiteSpace(actual) || !string.Equals(actual, expected, StringComparison.Ordinal))
            throw new IOException(Ui.Format("Model thực tế khác lựa chọn · {0}", actual ?? ""));
    }

    public static (bool Valid, JsonNode Args) ParseArguments(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw)) return (true, new JsonObject());
        try {
            var node = JsonNode.Parse(raw);
            return node is JsonObject obj ? (true, obj) : (false, new JsonObject());
        } catch(JsonException) {
            return (false, new JsonObject());
        }
    }

    public static (string[] Levels, string Default) TryParseReasoningLevels(JsonObject item)
    {
        var arr = (item["supported_reasoning_efforts"] ?? item["supportedReasoningEfforts"]) as JsonArray;
        if(arr == null || arr.Count == 0) return ([], "");
        var levels = new List<string>();
        foreach(var entry in arr) {
            string? val = entry switch {
                JsonValue v => v.ToString(),
                JsonObject o => (string?)(o["reasoningEffort"] ?? o["reasoning_effort"] ?? o["id"]),
                _ => null
            };
            if(!string.IsNullOrWhiteSpace(val) && !levels.Contains(val, StringComparer.Ordinal))
                levels.Add(val);
        }
        if(levels.Count == 0) return ([], "");
        var fallback = (string?)(item["default_reasoning_effort"] ?? item["defaultReasoningEffort"]);
        if(string.IsNullOrWhiteSpace(fallback) || !levels.Contains(fallback, StringComparer.Ordinal))
            fallback = levels[0];
        return (levels.ToArray(), fallback);
    }

    public static List<ProviderMessage> NormalizeHistory(IReadOnlyList<ProviderMessage> history, string currentPrompt)
    {
        var normalized = new List<ProviderMessage>();
        foreach(var msg in history) {
            if(string.IsNullOrWhiteSpace(msg.Text)) continue;
            var role = msg.Role == "assistant" ? "assistant" : "user";
            if(normalized.Count == 0 && role == "assistant") continue;
            if(normalized.Count > 0 && normalized[^1].Role == role) {
                normalized[^1] = normalized[^1] with { Text = normalized[^1].Text + "\n\n" + msg.Text };
            } else {
                normalized.Add(new(role, msg.Text));
            }
        }
        if(normalized.Count > 0 && normalized[^1].Role == "user") {
            normalized[^1] = normalized[^1] with { Text = normalized[^1].Text + "\n\n" + currentPrompt };
        } else {
            normalized.Add(new("user", currentPrompt));
        }
        return normalized;
    }
}
