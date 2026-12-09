# Central Hub for ChatGPT Project — v2.1

Đây là Central Hub deployment package for ChatGPT Project: bản phân phối dẫn xuất
của bộ Project hiện hành trong repository. Nguồn canonical vẫn ở
[Central Hub](https://github.com/lead21pc/ChatGPT-Creative-Workshops/tree/main/Central%20Hub).
Sửa nguồn rồi tái tạo package, không sửa bản sao và coi nó là nguồn có thẩm quyền độc lập.

Package này khác Central-Hub-Architecture-Pack (kiến trúc tham chiếu/starter) và
Central-Hub-App (ứng dụng riêng). Nó không chứa App, ImageT, archive hoặc candidate.

| Thành phần | Version |
| --- | --- |
| Hub CI / Router | 2.1 / 2.1 |
| Architecture / Catalog | 2.2 / 2.2 |
| AIS | 2.0 |
| Technical / Authoring / Food | 1.2 / 1.1 / 0.4 |
| Shopping Entry / Search | 1.3 / 1.2 |
| Media Entry / Movie / Music | 1.2 / 1.1 / 1.1 |

Version package theo active Hub CI; mỗi thành phần giữ version riêng.
Xem [cài đặt](INSTALL.md) và [cách dùng hiện hành](USAGE.md), sao nguyên byte từ
`Central Hub/How to use.md`. README/INSTALL là tài liệu phân phối, không phải control.
Tái tạo từ repository: `python -B distribution/build_central_hub_project.py`.

Đã kiểm đóng gói, byte nguồn và hợp đồng tĩnh; chưa cài hoặc kiểm chứng live bộ này
trên ChatGPT Project hay client khác trong tác vụ đóng gói. Không suy kiểm chứng App
hoặc hành vi live từ ZIP. Bằng chứng của revision trước giữ phạm vi ghi tại
[nhật ký nguồn](https://github.com/lead21pc/ChatGPT-Creative-Workshops/blob/main/Central%20Hub/RUNTIME_EVIDENCE_CHANGELOG.md).
Giấy phép: [MIT của repository](https://github.com/lead21pc/ChatGPT-Creative-Workshops/blob/main/LICENSE).
