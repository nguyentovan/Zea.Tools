# Ghi số đo ban đầu cho engine gợi ý SQL

Ghi chi phí API `Complete`, `Prepare` và `TryFilter` sau warmup cho một bản build production. Công cụ không so sánh với bản thay đổi hoặc đo độ trễ từ phím bấm tới popup.

<a id="chuan-bi"></a>

## Chuẩn bị

- Windows x64, PowerShell 7 và .NET 10 SDK.
- Package NuGet, runtime pack win-x64 và các pack ReadyToRun đã có trong cache. Bước restore tắt các nguồn package.
- Cache package hiện có tại `../packages`, hoặc cache truyền qua `-PackagesPath`.
- Git HEAD hợp lệ và source không đổi trong suốt lần chạy.

Chạy lệnh từ thư mục gốc repository.

<a id="xac-minh-workload"></a>

## Xác minh workload

```powershell
./scripts/CompletionLatencyChecks/Run.ps1 -ValidateOnly
```

Script publish executable Release cùng dependency production `Zea.Sql.Core`. Đầu ra là self-contained win-x64, ReadyToRun, không trim và gồm nhiều file.

Lần chạy thành công in `Artifacts saved in` cùng thư mục đầu ra. Đọc `manifest.json` trong thư mục đó. Yêu cầu `Complete: true` và `Status: VALIDATION_ONLY`. Chế độ này không ghi thời gian.

<a id="ghi-thoi-gian"></a>

## Ghi thời gian

```powershell
./scripts/CompletionLatencyChecks/Run.ps1 -Runs 7 -WarmupCycles 3 -TargetMilliseconds 200 -MaximumCycles 512
```

Dùng thư mục `latency-*` mới nằm trực tiếp dưới `artifacts/performance/sql-completion` cho mỗi lần chạy. Script tự chọn thư mục này theo mặc định. Để chọn cache, thêm `-PackagesPath <cache-directory>`.

Yêu cầu `Complete: true`, `Status: VALIDATED_BASELINE` và `SourceChanged: false` trong `manifest.json`. `PerformanceVerdict` giữ giá trị `INCONCLUSIVE` vì lần chạy không so sánh với bản thay đổi.

<a id="doc-dau-ra"></a>

## Đọc đầu ra

| File | Mục đích |
| --- | --- |
| `results.json` | Đọc xác minh fixture, mẫu API, bộ đếm cấp phát và tổng hợp các lượt đo. |
| `manifest.json` | Kiểm tra trạng thái hoàn tất, trạng thái chạy, HEAD, thay đổi cục bộ, SDK và xác minh source. |
| `sources-before.json`, `sources-after.json` | Xác định source được đo, kể cả thay đổi chưa commit. |
| `published-files.json` | Xác định binary đã publish bằng hash. |
| `build.command.json`, `run.command.json` | Xem các mảng đối số lệnh đã chạy. |
| `build.log`, `run.log` và log stderr | Chẩn đoán lỗi build hoặc workload. |
| `machine-before.json`, `machine-after.json` | Kiểm tra CPU, bộ nhớ, tiến trình desktop đã quan sát và trường snapshot không đọc được. |

Đọc trung vị và khoảng nhỏ nhất tới lớn nhất của trung bình các lượt đo, tính bằng mili giây, cùng số byte API cấp phát trên mỗi lời gọi hoàn tất. Các giá trị này không phải percentile của từng sự kiện. CPU tiến trình trong snapshot máy là giá trị tích lũy, không phải mức sử dụng CPU theo thời gian.

<a id="xac-minh-pham-vi-ket-qua"></a>

## Xác minh phạm vi kết quả

Trước khi dùng số đo ban đầu, xác nhận các thông tin sau trong báo cáo.

- Cả bốn fixture đều đạt. Mỗi dialect T-SQL và PostgreSQL dùng catalog có 72 và 4096 cột, một relation và tiền tố alias có dấu phân cách.
- Mỗi từ trong chuỗi thao tác gõ và xóa cố định tạo đúng số candidate và checksum đã xác minh. Workload so sánh edit, label, detail, kind, filter text, score và vị trí con trỏ.
- `Complete` dùng request mới, `TryFilter` dùng lại session đã chuẩn bị và `Prepare` đọc batch đầu của session mới với tiến trình và cache cú pháp đã warmup.
- Mỗi API có ít nhất bảy lượt đo. Mặc định có ba chu kỳ warmup. Các lời gọi thăm dò chọn số chu kỳ để đạt khoảng 200 mili giây công việc API, tối đa 512 chu kỳ. Thứ tự API luân phiên giữa các lượt.
- Bộ đo thời gian API loại trừ tạo request, tạo catalog, xác minh và checksum kết quả. `ApiAllocatedBytes` loại trừ tính checksum. Bộ đếm CPU, cấp phát và GC của toàn vòng lặp bao gồm xác minh và checksum.
- Bộ đếm cấp phát chỉ tính thread hiện tại. Workload đồng bộ không đổi thread. Đối chứng cấp phát không edit, chạy ngoài phép đo thời gian, không áp đặt giới hạn cấp phát.
- Fingerprint source trước và sau lần chạy khớp nhau. Executable ghi hash assembly engine và checks thực tế.

Fixture không bao phủ tài liệu lớn, join, truy vấn schema thật hoặc mọi vai trò completion. Executable được đo không chạy đọc editor, dispatcher, bố cục popup, render, database hoặc mạng.

Để kết luận tăng tốc, cần bản thay đổi, các lượt đo cùng khối lượng công việc, thứ tự build luân phiên, kiểm tra lặp lại và profile thao tác gây giới hạn. Đo riêng độ trễ popup, startup, settings, shutdown, refresh schema và idle CPU. Giữ snapshot máy vì hoạt động desktop có thể ảnh hưởng thời gian.
