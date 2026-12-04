using System.Text.Json;
using System.Text.Json.Nodes;

namespace RevampNext.Core;

public sealed class InvalidWorkProductException : Exception
{
    public InvalidWorkProductException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

public sealed record ParsedResponsesEnvelope(
    SemanticWorkProduct WorkProduct,
    string? ProviderReportedModelId,
    ProviderUsage? Usage);

/// <summary>
/// Strict structural validator for OpenAI Responses API output and Revamp SemanticWorkProduct JSON.
/// Never infers CurrentConclusion from prose.
/// </summary>
public static class WorkProductValidator
{
    private static readonly string[] RequiredKeys =
    [
        "current_understanding",
        "material_claims",
        "unknowns",
        "diagnosis",
        "current_conclusion",
        "conclusion_explanation",
        "local_correction",
        "proposal",
        "evidence_needed_next"
    ];

    private static readonly string[] RequiredClaimKeys =
    [
        "claim_text",
        "classification",
        "basis_status",
        "basis_reference"
    ];

    public static JsonObject BuildStrictJsonSchema()
    {
        return JsonNode.Parse("""
            {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "current_understanding",
                "material_claims",
                "unknowns",
                "diagnosis",
                "current_conclusion",
                "conclusion_explanation",
                "local_correction",
                "proposal",
                "evidence_needed_next"
              ],
              "properties": {
                "current_understanding": { "type": "string" },
                "material_claims": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["claim_text", "classification", "basis_status", "basis_reference"],
                    "properties": {
                      "claim_text": { "type": "string" },
                      "classification": {
                        "type": "string",
                        "enum": ["OBSERVED", "INFERRED", "UNKNOWN", "PROPOSED"]
                      },
                      "basis_status": {
                        "type": "string",
                        "enum": ["SUPPLIED_SOURCE", "UNAVAILABLE_FOR_CHECK"]
                      },
                      "basis_reference": { "type": ["string", "null"] }
                    }
                  }
                },
                "unknowns": {
                  "type": "array",
                  "items": { "type": "string" }
                },
                "diagnosis": { "type": "string" },
                "current_conclusion": {
                  "type": "string",
                  "enum": ["NO_DESIGN_NEEDED", "LOCAL_CORRECTION", "UNKNOWN", "PROPOSAL"]
                },
                "conclusion_explanation": { "type": "string" },
                "local_correction": { "type": ["string", "null"] },
                "proposal": { "type": ["string", "null"] },
                "evidence_needed_next": { "type": ["string", "null"] }
              }
            }
            """)!.AsObject();
    }

    public static ParsedResponsesEnvelope ParseResponsesApiEnvelope(
        string responseJson,
        string providerId,
        string configuredModelId)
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
            RejectDuplicateFields(root);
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

            var effectiveModelForSource = string.IsNullOrWhiteSpace(reportedModel) ? configuredModelId : reportedModel;
            var classificationSource = $"Reasoner ({providerId} / {effectiveModelForSource})";
            var workProduct = ParseWorkProductJson(assistantTexts[0], classificationSource);

