# Trạng thái refactor Zea.Tools từ lõi SQL đến MVVM

Phạm vi chỉ gồm T-SQL và PostgreSQL. R00 đã có runner và baseline tự động trên bộ test hiện có.
R00 được người dùng chấp nhận làm baseline có giới hạn theo [điều chỉnh gate](refactor-r00-gate-adjustment.md), chưa đạt toàn bộ checklist gốc. R01, R02, phần dọn trùng và Settings/Updates MVVM đã hoàn tất theo phạm vi rút gọn trong kế hoạch. Nhánh cục bộ hiện tại là `codex/refactor-mvvm`; chưa push, merge hoặc phát hành ra ngoài.

## Kết quả phạm vi rút gọn

`825f83c` gộp đúng hai cancellation input giống nhau và xóa nhánh selector không thể tới sau registry: thêm 23, xóa 36 dòng. Sáu bước kiểm tra chọn lọc qua, source không đổi và review độc lập không có finding.

`981d299` chuyển Settings/Updates sang một `MainWindowViewModel` dài 132 dòng, có sáu thuộc tính, snapshot cấu hình, trạng thái update và hai command. Xóa mapping controls, cờ chặn event và các event trung gian trong Window. Production của bước này thêm ròng 58 dòng; không thêm package, store, coordinator, runtime abstraction hoặc ViewModel thứ hai.

| Chủ sở hữu | Trách nhiệm hiện tại |
| --- | --- |
| `Zea.Sql.Core` | Registry hai dialect, formatter, completion và grammar; không phụ thuộc UI/editor. |
| `Zea.SqlIntegration` | Editor, clipboard, subprocess, capture/schema protocol và cache hiện có. |
| `App`, `FeatureSettings`, `AppUpdater` | Điều phối vòng đời, apply/lưu/khôi phục cấu hình và nghiệp vụ cập nhật; giữ chính sách hiện có. |
| `MainWindowViewModel` | Trạng thái trình bày Settings/Updates, thay đổi tùy chọn và khả năng thực hiện command. |
| `MainWindow` | Render, close/hide và notifications. Completion giữ controller và `CompletionSelectionPolicy` đã tách sẵn. |

`MVVM/final-affected-flows/report.json` qua 15 bước, Complete true, SourceChanged false tại code head `981d299`. Bao gồm 83 presentation checks độc lập Avalonia, 411 completion, 162 grammar, 94 policy, 105 prediction, hai bộ schema, host/native, startup/updater, 474 focused PostgreSQL và desktop SQL. Selector 93 và format fixture 15 đều qua. FullGroup false: đây là kiểm tra các luồng liên quan, không phải chạy lại toàn bộ corpus tại head cuối.

Corpus đầy đủ đã qua tại R02. `MVVM/Verify-FormatterLineage.ps1` xác nhận cùng danh sách và hash của 67 file CLI, phần Core ngoài Completion và cấu hình build/package. Bằng chứng này cho phép dẫn lại corpus của thuật toán formatter không đổi; không khẳng định hai binary có cùng hash. Binary mới được kiểm tra riêng qua fixtures và package gates.

`MVVM/final-package.log` ghi local self-contained publish và portable ZIP qua gate, gồm Core, hai SQL executable, ReadyToRun và licenses. Một lần copy ScriptDom cần retry rồi thành công; hash năm file license trong publish khớp source. `package-verification.json` xác nhận source không đổi khi build; `final-package-properties.json` ghi cache/offline restore và các cờ build thực tế. Đây là artifact kiểm thử cục bộ, không phải phát hành.

Live Settings dùng chính executable vừa publish. Mở cửa sổ không ghi cấu hình; tắt SQL Format chỉ đổi trường tương ứng; bật lại khôi phục đúng hash file ban đầu. Nút update chuyển sang disabled “Đang kiểm tra…” rồi khả dụng trở lại. Với CloseToTray tạm tắt, nút đóng làm tiến trình sở hữu thoát; không dùng force stop. Sau đó bản sao cấu hình gốc được khôi phục với guard hash, journal lease rỗng và không còn cửa sổ/tiến trình thử nghiệm. Xem `MVVM/live-settings/cleanup-verification.json` cùng ảnh và observation files.

