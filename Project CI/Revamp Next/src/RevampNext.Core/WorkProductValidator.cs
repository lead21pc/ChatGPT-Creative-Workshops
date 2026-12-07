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

/// <summary>
/// Strict structural validator for provider-neutral Revamp SemanticWorkProduct JSON.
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

    internal static void RejectDuplicateFields(JsonElement node)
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
}
