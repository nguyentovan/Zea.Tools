# Zea.Tools

Bộ công cụ hỗ trợ thao tác trên Windows và xử lý SQL. Ứng dụng `Zea.Tweakr` chạy ở khay hệ thống, tích hợp với File Explorer, SSMS và DBeaver.

## Tính năng

| Phím tắt | Chức năng |
| --- | --- |
| **Win+E** | Mở File Explorer hoặc thêm tab vào cửa sổ hiện có. |
| **Ctrl+K, Ctrl+Y** | Định dạng SQL đang chọn trong SSMS hoặc DBeaver. |
| **Ctrl+K, Ctrl+G** | Chuyển log iBatis đang chọn thành SQL, rồi định dạng nếu tính năng được bật. |
| **Ctrl+Space** | Mở gợi ý SQL trong SSMS hoặc DBeaver khi Sql Completion được bật. |
| **Ctrl+K, Ctrl+R** | Lấy schema từ tab SSMS hoặc PostgreSQL trong DBeaver đang kết nối để cập nhật cache gợi ý. |

Mở **Cài đặt** từ biểu tượng khay hệ thống để bật hoặc tắt từng chức năng. Với phím tắt SQL hai bước, giữ **Ctrl**, nhấn **K**, rồi nhấn **Y**, **G** hoặc **R**. Xem [hướng dẫn Sql Completion](docs/Zea.Tweakr.md#sql-completion) để cập nhật cache schema và chọn gợi ý.

Các công cụ `Zea.SqlFormat` và `Zea.SqlLogConvert` cũng có thể chạy độc lập qua dòng lệnh. Formatter hiện hỗ trợ T-SQL và PostgreSQL, không cần kết nối cơ sở dữ liệu. Các dialect khác chỉ được bổ sung sau khi có kiểm thử xác nhận.

## Tải bản portable

Tải `Zea.Tweakr.App-stable-Portable.zip` từ [GitHub Releases](https://github.com/nguyentovan/Zea.Tools/releases/latest), giải nén toàn bộ rồi chạy `Zea.Tweakr.exe` ở thư mục gốc. Gói dành cho Windows x64, có sẵn .NET Runtime và tự tải bản cập nhật mới.

Xem [hướng dẫn chạy, cập nhật và phát hành](docs/releases.md) để giữ đúng cấu trúc portable và tạo shortcut.

## Chạy từ mã nguồn

Yêu cầu Windows và .NET 10 SDK. Chạy từ thư mục gốc repository.

```powershell
dotnet run --project src/Zea.Tweakr
```

## Build bản portable

```powershell
./scripts/Build-Release.ps1 -Version 0.1.0
```

Kết quả nằm trong `artifacts/releases/0.1.0/Releases`. Script yêu cầu PowerShell 7 và dùng Velopack đã ghim phiên bản để tạo ZIP portable cùng feed cập nhật. Xem [quy trình phát hành](docs/releases.md).

## Cấu trúc repository

| Thư mục | Nội dung |
| --- | --- |
| `src/` | Mã ứng dụng và thư viện. |
| `scripts/` | Build, đóng gói, các bộ checks cho CI và công cụ đo hiệu năng. |
| `tests/` | Bộ test và corpus cục bộ của người phát triển. Toàn bộ thư mục nằm ngoài Git. |
| `docs/` | Hướng dẫn sử dụng, phát triển và quyết định thiết kế. |
| `artifacts/` | Đầu ra sinh ra khi chạy kiểm thử, đo và đóng gói. Git bỏ qua. |
| `.worktrees/` | Checkout phụ do Git quản lý, được bỏ qua ở checkout chính. |

Các checks và fixture cần cho CI được theo dõi trong `scripts/`. Xem [hướng dẫn chạy checks](scripts/RefactorChecks/README.md) để kiểm thử từ một checkout mới.

Đầu ra được gom theo `artifacts/tests/`, `artifacts/performance/`, `artifacts/verification/` và `artifacts/releases/`. Dependency cục bộ dùng `artifacts/tools/`. Git bỏ qua toàn bộ `tests/`, `artifacts/` và `.worktrees/`.

## Tài liệu

- [Ứng dụng Windows](docs/Zea.Tweakr.md).
- [Chuyển log và định dạng SQL](docs/sql-tools.md).
- [Bản portable, cập nhật và phát hành](docs/releases.md).
- [Kiến trúc và trách nhiệm các thành phần](docs/architecture.md).
- [Kiểm thử và phạm vi kiểm chứng](docs/verification.md).

## Giấy phép

`Zea.SqlFormat` sử dụng [GNU AGPL v3.0](LICENSE). Xem [phạm vi giấy phép và thành phần bên thứ ba](docs/licensing.md).
