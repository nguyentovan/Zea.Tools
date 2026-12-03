# Kiểm chứng thay đổi

Chọn bộ kiểm tra theo phần mã đã thay đổi. Kết quả của lần chạy chỉ áp dụng cho input và source snapshot được ghi trong báo cáo.

<a id="dieu-kien"></a>

## Điều kiện

- Windows, PowerShell 7 và .NET 10 SDK.
- Repository `Zea.Core` nằm cạnh `Zea.Tools` để build solution và desktop UI.
- Chạy lệnh từ thư mục gốc `Zea.Tools`.
- Dừng sửa source trong lúc runner chụp fingerprint hoặc chạy checks.

<a id="chay-bo-checks-duoc-theo-doi-trong-git"></a>

## Chạy bộ checks được theo dõi trong Git

1. Chạy các project và fixture trong `scripts/`.

	```powershell
	./scripts/RefactorChecks/Run.ps1 -Group all -Check @('format-fixtures', 'completion', 'grammar', 'policy', 'prediction', 'host', 'schema', 'postgres-schema', 'native', 'presentation', 'startup', 'updater')
	```

2. Chạy các kiểm tra của runner và các expectation cố ý sai.

	```powershell
	./scripts/RefactorChecks/Test-Harness.ps1
	```

3. Đọc `report.json` trong thư mục đầu ra được lệnh in ra. Với `Run.ps1`, chỉ chấp nhận kết quả có `Complete: true` và `Status: PASS`.

Runner trả mã `0` cho PASS, `1` cho FAIL và `2` cho BLOCKED. Bộ chọn trên không cần corpus trong `tests/`. Startup checks tạo rồi xóa một Registry subkey thử nghiệm riêng. Xem [tham số, log và báo cáo của runner](../scripts/RefactorChecks/README.md).

<a id="chay-corpus-cuc-bo"></a>

## Chạy corpus cục bộ

1. Cung cấp bộ dữ liệu gốc trong `tests/` và các dependency Python được runner yêu cầu.
2. Chạy toàn bộ registry.

	```powershell
	./scripts/RefactorChecks/Run.ps1 -Group all
	```

3. Kiểm tra `FullGroup: true`, `Complete: true` và `Status: PASS` trong `report.json`.

Toàn bộ `tests/` bị Git bỏ qua. Full converter regression cần archive gốc `tests/Zea.SqlLogConvert/tsql/ConvertCorpus.log.gz`. Khi thiếu input, giữ kết quả BLOCKED. Không tạo archive thay thế hoặc sửa expected output để bỏ qua dữ liệu thiếu.

<a id="kiem-tra-cua-so-cai-dat"></a>

## Kiểm tra cửa sổ cài đặt

1. Chạy kiểm tra Headless/Skia trên form thật, popup gợi ý, tiến độ schema và notification với callback giả lập.

	```powershell
	./scripts/UiChecks/Verify.ps1
	```

2. Kiểm tra `ui-checks.log`, `snapshots.json`, `sidebar-states.json` và ảnh trong `artifacts/verification/core-ui-migration/checks`. Lần chạy thành công có dòng `PASS actual settings form` cùng mô tả phạm vi. Thư mục `auxiliary/` chứa ảnh sáng, tối và `states.json` cho popup, sáu giai đoạn schema, bốn loại thông báo và tự đóng. Popup headless dùng overlay vì nền tảng này không tạo popup native; kiểm tra focus native riêng trên Windows.
3. Mở ứng dụng để kiểm tra vòng đời thật.

	```powershell
	dotnet run --project src/Zea.Tweakr -- --settings
	```

4. Kiểm tra hai tab, sidebar, thay đổi tùy chọn, đóng rồi mở lại cửa sổ và thông báo. Tùy chọn phải giữ đúng giá trị sau khi mở lại.
5. Với designer, xác nhận preview dùng cùng Core runtime và không ghi lựa chọn chỉ dành cho preview vào AXAML.

Headless checks kiểm tra dependency, theme, binding và thao tác trên form bằng Headless/Skia. Checks không ghi settings, đăng ký startup hoặc khởi động dịch vụ của ứng dụng. Xem [theme và dependency UI](01-kien-truc.md#theme-va-dependency-ui).

<a id="kiem-tra-completion-trong-editor"></a>

## Kiểm tra completion trong editor

Lặp các bước sau trong SSMS với T-SQL và DBeaver với PostgreSQL.

1. Bật **Sql Completion** và mở một tab SQL đã kết nối.
2. Nhấn **Ctrl+K, Ctrl+R**. Chờ refresh hoàn tất. Tab nguồn phải hoạt động trở lại.
3. Gõ một tên cột chưa hoàn chỉnh. Kiểm tra popup, lựa chọn bằng bàn phím và chèn bằng **Enter**, **Tab** hoặc click.
4. Xác nhận SQL chỉ đổi trong vùng thay thế. Dùng một lần undo để khôi phục SQL ban đầu.
5. Đổi tab hoặc sửa buffer khi request đang chờ. Kết quả cũ không được chèn vào ngữ cảnh mới.
6. Kiểm tra focus vẫn ở editor và clipboard được khôi phục cho các định dạng đã dùng trong ca thử.

Engine và host checks không thay thế các bước này. Xem [cấu hình completion](00-zea-tools.md#sql-completion) trước khi thử DBeaver.

<a id="kiem-tra-portable-va-cap-nhat"></a>

## Kiểm tra portable và cập nhật

Chạy [quy trình build portable](00-zea-tools.md#build-mot-ban-portable), rồi chạy [portable update probe](../scripts/update-smoke/README.md). Probe dùng executable thử nghiệm riêng. Kiểm tra restart, lưu settings và khôi phục lỗi trên ứng dụng thật khi thay đổi vòng đời cập nhật.

<a id="doc-ket-qua-hieu-nang"></a>

## Đọc kết quả hiệu năng

Đầu ra kiểm thử nằm dưới `artifacts/tests/`; kết quả đo nằm dưới `artifacts/performance/`; ảnh và báo cáo UI nằm dưới `artifacts/verification/`. Git bỏ qua các thư mục này.

[CompletionLatencyChecks](../scripts/CompletionLatencyChecks/README.md) đo API engine. [Measure.ps1](../scripts/RefactorChecks/README.md#so-sanh-hai-ban-build-formatter) so sánh hai formatter build. Các phép đo này không xác nhận độ trễ popup, thời gian sẵn sàng của SQL, apply settings, shutdown, schema qua mạng hoặc idle CPU. Dùng workload và phép đo riêng cho từng hành vi đó.
