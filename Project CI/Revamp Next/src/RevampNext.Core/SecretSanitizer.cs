using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevampNext.Core;

public static partial class SecretSanitizer
{
    // Visit decoded values rather than serialized JSON: escaping must not hide a secret.
    public static T Protect<T>(T value, IEnumerable<string?>? knownSecrets = null)
    {
        var node = JsonSerializer.SerializeToNode(value, JsonDefaults.Options)!;
        var changed = false;
        void Visit(JsonNode? current)
        {
            if (current is JsonObject obj)
            {
                foreach (var key in obj.Select(p => p.Key).ToArray())
                {
                    if (obj[key] is JsonValue v && v.TryGetValue<string>(out var s))
                    {
                        var (clean, modified) = Sanitize(s, knownSecrets);
                        if (modified) { obj[key] = clean; changed = true; }
                    }
                    else Visit(obj[key]);
                }
            }
            else if (current is JsonArray array)
            {
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue v && v.TryGetValue<string>(out var s))
                    {
                        var (clean, modified) = Sanitize(s, knownSecrets);
                        if (modified) { array[i] = clean; changed = true; }
                    }
                    else Visit(array[i]);
                }
            }
        }
        Visit(node);
        if (changed && node is JsonObject root) root["dataWasSanitized"] = true;
        return node.Deserialize<T>(JsonDefaults.Options)!;
    }

    public static string SanitizeCapture(string text, IEnumerable<string?> knownSecrets)
    {
        try
        {
            var node = JsonNode.Parse(text);
            if (node is JsonObject or JsonArray)
                return Protect(node, knownSecrets).ToJsonString();
        }
        catch (JsonException) { }
        catch (ArgumentException) { } // Ambiguous duplicate fields cannot be captured safely.
        return "[CAPTURE_OMITTED: không dựng được JSON capture an toàn]";
    }

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._\-+/=]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_\-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex OpenAiKeyRegex();

    [GeneratedRegex(@"(Authorization\s*:\s*)([^\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AuthorizationHeaderRegex();

    [GeneratedRegex(@"(""(?:api_key|apiKey|authorization|secret|token)""\s*:\s*"")([^""]*)("")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JsonSecretFieldRegex();

    public static (string SanitizedText, bool WasModified) Sanitize(string? input, IEnumerable<string?>? knownSecrets = null)
    {
        if (string.IsNullOrEmpty(input))
        {
            return (string.Empty, false);
        }

        var current = input;
        var modified = false;

        if (knownSecrets is not null)
        {
            foreach (var secret in knownSecrets)
            {
                if (string.IsNullOrEmpty(secret))
                {
                    continue;
                }

                if (current.Contains(secret, StringComparison.Ordinal))
                {
                    current = current.Replace(secret, "[REDACTED_SECRET]", StringComparison.Ordinal);
                    modified = true;
                }

                var escaped = Uri.EscapeDataString(secret);
                if (!string.IsNullOrEmpty(escaped) && !string.Equals(escaped, secret, StringComparison.Ordinal)
                    && current.Contains(escaped, StringComparison.Ordinal))
                {
                    current = current.Replace(escaped, "[REDACTED_SECRET]", StringComparison.Ordinal);
                    modified = true;
                }
                var jsonEscaped = JsonSerializer.Serialize(secret)[1..^1];
                if (jsonEscaped != secret && current.Contains(jsonEscaped, StringComparison.Ordinal))
                {
                    current = current.Replace(jsonEscaped, "[REDACTED_SECRET]", StringComparison.Ordinal);
                    modified = true;
                }
            }
        }

        var afterBearer = BearerRegex().Replace(current, "Bearer [REDACTED]");
        if (!string.Equals(afterBearer, current, StringComparison.Ordinal))
        {
            current = afterBearer;
            modified = true;
        }

        var afterOpenAi = OpenAiKeyRegex().Replace(current, "[REDACTED_KEY]");
        if (!string.Equals(afterOpenAi, current, StringComparison.Ordinal))
        {
            current = afterOpenAi;
            modified = true;
        }

        var afterHeader = AuthorizationHeaderRegex().Replace(current, "$1[REDACTED]");
        if (!string.Equals(afterHeader, current, StringComparison.Ordinal))
        {
            current = afterHeader;
            modified = true;
        }

        var afterJson = JsonSecretFieldRegex().Replace(current, "$1[REDACTED]$3");
        if (!string.Equals(afterJson, current, StringComparison.Ordinal))
        {
            current = afterJson;
            modified = true;
        }

        return (current, modified);
    }
}
