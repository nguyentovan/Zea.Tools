# Kiểm tra trạng thái trình bày của settings và cập nhật

Kiểm tra binding settings và cập nhật mà không tạo cửa sổ Avalonia.

<a id="chuan-bi"></a>

## Chuẩn bị

Dùng .NET 10 SDK. Chạy từ thư mục gốc repository.

<a id="chay-checks"></a>

## Chạy checks

```powershell
dotnet run --project scripts/PresentationChecks -c Release
```

Lần chạy thành công in `Passed <count> presentation checks without Avalonia or a Window.` và trả mã `0`.

Để chạy thêm kiểm tra format, startup và updater, dùng Windows, PowerShell 7 và checkout `Zea.Core` nằm cạnh repository này. Chạy lệnh sau.

```powershell
./scripts/RefactorChecks/Run.ps1 -Group all -Check @('format-fixtures', 'presentation', 'startup', 'updater')
```

Chỉ chấp nhận báo cáo runner khi `Complete` là `true` và `Status` là `PASS`.

<a id="pham-vi-kiem-tra"></a>

## Phạm vi kiểm tra

Checks bao phủ settings ban đầu, sáu thay đổi, snapshot đầy đủ, gán lại cùng giá trị, thông báo property và khôi phục qua callback. Checks cập nhật bao phủ tiêu đề, chữ nút, hiển thị nút restart, trạng thái enabled, chuyển tiếp command và phục hồi sau restart thất bại.

Project dùng source-link cho `MainWindowViewModel`, `FeatureSettings` và định nghĩa trạng thái `AppUpdater`. Project dùng Velopack và không phụ thuộc Avalonia. Checks không lưu settings, đổi đăng ký startup hoặc liên hệ server cập nhật.

Dùng [checklist UI settings](../../docs/02-kiem-chung.md#kiem-tra-cua-so-cai-dat) để xác minh binding thật, mở lại, thông báo và vòng đời. Xem [trách nhiệm thành phần](../../docs/01-kien-truc.md#settings-va-cap-nhat) để hiểu phân chia giữa view và dịch vụ.
