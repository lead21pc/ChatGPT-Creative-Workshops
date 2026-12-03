using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class SemanticPackageTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"revamp-pkg-test-{Guid.NewGuid():N}");

    [Fact]
    public void DefaultLoad_PinsExpectedHead_AndSendsCoreOnly()
    {
        var loader = new SemanticPackageLoader();
        var loaded = loader.Load();

        Assert.Equal("74ea83efca906759712ccb229d9ef15f23218beb", loaded.Provenance.PackageRevision);
        Assert.Equal("skills/revamp-system/SKILL.md", loaded.Provenance.CoreSent.CanonicalPath);
        Assert.Equal(29373, loaded.Provenance.CoreSent.ByteSize);
        Assert.Equal("2aef886fa7df0c0a4943d0f3ad58d2d88bf475b20cc346bdaf3548858fb5a3ef", loaded.Provenance.CoreSent.Sha256);

        Assert.Empty(loaded.Provenance.ConditionalReferencesSent);
        Assert.Equal(4, loaded.Provenance.PackagedReferencesNotSent.Count);
        Assert.Contains("history", loaded.Provenance.PackagedReferencesNotSent);
        Assert.Contains("architecture", loaded.Provenance.PackagedReferencesNotSent);
        Assert.Contains("verification", loaded.Provenance.PackagedReferencesNotSent);
        Assert.Contains("handoff", loaded.Provenance.PackagedReferencesNotSent);
    }

    [Fact]
    public void ConditionalLoad_LoadsOnlyRequestedReference_AndTracksNotSentSeparately()
    {
        var loader = new SemanticPackageLoader();
        var loaded = loader.Load(["history"]);

        Assert.Single(loaded.Provenance.ConditionalReferencesSent);
        Assert.Equal("history", loaded.Provenance.ConditionalReferencesSent[0].Key);
        Assert.True(loaded.ConditionalReferenceTexts.ContainsKey("history"));
        Assert.Equal(3, loaded.Provenance.PackagedReferencesNotSent.Count);
        Assert.DoesNotContain("history", loaded.Provenance.PackagedReferencesNotSent);
    }

    [Fact]
    public void TamperedCoreOrMissingReference_ThrowsLoudly()
    {
        CopyDirectory(Path.Combine(AppContext.BaseDirectory, "SemanticPackage"), _tempDir);

        // Corrupt SKILL.md
        var skillPath = Path.Combine(_tempDir, "SKILL.md");
        File.AppendAllText(skillPath, "\nTAMPERED");

        var loader = new SemanticPackageLoader(_tempDir);
        Assert.Throws<SemanticPackageException>(() => loader.Load());

        // Restore SKILL.md, delete architecture reference
        File.Copy(Path.Combine(AppContext.BaseDirectory, "SemanticPackage", "SKILL.md"), skillPath, overwrite: true);
        File.Delete(Path.Combine(_tempDir, "references", "ARCHITECTURE_PREFLIGHT.md"));

        // Core still loads without architecture
        var coreOnly = loader.Load();
        Assert.Empty(coreOnly.Provenance.ConditionalReferencesSent);

        // Requesting deleted reference fails loudly
        Assert.Throws<SemanticPackageException>(() => loader.Load(["architecture"]));
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(dir, Path.Combine(dest, Path.GetFileName(dir)));
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
