using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RevampNext.Core;

public sealed class SemanticPackageException : Exception
{
    public SemanticPackageException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

public sealed record LoadedSemanticPackage(
    string CoreText,
    IReadOnlyDictionary<string, string> ConditionalReferenceTexts,
    SentPackageProvenance Provenance);

/// <summary>
/// Loads and verifies the pinned canonical Revamp semantic package byte-for-byte.
/// Distinguishes packaged resources from resources actually included in effective input.
/// </summary>
public sealed class SemanticPackageLoader
{
    public static readonly IReadOnlyList<string> ConditionalReferenceKeys =
    [
        "history",
        "architecture",
        "verification",
        "handoff"
    ];

    private sealed class ManifestDocument
    {
        public string RepositoryHead { get; set; } = string.Empty;
        public string PackageVersion { get; set; } = string.Empty;
        public List<ManifestEntry> Files { get; set; } = [];
    }

    private sealed class ManifestEntry
    {
        public string Key { get; set; } = string.Empty;
        public string CanonicalRelativePath { get; set; } = string.Empty;
        public string PackagedResourcePath { get; set; } = string.Empty;
        public long ByteSize { get; set; }
        public string Sha256 { get; set; } = string.Empty;
    }

    private readonly string _packageRoot;

    public SemanticPackageLoader(string? packageRoot = null)
    {
        _packageRoot = packageRoot ?? Path.Combine(AppContext.BaseDirectory, "SemanticPackage");
    }

    public LoadedSemanticPackage Load(IEnumerable<string>? requestedReferenceKeys = null)
    {
        var manifest = ReadAndValidateManifest();
        var byKey = manifest.Files.ToDictionary(f => f.Key, StringComparer.Ordinal);

        if (!byKey.TryGetValue("core", out var coreEntry))
        {
            throw new SemanticPackageException("Manifest thiếu tài nguyên bắt buộc 'core'.");
        }

        var (coreText, coreRecord) = LoadAndVerifyEntry(coreEntry);

        var requestedSet = (requestedReferenceKeys ?? [])
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var sentRefs = new List<SemanticResourceRecord>();
        var refTexts = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var key in requestedSet)
        {
            if (string.Equals(key, "core", StringComparison.Ordinal))
            {
                continue;
            }

            if (!byKey.TryGetValue(key, out var refEntry))
            {
                throw new SemanticPackageException($"Reference được yêu cầu '{key}' không tồn tại trong gói semantic đã ghim.");
            }

            var (text, record) = LoadAndVerifyEntry(refEntry);
            sentRefs.Add(record);
            refTexts[key] = text;
        }

        var notSent = ConditionalReferenceKeys
            .Where(k => !refTexts.ContainsKey(k))
            .ToList();

        var provenance = new SentPackageProvenance(
            PackageRevision: manifest.RepositoryHead,
            PackageVersion: manifest.PackageVersion,
            CoreSent: coreRecord,
            ConditionalReferencesSent: sentRefs,
            PackagedReferencesNotSent: notSent);

        return new LoadedSemanticPackage(coreText, refTexts, provenance);
    }

    private ManifestDocument ReadAndValidateManifest()
    {
        var manifestPath = Path.Combine(_packageRoot, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new SemanticPackageException($"Không tìm thấy manifest semantic tại '{manifestPath}'.");
        }

        ManifestDocument? manifest;
        try
        {
            var json = File.ReadAllText(manifestPath, Encoding.UTF8);
            manifest = JsonSerializer.Deserialize<ManifestDocument>(json, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
            });
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            throw new SemanticPackageException("Không đọc được manifest semantic hợp lệ.", ex);
        }

        if (manifest is null
            || string.IsNullOrWhiteSpace(manifest.RepositoryHead)
            || string.IsNullOrWhiteSpace(manifest.PackageVersion)
            || manifest.Files.Count != 5)
        {
            throw new SemanticPackageException("Manifest semantic không đầy đủ hoặc sai số lượng tài nguyên.");
        }

        var expectedKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "core", "history", "architecture", "verification", "handoff"
        };
        var actualKeys = manifest.Files.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        if (!expectedKeys.SetEquals(actualKeys))
        {
            throw new SemanticPackageException("Manifest semantic thiếu hoặc thừa key tài nguyên.");
        }

        return manifest;
    }

    private (string Text, SemanticResourceRecord Record) LoadAndVerifyEntry(ManifestEntry entry)
    {
        var relativeOsPath = entry.PackagedResourcePath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(_packageRoot, relativeOsPath));
        var normalizedRoot = Path.GetFullPath(_packageRoot);
        if (!normalizedRoot.EndsWith(Path.DirectorySeparatorChar))
        {
            normalizedRoot += Path.DirectorySeparatorChar;
        }

        if (!fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new SemanticPackageException($"Đường dẫn tài nguyên semantic thoát khỏi thư mục gói: '{entry.PackagedResourcePath}'.");
        }

        if (!File.Exists(fullPath))
        {
            throw new SemanticPackageException($"Thiếu tệp semantic '{entry.PackagedResourcePath}'.");
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(fullPath);
        }
        catch (IOException ex)
        {
            throw new SemanticPackageException($"Không đọc được tệp semantic '{entry.PackagedResourcePath}'.", ex);
        }

        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (bytes.LongLength != entry.ByteSize || !string.Equals(sha256, entry.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new SemanticPackageException(
                $"Checksum hoặc kích thước không khớp cho '{entry.PackagedResourcePath}' (expected {entry.ByteSize} bytes / {entry.Sha256}, actual {bytes.LongLength} bytes / {sha256}).");
        }

        var text = Encoding.UTF8.GetString(bytes);
        var record = new SemanticResourceRecord(
            Key: entry.Key,
            CanonicalPath: entry.CanonicalRelativePath,
            PackagedPath: entry.PackagedResourcePath,
            Sha256: sha256,
            ByteSize: bytes.LongLength);

        return (text, record);
    }
}
