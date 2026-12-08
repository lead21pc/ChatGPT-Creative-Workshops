using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace RevampNext.Core;

public sealed record ParsedResponsesEnvelope(
    SemanticWorkProduct WorkProduct,
    string? ProviderReportedModelId,
    ProviderUsage? Usage);

/// <summary>
/// Single direct OpenAI Responses API adapter.
/// Enforces tools=[], tool_choice="none", store=false, stream=false, strict JSON Schema,
/// per-call credential lookup, and pre-persistence secret sanitization.
/// </summary>
public sealed class OpenAiResponsesAdapter : IReasonerAdapter, IDisposable
{
    public const string ProductionEndpoint = "https://api.openai.com/v1/responses";
    private const int MaxResponseBytes = 2 * 1024 * 1024;
    private const int MaxSummaryChars = 16_384;

    private readonly ICredentialStore _credentialStore;
    private readonly Uri _endpoint;
    private readonly HttpClient _httpClient;

    public string ProviderId => "openai";

    public OpenAiResponsesAdapter(ICredentialStore credentialStore)
        : this(credentialStore, new Uri(ProductionEndpoint, UriKind.Absolute))
    {
    }

    private OpenAiResponsesAdapter(ICredentialStore credentialStore, Uri endpoint)
    {
        _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
        _endpoint = endpoint;

        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false
        };
        _httpClient = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    /// <summary>
    /// Internal test-only factory allowing literal loopback http://127.0.0.1:&lt;port&gt;/v1/responses.
    /// </summary>
    public static OpenAiResponsesAdapter CreateForLoopbackTest(ICredentialStore credentialStore, Uri loopbackUri)
    {
        ArgumentNullException.ThrowIfNull(loopbackUri);
        if (!string.Equals(loopbackUri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
            || (loopbackUri.Host != "127.0.0.1" && loopbackUri.Host != "::1" && loopbackUri.Host != "[::1]")
            || !string.IsNullOrEmpty(loopbackUri.UserInfo)
            || !string.IsNullOrEmpty(loopbackUri.Query)
            || !string.IsNullOrEmpty(loopbackUri.Fragment)
            || !string.Equals(loopbackUri.AbsolutePath, "/v1/responses", StringComparison.Ordinal))
        {
            throw new ArgumentException("Loopback test endpoint phải là URL http://127.0.0.1:<port>/v1/responses.", nameof(loopbackUri));
        }

        return new OpenAiResponsesAdapter(credentialStore, loopbackUri);
    }

    public async Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.ConfiguredModelId))
        {
            return new AdapterCallOutcome(
                AdapterOutcomeKind.TransportError,
                null,
                null,
                null,
                "MODEL_NOT_CONFIGURED",
                "Model ID chưa được cấu hình.",
                "NOT_ATTEMPTED",
                string.Empty);
        }

        if (string.IsNullOrWhiteSpace(request.CredentialTargetName))
        {
            return new AdapterCallOutcome(
                AdapterOutcomeKind.CredentialMissing,
                null,
                null,
                null,
                "CREDENTIAL_TARGET_MISSING",
                "Tên target trong Windows Credential Manager chưa được cấu hình.",
                "NOT_ATTEMPTED",
                string.Empty);
        }

        string? secret;
        try
        {
            secret = _credentialStore.ReadSecret(request.CredentialTargetName);
        }
        catch (Exception ex)
        {
            var (sanitizedEx, _) = SecretSanitizer.Sanitize(ex.Message);
            return new AdapterCallOutcome(
                AdapterOutcomeKind.CredentialMissing,
                null,
                null,
                null,
                "CREDENTIAL_READ_FAILED",
                $"Không đọc được credential từ Windows Credential Manager: {sanitizedEx}",
                "NOT_ATTEMPTED",
                string.Empty);
        }

        if (string.IsNullOrWhiteSpace(secret))
        {
            return new AdapterCallOutcome(
                AdapterOutcomeKind.CredentialMissing,
                null,
                null,
                null,
                "CREDENTIAL_MISSING",
                $"Chưa tìm thấy API key tại Windows Credential Manager target '{request.CredentialTargetName}'.",
                "NOT_ATTEMPTED",
                string.Empty);
        }

        var payloadJson = BuildRequestBody(request);
        var (sanitizedRequestSummary, _) = SecretSanitizer.Sanitize(
            $"POST {_endpoint} | model={request.ConfiguredModelId} | tools=[] | tool_choice=none | store=false | stream=false | instructionsChars={request.Instructions.Length} | userChars={request.UserPayload.Length}",
            [secret]);

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(1, request.TimeoutSeconds)));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _endpoint)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);

            using var httpResponse = await _httpClient.SendAsync(
                httpRequest,
                HttpCompletionOption.ResponseHeadersRead,
                linkedCts.Token).ConfigureAwait(false);

            var responseBytes = await ReadBoundedBytesAsync(httpResponse.Content, linkedCts.Token).ConfigureAwait(false);
            var rawBody = Encoding.UTF8.GetString(responseBytes);
            var safeBody = SecretSanitizer.SanitizeCapture(rawBody, [secret]);
            var sanitizedBody = TruncateForSummary(safeBody);

            if (!httpResponse.IsSuccessStatusCode)
            {
                var statusCode = (int)httpResponse.StatusCode;
                if (httpResponse.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    return new AdapterCallOutcome(
                        AdapterOutcomeKind.CredentialRejected,
                        null,
                        null,
                        null,
                        "CREDENTIAL_REJECTED",
                        $"Provider từ chối credential (HTTP {statusCode}): {sanitizedBody}",
                        sanitizedRequestSummary,
                        sanitizedBody);
                }

                return new AdapterCallOutcome(
                    AdapterOutcomeKind.TransportError,
                    null,
                    null,
                    null,
                    $"HTTP_{statusCode}",
                    $"Provider trả lỗi HTTP {statusCode}: {sanitizedBody}",
                    sanitizedRequestSummary,
                    sanitizedBody);
            }

            try
            {
                var envelope = ParseEnvelope(rawBody);
                var effectiveModel = string.IsNullOrWhiteSpace(envelope.Model) ? request.ConfiguredModelId : envelope.Model;
                var workProduct = request.Formation ? null : WorkProductValidator.ParseWorkProductJson(
                    envelope.Text, $"Reasoner ({ProviderId} / {effectiveModel})");
                var formation = request.Formation ? FormationContract.Parse(envelope.Text) : null;
                linkedCts.Token.ThrowIfCancellationRequested();
                return new AdapterCallOutcome(
                    AdapterOutcomeKind.Success,
                    workProduct is null ? null : SecretSanitizer.Protect(workProduct, [secret]),
                    SecretSanitizer.Sanitize(envelope.Model, [secret]).SanitizedText,
                    envelope.Usage,
                    null,
                    null,
                    sanitizedRequestSummary,
                    sanitizedBody,
                    formation is null ? null : SecretSanitizer.Protect(formation, [secret]));
            }
            catch (InvalidWorkProductException ex)
            {
                var (sanitizedErr, _) = SecretSanitizer.Sanitize(ex.Message, [secret]);
                return new AdapterCallOutcome(
                    AdapterOutcomeKind.InvalidResponse,
                    null,
                    null,
                    null,
                    "INVALID_RESPONSE",
                    sanitizedErr,
                    sanitizedRequestSummary,
                    sanitizedBody);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new AdapterCallOutcome(
                AdapterOutcomeKind.Cancelled,
                null,
                null,
                null,
                "CALL_CANCELLED",
                "Yêu cầu Reasoner đã bị người dùng hủy.",
                sanitizedRequestSummary,
                string.Empty);
        }
        catch (OperationCanceledException)
        {
            return new AdapterCallOutcome(
                AdapterOutcomeKind.TimedOut,
                null,
                null,
                null,
                "CALL_TIMED_OUT",
                $"Yêu cầu Reasoner quá thời gian chờ ({request.TimeoutSeconds}s).",
                sanitizedRequestSummary,
                string.Empty);
        }
        catch (InvalidWorkProductException ex)
        {
            var (sanitizedErr, _) = SecretSanitizer.Sanitize(ex.Message, [secret]);
            return new AdapterCallOutcome(
                AdapterOutcomeKind.InvalidResponse,
                null,
                null,
                null,
                "RESPONSE_TOO_LARGE",
                sanitizedErr,
                sanitizedRequestSummary,
                string.Empty);
        }
        catch (Exception ex)
        {
            var (sanitizedErr, _) = SecretSanitizer.Sanitize(ex.Message, [secret]);
            return new AdapterCallOutcome(
                AdapterOutcomeKind.TransportError,
                null,
                null,
                null,
                "TRANSPORT_ERROR",
                $"Lỗi kết nối tới provider: {sanitizedErr}",
                sanitizedRequestSummary,
                string.Empty);
        }
    }

    public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Local lookup only. Never include credentials in the durable capture.
        string? secret = null;
        try { secret = _credentialStore.ReadSecret(request.CredentialTargetName); }
        catch { /* InvokeAsync reports credential-read failures without sending HTTP. */ }
        return (_endpoint.AbsoluteUri, SecretSanitizer.SanitizeCapture(BuildRequestBody(request), [secret]));
    }

    public static string BuildRequestBody(ReasonerInvocationRequest request)
    {
        var payloadNode = new JsonObject
        {
            ["model"] = request.ConfiguredModelId,
            ["instructions"] = request.Instructions,
            ["input"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = request.TextAttachments.Count == 0 ? JsonValue.Create(request.UserPayload) :
                        new JsonArray(new[] { request.UserPayload }
                            .Concat(request.TextAttachments).Select(text => (JsonNode)new JsonObject {
                                ["type"] = "input_text",
                                ["text"] = text
                            }).ToArray())
                }
            },
            ["tools"] = new JsonArray(),
            ["tool_choice"] = "none",
            ["store"] = false,
            ["stream"] = false,
            ["max_output_tokens"] = request.MaxOutputTokens,
            ["text"] = new JsonObject
            {
                ["format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["name"] = request.Formation ? "revamp_formation" : "revamp_semantic_work_product",
                    ["strict"] = true,
                    ["schema"] = request.Formation ? FormationContract.BuildStrictJsonSchema() : WorkProductValidator.BuildStrictJsonSchema()
                }
            }
        };

        return payloadNode.ToJsonString();
    }

    public static ParsedResponsesEnvelope ParseResponsesApiEnvelope(
        string responseJson,
        string providerId,
        string configuredModelId)
    {
        var envelope = ParseEnvelope(responseJson);
        var effectiveModel = string.IsNullOrWhiteSpace(envelope.Model) ? configuredModelId : envelope.Model;
        var source = $"Reasoner ({providerId} / {effectiveModel})";
        return new(WorkProductValidator.ParseWorkProductJson(envelope.Text, source), envelope.Model, envelope.Usage);
    }

    private static (string Text, string? Model, ProviderUsage? Usage) ParseEnvelope(string responseJson)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(responseJson);
        }
        catch (JsonException ex)
        {
            throw new InvalidWorkProductException("Phản hồi từ provider không phải JSON hợp lệ.", ex);
        }

        using (doc)
        {
            var root = doc.RootElement;
            WorkProductValidator.RejectDuplicateFields(root);
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidWorkProductException("JSON gốc của provider không phải object.");
            }

            if (!TryGetNonEmptyString(root, "status", out var status) || status != "completed")
            {
                throw new InvalidWorkProductException($"Response chưa hoàn tất (status = '{GetStringOrNull(root, "status") ?? "missing"}').");
            }

            if (HasNonNullProperty(root, "error") || HasNonNullProperty(root, "incomplete_details"))
            {
                throw new InvalidWorkProductException("Response chứa error hoặc incomplete_details (có thể bị cắt cụt).");
            }

            if (root.TryGetProperty("tools", out var toolsEl)
                && toolsEl.ValueKind == JsonValueKind.Array
                && toolsEl.GetArrayLength() > 0)
            {
                throw new InvalidWorkProductException("Response chứa tools ngoài contract (phải rỗng).");
            }

            if (root.TryGetProperty("tool_choice", out var tcEl)
                && tcEl.ValueKind == JsonValueKind.String
                && !string.Equals(tcEl.GetString(), "none", StringComparison.Ordinal))
            {
                throw new InvalidWorkProductException($"tool_choice ngoài contract: '{tcEl.GetString()}'.");
            }

            var reportedModel = GetStringOrNull(root, "model");
            var usage = ParseUsage(root);

            if (!root.TryGetProperty("output", out var outputEl) || outputEl.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidWorkProductException("Response thiếu mảng 'output'.");
            }

            var assistantTexts = new List<string>();
            foreach (var item in outputEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidWorkProductException("Phần tử trong 'output' không phải object.");
                }

                var itemType = GetStringOrNull(item, "type");
                if (itemType == "reasoning")
                {
                    continue;
                }

                if (itemType != "message"
                    || GetStringOrNull(item, "role") != "assistant"
                    || GetStringOrNull(item, "status") != "completed"
                    || !item.TryGetProperty("content", out var contentEl)
                    || contentEl.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidWorkProductException($"Output item nằm ngoài contract (type='{itemType}').");
                }

                if (contentEl.GetArrayLength() != 1)
                {
                    throw new InvalidWorkProductException("Message output phải có đúng 1 content item.");
                }

                var contentItem = contentEl[0];
                if (contentItem.ValueKind != JsonValueKind.Object
                    || GetStringOrNull(contentItem, "type") != "output_text"
                    || !TryGetNonEmptyString(contentItem, "text", out var text))
                {
                    throw new InvalidWorkProductException("Content item không phải output_text hợp lệ (có thể là refusal hoặc rỗng).");
                }

                assistantTexts.Add(text);
            }

            if (assistantTexts.Count != 1)
            {
                throw new InvalidWorkProductException($"Response phải chứa đúng 1 assistant message, nhưng nhận được {assistantTexts.Count}.");
            }

            return (assistantTexts[0], reportedModel, usage);
        }
    }

    private static ProviderUsage? ParseUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usageEl) || usageEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        int? input = usageEl.TryGetProperty("input_tokens", out var iEl) && iEl.TryGetInt32(out var iv) ? iv : null;
        int? output = usageEl.TryGetProperty("output_tokens", out var oEl) && oEl.TryGetInt32(out var ov) ? ov : null;
        int? total = usageEl.TryGetProperty("total_tokens", out var tEl) && tEl.TryGetInt32(out var tv) ? tv : null;

        int? cached = usageEl.TryGetProperty("input_tokens_details", out var details)
            && details.ValueKind == JsonValueKind.Object
            && details.TryGetProperty("cached_tokens", out var cachedEl)
            && cachedEl.ValueKind == JsonValueKind.Number && cachedEl.TryGetInt32(out var cv) ? cv : null;

        if (input is null && output is null && total is null && cached is null)
        {
            return null;
        }

        return new ProviderUsage(input, output, total, cached);
    }

    private static bool TryGetNonEmptyString(JsonElement obj, string propName, out string value)
    {
        value = string.Empty;
        if (!obj.TryGetProperty(propName, out var el) || el.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var str = el.GetString();
        if (string.IsNullOrWhiteSpace(str))
        {
            return false;
        }

        value = str;
        return true;
    }

    private static string? GetStringOrNull(JsonElement obj, string propName)
    {
        return obj.TryGetProperty(propName, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;
    }

    private static bool HasNonNullProperty(JsonElement obj, string propName)
    {
        return obj.TryGetProperty(propName, out var el) && el.ValueKind != JsonValueKind.Null;
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(HttpContent content, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        var total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > MaxResponseBytes)
            {
                throw new InvalidWorkProductException($"Phản hồi từ provider vượt quá giới hạn {MaxResponseBytes} bytes.");
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static string TruncateForSummary(string text)
    {
        if (text.Length <= MaxSummaryChars)
        {
            return text;
        }

        return text[..MaxSummaryChars] + "\n...[TRUNCATED_FOR_DIAGNOSTIC_SUMMARY]";
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