Hai lỗi probe được giữ để đối chiếu: so sánh Count trên PowerShell member collection và parse lại timestamp JSON đã bị tự chuyển thành DateTime. Probe sau so key set và giữ chuỗi ISO để kiểm tra chính xác PID/start time. Attached Process không trả mã thoát sau WaitForExit, nên không có kết luận exit 0. Không suy ra đủ mọi metric shutdown hoặc performance từ việc tiến trình đã thoát.

Review độc lập của MVVM không có finding; stable patch khớp commit worktree `9974287`. `MVVM/review.json` và `acceptance.json` ghi phạm vi, snapshot và giới hạn. Đường dẫn rút gọn trong phần này nằm dưới `.audit/refactor-sql-mvvm/`.

Các recipe R05–R07, tách runtime R09 và completion ViewModel bổ sung được bỏ khỏi phạm vi hiện tại, không đánh dấu đã triển khai. Converter đầy đủ vẫn hoãn. Chưa có đủ live/perf gốc, fault injection cho compensation trong App hoặc kiểm thử restart thật; 83 checks chỉ chứng minh state/command presentation và callback rollback, không chứng minh những luồng đó.

## Kiểm chứng click trên bản Release cuối ngày 2026-11-29

Click completion đã qua trên bản Release self-contained/R2R cuối, không thêm trace hoặc rebuild. Process chạy đúng đường dẫn executable đã publish. SHA256 của `Zea.Tweakr.dll` và bốn file source liên quan khớp các snapshot tương ứng; không có fingerprint toàn bộ package. Người dùng click thật `Patient Id` trên SSMS và DBeaver. Hai buffer được lưu và so toàn bộ nội dung với SQL mong đợi, đều khớp. Một undo trên mỗi editor trả lại chính xác SQL ban đầu. SSMS quan sát được caret 23 sau chèn và 11 sau undo. DBeaver sau khi người dùng mở lại cửa sổ thu nhỏ không hiển thị trường caret trong cửa sổ hẹp, nên lượt này không khẳng định offset PostgreSQL.

Phiên thử nghiệm thoát bình thường với mã 0. Settings khớp bản sao lưu, cache không đổi và native lease rỗng. Fingerprint clipboard Unicode text khớp baseline ngay trước lượt này. Hai tab thử nghiệm đã đóng, inventory còn `SQLQuery1.sql` chưa lưu và `Script-30`. Không so toàn bộ nội dung hai tab gốc. Native preference được suy ra là khôi phục từ lease và lifecycle của sản phẩm, không có phép đọc độc lập sau cleanup.

Bằng chứng tại `.audit/final-release-click/`, gồm `running-package.json`, `click-verified.json`, hai file `*-after-click.sql`, `undo-verified.json`, `cleanup-verified.json`, `final-tab-inventory.json` và `clipboard-after-fingerprint.json`.

Phần triển khai và các lỗi live đã hoàn tất theo phạm vi rút gọn cho T-SQL và PostgreSQL. Converter corpus đầy đủ vẫn hoãn. Các metric performance và fault/restart checks trong checklist gốc chưa được kiểm chứng đầy đủ, như ghi bên dưới. Không gộp kết luận hoàn tất phạm vi đã chốt với VERIFIED toàn bộ kế hoạch ban đầu.

## Sửa lỗi completion và refresh PostgreSQL ngày 2026-11-29

Hai lỗi live bên dưới đã được sửa. Phạm vi production chỉ gồm popup completion và vòng chờ tab PostgreSQL.

Click thất bại vì Avalonia `Window` lấy native focus trước khi phát sự kiện nhấn chuột. Đổi sang `Popup` tránh lời gọi `SetFocus`, nhưng thử nghiệm đầu vẫn mất foreground tạm thời. Bản cuối dùng `Popup` và đặt `WS_EX_NOACTIVATE` trên HWND popup thực tế mỗi lần mở. Không đổi quy tắc nhấn/nhả chuột, kiểm tra focus hoặc điều kiện chèn của host.

