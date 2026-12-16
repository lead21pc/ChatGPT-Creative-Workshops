# Project Feather Core — Consolidation Index

Đọc đầy đủ chỉ mục và [92 — Sổ vấn đề hiện hành](92_OPEN_ISSUES_CURRENT.md) từ cùng một thế hệ gói khi vào các bước kiểm tra nguồn hiện hành. Dùng bảng để tìm nơi quản lý nội dung theo miền. Việc liệt kê không cấp quyền truy cập, tiếp nhận, thẩm quyền hay phụ thuộc. Mã `AFM-*` nhận dạng mô-đun. Số đầu tên file chỉ địa chỉ tài liệu.

Ngoại lệ đọc 92 cho tác vụ hẹp theo Router 6.0: discovery đã ACK cùng group closure đã kiểm chứng và ACK có thể thay lần đọc toàn sổ. Chưa chứng minh đủ phạm vi, audit rộng hoặc lỗi cấu trúc thì quay về 92 FULL_FILE. Quy tắc và quyền nguồn giữ theo Router.

## 1. Nơi quản lý theo miền

| Miền | Nguồn quản lý |
| --- | --- |
| Toàn cục và xuyên quốc gia | `01` thế giới, thiết chế và địa chính trị. `02` nền công nghệ và giao diện dịch vụ. `03` metafiction và dòng thời gian. `04` người kể chuyện, POV và hài. `05` căn tính MC4. `06` hàng không ổn định và không phận RF. |
| AetherFire | `10` hồ sơ quốc gia và khu Đông Bắc. `11` địa vị, Civil và lao động. `12` chính trị, vương triều và an ninh. `13` hệ sinh thái nghề Undie và Undi. `14` nội bộ Battlemage Academy. |
| Hoa Nguyệt | `20` hồ sơ nền, nguồn gốc. `21` văn hóa, ngôn ngữ và phục sức. `22` quốc hiệu và biểu tượng. `23` địa lý, giao thương và đối ngoại. |
| RF và Matriarch's Lament | `30` nội bộ liên hiệp RF và lịch sử vương triều thuộc miền. `40` nội bộ Matriarch's Lament và các giao diện vùng đã chốt. |

AetherFire là một quốc gia trong FTH (`PROJECT FEATHER CORE / FTH != AETHERFIRE THE COUNTRY`). Tổ chức file theo họ không xác lập bậc thẩm quyền trong thế giới. Ví dụ, `14` quản lý đào tạo nội bộ, `10` quản lý địa điểm và các cơ sở cùng site, `12` quản lý thẩm quyền chính trị. Các mệnh đề từng mô-đun có thể cần được đọc cùng nhau để trả lời phần giao diện.

## 2. Hồ sơ hỗ trợ

| Hồ sơ | Dùng khi |
| --- | --- |
| [90 — Lịch sử thiết kế](90_DESIGN_HISTORY_AND_RECONSIDERATIONS.md) | Cần giải thích yêu cầu, lỗi và quá trình đi tới thiết kế hiện hành. |
| [91 — Hòa giải và nguồn gốc quyết định](91_RECONCILIATION_RECORD.md) | Xung đột, ưu tiên, phạm vi thay thế, nguồn gốc hoặc phụ thuộc của quyết định có thể ảnh hưởng tác vụ. |
| [92 — Sổ vấn đề hiện hành](92_OPEN_ISSUES_CURRENT.md) | Nguồn khởi đầu, giữ các phần chưa chốt, hoãn, xung đột hoặc đang xem xét. |
| [93 — Chi tiết thiết kế đã rút](93_SUPERSEDED_IDEAS.md) | Yêu cầu rõ về nội dung của ý tưởng đã bị thay thế hoặc rút. |

Đọc lịch sử hoặc chi tiết cũ chỉ theo nhu cầu rõ ràng và đường truy cập được phép của Router đang dùng. Cả hai tài liệu đều nằm ngoài danh mục lore hiện hành. Khi thiếu nguồn hiện hành, phần phụ thuộc vẫn bị chặn theo Router. Hồ sơ lịch sử không dùng để thay thế nguồn bị thiếu.

<!-- BEGIN GENERATED MODULE CATALOG -->
## Runtime Module Catalog

> Derived routing index only. A row does not establish canon, authority,
> automatic admission, or dependency. Check the source header and package
> state before using a module. This table does not change the canonical
> reading order above.

| Module ID | Current source path (relative to Project Feather Core/) |
| --- | --- |
| `AFM-001` | `01_WORLD_INSTITUTIONS_GEOPOLITICS_CURRENT.md` |
| `AFM-002` | `11_STATUS_CIVIL_LABOR_CURRENT.md` |
| `AFM-003` | `13_UNDIE_SYSTEM_CURRENT.md` |
| `AFM-004` | `03_METAFICTION_CANON_TIMELINE_CURRENT.md` |
| `AFM-005` | `04_NARRATORS_POV_AND_HUMOR_CURRENT.md` |
| `AFM-006` | `05_MC4_IDENTITY_CURRENT.md` |
| `AFM-007` | `40_MATRIARCHS_LAMENT_CURRENT.md` |
| `AFM-008` | `06_STABLE_AVIATION_RF_AIRSPACE_CURRENT.md` |
| `AFM-009` | `14_BATTLEMAGE_ACADEMY_CURRENT.md` |
| `AFM-010` | `02_TECHNOLOGY_AND_PUBLIC_SERVICE_INFRASTRUCTURE_CURRENT.md` |
| `AFM-011` | `12_POLITICS_DYNASTIC_SECURITY_CURRENT.md` |
| `AFM-012` | `20_HOA_NGUYET_NATIONAL_CANON_CURRENT.md` |
| `AFM-013` | `10_AETHERFIRE_NATIONAL_CANON_CURRENT.md` |
| `AFM-014` | `30_RF_NATIONAL_CANON_CURRENT.md` |
| `AFM-015` | `21_HOA_NGUYET_CULTURE_LANGUAGE_DRESS_CURRENT.md` |
| `AFM-016` | `22_HOA_NGUYET_STATE_IDENTITY_SYMBOLS_CURRENT.md` |
| `AFM-017` | `23_HOA_NGUYET_GEOGRAPHY_TRADE_RELATIONS_CURRENT.md` |

<!-- END GENERATED MODULE CATALOG -->

## Delta Canon 2 Rumor/ML/phản quốc — nhập 27/11/2026

`01` giữ lớp Rumor và giao diện khủng hoảng. `40` §28 giữ ML ly khai/phân mảnh, chiến tranh và phong tỏa TE. `06` giữ điều chỉnh hàng không, `12` giữ hai tin đồn, áp lực gọi Elena về và phản quốc/giam giữ. `03` §14.1 giữ tri thức tại Học viện, hội tụ tử vong và can thiệp POC; `05` giữ Maylander, `14` giữ giao diện Học viện, `30` giữ tên node nhà ngoại. `91` ghi đối chiếu; `92` giữ các câu hỏi còn mở.
