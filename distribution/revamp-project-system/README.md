# Revamp Project System — bản phân phối v3.1.1

Đây là bản phân phối dẫn xuất của bộ Project CI/Router/AT_R hiện hành.
Nguồn canonical vẫn nằm tại `Project CI/` trong
[repository](https://github.com/lead21pc/ChatGPT-Creative-Workshops/tree/main/Project%20CI).
Package không phải nguồn có thẩm quyền độc lập. Sửa nguồn canonical rồi chạy lại
`python -B distribution/build_revamp_package.py` từ repository để tái tạo.

Dùng toàn bộ nội dung `Revamp_Project_System_CI_v3.1.md` cho Project Instructions.
Giữ nguyên cấu trúc khi copy/upload: CI ở thư mục gốc, Router và các tài liệu
trong `Revamp Project System/`, CURRENT trong `Revamp Project System/Handoffs/`.
Không đổi đường dẫn hoặc dồn mọi file vào một thư mục. Nơi nhận phải hỗ trợ
các đường dẫn này; việc tạo ZIP không cài đặt hoặc kiểm chứng khả năng nạp của nơi nhận.

Version bộ v3.1.1 độc lập với CI v3.1; Router v2.2 và AT_R v1.2
giữ version riêng. Nội dung nguồn canonical được sao nguyên byte. Bản portable skill là một nguồn song song,
không nằm trong package Project này.

CURRENT chỉ là trạng thái tiếp nối có điều kiện, không tự kích hoạt hoặc cấp quyền.
Các dẫn chiếu lịch sử/provenance tới archive, project khác và tài liệu toàn repository
được giữ nguyên trong bản sao nguồn; chúng cần repository gốc khi tra cứu và không
phải dependency vận hành được đóng kèm. Không kèm archive, tests, runtime hoặc
CURRENT của workstream khác. Chưa kiểm chứng hành vi live hoặc khả năng vận hành
trên client khác; đóng gói không phải deployment.