Click thật trên SSMS và DBeaver đã giữ nguyên focus editor, nhận đúng dòng và trả `Applied`. Hai buffer sau chèn được lưu và so toàn bộ nội dung với SQL mong đợi. Một undo trên mỗi editor trả về đúng SQL ban đầu và caret 11. Bằng chứng click lấy từ bản Release tối ưu có trace chẩn đoán. Bản Release cuối đã bỏ trace, publish self-contained/R2R thành công và qua kiểm tra Enter hoặc Tab cùng một undo trong hai editor.

Refresh PostgreSQL từng thoát sớm khi UI Automation phát `ElementNotAvailableException` trong lúc DBeaver tạo tab mới. Bản sửa chỉ bắt ngoại lệ này trong vòng chờ khám phá tab hiện có, giữ nguyên deadline và mọi kiểm tra sở hữu. Ba lần live đều hoàn tất, có một lần thực sự đi qua nhánh retry. Bản Release cuối cũng ghi cache mới với 409 relation và 5.990 column, dọn tab tạm và trả về nguyên SQL, caret 11 ở tab nguồn.

Các kiểm tra schema PostgreSQL 121, prediction 105, policy 94 và host đều qua. Các phiên kiểm chứng cuối thoát bình thường với mã 0. Settings và hai file cache khớp hash sao lưu, native lease rỗng. Fingerprint clipboard Unicode text khớp baseline trước các phiên kiểm chứng từ 18:55, không chứng minh mọi định dạng hoặc toàn bộ thời gian từ đầu đợt sửa lỗi. Hai tab thử nghiệm đã đóng; cửa sổ vẫn hiển thị `SQLQuery1.sql` chưa lưu và `Script-30`. Không gửi thao tác sửa nội dung vào hai tab gốc, nhưng không có phép so sánh toàn bộ nội dung của chúng. Không sửa dữ liệu hoặc schema database.

Bằng chứng nằm tại `.audit/completion-schema-fix/`, gồm `style-fixed-click-success.log`, `style-fixed-click-files-verified.json`, `physical-click-undo-verified.json`, `pg-fixed-live-three.log`, `final-release-pg-cache.json` và `final-cleanup.json`. Không đo lại hiệu năng trong đợt sửa lỗi này. Các metric chưa đo ở phần tiếp theo và full converter corpus vẫn giữ nguyên giới hạn.

## Kiểm chứng live/perf trước khi sửa lỗi ngày 2026-11-29

Phần này ghi kết quả trước đợt sửa lỗi bên trên. Phần triển khai refactor đã hoàn tất theo phạm vi rút gọn đã chốt. Tại thời điểm kiểm chứng này còn lỗi quan sát được và metric chưa đo. Không sửa mã production hoặc expected SQL trong lượt kiểm chứng trước đó.

| Hạng mục | Kết quả |
| --- | --- |
| Format và undo | Hai mẫu Unicode T-SQL/PostgreSQL khớp CLI của candidate; một lần undo trả lại đúng SQL ban đầu. |
| Completion bàn phím | Enter và Tab chèn đúng trên cả SSMS/DBeaver; con trỏ và một lần undo đúng. Esc, lọc `Pa` và chuyển sang tab mới không chèn kết quả cũ. |
| Completion bằng click | Chưa đạt. Người dùng click `Patient Id` rồi lưu cả hai tab, nhưng hai file vẫn nguyên SQL trước chèn. Chưa xác định nguyên nhân; chưa thử click trực tiếp trên baseline. Source đường click không đổi không đủ chứng minh hành vi baseline. |
| Schema T-SQL | Qua. Lưu 391 bảng/view và 5.925 cột, khôi phục SQL/con trỏ; completion nhận cột thật từ catalog. |
| Schema PostgreSQL | Chưa đạt live trên môi trường hiện tại. Candidate và baseline `72c8aac` đều tạo tab trống nhưng không cập nhật cache hoặc tự trở lại tab nguồn. Chưa xác định nguyên nhân; không kết luận là hồi quy refactor. |
| Native và khôi phục | Qua hai trạng thái IntelliSense ban đầu bật/tắt. Các phiên sở hữu thoát bình thường với mã 0. Profile và cache khớp hash sao lưu, lease rỗng, clipboard Unicode text khớp; tab gốc được giữ nguyên. Không xác minh mọi định dạng clipboard. |
| Hiệu năng đã đo | Bảy cặp Release self-contained/R2R mỗi phía, 19.992 lượt gọi API có checksum đúng; không có mức tăng vượt ngưỡng chẩn đoán và dao động. Cold formatter giữ verdict INCONCLUSIVE. Trung vị CPU Settings đứng yên khoảng 0,026% cả hai phía, vẫn giữ các mẫu candidate cao hơn trong dữ liệu. Không tuyên bố tăng tốc hoặc tương đương mọi trường hợp. |

