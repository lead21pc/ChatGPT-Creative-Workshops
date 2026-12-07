using System.Text.Json;
using System.Text.Json.Nodes;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class TextOnlyCleanupTests
{
    // Simulate a pre-cleanup persisted issue. Never pass legacy bytes through active capture.
    internal static AttachmentRecord SeedLegacyImage(IssueStore store, Issue issue)
    {
        var path = Path.Combine(store.DataRoot, "issues", issue.IssueId, "issue.json");
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        var attachment = JsonNode.Parse("""
            {"attachmentId":"ATT-LEGACY","displayName":"old.png","originalPath":null,
             "sourceKind":"Clipboard","mediaType":"image/png","byteSize":8000000,
             "sourceSha256":null,"snapshotSha256":"LEGACY-SNAPSHOT-HASH",
             "capturedAtUtc":"2026-12-01T00:00:00+00:00","dataWasSanitized":false}
            """)!;
        json["attachments"]!.AsArray().Add(attachment);
        json["revisions"]!.AsArray().Last()!["activeAttachmentIds"]!.AsArray().Add("ATT-LEGACY");
        File.WriteAllText(path, json.ToJsonString());
        return store.LoadIssue(issue.IssueId).Attachments.Single();
    }

    private sealed class CountingAdapter : IReasonerAdapter
    {
        public string ProviderId => "openai";
        public int Captures, Invocations;
        public (string Endpoint, string RequestBodyJson) PrepareAuditCapture(ReasonerInvocationRequest request)
        { Captures++; return ("fixture", "{}"); }
        public Task<AdapterCallOutcome> InvokeAsync(ReasonerInvocationRequest request, CancellationToken cancellationToken)
        { Invocations++; return Task.FromResult(HardeningTests.Success()); }
    }

    [Fact]
    public async Task LegacySelectedImageBlocksBeforeBlobReadCapturePendingOrAnyWrite()
    {
        using var files = new StandaloneAttachmentTests();
        var store = new IssueStore(Path.Combine(files.Root, "data")); var adapter = new CountingAdapter();
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), adapter);
        var issue = await coord.CreateIssueAsync("Legacy", "Analyze", "");
        SeedLegacyImage(store, issue); // No blob exists, so a read would fail with FileNotFoundException.
        var before = File.ReadAllText(Path.Combine(store.DataRoot, "issues", issue.IssueId, "issue.json"));
        store.BeforeWrite = _ => throw new IOException("No writes allowed before legacy rejection");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => coord.SubmitReasonerCallAsync(issue.IssueId, new()));
        Assert.Contains("chỉ nhận nguồn dạng văn bản", error.Message); Assert.Contains("lưu trước khi chạy", error.Message);
        Assert.Equal(0, adapter.Captures); Assert.Equal(0, adapter.Invocations);
        Assert.Empty(store.LoadIssue(issue.IssueId).Calls); Assert.False(coord.HasActiveCall(issue.IssueId));
        Assert.Equal(before, File.ReadAllText(Path.Combine(store.DataRoot, "issues", issue.IssueId, "issue.json")));
        Assert.False(Directory.Exists(Path.Combine(store.DataRoot, "issues", issue.IssueId, "calls")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveTextWithLegacySelectionThenRemovePreservesRevisionsAndOldBlob(bool blobExists)
    {
        using var files = new StandaloneAttachmentTests();
        var store = new IssueStore(Path.Combine(files.Root, "data")); var adapter = new CountingAdapter();
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), adapter);
        var issue = await coord.CreateIssueAsync("Legacy", "Analyze", ""); var record = SeedLegacyImage(store, issue);
        var blob = store.AttachmentPath(issue.IssueId, record.AttachmentId);
        if (blobExists) { Directory.CreateDirectory(Path.GetDirectoryName(blob)!); File.WriteAllText(blob, "legacy bytes untouched"); }
        var candidate = AttachmentCapture.TextFile(issue.IssueId, files.Source("New text"));
        var selected = new[] { record.AttachmentId, candidate.Record.AttachmentId };
        var saved = await coord.SaveInputAsync(issue.IssueId, issue.Title, "Edited", "Context", [], selected, [candidate]);
        Assert.Equal("R2", saved.Issue.CurrentRevisionId);
        Assert.Equal(selected, saved.Issue.Revisions.Last().ActiveAttachmentIds);
        Assert.Equal(new[] { record.AttachmentId }, saved.Issue.Revisions[0].ActiveAttachmentIds);
        var removed = await coord.SaveInputAsync(issue.IssueId, issue.Title, "Edited", "Context", [], [candidate.Record.AttachmentId], []);
        Assert.Equal("R3", removed.Issue.CurrentRevisionId);
        Assert.Equal(selected, removed.Issue.Revisions[1].ActiveAttachmentIds);
        Assert.Equal(new[] { candidate.Record.AttachmentId }, removed.Issue.Revisions[2].ActiveAttachmentIds);
        Assert.Contains(record, removed.Issue.Attachments);
        Assert.Equal(blobExists, File.Exists(blob));
        if (blobExists) Assert.Equal("legacy bytes untouched", File.ReadAllText(blob));
        await coord.SubmitReasonerCallAsync(issue.IssueId, new());
        Assert.Equal(1, adapter.Invocations);
    }

    [Fact]
    public async Task LegacyIssueAndCallJsonRoundTripRetainsImageProvenanceAndRawRequest()
    {
        using var files = new StandaloneAttachmentTests();
        var store = new IssueStore(Path.Combine(files.Root, "data"));
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), new StandaloneRequestTests.Adapter());
        var issue = await coord.CreateIssueAsync("Legacy", "Analyze", "");
        var call = (await coord.SubmitReasonerCallAsync(issue.IssueId, new())).CallRecord;
        var image = SeedLegacyImage(store, store.LoadIssue(issue.IssueId));
        var path = Path.Combine(store.DataRoot, "issues", issue.IssueId, "calls", call.CallId + ".json");
        var oldJson = JsonNode.Parse(File.ReadAllText(path))!;
        const string rawRequest = "{\"input\":[{\"type\":\"input_image\",\"image_url\":\"data:image/png;base64,AQID\"}]}";
        oldJson["effectiveInput"]!["requestBodyJson"] = rawRequest;
        oldJson["effectiveInput"]!["includedAttachments"] = JsonNode.Parse("""
            [{"attachmentId":"ATT-LEGACY","displayName":"old.png","sourceKind":"Clipboard",
              "mediaType":"image/png","snapshotByteSize":8000000,"sourceSha256":null,
              "snapshotSha256":"LEGACY-SNAPSHOT-HASH","dataWasSanitized":false,"deliveryKind":"Image","partIndex":2}]
            """);
        File.WriteAllText(path, oldJson.ToJsonString());
        var view = await coord.OpenIssueAsync(issue.IssueId);
        Assert.Equal(image, Assert.Single(view.Issue.Attachments));
        store.SaveIssue(view.Issue); store.SaveCall(issue.IssueId, Assert.Single(view.CallRecords));
        var reread = new IssueStore(store.DataRoot).LoadIssue(issue.IssueId);
        Assert.Equal(image, Assert.Single(reread.Attachments));
        Assert.Equal(AttachmentSourceKind.Clipboard, reread.Attachments[0].SourceKind);
        var capture = store.TryLoadCall(issue.IssueId, call.CallId)!.EffectiveInput;
        var included = Assert.Single(capture.IncludedAttachments!);
        Assert.Equal("Image", included.DeliveryKind); Assert.Equal(2, included.PartIndex);
        Assert.Equal(8000000, included.SnapshotByteSize); Assert.Equal(image.SnapshotSha256, included.SnapshotSha256);
        Assert.Null(included.SourceSha256); Assert.Equal("image/png", included.MediaType);
        Assert.Equal(AttachmentSourceKind.Clipboard, included.SourceKind); Assert.Equal(rawRequest, capture.RequestBodyJson);
        Assert.Equal(call.EffectiveInput.ContextSegments, capture.ContextSegments);
        Assert.False(File.Exists(store.AttachmentPath(issue.IssueId, image.AttachmentId)));
    }

    [Fact]
    public async Task UnsupportedCandidateRejectsEntireSaveBeforeWritingAnyArtifact()
    {
        using var files = new StandaloneAttachmentTests(); var store = new IssueStore(Path.Combine(files.Root, "data"));
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), new StandaloneRequestTests.Adapter());
        var issue = await coord.CreateIssueAsync("Text only", "Analyze", "");
        var text = AttachmentCapture.TextFile(issue.IssueId, files.Source("text sibling"));
        var bytes = new byte[] { 1, 2, 3 };
        var image = new CandidateSnapshot(issue.IssueId, new("ATT-NEW", "new.png", null, AttachmentSourceKind.Clipboard,
            "image/png", bytes.Length, null, AttachmentCapture.Hash(bytes), DateTimeOffset.UtcNow, false), bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => coord.SaveInputAsync(issue.IssueId, issue.Title, "Edited", "", [],
            [text.Record.AttachmentId, image.Record.AttachmentId], [text, image]));
        Assert.Empty(store.LoadIssue(issue.IssueId).Attachments); Assert.Equal("R1", store.LoadIssue(issue.IssueId).CurrentRevisionId);
        Assert.False(Directory.Exists(Path.Combine(store.DataRoot, "issues", issue.IssueId, "attachments")));
    }

    [Theory]
    [InlineData("png")]
    [InlineData("jpg")]
    [InlineData("JPEG")]
    public async Task RejectNewImageBeforeCaptureArtifactOrIssueMutationAndExcludeResolver(string extension)
    {
        using var files = new StandaloneAttachmentTests();
        var store = new IssueStore(Path.Combine(files.Root, "data"));
        using var coord = new IssueCoordinator(store, new(), new HardeningTests.Cred(), new StandaloneRequestTests.Adapter());
        var issue = await coord.CreateIssueAsync("Text only", "Analyze", "");
        // Even UTF-8 contents cannot make an image extension an active source.
        var path = files.Source("not an active text source", "new." + extension);
        var issuePath = Path.Combine(store.DataRoot, "issues", issue.IssueId, "issue.json");
        var before = File.ReadAllBytes(issuePath);
        Assert.Contains("chỉ nhận nguồn dạng văn bản", Assert.Throws<InvalidDataException>(() => AttachmentCapture.TextFile(issue.IssueId, path)).Message);
        Assert.False(SourceResolver.Supported(path)); Assert.Empty(SourceResolver.Search(files.Root, "new."));
        Assert.Empty(SourceResolver.Resolve(files.Root, Path.GetFileName(path)));
        Assert.Empty(SourceResolver.Mentions("Read `" + path + "`"));
        Assert.Equal(before, File.ReadAllBytes(issuePath));
        Assert.Empty(store.LoadIssue(issue.IssueId).Attachments);
        Assert.False(Directory.Exists(Path.Combine(store.DataRoot, "issues", issue.IssueId, "attachments")));
        File.Delete(path);
        Assert.Throws<InvalidDataException>(() => AttachmentCapture.TextFile(issue.IssueId, path)); // Rejection precedes binary read.
    }
}
