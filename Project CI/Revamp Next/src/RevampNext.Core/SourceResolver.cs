using System.Text.RegularExpressions;

namespace RevampNext.Core;

public static class SourceResolver
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".md", ".txt", ".cs", ".xaml", ".json", ".xml", ".yaml", ".yml", ".csv", ".py", ".js", ".ts", ".html", ".css", ".ps1", ".csproj", ".png", ".jpg", ".jpeg" };
    public static bool Supported(string path) => Extensions.Contains(Path.GetExtension(path));
    public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    public static bool Contains(string root, string path)
    {
        root = Normalize(root); path = Normalize(path);
        return path.Equals(root, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
    public static string? Root(string? workspace, string? scope)
    {
        if (string.IsNullOrWhiteSpace(workspace)) return null;
        var root = Normalize(workspace);
        if (scope is null or "") return root;
        if (Path.IsPathRooted(scope)) throw new InvalidDataException("Phạm vi tìm kiếm phải là đường dẫn tương đối.");
        var target = Normalize(Path.Combine(root, scope));
        if (!Contains(root, target) || HasReparse(root, target)) throw new InvalidDataException("Phạm vi tìm kiếm vượt gốc hoặc đi qua liên kết.");
        return target;
    }
    public static bool HasReparse(string root, string path)
    {
        for (var current = Normalize(path); ; current = Path.GetDirectoryName(current)!)
        {
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
            if (Path.GetDirectoryName(current) is null) return false;
        }
    }
    public static List<string> Search(string? root, string query)
    {
        var result = new List<string>();
        if (root is null || !Directory.Exists(root) || HasReparse(root, root)) return result;
        var pending = new Stack<string>(); pending.Push(root);
        while (pending.TryPop(out var dir))
        {
            try
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    var attrs = File.GetAttributes(entry);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                    if ((attrs & FileAttributes.Directory) != 0)
                    {
                        if (!new[] { ".git", "bin", "obj", "artifacts" }.Contains(Path.GetFileName(entry), StringComparer.OrdinalIgnoreCase)) pending.Push(entry);
                    }
                    else if (Supported(entry) && Path.GetFileName(entry).Contains(query, StringComparison.OrdinalIgnoreCase)) result.Add(entry);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return result.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }
    public static List<string> Resolve(string? root, string mention)
    {
        if (root is null) return [];
        var normalizedMention = mention.Replace('/', Path.DirectorySeparatorChar);
        try
        {
            var path = Path.GetFullPath(Path.Combine(root, normalizedMention));
            if (!Contains(root, path) || HasReparse(root, path)) return [];
            if (normalizedMention.Contains(Path.DirectorySeparatorChar)) return File.Exists(path) ? [path] : [];
            return Search(root, mention).Where(p => Path.GetFileName(p).Equals(mention, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        catch (ArgumentException) { return []; }
        catch (NotSupportedException) { return []; }
    }
    public static List<string> Mentions(string text, string? resolverRoot = null)
    {
        var found = new List<string>(); var fenced = false;
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            var trim = line.TrimStart();
            if (trim.StartsWith("```") || trim.StartsWith("~~~")) { fenced = !fenced; continue; }
            if (fenced || trim.StartsWith('>') || Regex.IsMatch(trim, @"^(at\s|\[|\d{4}-\d\d-|\d\d:\d\d|Traceback|File\s+""|ERROR\b|WARN\b|INFO\b)", RegexOptions.IgnoreCase)) continue;
            var standalone = trim.Trim();
            var separator = standalone.IndexOfAny(['\\', '/']);
            if (separator > 0 && Supported(standalone) && !standalone.Contains('`') && !standalone.Contains('"')
                && !standalone.Contains("://") && !standalone.Contains('=') && !standalone.Contains('('))
            {
                var explicitDrive = Regex.IsMatch(standalone, @"^[A-Za-z]:[\\/]");
                var firstDirectory = resolverRoot is null ? null : Path.GetFullPath(Path.Combine(resolverRoot, standalone[..separator]));
                if (explicitDrive || (firstDirectory is not null && Contains(resolverRoot!, firstDirectory)
                    && !HasReparse(resolverRoot!, firstDirectory) && Directory.Exists(firstDirectory)))
                { found.Add(standalone); continue; }
                // A prose prefix plus a possible directory containing spaces is ambiguous.
                if (standalone[..separator].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > 2) continue;
            }
            // Quoted paths permit spaces; unquoted paths are conservative standalone tokens.
            foreach (Match match in Regex.Matches(line, "`([^`\\r\\n]+)`|\"([^\"\\r\\n]+)\"|(?<![\\w.])([^\\s`\"<>|]+)"))
            {
                var token = (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value).TrimEnd(',', ';', ')', '.', ':');
                if (Supported(token) && !token.Contains("://") && !token.Contains('=') && !token.Contains('(')) found.Add(token);
            }
        }
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