Chưa đo rendered-popup P95, thời gian sẵn sàng thực hiện SQL, apply settings, shutdown tách khỏi driver hoặc thời gian schema qua mạng. Không thay các metric đó bằng thời gian gọi công cụ, log publish hoặc WaitForInputIdle. Converter đầy đủ vẫn được hoãn theo chỉ dẫn của người dùng.

Bằng chứng cục bộ tại `.audit/refactor-sql-mvvm/live-perf/RESULTS.md`, `remaining-v1/RESULTS.md`, `mouse-result.json`, `final-cleanup.json` và các report đối chiếu. `mouse-result.json` và `final-cleanup.json` nằm trong `remaining-v1`. Ở checkpoint này, click không chèn và refresh PostgreSQL còn mở. Hai lỗi đã được xử lý trong phần sửa lỗi bên trên. Các metric chưa đo vẫn giữ nguyên giới hạn, chưa có verdict VERIFIED cho toàn bộ checklist gốc.

## Kết quả R02

Commit `27cc53e` tách `Zea.Sql.Core` thành thư viện portable, được CLI và integration tham chiếu trực tiếp. Có 70 file được di chuyển; 67 file giữ nguyên byte, ba file chỉ đổi visibility hoặc đường dẫn manifest đã định trước. Không đổi thuật toán SQL, namespace hoặc thêm wrapper/provider. Hai API formatter và exception hiện có trở thành public.

Lượt kiểm tra `R02/full-available-baseline/report.json` kết thúc PASS với 18 bước, Complete true, SourceChanged false tại head trên. FullGroup false vì loại full converter regression đã hoãn. T-SQL qua 3.250 ca; PostgreSQL qua 3.014 Ready, 236 lỗi nguồn giữ riêng; oracle qua 3.014 Ready và 474 focused checks. Completion 411, grammar 162, selector 93, format 15 cùng các bộ integration/runtime đều qua.

Worktree thực hiện đã build và kiểm tra publish/portable thật, có Core cùng cả hai executable SQL; hash năm license khớp source trong build, publish và ZIP. Bốn fixture latency chạy ValidateOnly, source ổn định và engine assembly thực là Core. Không có timed run hoặc kết luận tăng tốc. Review độc lập không có finding; patch identity khớp nhánh tích hợp. Xem `.audit/refactor-sql-mvvm/R02/acceptance.json`, `review.json` và `owner/.audit/R02-owner/report.txt`.

R03–R04 chỉ giữ phần dọn trùng thực tế. MVVM dùng một ViewModel cho Settings/Updates; giữ AppUpdater, giao dịch settings và lifecycle hiện có. Các lớp tổng quát bị bỏ khỏi kế hoạch không được đánh dấu là đã triển khai hoặc đã qua checklist cũ.

## Kết quả R01

Commit code cục bộ `b804562` gom selector, năm alias và capability vào một registry nhỏ. Giữ API formatter/completion hiện có, bỏ danh sách 28 dialect và các nhánh chuẩn hóa trùng. Production thêm 90 dòng, xóa 107 dòng. Không sửa parser, layout, converter hoặc luồng chuyển log.

