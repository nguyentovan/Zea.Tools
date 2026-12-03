# Kiểm tra ranh giới completion với editor

Kiểm tra phân tích ngữ cảnh editor và hủy tác vụ mà không điều khiển editor thật.

<a id="chuan-bi"></a>

## Chuẩn bị

Dùng Windows và .NET 10 SDK. Chạy từ thư mục gốc repository.

<a id="chay-checks"></a>

## Chạy checks

```powershell
dotnet run --project scripts/CompletionHostChecks -p:NuGetAudit=false
```

Lần chạy thành công in `Host context, SWT, provider failure, and cleanup checks passed.` và trả mã `0`. Assertion thất bại trả mã khác `0`.

<a id="pham-vi-kiem-tra"></a>

## Phạm vi kiểm tra

Checks xác minh thông tin connection DBeaver, phân tích tiêu đề SSMS, vùng chọn UTF-16 của SWT, hình chữ nhật con trỏ theo tọa độ vật lý, lỗi provider và hủy tác vụ đang xếp hàng hoặc đã được điều phối. Edit đã được điều phối phải dọn dẹp xong trước khi task trả về. Edit bị hủy khi còn xếp hàng không được chạy.

Checks không dùng clipboard Windows hoặc thay đổi database. Để kiểm tra giao thức schema PostgreSQL và cache, chạy lệnh sau.

```powershell
dotnet run --project scripts/PostgreSqlSchemaChecks -p:NuGetAudit=false
```

Lần chạy thành công in các dòng `PASS` và bản tổng hợp JSON có số lượng `passed`. Dùng [checklist editor thật](../../docs/02-kiem-chung.md#kiem-tra-completion-trong-editor) để kiểm tra hiển thị popup, chèn, undo và focus.
