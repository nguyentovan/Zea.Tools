# Kiểm tra cập nhật portable

Kiểm tra tải portable, xác minh gói, áp dụng cập nhật, restart và giữ settings bằng chương trình thăm dò chạy riêng.

<a id="chuan-bi"></a>

## Chuẩn bị

Dùng Windows, PowerShell 7 và .NET 10 SDK. Chạy từ thư mục gốc repository.

<a id="chay-chuong-trinh-tham-do"></a>

## Chạy chương trình thăm dò

Khôi phục CLI Velopack đã ghim, rồi chạy script.

```powershell
dotnet tool restore
./scripts/update-smoke/Verify-PortableUpdate.ps1
```

Lần chạy thành công in `PASS Portable update 0.0.1 to 0.0.2` cùng hash settings và thư mục bằng chứng. Lỗi trả mã khác `0`.

Đọc `result.json`, `events.jsonl`, log gói và hash snapshot source trong thư mục bằng chứng. Đầu ra mặc định ở `artifacts/tests/update-smoke/<run>`. Giữ các file này cùng nhau khi lưu kết quả CI.

<a id="pham-vi-kiem-tra"></a>

## Phạm vi kiểm tra

Script build `Zea.Tweakr.UpdateSmoke` với `AppUpdater.cs` production và bộ quản lý cập nhật Velopack thật. Chương trình thăm dò dùng danh tính gói production. File giải nén, gói và settings nằm trong thư mục chạy riêng.

Chương trình kiểm tra cấu trúc portable đã giải nén, kết quả không có cập nhật, feed mạng không truy cập được, file tải hỏng cùng kích thước, tải thành công, áp dụng có đóng ứng dụng và restart sang assembly mới. Chương trình so sánh chính xác byte của dữ liệu settings đánh dấu trước và sau restart. Kiểm tra hash source từ chối lần chạy nếu updater production thay đổi trong lúc test.

Chương trình không tạo installer hoặc shortcut, và không xác minh UI hay vòng đời shutdown của ứng dụng production. Dùng [checklist ứng dụng](../../docs/02-kiem-chung.md#kiem-tra-portable-va-cap-nhat) khi thay đổi các hành vi đó.

<a id="doi-dau-ra-hoac-timeout"></a>

## Đổi đầu ra hoặc timeout

| Tham số | Mặc định | Mục đích |
| --- | --- | --- |
| `-OutputDirectory` | `artifacts/tests/update-smoke` | Thư mục cha chứa thư mục mới của lần chạy. |
| `-PackagesDirectory` | `artifacts/tests/update-smoke-packages` | Cache NuGet. |
| `-TimeoutSeconds` | `180` | Thời hạn chờ kết quả restart. |

Mỗi lần chạy dùng thư mục mới và giữ nguyên bằng chứng trước đó.