Lượt kiểm tra `.audit/refactor-sql-mvvm/R01/full-available-baseline/report.json` kết thúc PASS với 18 bước, Complete true và SourceChanged false tại code head `b804562`. FullGroup false vì chỉ loại full converter regression đã hoãn.

- 3.250 ca T-SQL khớp baseline; PostgreSQL có 3.014 ca Ready và 236 lỗi nguồn sao chép riêng.
- Oracle xác minh 3.014 Ready và 474 focused checks, không có failure.
- Completion 411/411, grammar 154, selector CLI 93, format fixture 15, host và hai bộ schema đều qua.
- Review độc lập không có finding. Bằng chứng và patch identity tại `.audit/refactor-sql-mvvm/R01/review.json`.
- Cold CLI calibration gồm 7 trial mỗi phía, kết luận INCONCLUSIVE tại `R01/cold-calibration/report.json`. Không có tuyên bố tăng tốc hoặc đủ mọi metric engine/editor.

Checker nhận `--check-selectors true` riêng để kiểm chứng policy mới. Mặc định vẫn chỉ so fixture SQL, vì bản R00 cố ý có danh sách dialect khác. Cả hai binary qua cùng 15 fixture; chỉ bản mới qua selector policy. Giữ công cụ đo trước/sau dùng được mà không đổi expected SQL.

Các lane native và metric chưa có bằng chứng vẫn chưa đánh dấu hoàn thành trong checklist gốc. Chưa publish, push, mở PR hoặc merge. Converter tiếp tục được hoãn.

## Đối chiếu kết quả R00

| Kiểm tra | Kết quả | Bằng chứng cục bộ |
| --- | --- | --- |
| Runner đầy đủ | 18 PASS, 1 BLOCKED, Complete true, SourceChanged false | `.audit/refactor-sql-mvvm/R00/full-baseline-2/report.json` |
| Corpus T-SQL | 3.250 case khớp kiểm tra và baseline đã lưu | `full-baseline-2/tsql-corpus.json` và stdout tương ứng |
| Corpus PostgreSQL | 3.014 Ready case qua normal, desktop và repeat checks | `full-baseline-2/postgres-corpus.json` |
| Lỗi nguồn PostgreSQL | 236 case sao chép riêng, không tính là format thành công | `full-baseline-2/postgres-corpus.json` |
| Oracle PostgreSQL | 3.014 Ready case được xác minh, 474 focused checks qua | `full-baseline-2/postgres-oracle.json` |
| Completion, grammar, policy, prediction, host, schema, native lease, startup, updater | Qua trong lần chạy đầy đủ | Các result và log trong `full-baseline-2` |
| Kiểm tra sau tích hợp runner | 13 bước PASS, Complete true, SourceChanged false; gồm build, fixture, 10 suite và T-SQL CLI | `.audit/refactor-sql-mvvm/R00/primary-final-checks/report.json` (FullGroup false) |
| Fixture format mới | 15 case so sánh byte UTF-8 và kiểm tra format lặp lại | `.audit/refactor-sql-mvvm/R00/primary-final-controls/valid.json` |
| Negative controls | SQL expectation sai, tập rỗng và ID trùng bị từ chối | `.audit/refactor-sql-mvvm/R00/primary-final-controls/report.json` |
| Runner controls | 12 trường hợp streaming, stale artifacts, process cleanup và provenance qua | `.audit/refactor-sql-mvvm/R00/primary-final-controls/runner/report.json` |
| Capture sau tích hợp | Publish Release thật, có valid HEAD và source fingerprints ổn định | `.audit/refactor-sql-mvvm/R00/primary-final-capture/manifest.json` |
| Hiệu năng | Calibration INCONCLUSIVE trên cùng production source | `.audit/refactor-sql-mvvm/R00/calibration-2/report.json` |
| Baseline completion API | 84 lượt đo có kiểm tra kết quả cho 2 dialect, 3 API và 2 kích thước catalog; 198.982 call hoàn tất | `R00/runner-owner/.audit/sql-completion/R00-engine-summary.json` dưới audit root |
| Probe completion sau tích hợp | VALIDATION_ONLY, Complete true, SourceChanged false; cả 4 fixture qua | `.audit/sql-completion/latency-R00-primary-validation/manifest.json` và `results.json` |
| Full converter corpus | BLOCKED vì không có archive gốc | `full-baseline-2/report.json`, bước `tsql-full-regression` |
| Converter assertions có sẵn | Script gốc in kết quả qua inline regression rồi dừng đúng chỗ thiếu archive; toàn script vẫn exit 1 | `.audit/refactor-sql-mvvm/R00/converter-available-diagnostic-2/stdout.log`, `stderr.log`, `result.json` |
| Live editor acceptance và đủ metric trong kế hoạch | Chưa xác minh đầy đủ | Không có bằng chứng để đánh dấu hoàn thành |

