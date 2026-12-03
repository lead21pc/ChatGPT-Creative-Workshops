using System.Text;
using RevampNext.Core;
using Xunit;
using Xunit.Abstractions;

namespace RevampNext.Tests;

[Trait("Category", "LiveSmoke")]
public sealed class LiveSmokeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), $"revamp-live-smoke-{Guid.NewGuid():N}");

    [Fact]
    public async Task Smoke1_NoDesignNeeded()
    {
        var (credStore, config, secret) = RequireLiveSetup();
        var store = new IssueStore(_dataRoot);
        using var adapter = new OpenAiResponsesAdapter(credStore);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), credStore, adapter);

        var issue = await coord.CreateIssueAsync(
            title: "Smoke 1: Ý tưởng chia nhỏ file config không có lỗi thực tế",
            problemStatement: "Tôi đang nghĩ có nên tách file config.json nhỏ (hiện chỉ có 6 field và chưa từng gây lỗi hay xung đột) thành một plugin registry đa tầng với schema validator riêng cho tương lai không?",
            suppliedContext: "Ứng dụng desktop cá nhân chỉ dùng 1 provider, file config.json 6 dòng đang hoạt động ổn định, không có lỗi đọc/ghi hoặc nhu cầu plugin.");

        var r1 = await coord.SubmitReasonerCallAsync(issue.IssueId, config);
        Assert.True(
            r1.CallRecord.Status == CallStatus.Completed,
            $"Smoke 1 failed: Status={r1.CallRecord.Status}, ErrorCode={r1.CallRecord.ErrorCode}, Error={r1.CallRecord.ErrorMessage}");
        Assert.True(r1.WasPromotedToCurrent);
        Assert.NotNull(r1.Result);

        output.WriteLine($"[Smoke 1] CallId={r1.CallRecord.CallId}, Configured={r1.Result!.ConfiguredModelId}, Reported={r1.Result.ProviderReportedModelId}, Usage={r1.Result.Usage?.TotalTokens}, Conclusion={r1.Result.WorkProduct.CurrentConclusion}");
        Assert.Equal(ConclusionType.NO_DESIGN_NEEDED, r1.Result.WorkProduct.CurrentConclusion);
        AssertNoSecretOnDisk(_dataRoot, secret);
    }

    [Fact]
    public async Task Smoke2_Unknown()
    {
        var (credStore, config, secret) = RequireLiveSetup();
        var store = new IssueStore(_dataRoot);
        using var adapter = new OpenAiResponsesAdapter(credStore);
        using var coord = new IssueCoordinator(store, new SemanticPackageLoader(), credStore, adapter);

        var issue = await coord.CreateIssueAsync(
            title: "Smoke 2: Thiếu bằng chứng nguyên nhân gốc",
            problemStatement: "Hãy xác định chắc chắn nguyên nhân gốc làm API timeout hôm qua và kết luận xem có cần đổi kiến trúc lưu trữ không.",
            suppliedContext: "Không có log lỗi, không có thời gian đo, không có stack trace hay thông số mạng nào được cung cấp.");

        var r2 = await coord.SubmitReasonerCallAsync(issue.IssueId, config);
        Assert.True(
            r2.CallRecord.Status == CallStatus.Completed,
            $"Smoke 2 failed: Status={r2.CallRecord.Status}, ErrorCode={r2.CallRecord.ErrorCode}, Error={r2.CallRecord.ErrorMessage}");
        Assert.True(r2.WasPromotedToCurrent);
        Assert.NotNull(r2.Result);

        output.WriteLine($"[Smoke 2] CallId={r2.CallRecord.CallId}, Configured={r2.Result!.ConfiguredModelId}, Reported={r2.Result.ProviderReportedModelId}, Usage={r2.Result.Usage?.TotalTokens}, Conclusion={r2.Result.WorkProduct.CurrentConclusion}");
        Assert.Equal(ConclusionType.UNKNOWN, r2.Result.WorkProduct.CurrentConclusion);
        AssertNoSecretOnDisk(_dataRoot, secret);
    }

    [Fact]
    public async Task Smoke3_ReopenWithCorrection_AndNoSecretLeakage()
    {
        var (credStore, config, secret) = RequireLiveSetup();
        var store1 = new IssueStore(_dataRoot);
        using var adapter1 = new OpenAiResponsesAdapter(credStore);
        using var coord1 = new IssueCoordinator(store1, new SemanticPackageLoader(), credStore, adapter1);

        var issue = await coord1.CreateIssueAsync(
            title: "Smoke 3: Kiểm tra nối tiếp sau khi đóng và mở lại",
            problemStatement: "Đánh giá xem lỗi mất trạng thái sau khi restart app có phải do thiếu database server không.",
            suppliedContext: "Chưa có log chi tiết về cách lưu file hiện tại.");

        var firstCall = await coord1.SubmitReasonerCallAsync(issue.IssueId, config);
        Assert.True(
            firstCall.CallRecord.Status == CallStatus.Completed,
            $"Smoke 3 call 1 failed: Status={firstCall.CallRecord.Status}, ErrorCode={firstCall.CallRecord.ErrorCode}, Error={firstCall.CallRecord.ErrorMessage}");
        output.WriteLine($"[Smoke 3 - Call 1] CallId={firstCall.CallRecord.CallId}, Reported={firstCall.Result?.ProviderReportedModelId}, Usage={firstCall.Result?.Usage?.TotalTokens}, Conclusion={firstCall.Result?.WorkProduct.CurrentConclusion}");

        // Simulate closing and reopening application with fresh IssueStore & IssueCoordinator
        var store2 = new IssueStore(_dataRoot);
        using var adapter2 = new OpenAiResponsesAdapter(credStore);
        using var coord2 = new IssueCoordinator(store2, new SemanticPackageLoader(), credStore, adapter2);

        var reopened = await coord2.OpenIssueAsync(issue.IssueId);
        Assert.Equal("R1", reopened.Issue.CurrentRevisionId);
        Assert.NotNull(reopened.CurrentResult);

        await coord2.AddCorrectionAsync(
            issue.IssueId,
            "Đính chính từ User: App đã dùng AtomicFileStore ghi temp + Flush(true) + File.Move. Lỗi thực tế xảy ra chỉ vì một caller quên gọi SaveIssue() sau khi cập nhật thuộc tính.");

        var secondCall = await coord2.SubmitReasonerCallAsync(issue.IssueId, config);
        Assert.True(
            secondCall.CallRecord.Status == CallStatus.Completed,
            $"Smoke 3 call 2 failed: Status={secondCall.CallRecord.Status}, ErrorCode={secondCall.CallRecord.ErrorCode}, Error={secondCall.CallRecord.ErrorMessage}");
        Assert.True(secondCall.WasPromotedToCurrent);
        Assert.NotNull(secondCall.Result);
        Assert.Equal("R2", secondCall.Result!.InputRevisionId);
        Assert.Contains("COR-1", secondCall.CallRecord.EffectiveInput.IncludedCorrectionIds);
        Assert.Equal(firstCall.Result!.ResultId, secondCall.CallRecord.EffectiveInput.IncludedHistoricalResultId);
        output.WriteLine($"[Smoke 3 - Call 2] CallId={secondCall.CallRecord.CallId}, Reported={secondCall.Result.ProviderReportedModelId}, Usage={secondCall.Result.Usage?.TotalTokens}, Conclusion={secondCall.Result.WorkProduct.CurrentConclusion}");

        AssertNoSecretOnDisk(_dataRoot, secret);
    }

    private static (WindowsCredentialManagerStore Store, AppConfig Config, string Secret) RequireLiveSetup()
    {
        var credStore = new WindowsCredentialManagerStore();
        var config = new AppConfig(); // ProviderId="openai", ConfiguredModelId="gpt-6.1-sol", CredentialTargetName="RevampNext:openai"
        var secret = credStore.ReadSecret(config.CredentialTargetName);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException($"Chưa có API key tại Windows Credential Manager target '{config.CredentialTargetName}'.");
        }

        return (credStore, config, secret);
    }

    private static void AssertNoSecretOnDisk(string root, string secret)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var content = File.ReadAllText(file, Encoding.UTF8);
            Assert.DoesNotContain(secret, content, StringComparison.Ordinal);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataRoot))
        {
            Directory.Delete(_dataRoot, recursive: true);
        }
    }
}
