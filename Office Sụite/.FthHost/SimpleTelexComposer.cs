// Only the current, uncommitted word is supplied. No editor or document authority.
static class SimpleTelexComposer
{
    internal readonly record struct Result(string Text, bool Literal);
    static readonly string[] Vowels = ["aáàảãạ", "ăắằẳẵặ", "âấầẩẫậ", "eéèẻẽẹ", "êếềểễệ",
        "iíìỉĩị", "oóòỏõọ", "ôốồổỗộ", "ơớờởỡợ", "uúùủũụ", "ưứừửữự", "yýỳỷỹỵ"];
    static (char plain, int tone) Decode(char c)
    {
        foreach (var row in Vowels) {
            int t = row.IndexOf(char.ToLowerInvariant(c));
            if (t >= 0) return (row[0], t);
        }
        return (char.ToLowerInvariant(c), 0);
    }
    static char Encode(char plain, int tone, bool upper)
    {
        var row = Vowels.FirstOrDefault(v => v[0] == plain);
        char c = row == null ? plain : row[tone];
        return upper ? char.ToUpperInvariant(c) : c;
    }
    static int[] Nucleus(string text)
    {
        var indices = Enumerable.Range(0, text.Length).Where(i => Vowels.Any(v => v.Contains(char.ToLowerInvariant(text[i])))).ToList();
        if (indices.Count > 1 && indices[0] == 1 && char.ToLowerInvariant(text[0]) == 'q' && Decode(text[1]).plain == 'u') indices.RemoveAt(0);
        if (indices.Count > 1 && indices[0] == 1 && char.ToLowerInvariant(text[0]) == 'g' && Decode(text[1]).plain == 'i') indices.RemoveAt(0);
        // A later vowel group starts a new local target; never bridge consonants.
        int start = indices.Count - 1;
        while (start > 0 && indices[start - 1] + 1 == indices[start]) start--;
        return start < 0 ? [] : indices.Skip(start).ToArray();
    }
    static string PlaceTone(string text, int tone)
    {
        int[] n = Nucleus(text);
        if (n.Length == 0) return text;
        int target = n.FirstOrDefault(i => Decode(text[i]).plain is 'ê' or 'ơ', -1);
        if (target < 0) target = n.LastOrDefault(i => Decode(text[i]).plain is 'ă' or 'â' or 'ô' or 'ư', -1);
        if (target < 0) target = n.Length >= 3 ? n[1] : n.Length == 2 && n[^1] == text.Length - 1 ? n[0] : n[^1];
        var chars = text.ToCharArray();
        foreach (int i in n) chars[i] = Encode(Decode(chars[i]).plain, i == target ? tone : 0, char.IsUpper(chars[i]));
        return new string(chars);
    }
    public static Result Append(string current, char key, bool literal = false)
    {
        if (literal) return new(current + key, true);
        char k = char.ToLowerInvariant(key);
        int[] n = Nucleus(current);
        int tone = n.Select(i => Decode(current[i]).tone).FirstOrDefault(t => t != 0);
        int requested = "sfrxj".IndexOf(k) + 1;
        if (requested > 0 && n.Length > 0) {
            if (tone == requested) return new(PlaceTone(current, 0) + key, true);
            return new(PlaceTone(current, requested), false);
        }
        if (k == 'd' && current.Length > 0 && char.ToLowerInvariant(current[^1]) is 'd' or 'đ') {
            bool repeat = char.ToLowerInvariant(current[^1]) == 'đ';
            return new(current[..^1] + (char.IsUpper(current[^1]) ? repeat ? 'D' : 'Đ' : repeat ? 'd' : 'đ') + (repeat ? key.ToString() : ""), repeat);
        }
        int index = n.LastOrDefault(i => k switch {
            'a' => Decode(current[i]).plain is 'a' or 'â' or 'ă',
            'e' => Decode(current[i]).plain is 'e' or 'ê',
            'o' => Decode(current[i]).plain is 'o' or 'ô' or 'ơ',
            'w' => Decode(current[i]).plain is 'a' or 'ă' or 'â' or 'o' or 'ô' or 'ơ' or 'u' or 'ư',
            _ => false
        }, -1);
        // Repeated vowels modify the end of a nucleus, not a vowel before a coda.
        if (index >= 0 && (k == 'w' || index == current.Length - 1)) {
            var chars = current.ToCharArray();
            char p = Decode(chars[index]).plain;
            char modified = k switch { 'a' => 'â', 'e' => 'ê', 'o' => 'ô', _ => p is 'a' or 'ă' or 'â' ? 'ă' : p is 'u' or 'ư' ? 'ư' : 'ơ' };
            bool repeat = p == modified;
            chars[index] = Encode(repeat ? k == 'w' ? p == 'ă' ? 'a' : p == 'ư' ? 'u' : 'o' : k : modified, 0, char.IsUpper(chars[index]));
            if (k == 'w' && index > 0 && Decode(current[index - 1]).plain is 'u' or 'ư' && p is 'o' or 'ô' or 'ơ')
                chars[index - 1] = Encode(repeat ? 'u' : 'ư', 0, char.IsUpper(chars[index - 1]));
            return new(PlaceTone(new string(chars), tone) + (repeat ? key.ToString() : ""), repeat);
        }
        string appended = current + key;
        // A new vowel group after a consonant must not inherit an earlier group's tone.
        bool sameNucleus = n.Length > 0 && Nucleus(appended).Contains(n[^1]);
        return new(tone == 0 || !sameNucleus ? appended : PlaceTone(appended, tone), false);
    }
}
