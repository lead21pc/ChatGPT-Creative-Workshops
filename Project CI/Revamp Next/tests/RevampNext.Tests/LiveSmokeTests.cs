using System.Text;
using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

[Trait("Category", "LiveSmoke")]
public sealed class LiveSmokeTests : IDisposable
{
    private readonly string _dataRoot = Path.Combine(Path.GetTempPath(), $"revamp-live-smoke-{Guid.NewGuid():N}");

    [Fact]
    public async Task LiveSmoke_NoDesignNeeded_Unknown_And_ReopenWithCorrection()
    {
        var credStore = new WindowsCredentialManagerStore();
        var config = new AppConfig(); // ProviderId="openai", ConfiguredModelId="gpt-6.1-sol", CredentialTargetName="RevampNext:openai"
        var secret = credStore.ReadSecret(config.CredentialTargetName);
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException($"Chưa có API key tại Windows Credential Manager target '{config.CredentialTargetName}'.");
        }

        var store1 = new IssueStore(_dataRoot);
        using var adapter1 = new OpenAiResponsesAdapter(credStore);
        using var coord1 = new IssueCoordinator(store1, new SemanticPackageLoader(), credStore, adapter1);

        // 1. NO_DESIGN_NEEDED smoke case
        var noDesignIssue = await coord1.CreateIssueAsync(
            title: "Smoke 1: Ý tưởng chia nhỏ file config không có lỗi thực tế",
            problemStatement: "Tôi đang nghĩ có nên tách file config.json nhỏ (hiện chỉ có 6 field và chưa từng gây lỗi hay xung đột) thành một plugin registry đa tầng với schema validator riêng cho tương lai không?",
            suppliedContext: "Ứng dụng desktop cá nhân chỉ dùng 1 provider, file config.json 6 dòng đang hoạt động ổn định, không có lỗi đọc/ghi hoặc nhu cầu plugin.");

        var r1 = await coord1.SubmitReasonerCallAsync(noDesignIssue.IssueId, config);
        Assert.Equal(CallStatus.Completed, r1.CallRecord.Status);
        Assert.True(r1.WasPromotedToCurrent);
        Assert.NotNull(r1.Result);
        Assert.Equal(ConclusionType.NO_DESIGN_NEEDED, r1.Result!.WorkProduct.CurrentConclusion);

        // 2. UNKNOWN smoke case
        var unknownIssue = await coord1.CreateIssueAsync(
            title: "Smoke 2: Thiếu bằng chứng nguyên nhân gốc",
            problemStatement: "Hãy xác định chắc chắn nguyên nhân gốc làm API timeout hôm qua và kết luận xem có cần đổi kiến trúc lưu trữ không.",
            suppliedContext: "Không có log lỗi, không có thời gian đo, không có stack trace hay thông số mạng nào được cung cấp.");

        var r2 = await coord1.SubmitReasonerCallAsync(unknownIssue.IssueId, config);
        Assert.Equal(CallStatus.Completed, r2.CallRecord.Status);
        Assert.True(r2.WasPromotedToCurrent);
        Assert.NotNull(r2.Result);
        Assert.Equal(ConclusionType.UNKNOWN, r2.Result!.WorkProduct.CurrentConclusion);

        // 3. Reopen + Correction smoke case
        var reopenIssue = await coord1.CreateIssueAsync(
            title: "Smoke 3: Kiểm tra nối tiếp sau khi đóng và mở lại",
            problemStatement: "Đánh giá xem lỗi mất trạng thái sau khi restart app có phải do thiếu database server không.",
            suppliedContext: "Chưa có log chi tiết về cách lưu file hiện tại.");

        var firstCall = await coord1.SubmitReasonerCallAsync(reopenIssue.IssueId, config);
        Assert.Equal(CallStatus.Completed, firstCall.CallRecord.Status);

        // Simulate closing and reopening application with fresh IssueStore & IssueCoordinator
        var store2 = new IssueStore(_dataRoot);
        using var adapter2 = new OpenAiResponsesAdapter(credStore);
        using var coord2 = new IssueCoordinator(store2, new SemanticPackageLoader(), credStore, adapter2);

        var reopened = await coord2.OpenIssueAsync(reopenIssue.IssueId);
        Assert.Equal("R1", reopened.Issue.CurrentRevisionId);
        Assert.NotNull(reopened.CurrentResult);

        await coord2.AddCorrectionAsync(
            reopenIssue.IssueId,
            "Đính chính từ User: App đã dùng AtomicFileStore ghi temp + Flush(true) + File.Move. Lỗi thực tế xảy ra chỉ vì một caller quên gọi SaveIssue() sau khi cập nhật thuộc tính.");

        var secondCall = await coord2.SubmitReasonerCallAsync(reopenIssue.IssueId, config);
        Assert.Equal(CallStatus.Completed, secondCall.CallRecord.Status);
        Assert.True(secondCall.WasPromotedToCurrent);
        Assert.NotNull(secondCall.Result);
        Assert.Equal("R2", secondCall.Result!.InputRevisionId);
        Assert.Contains("COR-1", secondCall.CallRecord.EffectiveInput.IncludedCorrectionIds);
        Assert.Equal(firstCall.Result!.ResultId, secondCall.CallRecord.EffectiveInput.IncludedHistoricalResultId);

        // Verify zero secret leakage on disk
        foreach (var file in Directory.EnumerateFiles(_dataRoot, "*", SearchOption.AllDirectories))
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
