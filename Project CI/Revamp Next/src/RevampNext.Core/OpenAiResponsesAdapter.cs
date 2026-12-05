using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace RevampNext.Core;

public sealed record ReasonerInvocationRequest(
    string CallId,
    string ConfiguredModelId,
    string CredentialTargetName,
    string Instructions,
    string UserPayload,
    int MaxOutputTokens,
    int TimeoutSeconds,
    string? PreparedRequestBody = null,
    IReadOnlyList<RequestContentPart>? AttachmentParts = null);

public enum AdapterOutcomeKind
{
    Success,
    CredentialMissing,
    CredentialRejected,
    InvalidResponse,
    TimedOut,
    Cancelled,
    TransportError
}

public sealed record AdapterCallOutcome(
    AdapterOutcomeKind Kind,
    SemanticWorkProduct? WorkProduct,
    string? ProviderReportedModelId,
    ProviderUsage? Usage,
    string? ErrorCode,
    string? SanitizedErrorMessage,
    string SanitizedRequestSummary,
    string SanitizedResponseSummary);

public interface IReasonerAdapter
{
    string ProviderId { get; }
    Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken);
}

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

        var payloadJson = request.PreparedRequestBody ?? BuildRequestBody(request);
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
                var parsed = WorkProductValidator.ParseResponsesApiEnvelope(rawBody, ProviderId, request.ConfiguredModelId);
                linkedCts.Token.ThrowIfCancellationRequested();
                return new AdapterCallOutcome(
                    AdapterOutcomeKind.Success,
                    SecretSanitizer.Protect(parsed.WorkProduct, [secret]),
                    SecretSanitizer.Sanitize(parsed.ProviderReportedModelId, [secret]).SanitizedText,
                    parsed.Usage,
                    null,
                    null,
                    sanitizedRequestSummary,
                    sanitizedBody);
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

    public static string BuildRequestBody(ReasonerInvocationRequest request, bool auditCapture = false)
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
                    ["content"] = request.AttachmentParts is not { Count: > 0 } ? JsonValue.Create(request.UserPayload) :
                        new JsonArray(new[] { new RequestContentPart("input_text", request.UserPayload) }
                            .Concat(request.AttachmentParts).Select(p => (JsonNode)new JsonObject {
                                ["type"] = p.Type,
                                [p.Type == "input_text" ? "text" : "image_url"] = p.Type == "input_image" && auditCapture
                                    ? $"[IMAGE AttachmentId={p.AttachmentId}; SnapshotSha256={p.SnapshotSha256}; ByteSize={p.ByteSize}]" : p.Content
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
                    ["name"] = "revamp_semantic_work_product",
                    ["strict"] = true,
                    ["schema"] = WorkProductValidator.BuildStrictJsonSchema()
                }
            }
        };

        return payloadNode.ToJsonString();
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
