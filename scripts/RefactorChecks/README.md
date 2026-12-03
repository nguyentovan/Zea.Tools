# Chạy checks cho refactor SQL

Chạy checks SQL và runtime theo thứ tự, đọc báo cáo và so sánh hai bản build formatter.

<a id="chuan-bi"></a>

## Chuẩn bị

- Windows, PowerShell 7 và .NET 10 SDK.
- Repository `Zea.Core` nằm cạnh `Zea.Tools` để build solution.
- Cây thư mục `tests/` cục bộ gốc để chạy corpus. Checks được theo dõi trong `scripts/` không cần cây thư mục này.
- Các package Python đã ghim cho PostgreSQL oracle. Dùng phiên bản trong `tests/Zea.SqlFormat/postgres/tools/requirements.txt`.

Chạy lệnh từ thư mục gốc repository. Dùng thư mục đầu ra mới cho mỗi lần chạy. Dừng sửa source khi checks hoặc capture đang chạy vì thay đổi source làm báo cáo mất hiệu lực.

<a id="chay-checks-duoc-theo-doi-trong-git"></a>

## Chạy checks được theo dõi trong Git

Dùng bộ chọn này khi checkout không có corpus cục bộ.

```powershell
./scripts/RefactorChecks/Run.ps1 -Group all -Check @('format-fixtures', 'completion', 'grammar', 'policy', 'prediction', 'host', 'schema', 'postgres-schema', 'native', 'presentation', 'startup', 'updater')
```

Mỗi lần chạy đều build solution Release trước khi thực thi checks đã chọn. Dòng console cuối có trạng thái và đường dẫn đầu ra. Mặc định đầu ra nằm trong thư mục mới `artifacts/tests/<unique>`.

Mở `report.json` tại đó. Chỉ chấp nhận lần chạy khi `Complete` là `true` và `Status` là `PASS`. Bộ chọn tường minh ghi `FullGroup: false` và không xác nhận toàn bộ corpus đạt.

| Mã thoát | Trạng thái | Thao tác |
| --- | --- | --- |
| `0` | `PASS` | Đọc danh sách checks đã chọn và giữ báo cáo. |
| `1` | `FAIL` | Đọc stdout, stderr và JSON kết quả của check thất bại. |
| `2` | `BLOCKED` | Cung cấp điều kiện còn thiếu rồi chạy lại trong thư mục mới. |

Thiếu file, executable hoặc package oracle đã ghim sẽ chặn checks liên quan. Checks độc lập có đủ điều kiện vẫn tiếp tục. Lỗi thực thi đầu tiên dừng các bước phía sau. Báo cáo đang chạy có `Status: RUNNING` và `Complete: false`.

<a id="chay-nhom-cuc-bo"></a>

## Chạy nhóm cục bộ

Khi có đủ điều kiện cục bộ, chọn một nhóm.

```powershell
./scripts/RefactorChecks/Run.ps1 -Group core
./scripts/RefactorChecks/Run.ps1 -Group integration
./scripts/RefactorChecks/Run.ps1 -Group runtime
./scripts/RefactorChecks/Run.ps1 -Group all
```

| Nhóm | Checks |
| --- | --- |
| `core` | Fixture format so sánh từng byte, completion, grammar, policy, prediction, CLI và corpus T-SQL, regression T-SQL đầy đủ, corpus PostgreSQL và oracle độc lập. |
| `integration` | Host, schema, cache PostgreSQL, lease native completion và tiến trình con SQL desktop. |
| `runtime` | Trạng thái trình bày settings và cập nhật không UI, tuần tự hóa startup, Registry thử nghiệm riêng và updater. |
| `all` | Hợp các nhóm theo thứ tự đã định. |

Truyền bản cài oracle hiện có qua `-PythonPath <package-directory>`. Runner cũng nhận diện `artifacts/tools/python`. Runner không cài dependency Python.

Git bỏ qua toàn bộ `tests/`. Full converter regression cần archive gốc `tests/Zea.SqlLogConvert/tsql/ConvertCorpus.log.gz`. Không tạo archive thay thế hoặc sửa expected output để bỏ qua input thiếu.

<a id="doc-bang-chung"></a>

## Đọc bằng chứng

Giữ `report.json`, fingerprint source, mảng đối số lệnh, stdout, stderr và file kết quả từng lệnh cùng nhau. Chỉ HEAD và trạng thái thay đổi cục bộ chưa đủ xác định snapshot source chưa commit.