            return new ParsedResponsesEnvelope(workProduct, reportedModel, usage);
        }
    }

    public static SemanticWorkProduct ParseWorkProductJson(string innerJson, string classificationSource)
    {
        JsonDocument innerDoc;
        try
        {
            innerDoc = JsonDocument.Parse(innerJson);
        }
        catch (JsonException ex)
        {
            throw new InvalidWorkProductException("Nội dung WorkProduct không phải JSON hợp lệ (có thể bị cắt cụt).", ex);
        }

        using (innerDoc)
        {
            var obj = innerDoc.RootElement;
            RejectDuplicateFields(obj);
            if (obj.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidWorkProductException("WorkProduct không phải JSON object.");
            }

            var actualKeys = obj.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            if (!actualKeys.SetEquals(RequiredKeys))
            {
                throw new InvalidWorkProductException("WorkProduct thiếu hoặc thừa trường so với schema.");
            }

            var currentUnderstanding = RequireNonEmptyString(obj, "current_understanding");
            var diagnosis = RequireNonEmptyString(obj, "diagnosis");
            var conclusionRaw = RequireNonEmptyString(obj, "current_conclusion");
            if (!TryNamedEnum<ConclusionType>(conclusionRaw, out var conclusion))
            {
                throw new InvalidWorkProductException($"CurrentConclusion không hợp lệ: '{conclusionRaw}'.");
            }

            var conclusionExplanation = RequireNonEmptyString(obj, "conclusion_explanation");

            var claims = new List<ClaimRecord>();
            if (!obj.TryGetProperty("material_claims", out var claimsEl) || claimsEl.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidWorkProductException("'material_claims' phải là mảng.");
            }

            foreach (var claimEl in claimsEl.EnumerateArray())
            {
                if (claimEl.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidWorkProductException("Phần tử trong 'material_claims' không phải object.");
                }

                var claimKeys = claimEl.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
                if (!claimKeys.SetEquals(RequiredClaimKeys))
                {
                    throw new InvalidWorkProductException("ClaimRecord thiếu hoặc thừa trường.");
                }

                var claimText = RequireNonEmptyString(claimEl, "claim_text");
                var classRaw = RequireNonEmptyString(claimEl, "classification");
                if (!TryNamedEnum<ClaimClassification>(classRaw, out var classification))
                {
                    throw new InvalidWorkProductException($"Classification của claim không hợp lệ: '{classRaw}'.");
                }

                var basisStatusRaw = RequireNonEmptyString(claimEl, "basis_status");
                if (!TryNamedEnum<BasisStatus>(basisStatusRaw, out var basisStatus))
                {
                    throw new InvalidWorkProductException($"BasisStatus của claim không hợp lệ: '{basisStatusRaw}'.");
                }

                var basisRef = RequireNullableString(claimEl, "basis_reference");
                claims.Add(new ClaimRecord
                {
                    ClaimText = claimText,
                    Classification = classification,
                    ClassificationSource = classificationSource,
                    BasisStatus = basisStatus,
                    BasisReference = basisRef
                });
            }

            var unknowns = new List<string>();
            if (!obj.TryGetProperty("unknowns", out var unknownsEl) || unknownsEl.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidWorkProductException("'unknowns' phải là mảng.");
            }

            foreach (var u in unknownsEl.EnumerateArray())
            {
                if (u.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(u.GetString()))
                {
                    throw new InvalidWorkProductException("Phần tử trong 'unknowns' phải là chuỗi khác rỗng.");
                }

                unknowns.Add(u.GetString()!);
            }

            return new SemanticWorkProduct
            {
                CurrentUnderstanding = currentUnderstanding,
                MaterialClaims = claims,
                Unknowns = unknowns,
                Diagnosis = diagnosis,
                CurrentConclusion = conclusion,
                ConclusionExplanation = conclusionExplanation,
                LocalCorrection = RequireNullableString(obj, "local_correction"),
                Proposal = RequireNullableString(obj, "proposal"),
                EvidenceNeededNext = RequireNullableString(obj, "evidence_needed_next")
            };
        }
    }

    private static bool TryNamedEnum<T>(string text, out T value) where T : struct, Enum
    {
        value = default;
        return Enum.GetNames<T>().Contains(text, StringComparer.Ordinal) && Enum.TryParse(text, out value);
    }

    private static void RejectDuplicateFields(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in node.EnumerateObject())
            {
                if (!keys.Add(p.Name)) throw new InvalidWorkProductException($"Trường JSON bị lặp: '{p.Name}'.");
                RejectDuplicateFields(p.Value);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (var item in node.EnumerateArray()) RejectDuplicateFields(item);
    }

    public static void ValidateStoredResult(ReasonerResult result)
    {
        var wp = result.WorkProduct;
        if (string.IsNullOrWhiteSpace(result.ResultId) || string.IsNullOrWhiteSpace(result.CallId)
            || string.IsNullOrWhiteSpace(result.IssueId) || string.IsNullOrWhiteSpace(result.InputRevisionId)
            || result.InputRevisionNumber < 1 || result.PackageProvenance?.CoreSent is null
            || wp is null || string.IsNullOrWhiteSpace(wp.CurrentUnderstanding)
            || string.IsNullOrWhiteSpace(wp.Diagnosis) || string.IsNullOrWhiteSpace(wp.ConclusionExplanation)
            || !Enum.IsDefined(wp.CurrentConclusion) || wp.MaterialClaims is null || wp.Unknowns is null
            || wp.MaterialClaims.Any(c => c is null || string.IsNullOrWhiteSpace(c.ClaimText)
                || !Enum.IsDefined(c.Classification) || !Enum.IsDefined(c.BasisStatus)))
            throw new InvalidDataException("Artifact kết quả không đầy đủ hoặc sai cấu trúc.");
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

    private static string RequireNonEmptyString(JsonElement obj, string propName)
    {
        if (!TryGetNonEmptyString(obj, propName, out var value))
        {
            throw new InvalidWorkProductException($"Trường bắt buộc '{propName}' bị thiếu hoặc rỗng.");
        }

        return value;
    }

    private static string? RequireNullableString(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var el))
        {
            throw new InvalidWorkProductException($"Thiếu trường '{propName}'.");
        }

        return el.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.String => string.IsNullOrWhiteSpace(el.GetString()) ? null : el.GetString(),
            _ => throw new InvalidWorkProductException($"Trường '{propName}' phải là string hoặc null.")
        };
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
}