Các đường dẫn rút gọn bắt đầu bằng `full-baseline-2` nằm dưới `.audit/refactor-sql-mvvm/R00/`.
Không đổi baseline SQL để làm test qua. Không tạo archive thay thế.
Các lần chạy trước có lỗi runner vẫn được giữ lại để đối chiếu.

## Phạm vi code đã chuẩn bị

- `scripts/SqlFormatChecks` gọi executable thật, giữ output bytes, kiểm tra expected diagnostics và idempotence.
- `scripts/RefactorChecks` chọn nhóm kiểm tra, lưu source fingerprints, trạng thái, argv và stdout, stderr.
- PowerShell headless dùng UTF-8 trước khi nhận output từ CLI. Trạng thái expected native rejection được phân biệt với script failure.
- Process helper dùng Windows lifetime job. Kết quả cleanup được quan sát sau helper exit, không khẳng định mọi process kết thúc cùng một thời điểm.
- Capture kiểm tra source trước và sau publish. Measure từ chối tập không có công việc thành công và không công bố speedup từ calibration cùng source.
- `scripts/CompletionLatencyChecks` đo riêng Complete, Prepare, TryFilter và current-thread allocations cho cả hai dialect. Output checksums nằm ngoài khoảng đo API.
- Workflow PR chạy tập kiểm tra đã tracked. Báo cáo ghi FullGroup false, không thay cho corpus local bị gitignore.
- Release checks được bổ sung PostgreSQL, alias và unsupported selector. Kiểm tra helper đã chạy, chưa phải bằng chứng portable package hoàn chỉnh.

Không sửa thuật toán hoặc cấu trúc production trong `src` ở R00.
Tại checkpoint R00, nhánh cục bộ là `codex/refactor-r00`; chưa push, mở PR hoặc merge ở thời điểm đó.

## Điều kiện chuyển sang R01

[Kế hoạch](refactor-sql-to-mvvm-plan.md) quy định phải có baseline green trước khi chuyển tiếp.
Archive `tests/Zea.SqlLogConvert/tsql/ConvertCorpus.log.gz` không có trong bộ test mà người dùng hiện có.
Gate đó vẫn BLOCKED. Bộ đo hiện tại cũng chưa chứng minh tất cả metric hoặc live acceptance của R00.

Người dùng đã chấp nhận dùng toàn bộ formatter corpus và completion checks hiện có làm gate tự động để tiếp tục.
Full converter corpus được hoãn và giữ là giới hạn chưa xác minh. Live và perf được thực hiện tại giai đoạn thay đổi luồng tương ứng theo tài liệu điều chỉnh gate.

## Kiểm tra trong editor của session hiện tại

Người dùng đã chấp nhận dùng phiên hiện tại với tab thử nghiệm mới thay cho profile/VM riêng.
Quyền trong session này gồm Visual Studio build/debug, SSMS/DBeaver với SQL mẫu và truy vấn đọc trên database Zea thử nghiệm,
khởi động/dừng bản app phục vụ kiểm tra và khôi phục tùy chọn tạm đổi. Không bao gồm sửa schema/dữ liệu, cài phần mềm, publish hoặc merge.

