// Only the current, uncommitted word is supplied. No editor or document authority.
static class SimpleTelexComposer
{
    internal readonly record struct Result(string Text, string Raw, bool Literal);
    static readonly string[] Vowels = ["aáàảãạ", "ăắằẳẵặ", "âấầẩẫậ", "eéèẻẽẹ", "êếềểễệ",
        "iíìỉĩị", "oóòỏõọ", "ôốồổỗộ", "ơớờởỡợ", "uúùủũụ", "ưứừửữự", "yýỳỷỹỵ"];
    static readonly string[] Onsets = ["", "b", "c", "d", "đ", "g", "h", "k", "l", "m", "n", "p", "q", "r", "s", "t", "v", "x",
        "ch", "gh", "gi", "kh", "ng", "ngh", "nh", "ph", "qu", "th", "tr"];
    static readonly string[] Codas = ["", "c", "ch", "m", "n", "ng", "nh", "p", "t"];
    static bool IsVowel(char c)
    {
        char lower = char.ToLowerInvariant(c);
        return Vowels.Any(v => v.Contains(lower));
    }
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
    static bool IsValidVietnameseToken(string text)
    {
        if (text.Length == 0) return true;
        int i = 0;
        var onsetBuilder = new StringBuilder();
        while (i < text.Length && !IsVowel(text[i]))
            onsetBuilder.Append(char.ToLowerInvariant(text[i++]));
        string onset = onsetBuilder.ToString();
        if (onset == "q" && i + 1 < text.Length && IsVowel(text[i + 1])) {
            var (plain, tone) = Decode(text[i]);
            if (plain == 'u' && tone == 0) { onset = "qu"; i++; }
        }
        else if (onset == "g" && i + 1 < text.Length && IsVowel(text[i + 1])) {
            var (plain, tone) = Decode(text[i]);
            if (plain == 'i' && tone == 0) { onset = "gi"; i++; }
        }
        var nucleusChars = new List<(char plain, int tone)>();
        while (i < text.Length && IsVowel(text[i]))
            nucleusChars.Add(Decode(text[i++]));
        var codaBuilder = new StringBuilder();
        while (i < text.Length && !IsVowel(text[i]))
            codaBuilder.Append(char.ToLowerInvariant(text[i++]));
        if (i < text.Length) return false; // Vowel after coda is never one Vietnamese syllable.
        string coda = codaBuilder.ToString();
        if (nucleusChars.Count == 0)
            return Onsets.Any(o => o.StartsWith(onset, StringComparison.Ordinal));
        if (onset == "q" && nucleusChars.Count == 1 && nucleusChars[0].plain == 'u' && coda.Length == 0)
            return true; // Intermediate "qu" while typing "qu*" onsets.
        if (!Onsets.Contains(onset, StringComparer.Ordinal)) return false;
        if (nucleusChars.Count > 3) return false;
        string cluster = new(nucleusChars.Select(v => v.plain).ToArray());
        bool validNucleus = nucleusChars.Count switch {
            1 => true,
            2 => cluster is "ai" or "ao" or "au" or "ay" or "âu" or "ây"
                         or "eo" or "êu"
                         or "ia" or "ie" or "iê" or "iu"
                         or "oa" or "oă" or "oe" or "oi" or "ôi" or "ơi"
                         or "ua" or "uâ" or "ue" or "uê" or "ui" or "uo" or "uô" or "uy"
                         or "ưa" or "ưi" or "ưo" or "ươ" or "ưu"
                         or "ye" or "yê",
            3 => cluster is "iêu" or "oai" or "oao" or "oay" or "oeo"
                         or "uay" or "uây" or "uôi" or "ươi" or "ươu"
                         or "uya" or "uye" or "uyê" or "uyu" or "yêu",
            _ => false
        };
        if (!validNucleus) return false;
        if (!Codas.Contains(coda, StringComparer.Ordinal)) return false;
        if (coda.Length > 0) {
            bool canTakeCoda = nucleusChars.Count == 1 ||
                cluster is "oa" or "oă" or "oe" or "ie" or "iê" or "ye" or "yê"
                        or "ua" or "uâ" or "ue" or "uê" or "uo" or "uô" or "ươ" or "uy"
                        or "uye" or "uyê";
            if (!canTakeCoda) return false;
            int tone = nucleusChars.Select(v => v.tone).FirstOrDefault(t => t != 0);
            if (coda is "c" or "ch" or "p" or "t" && tone is 2 or 3 or 4) return false;
        }
        return true;
    }
    static int[] Nucleus(string text)
    {
        var indices = Enumerable.Range(0, text.Length).Where(i => IsVowel(text[i])).ToList();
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
    public static Result Append(string current, string raw, char key, bool literal = false)
    {
        string nextRaw = raw + key;
        if (literal) return new(current + key, nextRaw, true);
        char k = char.ToLowerInvariant(key);
        int[] n = Nucleus(current);
        int tone = n.Select(i => Decode(current[i]).tone).FirstOrDefault(t => t != 0);
        int requested = "sfrxj".IndexOf(k) + 1;
        if (requested > 0 && n.Length > 0) {
            if (tone == requested) {
                string restored = PlaceTone(current, 0) + key;
                return new(restored, restored, true);
            }
            string toned = PlaceTone(current, requested);
            return IsValidVietnameseToken(toned) ? new(toned, nextRaw, false) : new(nextRaw, nextRaw, true);
        }
        if (k == 'd' && current.Length == 1 && char.ToLowerInvariant(current[0]) is 'd' or 'đ') {
            bool repeat = char.ToLowerInvariant(current[0]) == 'đ';
            string next = (char.IsUpper(current[0]) ? repeat ? 'D' : 'Đ' : repeat ? 'd' : 'đ') + (repeat ? key.ToString() : "");
            return new(next, repeat ? next : nextRaw, repeat);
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
            if (k == 'w' && index > 0 && n.Contains(index - 1) && Decode(current[index - 1]).plain is 'u' or 'ư' && p is 'o' or 'ô' or 'ơ')
                chars[index - 1] = Encode(repeat ? 'u' : 'ư', 0, char.IsUpper(chars[index - 1]));
            string candidate = PlaceTone(new string(chars), tone) + (repeat ? key.ToString() : "");
            if (repeat) return new(candidate, candidate, true);
            return IsValidVietnameseToken(candidate) ? new(candidate, nextRaw, false) : new(nextRaw, nextRaw, true);
        }
        if (k == 'e' && n.Length == 1 && tone != 0 && Decode(current[n[0]]).plain == 'u')
            return new(nextRaw, nextRaw, true);
        string appended = current + key;
        // A new vowel group after a consonant must not inherit an earlier group's tone.
        bool sameNucleus = n.Length > 0 && Nucleus(appended).Contains(n[^1]);
        string result = tone == 0 || !sameNucleus ? appended : PlaceTone(appended, tone);
        return IsValidVietnameseToken(result) ? new(result, nextRaw, false) : new(nextRaw, nextRaw, true);
    }
}
