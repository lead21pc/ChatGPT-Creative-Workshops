# Phân loại test sau cleanup

| Loại | Phạm vi đang giữ |
|---|---|
| CURRENT | ConversationFormationTests (ngoại trừ ca reader), EvidenceAcquisitionTests/LiveTests, ExecutionTests/LiveTests, WorkbenchTests, RuntimeSettingsTests, CredentialManagerTests, SemanticPackageTests; nhóm SourceResolver trong SharedCompatibilityTests. |
| LEGACY COMPATIBILITY | LegacyReaderTests; ca LegacyIssueBytesAndReader trong ConversationFormationTests; JSON defaults trong SharedCompatibilityTests; legacy usage trong ProviderUsageCompatibilityTests; enum/duplicate-field/sanitizer trong StoredResultValidationTests. Provider usage parser còn bảo vệ cả transport hiện hành. |
| ARCHIVE-ONLY | Snapshot nguyên byte của test Issue/Revision authoring, Host workflow, MainWindow/UI và qualification Q1–Q8 trong Source_Archive/RevampNext-Legacy/tests. Danh sách file và hash tại source-manifest.json. |
| OBSOLETE | Không dùng nhãn này để xóa test. Các behavior authoring cũ đã được quyết định loại khỏi runtime, source test vẫn được lưu. |
| UNKNOWN | Không có disposition chưa quyết định trong nhóm đã move; khả năng live còn thiếu được ghi riêng ở qualification, không đổi thành test obsolete. |

Snapshot hỗn hợp MultiProviderPhase1Tests, StandaloneRepairTests,
StructureAndContinuityTests và TokenAttributionTests vẫn giữ đầy đủ assertion gốc
trong archive. Các phần settings, resolver, JSON defaults, provider usage và
validator/sanitizer còn giá trị đã tách sang suite chính. GuiHardeningTests.OnUi
và credential fixture dùng chung được tách thành CurrentTestSupport.

245 test trước cleanup và 105 test hiện hành là hai tập khác nhau. 105/105 không
có nghĩa mọi behavior authoring đã lưu vẫn chạy trong runtime mới. Suite chính
bảo vệ M1–M4, settings và reader; archive không build mặc định và không tham chiếu
ngược vào current. Không xóa test để che failure; các lượt sandbox thất bại và
kết quả host tương ứng được giữ local.