App Release được chạy ở PID 26376. Tab mới `SQLQuery2.sql` trong SSMS chứa SQL mẫu, chưa thực thi.
Tab này đã lưu thành `R00/live-current-session/ssms-format.sql`. DBeaver có tab mới `Script-31` cho mẫu format.
Ảnh `R00/live-current-session/ssms-format-observed.png` cho thấy input vẫn chưa format; không phải bằng chứng format PASS.
Hotkey production phân biệt injected input và chỉ cho schema chord ở nhánh đó.
Phím giả lập từ driver không gọi được format, nên bước hotkey format cần phím trực tiếp của người dùng hoặc driver phần cứng phù hợp.
Không sửa production để bỏ qua điều kiện này.

`initial.json` của live evidence đọc nhầm LocalAppData bị sandbox chuyển hướng.
`desktop-profile-before-ui.json` và `settings-before-ui.json` là bản chụp profile desktop thật trước khi nhập SQL mẫu.
Chưa có kết luận clipboard, focus, native preference restoration hoặc shutdown PASS cho lần thử này.
Người dùng đã format và lưu cả hai mẫu. `saved-format-verification.json` xác nhận nội dung hai file, kết quả CLI và format lặp lại theo kỳ vọng riêng của editor.
DBeaver trả buffer LF qua UIA nhưng lưu file CRLF. Kiểm tra đầu tiên giả định hai biểu diễn phải giống byte đã FAIL và được giữ ở `saved-format-verification-initial.json`; kiểm tra sau tách rõ kỳ vọng, không chuẩn hóa nội dung thực tế.
App thử nghiệm đã dừng bằng kết thúc tiến trình sở hữu đã xác minh PID, start time và đường dẫn. Đây không phải bằng chứng graceful shutdown.
Probe recovery đầu tiên chưa xác minh được và giữ lease. Sau khi đưa SSMS vào focus, probe sản phẩm xác nhận native preference đã khôi phục và journal có danh sách lease rỗng. Hash settings không đổi. Xem `native-restore-probe-focused.log` và `post-restore-focused-state.json`.
Hai tab thử format đã đóng sau khi lưu; SSMS trở về `SQLQuery1.sql` và DBeaver trở về `Script-30`. Không xóa file thử đã lưu.

Một smoke test completion PostgreSQL đã qua trong tab mới `Script-32`.
Popup trả cột `Patient Id` từ derived table, Tab chèn chính xác quoted identifier và editor giữ focus.
Report, ảnh popup, nội dung trước/sau và ảnh kết quả nằm tại `R00/live-current-session/dbeaver-completion-*`.
Script đã lưu và tab thử completion đã đóng; tab ban đầu `Script-30` không bị sửa.
Kết quả này không thay cho toàn bộ live gate hoặc số đo input-to-popup.

## Đọc bằng chứng đúng phiên bản

Mỗi report ghi hash hoặc snapshot liên quan. Báo cáo trước khi runner đổi source không chứng minh đúng từng byte của runner mới.
Corpus SQL là bằng chứng cho formatter production chưa thay đổi. Runner được kiểm tra riêng bằng controls.
Các sửa cuối cùng về test exit code và bounded process wait đã qua `primary-final-controls`.
Lần này gọi harness bằng footer truyền LASTEXITCODE giống GitHub Actions và kết thúc exit 0.
Kiểm tra âm cố tình in FAIL trong log nhưng toàn bộ mutation controls PASS; đó là hành vi được kiểm chứng.
Baseline completion API chạy trong worktree riêng, production source khớp văn bản với primary nhưng có khác biệt CRLF/LF được ghi riêng.
Artifact timing `latency-R00-baseline-v1` giữ đủ 81 file input và raw hash trước lần sửa guard allocation cuối.
Source probe cuối đã qua `latency-R00-validation-final-v2`; validation cho phép allocation bằng 0 và không đặt budget mới cho engine.
Kết quả timing vẫn INCONCLUSIVE, chưa so candidate/trunk, chưa profile limiter và chưa đo popup hoặc lifecycle.
Decision trail append-only nằm tại `.audit/refactor-sql-mvvm/decisions.tsv`.
