using System.Security.Cryptography;
using System.Text;

namespace RevampNext.Core;

public static class ContextAttribution
{
    public static IReadOnlyList<ContextSegmentComparison>? Compare(
        EffectiveInputSnapshot previous, EffectiveInputSnapshot current)
    {
        if (previous.IssueId != current.IssueId)
            throw new ArgumentException("Chỉ so sánh các call thuộc cùng Issue.");
        if (previous.ContextSegments is null || current.ContextSegments is null) return null;
        var before = previous.ContextSegments.ToDictionary(s => s.Key, StringComparer.Ordinal);
        var after = current.ContextSegments.ToDictionary(s => s.Key, StringComparer.Ordinal);
        return before.Keys.Union(after.Keys, StringComparer.Ordinal).Select(key =>
        {
            var a = before.GetValueOrDefault(key);
            var b = after.GetValueOrDefault(key);
            var state = (a?.Present ?? false, b?.Present ?? false) switch
            {
                (false, true) => "ADDED",
                (true, false) => "REMOVED",
                _ => a?.Sha256 == b?.Sha256 ? "SAME" : "CHANGED"
            };
            return new ContextSegmentComparison(key, state, a, b);
        }).ToList();
    }
}

// Observes appended ranges only. Never writes to the provider input builders.
internal sealed class ContextSegmentRecorder(StringBuilder builder)
{
    private int _position;
    private readonly Dictionary<string, StringBuilder> _text = new(StringComparer.Ordinal);
    private readonly HashSet<string> _present = new(StringComparer.Ordinal);

    public void Capture(string key, bool present = true)
    {
        if (!_text.TryGetValue(key, out var text)) _text[key] = text = new StringBuilder();
        text.Append(builder.ToString(_position, builder.Length - _position));
        _position = builder.Length;
        if (present) _present.Add(key);
    }

    public List<ContextSegmentMeasurement> Measurements() => _text.Select(entry =>
    {
        var text = entry.Value.ToString();
        var bytes = Encoding.UTF8.GetBytes(text);
        return new ContextSegmentMeasurement(entry.Key, _present.Contains(entry.Key), text.Length, bytes.Length,
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }).ToList();
}