Checks format so sánh byte đầu ra gốc, không trim hoặc chuẩn hóa. Format T-SQL thông thường yêu cầu kiểu xuống dòng của platform và ký tự xuống dòng cuối. Bước `format-fixtures` cũng kiểm tra chính sách chọn dialect bằng `--check-selectors true`.

Đầu ra tiến trình con được ghi đồng thời ra console và các log riêng. Windows job helper giữ quyền quản lý tiến trình con và hậu duệ tới khi dọn dẹp xong. Xem [source helper tiến trình](../SqlFormatChecks/OwnedProcess.cs) để tra hợp đồng thực thi.

[Workflow PR](../../.github/workflows/refactor-checks.yml) chọn checks được theo dõi trong Git và giữ bằng chứng dưới `artifacts/tests/refactor-ci` và `artifacts/tests/refactor-mutation`. Môi trường build cần dependency Core giống khi build solution cục bộ.

Startup checks tạo rồi xóa một Registry subkey riêng, nên cần quyền ghi subkey đó. Checks SQL desktop kiểm tra tiến trình con. Dùng [checklist editor thật](../../docs/02-kiem-chung.md#kiem-tra-completion-trong-editor) để kiểm tra chèn, undo, focus, khôi phục clipboard và refresh schema.

<a id="kiem-tra-runner"></a>

## Kiểm tra runner

Chạy checks được theo dõi trong Git ở trên để build formatter trước. Sau đó chạy các ca đối chứng.

```powershell
./scripts/RefactorChecks/Test-Harness.ps1
```

Lần chạy thành công in `PASS format fixture mutation controls.` và thư mục báo cáo. Các ca đối chứng yêu cầu fixture hợp lệ phải đạt trước. Sau đó, expected SQL sai, bộ fixture rỗng và ID trùng đều phải thất bại. Runner sao chép fixture vào thư mục đầu ra và giữ nguyên fixture trong repository.

Cùng lệnh này kiểm tra thu thập đầu ra, artifact cũ, timeout, pipe kế thừa, mã thoát PowerShell, fingerprint capture, phép đo chỉ có fixture bị từ chối và dọn dẹp tiến trình con.

Để chỉ kiểm tra runner tiến trình mà không build formatter, chạy lệnh sau.

```powershell
./scripts/RefactorChecks/Test-Harness.ps1 -RunnerOnly
```

Báo cáo có `Status: PASS` và `FixtureControls: NOT_RUN`. Để dùng formatter hiện có cho đối chứng fixture, bỏ `-RunnerOnly` và truyền `-FormatterPath <executable-or-DLL>`.

<a id="so-sanh-hai-ban-build-formatter"></a>

## So sánh hai bản build formatter

1. Capture bản gốc trước khi đổi source production.

	```powershell
	./scripts/RefactorChecks/Capture-Formatter.ps1 -OutputDirectory artifacts/verification/refactor/baseline-formatter
	```

2. Sửa source, rồi capture bản thay đổi trong thư mục riêng.

	```powershell
	./scripts/RefactorChecks/Capture-Formatter.ps1 -OutputDirectory artifacts/verification/refactor/candidate-formatter
	```

3. So sánh hai capture với cùng expected output của fixture.

	```powershell
	./scripts/RefactorChecks/Measure.ps1 -BaselineDirectory artifacts/verification/refactor/baseline-formatter -CandidateDirectory artifacts/verification/refactor/candidate-formatter
	```

Capture ghi hash source, chế độ build, SDK, HEAD, thay đổi cục bộ và hash các file đã publish. Danh sách source gồm `Directory.Build.local.props` nếu có và loại trừ `bin`, `obj`. Thay đổi source trong lúc publish làm capture bị từ chối.

Phép đo mặc định dùng thư mục mới `artifacts/performance/refactor/<unique>`. Script xác minh cả hai capture trước khi so sánh các lần chạy tiến trình chưa warmup, luân phiên thứ tự lượt sau warmup và giữ mọi mẫu. Checks fixture trực tiếp và phép đo mặc định không bật kiểm tra chính sách chọn dialect.

Capture có source production không đổi tạo bằng chứng hiệu chuẩn `INCONCLUSIVE`. Bộ fixture chỉ gồm ca bị từ chối không thể đưa ra kết luận thời gian. Công cụ không đo lời gọi API engine, độ trễ popup, startup, settings, schema, shutdown hoặc idle CPU. Xem [phạm vi kiểm chứng](../../docs/02-kiem-chung.md) cho các checks đó.
