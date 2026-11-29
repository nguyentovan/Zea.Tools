# Kế hoạch refactor Zea.Tools từ lõi SQL đến MVVM

Giữ hành vi T-SQL và PostgreSQL đã chấp nhận, tách lõi SQL dùng chung và chuyển trạng thái Settings/Updates sang MVVM.
Chỉ công khai hai dialect này. Database khác được xem là chưa hỗ trợ cho đến khi có kiểm thử chấp nhận riêng.
R00, R01 và R02 đã qua các gate khả dụng theo điều chỉnh được người dùng chấp nhận.
Phạm vi còn lại được rút gọn theo yêu cầu ngày 2026-11-29: đơn giản, hiệu quả, tránh overengineering.
Bước dọn trùng và MVVM đã hoàn tất theo phạm vi rút gọn; còn các giới hạn kiểm chứng được ghi trong báo cáo thực hiện.
Xem [báo cáo thực hiện](refactor-sql-to-mvvm-status.md) để đối chiếu kết quả và giới hạn kiểm chứng. Chưa có giai đoạn nào đạt verdict VERIFIED.
Người dùng giữ quyền merge. Chưa push, mở PR hoặc publish; production source trong `src` chưa thay đổi tại thời điểm chấp nhận baseline R00.
Các tên file và API của giai đoạn chưa thực hiện vẫn là đầu ra dự kiến.

## Trình tự thực hiện đã rút gọn

Phần này thay các yêu cầu tạo lớp và thứ tự R03–R11 bên dưới. Checklist cũ được giữ làm lịch sử thiết kế; hạng mục bỏ không được tính là đã kiểm chứng.

| Đơn vị | Thực hiện | Kết quả khả dụng |
| --- | --- | --- |
| R03–R04, phần cần thiết | Gộp hai `CancellableInput` giống hệt nhau thành một lớp internal; xóa nhánh dialect không thể tới sau registry. Giữ mỗi request có stream riêng. | PASS: build và năm suite chọn lọc, source ổn định; review độc lập không có finding. Commit `825f83c`. |
| R08–R10, phần cần thiết | Một `MainWindowViewModel`: sáu tùy chọn, trạng thái update và hai command gọi handler App hiện có. `SetSettings` nạp/rollback không phát sinh lưu. Xóa mapping controls và event trung gian đã thay thế. | PASS: 83 presentation checks, startup/updater và binding trong cửa sổ thật. Commit `981d299`. |
| R11, kiểm tra cuối | Giữ controller và `CompletionSelectionPolicy`; ghi rõ trách nhiệm cuối cùng, kiểm tra deploy/portable và các luồng bị thay đổi. | PASS: 15 bước tại snapshot `981d299`, local publish/portable và live Settings. Corpus đầy đủ dẫn từ R02; 67 file đầu vào formatter vẫn khớp hash. Không có verdict đủ toàn bộ live/perf gốc. |

Không tạo dialect profile/provider tổng quát, source snapshot mới, lexer chung có nhiều cờ, syntax tree/binder thứ hai, SettingsStore/Coordinator, ApplicationRuntime hoặc completion ViewModel chỉ để hoàn thành sơ đồ.
R01 đã tập trung quyết định hỗ trợ dialect. R02 đã cho formatter và completion dùng chung thư viện và grammar hiện có.
Lexer format nghiêm ngặt và lexer completion phục hồi SQL đang gõ có hợp đồng khác nhau; không ép dùng chung.
R05–R07 và phần tách runtime R09 không còn là điều kiện trước MVVM. Cache hiện có cố ý thay một file theo endpoint/database và kiểm tra principal khi đọc; không đổi policy hoặc định dạng cache trong refactor này.
Giữ apply/rollback settings, scheduling và shutdown trong App; giữ nghiệp vụ update trong AppUpdater. View giữ close/hide, focus và notification rendering.
Chỉ thêm database mới sau kiểm thử chấp nhận riêng. Converter và các khoảng trống live/perf gốc vẫn giữ trạng thái đã công bố, không suy ra tăng tốc từ refactor cấu trúc.

## How to read this

One box is one unit of work. Every box names the evidence that checks it. Check a box only when its evidence exists.
Trình tự rút gọn phía trên là phạm vi đang thực hiện. Body còn lại và appendices lưu checklist, kiến trúc và lý do của thiết kế ban đầu.
The program runs `skills/poteto-mode/playbooks/autopilot-stack.md` under the installed plugin.
Người dùng đã yêu cầu thực hiện lần lượt. Checklist dưới đây ghi tiến độ theo bằng chứng; ô chưa đánh dấu không đồng nghĩa với lỗi phần mềm.
R00 đến R11 dừng ở trạng thái verified và merge-ready. Người dùng merge theo dependency order.
Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

Người dùng đã chấp nhận [điều chỉnh gate R00](refactor-r00-gate-adjustment.md) trong session ngày 2026-11-29. Quyết định này thay điều kiện chuyển giai đoạn và cách phân bổ live/perf theo luồng thay đổi. Các checklist gốc được giữ lại để thấy phần chưa xác minh. R00 được chấp nhận làm baseline có giới hạn, không phải VERIFIED theo toàn bộ checklist gốc. Converter được hoãn và corpus thiếu tiếp tục BLOCKED.

| Giai đoạn | Đầu ra chính | Điều kiện qua |
| --- | --- | --- |
| R00 | Ghi lại hành vi và dựng bộ kiểm tra hồi quy | Đủ bằng chứng unit, live và perf tại head SHA. |
| R01 | Chuẩn hóa dialect và giới hạn hỗ trợ công khai | Đủ bằng chứng unit, live và perf tại head SHA. |
| R02 | Tách thư viện lõi SQL khỏi executable | Đủ bằng chứng unit, live và perf tại head SHA. |
| R03 | Tập trung quy tắc T-SQL và PostgreSQL | Đủ bằng chứng unit, live và perf tại head SHA. |
| R04 | Chuẩn hóa snapshot và chia sẻ phân tích lexical có kiểm chứng | Đủ bằng chứng unit, live và perf tại head SHA. |
| R05 | Tách cú pháp phục hồi khỏi phân giải catalog | Đủ bằng chứng unit, live và perf tại head SHA. |
| R06 | Tách provider schema khỏi thao tác editor | Đủ bằng chứng unit, live và perf tại head SHA. |
| R07 | Chuẩn hóa danh tính catalog và chuyển cache an toàn | Đủ bằng chứng unit, live và perf tại head SHA. |
| R08 | Tách giao dịch Settings khỏi App và controls | Đủ bằng chứng unit, live và perf tại head SHA. |
| R09 | Tách vòng đời ứng dụng và điều phối tác vụ | Đủ bằng chứng unit, live và perf tại head SHA. |
| R10 | Chuyển Settings và Updates sang MVVM | Đủ bằng chứng unit, live và perf tại head SHA. |
| R11 | Tách trạng thái trình bày Completion và kiểm tra toàn hệ thống | Đủ bằng chứng unit, live và perf tại head SHA. |

Mỗi PR giữ green baseline trước khi bắt đầu PR tiếp theo. Nếu phát hiện defect sẵn có, ghi riêng bằng chứng trunk.
Nếu cần sửa defect để tiếp tục, tách thành thay đổi có test tái hiện. Không tự duyệt expected output mới để che hồi quy.
Thiếu corpus, dependency, editor hoặc fixture database thì đánh dấu BLOCKED hoặc INCONCLUSIVE. Không đánh dấu PASS.
R01 được phép thu hẹp danh sách dialect công khai. R08 và R10 được phép làm rõ kết quả khôi phục chưa hoàn tất.
Các thay đổi hành vi khác phải được giải thích và kiểm tra riêng.

## Program checklist

### Arm the program

- [x] Trình bày kế hoạch và phạm vi cho người dùng. Chỉ bắt đầu implementation khi có yêu cầu triển khai.
- [ ] Đọc execution playbook từ the installed plugin, `skills/swarm/SKILL.md`, `skills/poteto-mode/playbooks/opening-a-pr.md` và các leaf skill áp dụng.
- [ ] Dùng driver CLI tương đương run trong `skills/poteto-mode/references/codex-tools.md`. Với desktop, đọc skill computer-use trước khi điều khiển Windows.
- [ ] Khi thực hiện dài, giữ hourly audit trong chính lượt làm việc, ghi decision trail và chỉ gửi status message khi có thay đổi có ý nghĩa. Không tạo automation để theo dõi tác vụ.
- [ ] Ở mỗi audit, đọc lại execution playbook. Kiểm tra head SHA, process đang chạy, artifact mới, gate bị thiếu và quyết định chưa giải quyết.
- [ ] Khi người dùng yêu cầu dừng, ngừng mọi writer trước khi tiếp tục điều phối.

### Spawn owners

- [ ] Chỉ giao implementation cho owner sau khi phạm vi PR và base SHA đã rõ. Mỗi writer dùng worktree riêng.
- [ ] Dùng dependency tuyến tính `R00 -> R01 -> R02 -> R03 -> R04 -> R05 -> R06 -> R07 -> R08 -> R09 -> R10 -> R11`.
- [ ] Same-repository stack child target parent branch. Sau khi parent merge, restack đúng recorded parent tip và kiểm tra lại thay đổi.
- [ ] Giữ file boundaries trong từng PR. Không đồng thời sửa lexical contracts và MVVM.
- [ ] R01, R08, R10 và R11 có review gate vì đổi hành vi công khai hoặc interaction. Các PR còn lại giữ tương tác hiện tại.
- [ ] Trước quyết định không thể hoàn tác dễ dàng về API ở R04 đến R07, thực hiện architect exploration trong phạm vi implementation đã được giao. Không viết toàn bộ hệ thống trước khi kiểm tra consumer đầu tiên.

### PR mechanics, for every PR

- [ ] Xác minh forge và base repository bằng công cụ thực tế. Dùng branch prefix `codex/`. Không suy luận repository đích từ tên thư mục.
- [ ] Chỉ mở PR khi được giao triển khai hoặc chuẩn bị PR. Tài liệu này không tự cấp quyền push, merge hoặc publish.
- [ ] Ghi base SHA và head SHA vào artifact của từng gate. Link đến evidence thực, không dùng tên file làm bằng chứng PASS.
- [ ] Chạy build và checks phù hợp trước push. Dùng deslop trước commit và no-comments trước code review theo skill đã chọn.
- [ ] Cập nhật caller, project references, generated-source recipe, source-linked tests và license assets trong cùng PR có di chuyển file.
- [ ] Triage review bot theo bằng chứng. Không đổi code chỉ để làm mất comment chưa được chứng minh.
- [ ] Không rebase hoặc force-push shared branch ngoài phạm vi đã được cho phép.

### Verdict and merge, for every PR

- [ ] Owner tự kiểm tra diff. Root đọc artifact và kết luận VERIFIED, NOT VERIFIED hoặc INCONCLUSIVE.
- [ ] Resolve configured `swarm workers` tại thời điểm execution. Giữ provider, model, effort, SHA và receipt cho từng live lane.
- [ ] Chạy full verification tại code-ready head. Chỉ mở lại toàn bộ khi có thay đổi hành vi hoặc diff lớn.
- [ ] Regression lane against trunk so cùng scenario ở trunk và head. Lỗi tồn tại trên trunk ghi riêng, không tự nhận là lỗi của PR.
- [ ] Nếu trunk chưa có capability mới, ghi rõ không có baseline tương đương. Kiểm tra phần thêm mới bằng acceptance và budget riêng.
- [ ] Không dùng verdict cũ cho head đã thay đổi behavior. Rebase cơ học phải được kiểm tra theo patch identity và execution playbook.
- [ ] Dừng ở verified và merge-ready. Người dùng merge stack theo thứ tự đã ghi.

### Boot recipe, for every live lane

- [ ] Dùng worktree tại exact SHA và output directory riêng `.audit/refactor-sql-mvvm/<pr-id>/worker-<n>/`.
- [ ] Với CLI, build Release rồi chạy executable thật với fixture input. Ghi stdout, stderr và exit code trước khi chụp terminal evidence.
- [ ] Với desktop, dùng Windows test profile hoặc VM riêng, SSMS và DBeaver đã ghi version. Không chạy nhiều lane UI đồng thời trên cùng desktop.
- [ ] Có thể thực hiện mười lane theo từng đợt vì giới hạn số agent. Không có yêu cầu phải chạy mười agent cùng lúc.
- [ ] Với live database, chỉ dùng fixture database đã được cho phép. Query metadata và thao tác scratch phải được ghi lại. Không tự setup hoặc thay schema production.
- [ ] Khôi phục preference, settings, clipboard và scratch context của profile thử nghiệm theo contract. Chỉ dọn tài nguyên thuộc lane.
- [ ] Lưu screenshot thực của mỗi scenario. Với lỗi dữ liệu hoặc state, lưu thêm stdout hoặc JSON có assertions. Screenshot không thay thế kiểm tra nội dung.
- [ ] Manual bước bắt buộc phải được ghi pending. Không coi yêu cầu người dùng tự thử là bằng chứng đã kiểm tra.

## Ghi lại hành vi và dựng bộ kiểm tra hồi quy (R00)

**Depends on.** None.

**Files.**

- [ ] Mở rộng `tests/Zea.SqlFormat/tsql/`, `tests/Zea.SqlFormat/postgres/` và `scripts/CompletionChecks/`. Tạo `tests/SqlFixtures/` chỉ cho fixture chia sẻ còn thiếu.
- [x] Tạo `scripts/SqlFormatChecks/` và `scripts/RefactorChecks/Run.ps1`.
- [x] Tạo `scripts/RefactorChecks/Measure.ps1` và `scripts/RefactorChecks/README.md`.
- [x] Sửa `.github/workflows/` để chạy checks ở pull request trên Windows, không publish release. Workflow chưa chạy trên GitHub; tập tương đương đã chạy local.

**Build.**

- [x] Chốt fixture T-SQL và PostgreSQL cho format thường và preserve-tokens. Ghi input, expected output, expected diagnostic và lý do giữ nguyên nguồn. Bằng chứng tại `R00/primary-final-controls/valid.json` dưới audit root.
- [ ] Bổ sung fixture câu đang gõ dở, quoted identifiers, strings, comments, CTE, correlated query, Unicode và script nhiều statement.
- [ ] Phân loại khác biệt giữa lỗi tồn tại trên trunk và hồi quy do refactor. Không duyệt snapshot tự động chỉ vì code hiện tại tạo ra nó.
- [x] Tạo runner fail-fast có lựa chọn nhóm core, integration, runtime và all. Ghi SHA, lệnh, môi trường, exit code và artifact mỗi lần chạy. Bước BLOCKED cho phép kiểm tra độc lập tiếp tục; FAIL dừng các bước sau.
- [ ] Tạo probe dùng cùng fixture ở trunk và head. Đo format qua executable và engine completion riêng. Thêm probe input-to-popup và shutdown có timestamp đồng hồ đơn điệu.
- [x] Giữ checks existing làm nguồn kiểm tra. Không chuyển sang test framework mới chỉ để đổi hình thức.
- [x] Tận dụng corpus và oracle hiện có. Ghi rõ T-SQL regression cần archive ignored, PostgreSQL oracle cần Python dependencies. Thiếu dữ liệu bắt buộc phải là BLOCKED, không phải PASS.
- [x] Bổ sung published PostgreSQL sample và kiểm tra selector vào `scripts/Test-Release.ps1`. Giữ release workflow tách khỏi PR workflow. Đã kiểm tra helper với Release executable; chưa chạy portable package hoàn chỉnh.

**You see.**

- [ ] Một lệnh chạy được các kiểm tra ngoại tuyến. Báo cáo tách kết quả tự động, live và đo hiệu năng. Chưa thay đổi thuật toán production. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R00/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy toàn bộ checks có sẵn bằng lệnh ở Appendix D. Ghi mọi lỗi baseline trước khi sửa production.
- [ ] Sau khi tạo, chạy `./scripts/RefactorChecks/Run.ps1 -Group all -Configuration Release`. Đưa một fixture sai có chủ đích vào bản sao tạm và chứng minh runner trả exit code khác 0.
- [ ] Kiểm tra formatter giữ token đúng theo mode, format hai lần ổn định và completion trả đúng toàn bộ edit cùng caret. Không dùng output mới làm expected tự động.
- [x] Chạy lệnh corpus formatter T-SQL và PostgreSQL ở Appendix D. Không thay chúng bằng vài SELECT đơn giản. Report tại `R00/full-baseline-2` ghi 3.250 T-SQL và 3.014 PostgreSQL Ready case qua; full converter archive vẫn thiếu.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R00/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Format CLI trên corpus T-SQL cùng một mẫu ở trunk và head. Save `.audit/refactor-sql-mvvm/R00/worker-1/scenario.png`. Pass when stdout, exit code và nội dung protected khớp contract.
- [ ] Lane 2. Format CLI PostgreSQL có dollar strings và comments. Save `.audit/refactor-sql-mvvm/R00/worker-2/scenario.png`. Pass when token được bảo toàn và lần format thứ hai ổn định.
- [ ] Lane 3. Format preserve-tokens trên T-SQL nhiều statement. Save `.audit/refactor-sql-mvvm/R00/worker-3/scenario.png`. Pass when chỉ khoảng trắng được phép thay đổi.
- [ ] Lane 4. PostgreSQL input có ambiguous backslash. Save `.audit/refactor-sql-mvvm/R00/worker-4/scenario.png`. Pass when giữ nguyên input hoặc kết quả an toàn đúng fixture.
- [ ] Lane 5. CLI với input lỗi và stderr. Save `.audit/refactor-sql-mvvm/R00/worker-5/scenario.png`. Pass when không có SQL một phần bị coi là thành công.
- [ ] Lane 6. Format vùng chọn trong SSMS. Save `.audit/refactor-sql-mvvm/R00/worker-6/scenario.png`. Pass when vùng được chọn đổi đúng và clipboard được khôi phục.
- [ ] Lane 7. Format vùng chọn PostgreSQL trong DBeaver. Save `.audit/refactor-sql-mvvm/R00/worker-7/scenario.png`. Pass when đúng dialect và không đổi tab hoặc focus.
- [ ] Lane 8. Completion trên câu chưa hoàn chỉnh ở SSMS. Save `.audit/refactor-sql-mvvm/R00/worker-8/scenario.png`. Pass when popup trả mục đúng và không chiếm focus.
- [ ] Lane 9. Completion PostgreSQL với quoted alias trong DBeaver. Save `.audit/refactor-sql-mvvm/R00/worker-9/scenario.png`. Pass when đúng tên, scope và edit.
- [ ] Lane 10. Hủy format hoặc đổi vùng chọn khi subprocess đang chạy. Save `.audit/refactor-sql-mvvm/R00/worker-10/scenario.png`. Pass when không dán vào vùng mới và không còn process mồ côi.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Thời gian format qua executable theo fixture và thời gian API completion, allocations theo từng metric riêng.
- [ ] Probe. Format cold hoặc warm được ghi riêng. Dùng fixture T-SQL và PostgreSQL cố định, cùng output checksum. So engine Complete, Prepare và TryFilter độc lập. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** None. R00 is not review-gated.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R00 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Chuẩn hóa dialect và giới hạn hỗ trợ công khai (R01)

**Depends on.** R00.

**Files.**

- [x] Tạo `src/Zea.SqlFormat/Dialects/SqlDialectId.cs` và `SqlDialectRegistry.cs`.
- [x] Sửa `src/Zea.SqlFormat/SqlFormatter.cs`, `Program.cs` và `Completion/CompletionGrammarInspection.cs`.
- [x] Sửa `src/Zea.SqlFormat/Completion/SqlCompletionEngine.cs` và `src/Zea.SqlIntegration/DBeaverSqlDialect.cs`.
- [x] Cập nhật `docs/sql-tools.md`, CLI fixtures và capability checks.

**Build.**

- [x] Định nghĩa hai ID chuẩn `tsql` và `postgres`. Chuẩn hóa tên không phân biệt hoa thường tại boundary.
- [x] Giữ alias đã công bố hoặc đã kiểm thử. Test `postgresql`, `pgsql`, `sqlserver`, `mssql` và `t-sql` trước khi công bố đồng nhất giữa entry point.
- [x] Để `--dialects` trả đúng hai tên chuẩn. Formatter và completion từ chối dialect chưa hỗ trợ bằng kết quả có chủ đích.
- [x] Giữ nhận diện nhãn driver trong adapter DBeaver, sau đó đối chiếu registry. Không suy ra hỗ trợ từ việc grammar có nhánh tương ứng.
- [x] Khai báo khả năng format, completion, schema và chuyển log độc lập. Chuyển log hiện chỉ T-SQL. Giữ các cặp schema đã xác minh.
- [x] Không xóa grammar đa dialect hoặc code sinh tự động ở bước này. Việc thu hẹp danh sách công khai là thay đổi hành vi có chủ đích.

**You see.**

- [ ] CLI chỉ liệt kê T-SQL và PostgreSQL. Dialect khác báo chưa hỗ trợ và không ghi ngược vào editor. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R01/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [x] Chạy SqlFormatChecks qua runner và toàn bộ checks/corpus khả dụng theo gate đã duyệt. Report tại `.audit/refactor-sql-mvvm/R01/full-available-baseline/report.json`.
- [x] Kiểm tra danh sách đúng hai tên, alias cùng kết quả, dialect không biết trả exit code 2 ở CLI và completion không dùng keyword T-SQL như fallback.
- [ ] Kiểm tra DBeaver phát hiện database ngoài phạm vi thì dừng với lỗi rõ ràng. Không thay nội dung editor hoặc clipboard.
- [x] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R01/full-available-baseline/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Gọi --dialects ở trunk và head. Save `.audit/refactor-sql-mvvm/R01/worker-1/scenario.png`. Pass when head chỉ có tsql và postgres, khác biệt trunk được ghi là chủ đích.
- [ ] Lane 2. Format cùng input qua postgres và postgresql. Save `.audit/refactor-sql-mvvm/R01/worker-2/scenario.png`. Pass when output và trạng thái lỗi đồng nhất.
- [ ] Lane 3. Gọi CLI với mysql, oracle và dialect không biết. Save `.audit/refactor-sql-mvvm/R01/worker-3/scenario.png`. Pass when exit code 2, stderr rõ và không có SQL output.
- [ ] Lane 4. DBeaver có driver ngoài phạm vi trong profile thử nghiệm. Save `.audit/refactor-sql-mvvm/R01/worker-4/scenario.png`. Pass when tác vụ bị từ chối và editor giữ nguyên.
- [ ] Lane 5. Format T-SQL tại SSMS. Save `.audit/refactor-sql-mvvm/R01/worker-5/scenario.png`. Pass when kết quả đúng fixture đã chấp nhận.
- [ ] Lane 6. Format PostgreSQL tại DBeaver. Save `.audit/refactor-sql-mvvm/R01/worker-6/scenario.png`. Pass when kết quả đúng fixture đã chấp nhận.
- [ ] Lane 7. Completion T-SQL và PostgreSQL tại hai editor. Save `.audit/refactor-sql-mvvm/R01/worker-7/scenario.png`. Pass when không có builtins hoặc keyword lẫn dialect.
- [ ] Lane 8. Refresh schema hai cặp editor-engine hiện có. Save `.audit/refactor-sql-mvvm/R01/worker-8/scenario.png`. Pass when chỉ cặp đã xác minh được thực thi.
- [ ] Lane 9. Dùng alias tại entry point completion trong harness đã tạo ở R00. Save `.audit/refactor-sql-mvvm/R01/worker-9/scenario.png`. Pass when cùng dialect chuẩn và cùng edit.
- [ ] Lane 10. Convert log T-SQL rồi format. Save `.audit/refactor-sql-mvvm/R01/worker-10/scenario.png`. Pass when giá trị và cấu trúc đúng, không nhận là chuyển đổi sang PostgreSQL.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Thời gian format qua executable theo fixture và thời gian API completion, allocations theo từng metric riêng.
- [ ] Probe. Format cold hoặc warm được ghi riêng. Dùng fixture T-SQL và PostgreSQL cố định, cùng output checksum. So engine Complete, Prepare và TryFilter độc lập. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** The operator reviews before merge.

- [ ] Copy lane 1, 2 và các lane đổi interaction vào `.audit/refactor-sql-mvvm/review/R01/`.
- [ ] Record a 30 to 60 second video của CLI hoặc desktop interaction liên quan. Lưu `.audit/refactor-sql-mvvm/review/R01/review.mp4`.
- [ ] Post the screenshots and the video in chat. Dừng ở merge-ready cho người dùng review.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R01 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Tách thư viện lõi SQL khỏi executable (R02)

**Depends on.** R01.

**Files.**

- [ ] Tạo `src/Zea.Sql.Core/Zea.Sql.Core.csproj`.
- [ ] Di chuyển logic thuần từ `src/Zea.SqlFormat/` vào `src/Zea.Sql.Core/`, giữ CLI ở project cũ.
- [ ] Cập nhật project references trong `src/`, `scripts/*Checks/` và phần publish.
- [ ] Cập nhật resource licenses, hướng dẫn sinh grammar và `scripts/CompletionLatencyChecks/`.
- [ ] Cập nhật `Zea.Tweakr.slnx`, source hashes trong latency harness và source reads trong `tests/Zea.Tweakr/Test-DesktopHotkeys.ps1` nếu namespace hoặc đường dẫn đổi.

**Build.**

- [ ] Đưa formatter, parser, completion model, dialect registry và engine vào thư viện portable `net10.0`. Không tham chiếu Avalonia, WPF hoặc Windows APIs.
- [ ] Giữ `Zea.SqlFormat` là executable mỏng, bảo toàn stdin, stdout, stderr, cờ CLI và exit code.
- [ ] Công khai API format tối thiểu cho CLI gọi từ assembly khác. Giữ parser adapters và layout internals ẩn. Không đổi mọi kiểu internal thành public.
- [ ] Chuyển package references, generated grammar, attribution và license assets đúng nơi. Cập nhật namespace, callers và command sinh grammar trong cùng PR.
- [ ] Để `Zea.SqlIntegration` phụ thuộc lõi SQL, không phụ thuộc project CLI. Giữ `SqlToolProcess` gọi executable như trước.
- [ ] Giữ `Zea.SqlLogConvert` riêng. Không ép converter dùng parser mới hoặc hỗ trợ PostgreSQL trong đợt này.
- [ ] Cập nhật harness latency vốn publish project formatter và source hashes. Không bỏ checksum hoặc đếm kết quả để làm probe chạy được.

**You see.**

- [ ] Lõi SQL build độc lập không cần GUI. CLI và ứng dụng portable vẫn gọi đúng executable và trả cùng kết quả. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R02/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy `dotnet build src/Zea.Sql.Core/Zea.Sql.Core.csproj -c Release` và nhóm core, integration.
- [ ] Kiểm tra dependency graph không có đường từ Core tới CLI, Avalonia hoặc SqlIntegration.
- [ ] Thêm caller test từ assembly riêng cho API format. Kiểm tra cả success và diagnostic, không dùng reflection để vượt qua ranh giới public.
- [ ] Build ứng dụng và hai executable. Kiểm tra resource licenses và publish layout bằng script release trong thư mục output mới.
- [ ] Chạy toàn bộ corpus format và completion trước và sau. Chỉ chấp nhận khác biệt danh sách dialect đã duyệt ở R01.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R02/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Format CLI trên corpus T-SQL cùng một mẫu ở trunk và head. Save `.audit/refactor-sql-mvvm/R02/worker-1/scenario.png`. Pass when stdout, exit code và nội dung protected khớp contract.
- [ ] Lane 2. Format CLI PostgreSQL có dollar strings và comments. Save `.audit/refactor-sql-mvvm/R02/worker-2/scenario.png`. Pass when token được bảo toàn và lần format thứ hai ổn định.
- [ ] Lane 3. Format preserve-tokens trên T-SQL nhiều statement. Save `.audit/refactor-sql-mvvm/R02/worker-3/scenario.png`. Pass when chỉ khoảng trắng được phép thay đổi.
- [ ] Lane 4. PostgreSQL input có ambiguous backslash. Save `.audit/refactor-sql-mvvm/R02/worker-4/scenario.png`. Pass when giữ nguyên input hoặc kết quả an toàn đúng fixture.
- [ ] Lane 5. CLI với input lỗi và stderr. Save `.audit/refactor-sql-mvvm/R02/worker-5/scenario.png`. Pass when không có SQL một phần bị coi là thành công.
- [ ] Lane 6. Format vùng chọn trong SSMS. Save `.audit/refactor-sql-mvvm/R02/worker-6/scenario.png`. Pass when vùng được chọn đổi đúng và clipboard được khôi phục.
- [ ] Lane 7. Format vùng chọn PostgreSQL trong DBeaver. Save `.audit/refactor-sql-mvvm/R02/worker-7/scenario.png`. Pass when đúng dialect và không đổi tab hoặc focus.
- [ ] Lane 8. Completion trên câu chưa hoàn chỉnh ở SSMS. Save `.audit/refactor-sql-mvvm/R02/worker-8/scenario.png`. Pass when popup trả mục đúng và không chiếm focus.
- [ ] Lane 9. Completion PostgreSQL với quoted alias trong DBeaver. Save `.audit/refactor-sql-mvvm/R02/worker-9/scenario.png`. Pass when đúng tên, scope và edit.
- [ ] Lane 10. Hủy format hoặc đổi vùng chọn khi subprocess đang chạy. Save `.audit/refactor-sql-mvvm/R02/worker-10/scenario.png`. Pass when không dán vào vùng mới và không còn process mồ côi.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Thời gian format qua executable theo fixture và thời gian API completion, allocations theo từng metric riêng.
- [ ] Probe. Format cold hoặc warm được ghi riêng. Dùng fixture T-SQL và PostgreSQL cố định, cùng output checksum. So engine Complete, Prepare và TryFilter độc lập. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** None. R02 is not review-gated.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R02 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Tập trung quy tắc T-SQL và PostgreSQL (R03)

**Depends on.** R02.

**Files.**

- [ ] Tạo `src/Zea.Sql.Core/Dialects/TsqlDialectProfile.cs` và `PostgreSqlDialectProfile.cs`.
- [ ] Sửa `Completion/SqlCompletionEngine.cs`, `CompletionSyntax.cs`, `CompletionLexing.cs` trong Core.
- [ ] Sửa `Parsing/SqlGrammarPredicates.cs` qua API hỗ trợ, không sửa tay file Generated.
- [ ] Bổ sung fixture cho định danh, functions, types và name resolution.

**Build.**

- [ ] Gom quoting, escaping, keyword, built-in function, type fallback và quy tắc so sánh tên vào profile tương ứng.
- [ ] Biểu diễn khác biệt ngữ nghĩa bằng policy có tên khi dữ liệu bảng không đủ. Giữ logic chung ở engine.
- [ ] Dùng profile cho các predicate lexical có thể chia sẻ. Không thay grammar bằng danh sách keyword.
- [ ] Tách quy tắc dialect khỏi thông tin runtime như collation và search path trong catalog. Không gom các thông tin này thành một bool case-sensitive.
- [ ] Giữ scope rules của T-SQL và PostgreSQL bằng các test cụ thể. Không dùng nhánh else để mặc định thành T-SQL.

**You see.**

- [ ] Hai dialect giữ đúng gợi ý và cách chèn tên. Thêm quy tắc mới cho một dialect không phải sửa các nhánh chọn dialect rải trong engine. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R03/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy nhóm core và `CompletionGrammarChecks`.
- [ ] Kiểm tra alias quoted và unquoted, reserved name, escaping, PostgreSQL lower-case folding, search path và T-SQL collation theo fixture.
- [ ] Kiểm tra builtins và keyword không trộn giữa hai dialect. Giữ thứ tự và toàn bộ payload edit của fixture hiện có.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R03/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Gõ và chọn cùng một tên có quote ở trunk và head. Save `.audit/refactor-sql-mvvm/R03/worker-1/scenario.png`. Pass when candidate và whole edit khớp contract.
- [ ] Lane 2. Format T-SQL với identifier brackets và nested comments. Save `.audit/refactor-sql-mvvm/R03/worker-2/scenario.png`. Pass when protected content giữ nguyên.
- [ ] Lane 3. Format PostgreSQL có dollar string và escape string. Save `.audit/refactor-sql-mvvm/R03/worker-3/scenario.png`. Pass when protected content và delimiters giữ nguyên.
- [ ] Lane 4. Gõ trong literal hoặc comment. Save `.audit/refactor-sql-mvvm/R03/worker-4/scenario.png`. Pass when không xuất hiện gợi ý gây sửa vùng được bảo vệ.
- [ ] Lane 5. Gõ PostgreSQL quoted alias khác hoa thường. Save `.audit/refactor-sql-mvvm/R03/worker-5/scenario.png`. Pass when giữ đúng case và source binding.
- [ ] Lane 6. Gõ T-SQL với local variables và temp names. Save `.audit/refactor-sql-mvvm/R03/worker-6/scenario.png`. Pass when đúng policy của T-SQL.
- [ ] Lane 7. Đổi dialect giữa hai editor. Save `.audit/refactor-sql-mvvm/R03/worker-7/scenario.png`. Pass when không tái dùng token hoặc candidate sai dialect.
- [ ] Lane 8. Gõ SQL chưa đóng quote rồi sửa lại. Save `.audit/refactor-sql-mvvm/R03/worker-8/scenario.png`. Pass when phục hồi đúng và không sai UTF-16 span.
- [ ] Lane 9. Gõ câu có CTE và correlated subquery. Save `.audit/refactor-sql-mvvm/R03/worker-9/scenario.png`. Pass when gợi ý chỉ từ scope được nhìn thấy.
- [ ] Lane 10. Gõ nhanh, hủy và chuyển tab. Save `.audit/refactor-sql-mvvm/R03/worker-10/scenario.png`. Pass when không publish kết quả từ nguồn cũ.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Median milliseconds per API call cho Complete, Prepare, TryFilter và allocations. Đo input-to-popup riêng khi consumer presentation thay đổi.
- [ ] Probe. Dùng latency harness hiện có và fixture PostgreSQL bổ sung ở R00. Xác minh item count và full edit checksum trước mọi phép đo. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** None. R03 is not review-gated.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R03 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Chuẩn hóa snapshot và chia sẻ phân tích lexical có kiểm chứng (R04)

**Depends on.** R03.

**Files.**

- [ ] Tạo `src/Zea.Sql.Core/Analysis/SqlSourceSnapshot.cs`, `SqlTextSpan.cs` và lexical contract.
- [ ] Sửa adapter trong `Parsing/`, `Completion/CompletionLexing.cs` và `Postgres/`.
- [ ] Bổ sung fixture cross-consumer cùng transcript token và protected spans.

**Build.**

- [ ] Định nghĩa văn bản bất biến, dialect, phiên bản và lexical options. Span dùng UTF-16, end-exclusive.
- [ ] Giữ raw text, trivia, protected spans, complete hoặc incomplete và diagnostics trong kết quả lexical. Không lộ token ANTLR mutable ra API chung.
- [ ] Cung cấp cách phân tích theo nhu cầu format và completion. Completion giữ khả năng đọc văn bản chưa hoàn chỉnh.
- [ ] Dùng adapter cho các đường hiện có. Chia sẻ identifier rules, quote scanning hoặc delimiter facts chỉ sau khi fixture chứng minh tương đương.
- [ ] Giữ PostgreSQL source-preserving lexer nếu chưa đạt tương đương. Ghi phần đã chia sẻ và phần còn riêng. Không viết universal AST.
- [ ] Mỗi request sở hữu parser state. Nếu thêm cache thì chỉ cache kết quả bất biến, có key dialect, options và source revision. Chưa thêm cache cross-process.

**You see.**

- [ ] Consumers dùng chung kiểu nguồn và span. Format giữ độ an toàn hiện tại, completion vẫn hoạt động khi SQL chưa hoàn chỉnh. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R04/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy corpus lexical cả hai dialect và nhóm core.
- [ ] Kiểm tra ghép raw tokens và trivia khôi phục đúng từng code unit của nguồn, gồm CRLF và surrogate pairs.
- [ ] Kiểm tra comments, escaped quotes, PostgreSQL dollar strings và ambiguous backslash. Unfinished text không làm format falsely validated.
- [ ] Kiểm tra cancellation và requests khác dialect hoặc lexical options không dùng nhầm kết quả.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R04/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Gõ và chọn cùng một tên có quote ở trunk và head. Save `.audit/refactor-sql-mvvm/R04/worker-1/scenario.png`. Pass when candidate và whole edit khớp contract.
- [ ] Lane 2. Format T-SQL với identifier brackets và nested comments. Save `.audit/refactor-sql-mvvm/R04/worker-2/scenario.png`. Pass when protected content giữ nguyên.
- [ ] Lane 3. Format PostgreSQL có dollar string và escape string. Save `.audit/refactor-sql-mvvm/R04/worker-3/scenario.png`. Pass when protected content và delimiters giữ nguyên.
- [ ] Lane 4. Gõ trong literal hoặc comment. Save `.audit/refactor-sql-mvvm/R04/worker-4/scenario.png`. Pass when không xuất hiện gợi ý gây sửa vùng được bảo vệ.
- [ ] Lane 5. Gõ PostgreSQL quoted alias khác hoa thường. Save `.audit/refactor-sql-mvvm/R04/worker-5/scenario.png`. Pass when giữ đúng case và source binding.
- [ ] Lane 6. Gõ T-SQL với local variables và temp names. Save `.audit/refactor-sql-mvvm/R04/worker-6/scenario.png`. Pass when đúng policy của T-SQL.
- [ ] Lane 7. Đổi dialect giữa hai editor. Save `.audit/refactor-sql-mvvm/R04/worker-7/scenario.png`. Pass when không tái dùng token hoặc candidate sai dialect.
- [ ] Lane 8. Gõ SQL chưa đóng quote rồi sửa lại. Save `.audit/refactor-sql-mvvm/R04/worker-8/scenario.png`. Pass when phục hồi đúng và không sai UTF-16 span.
- [ ] Lane 9. Gõ câu có CTE và correlated subquery. Save `.audit/refactor-sql-mvvm/R04/worker-9/scenario.png`. Pass when gợi ý chỉ từ scope được nhìn thấy.
- [ ] Lane 10. Gõ nhanh, hủy và chuyển tab. Save `.audit/refactor-sql-mvvm/R04/worker-10/scenario.png`. Pass when không publish kết quả từ nguồn cũ.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Median milliseconds per API call cho Complete, Prepare, TryFilter và allocations. Đo input-to-popup riêng khi consumer presentation thay đổi.
- [ ] Probe. Dùng latency harness hiện có và fixture PostgreSQL bổ sung ở R00. Xác minh item count và full edit checksum trước mọi phép đo. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** None. R04 is not review-gated.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R04 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Tách cú pháp phục hồi khỏi phân giải catalog (R05)

**Depends on.** R04.

**Files.**

- [ ] Tách `src/Zea.Sql.Core/Completion/CompletionSyntax.cs` thành syntax reader và binder theo domain.
- [ ] Sửa `SqlCompletionEngine.cs`, `PreparedCompletion.cs` và models liên quan.
- [ ] Bổ sung tests scope, catalog revision và stale prepared completion.

**Build.**

- [ ] Để syntax reader tạo statement, scope, alias, CTE và cấu trúc nguồn từ snapshot, không truy cập database hoặc catalog.
- [ ] Để semantic binder nhận syntax cùng catalog bất biến và tạo resolved hoặc unresolved sources với tuple completeness và column origins.
- [ ] Giữ completion ordering, qualification, wildcard expansion, correlated query và shadowing theo fixture.
- [ ] Giữ grammar inspector riêng để tạo caret expectations. Chỉ dùng inspection reliable để giới hạn proposals theo hợp đồng hiện tại.
- [ ] Gắn prepared completion với source, dialect và phiên catalog cần thiết. Catalog đổi phải làm mới binding phù hợp.
- [ ] Chuyển callers và xóa API nội bộ cũ trong cùng PR. Không giữ hai reader cạnh nhau chạy dài hạn.

**You see.**

- [ ] Cùng syntax có thể được bind lại khi schema đổi. Gợi ý không giữ bảng, cột hoặc quyền từ catalog trước. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R05/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy `CompletionChecks`, `CompletionGrammarChecks`, `CompletionPredictionChecks` và nhóm core.
- [ ] Kiểm tra CTE, recursive CTE, derived sources, lateral hoặc APPLY, UNION scope, ambiguous names, search path và incomplete tuples.
- [ ] Kiểm tra thay catalog thì gợi ý cập nhật. Chỉ bind lại khi phù hợp, không dùng stale prepared candidates.
- [ ] Kiểm tra không có wildcard expansion làm mất cột chưa biết. Assert whole edited SQL và caret theo UTF-16.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R05/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Chọn cùng một completion ở trunk và head. Save `.audit/refactor-sql-mvvm/R05/worker-1/scenario.png`. Pass when SQL cuối cùng và vị trí caret theo contract.
- [ ] Lane 2. Gõ CTE rồi truy vấn CTE trong SSMS. Save `.audit/refactor-sql-mvvm/R05/worker-2/scenario.png`. Pass when đúng cột và không rò scope.
- [ ] Lane 3. Gõ recursive CTE hoặc lateral trong PostgreSQL. Save `.audit/refactor-sql-mvvm/R05/worker-3/scenario.png`. Pass when đúng visibility theo fixture.
- [ ] Lane 4. Gõ với hai bảng cùng basename. Save `.audit/refactor-sql-mvvm/R05/worker-4/scenario.png`. Pass when qualification phân biệt đúng nguồn.
- [ ] Lane 5. Gõ wildcard với nguồn chưa xác định. Save `.audit/refactor-sql-mvvm/R05/worker-5/scenario.png`. Pass when không expand làm mất cột chưa biết.
- [ ] Lane 6. Đổi catalog fixture trong cùng session. Save `.audit/refactor-sql-mvvm/R05/worker-6/scenario.png`. Pass when không giữ candidate thuộc catalog cũ.
- [ ] Lane 7. Nhấn Tab và Enter, giữ rồi nhả phím. Save `.audit/refactor-sql-mvvm/R05/worker-7/scenario.png`. Pass when commit đúng một lần sau gesture hợp lệ.
- [ ] Lane 8. Click item rồi release tại item khác hoặc đổi site. Save `.audit/refactor-sql-mvvm/R05/worker-8/scenario.png`. Pass when không commit item không còn hợp lệ.
- [ ] Lane 9. Di chuyển popup qua màn hình có DPI khác. Save `.audit/refactor-sql-mvvm/R05/worker-9/scenario.png`. Pass when đúng anchor, không lấy focus, scrolling đúng.
- [ ] Lane 10. Undo sau insertion rồi tắt completion và thoát. Save `.audit/refactor-sql-mvvm/R05/worker-10/scenario.png`. Pass when undo đúng và native completion được trả lại.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Median milliseconds per API call cho Complete, Prepare, TryFilter và allocations. Đo input-to-popup riêng khi consumer presentation thay đổi.
- [ ] Probe. Dùng latency harness hiện có và fixture PostgreSQL bổ sung ở R00. Xác minh item count và full edit checksum trước mọi phép đo. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** None. R05 is not review-gated.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R05 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Tách provider schema khỏi thao tác editor (R06)

**Depends on.** R05.

**Files.**

- [ ] Tạo provider và contracts trong `src/Zea.SqlIntegration/Completion/Catalog/`.
- [ ] Sửa `SqlCompletionHost.CatalogCapture.cs`, `SqlCompletionHost.DBeaverCatalogCapture.cs` và connection-context adapters.
- [ ] Giữ `SqlServerSchemaProtocol.cs` và `PostgreSqlSchemaProtocol.cs` sau provider.

**Build.**

- [ ] Để provider engine sở hữu query metadata, protocol parse, xác minh kết quả và capability.
- [ ] Để adapter editor sở hữu capture context, scratch tab, chạy query qua editor, đọc result và cleanup.
- [ ] Đăng ký tường minh hai cặp schema hiện có là T-SQL qua SSMS và PostgreSQL qua DBeaver. Không suy ra hỗ trợ cặp mới.
- [ ] Giữ kiểm tra editor identity, connection identity, principal, stale context, complete result và cleanup-before-return.
- [ ] Giữ worker MTA, queue giới hạn và UI-thread contract của từng service. Không bọc toàn bộ flow bằng Task.Run.
- [ ] Trả kết quả typed cho unsupported, stale, cancelled, cleanup incomplete và query failure. Không biến chúng thành empty catalog.

**You see.**

- [ ] Refresh schema giữ cache cũ khi không xác minh được nguồn hoặc cleanup. Provider không gọi trực tiếp Avalonia controls. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R06/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy `CompletionHostChecks`, `CompletionSchemaChecks`, `PostgreSqlSchemaChecks` và `NativeCompletionChecks`.
- [ ] Bổ sung test dispatch theo cặp editor-engine, từ chối T-SQL DBeaver schema khi chưa có hỗ trợ đã kiểm chứng.
- [ ] Kiểm tra cancellation trước dispatch không chạy lệnh. Cancellation sau dispatch vẫn đợi cleanup cần thiết.
- [ ] Dùng fixture transport có fault injection để kiểm tra mọi bước cleanup. Live dùng database fixture được cho phép, không dùng database production.
- [ ] Thêm helper process được kiểm tra trong PR để test UTF-8, stdout và stderr lớn, cancellation và timeout của `SqlToolProcess`. Không chỉ test mock process.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R06/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Refresh schema cùng connection ở trunk và head. Save `.audit/refactor-sql-mvvm/R06/worker-1/scenario.png`. Pass when catalog và trạng thái editor cuối cùng đúng contract.
- [ ] Lane 2. Refresh T-SQL tại SSMS fixture đã được cho phép. Save `.audit/refactor-sql-mvvm/R06/worker-2/scenario.png`. Pass when identity và metadata được xác minh trước khi lưu.
- [ ] Lane 3. Refresh PostgreSQL tại DBeaver fixture đã được cho phép. Save `.audit/refactor-sql-mvvm/R06/worker-3/scenario.png`. Pass when đúng endpoint, principal và database.
- [ ] Lane 4. Yêu cầu cặp editor-engine chưa hỗ trợ trong harness. Save `.audit/refactor-sql-mvvm/R06/worker-4/scenario.png`. Pass when không gửi query và cache cũ còn nguyên.
- [ ] Lane 5. Chuyển tab khi đang capture hoặc chờ kết quả. Save `.audit/refactor-sql-mvvm/R06/worker-5/scenario.png`. Pass when từ chối stale context và không lưu catalog nhầm.
- [ ] Lane 6. Hủy trước khi lệnh được dispatch. Save `.audit/refactor-sql-mvvm/R06/worker-6/scenario.png`. Pass when không mở scratch tab hoặc chạy query.
- [ ] Lane 7. Hủy sau khi query được dispatch. Save `.audit/refactor-sql-mvvm/R06/worker-7/scenario.png`. Pass when hoàn tất cleanup cần thiết trước khi trả về.
- [ ] Lane 8. Giả lập result thiếu hoặc sai protocol trong harness. Save `.audit/refactor-sql-mvvm/R06/worker-8/scenario.png`. Pass when không thay cache đã xác minh.
- [ ] Lane 9. Giả lập clipboard bị chiếm hoặc bị người dùng đổi. Save `.audit/refactor-sql-mvvm/R06/worker-9/scenario.png`. Pass when không ghi đè clipboard mới.
- [ ] Lane 10. Thoát ứng dụng khi schema refresh đang chạy. Save `.audit/refactor-sql-mvvm/R06/worker-10/scenario.png`. Pass when không còn scratch tab thuộc tác vụ và không mất native state.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Thời gian format end-to-end, input-to-popup, schema refresh và shutdown, mỗi scenario báo riêng.
- [ ] Probe. Đo một fixture connection có cache warm và cold được tách. Schema query time báo riêng. Không coi tốc độ network là tốc độ binder. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** None. R06 is not review-gated.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R06 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Chuẩn hóa danh tính catalog và chuyển cache an toàn (R07)

**Depends on.** R06.

**Files.**

- [ ] Sửa `src/Zea.SqlIntegration/Completion/Catalog/SqlVerifiedCatalog.cs` và `SqlEditorCatalogs.cs`.
- [ ] Bổ sung `CatalogIdentity` có phần chung và payload engine đã xác minh.
- [ ] Bổ sung migration fixtures cho cache v1 và test isolation.

**Build.**

- [ ] Để provider xác định canonical identity theo engine, endpoint, database và phạm vi quyền cần thiết. Không ép mọi engine theo trường SQL Server.
- [ ] Tách record snapshot ngữ nghĩa khỏi bằng chứng xác minh và thông tin lưu trữ.
- [ ] Version schema cache. Đưa engine cùng các thành phần identity cần thiết vào key và tên file mới.
- [ ] Đọc v1 theo policy tương thích có kiểm tra. Nếu không chứng minh được identity thì coi là cache miss và yêu cầu refresh, giữ nguyên file cũ.
- [ ] Ghi atomic vào file mới. Không overwrite hai engine có cùng nhãn server và database. Không nâng phạm vi quyền qua cache.
- [ ] Không xóa cache người dùng trong migration. Chuyển alias về cùng canonical identity.

**You see.**

- [ ] Hai connection có nhãn giống nhau nhưng khác engine hoặc phạm vi quyền không nhận nhầm catalog. Cache cũ không bị mất do nâng cấp. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R07/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy `PostgreSqlSchemaChecks`, `CompletionSchemaChecks` và nhóm integration.
- [ ] Kiểm tra alias identity, endpoint, principal hoặc visibility, corruption, wrong version, interrupted write và file lock.
- [ ] Kiểm tra migration v1 hợp lệ, migration không xác minh được thành cache miss và giữ bytes file cũ.
- [ ] Kiểm tra engine mới và v1 file cùng tồn tại, không stale write đè catalog vừa refresh.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R07/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Mở cùng cache v1 ở trunk và head trong bản sao. Save `.audit/refactor-sql-mvvm/R07/worker-1/scenario.png`. Pass when head migrate có xác minh hoặc cache miss rõ, giữ file gốc.
- [ ] Lane 2. Refresh hai engine có cùng nhãn server và database. Save `.audit/refactor-sql-mvvm/R07/worker-2/scenario.png`. Pass when file và snapshot không ghi đè lẫn nhau.
- [ ] Lane 3. Mở alias postgres và postgresql cùng endpoint. Save `.audit/refactor-sql-mvvm/R07/worker-3/scenario.png`. Pass when dùng cùng canonical identity.
- [ ] Lane 4. Đổi principal hoặc phạm vi quyền của fixture. Save `.audit/refactor-sql-mvvm/R07/worker-4/scenario.png`. Pass when không dùng catalog ngoài phạm vi đã xác minh.
- [ ] Lane 5. Ngắt ghi file cache trong harness. Save `.audit/refactor-sql-mvvm/R07/worker-5/scenario.png`. Pass when bản committed trước còn đọc được.
- [ ] Lane 6. Mở cache sai hash hoặc version. Save `.audit/refactor-sql-mvvm/R07/worker-6/scenario.png`. Pass when bỏ qua có chủ đích, không dùng dữ liệu lỗi.
- [ ] Lane 7. Mở cache đang bị khóa. Save `.audit/refactor-sql-mvvm/R07/worker-7/scenario.png`. Pass when ứng dụng xử lý lỗi và giữ trạng thái trước.
- [ ] Lane 8. Refresh rồi restart production app trong profile thử nghiệm. Save `.audit/refactor-sql-mvvm/R07/worker-8/scenario.png`. Pass when đọc lại đúng catalog đã lưu.
- [ ] Lane 9. Đổi connection khi warm cache đang chạy. Save `.audit/refactor-sql-mvvm/R07/worker-9/scenario.png`. Pass when không publish catalog cho connection cũ.
- [ ] Lane 10. Hủy refresh trước persistence. Save `.audit/refactor-sql-mvvm/R07/worker-10/scenario.png`. Pass when cache trước giữ nguyên từng byte.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Thời gian format end-to-end, input-to-popup, schema refresh và shutdown, mỗi scenario báo riêng.
- [ ] Probe. Đo một fixture connection có cache warm và cold được tách. Schema query time báo riêng. Không coi tốc độ network là tốc độ binder. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** None. R07 is not review-gated.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R07 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Tách giao dịch Settings khỏi App và controls (R08)

**Depends on.** R07.

**Files.**

- [ ] Tạo `src/Zea.Tweakr/Features/Settings/SettingsStore.cs`, `SettingsCoordinator.cs` và result model.
- [ ] Sửa `FeatureSettings.cs`, `App.axaml.cs` và `StartupRegistration.cs`.
- [ ] Tạo `scripts/SettingsChecks/` và cập nhật `StartupChecks` khi di chuyển source.

**Build.**

- [ ] Giữ FeatureSettings là immutable snapshot. Chuyển JSON, INI migration và atomic save vào store có thể thay thế trong tests.
- [ ] Giữ Registry làm nguồn StartWithWindows, không serialize tùy chọn này vào JSON.
- [ ] Coordinator thực hiện apply runtime, startup và save theo policy hiện có, với compensation có kết quả rõ.
- [ ] Phân biệt Applied, RejectedAndRestored và RecoveryIncomplete. Khi chưa xác nhận được state thực thì báo chưa đồng bộ, không giả định rollback thành công.
- [ ] Giữ áp dụng ngay khi đổi checkbox. Chưa đổi layout hoặc chuyển sang nút Save.
- [ ] Thông báo lỗi bằng dữ liệu trình bày, không tạo Notification Avalonia trong logic quyết định.

**You see.**

- [ ] Thay settings vẫn có hiệu lực ngay. Khi lưu hoặc khôi phục thất bại, người dùng nhận trạng thái đúng với phần đã xác minh. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R08/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy `StartupChecks`, `UpdateChecks` và `dotnet run --project scripts/SettingsChecks -c Release` sau khi tạo.
- [ ] Inject lỗi apply, Registry, JSON save và lỗi khôi phục tại từng boundary. Assert snapshot, file và hiệu ứng bên ngoài đã xác minh.
- [ ] Kiểm tra JSON cũ, mặc định CloseToTray, INI migration và StartWithWindows không nằm trong JSON.
- [ ] Kiểm tra publish settings trong code không tự kích hoạt vòng lưu mới.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R08/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Đổi cùng checkbox ở trunk và head. Save `.audit/refactor-sql-mvvm/R08/worker-1/scenario.png`. Pass when hiệu ứng bên ngoài khớp contract, trừ cải thiện báo RecoveryIncomplete đã duyệt.
- [ ] Lane 2. Mở Settings lần đầu rồi đóng và mở lại. Save `.audit/refactor-sql-mvvm/R08/worker-2/scenario.png`. Pass when nạp đúng sáu tùy chọn, không phát sinh ghi lúc nạp.
- [ ] Lane 3. Đổi từng tùy chọn chức năng. Save `.audit/refactor-sql-mvvm/R08/worker-3/scenario.png`. Pass when áp dụng ngay đúng một lần.
- [ ] Lane 4. Bật và tắt StartWithWindows trong profile thử nghiệm. Save `.audit/refactor-sql-mvvm/R08/worker-4/scenario.png`. Pass when Registry readback đúng, JSON không lưu trường này.
- [ ] Lane 5. Dùng JSON cũ và legacy INI trong profile thử nghiệm. Save `.audit/refactor-sql-mvvm/R08/worker-5/scenario.png`. Pass when giữ defaults và migration theo fixture.
- [ ] Lane 6. Inject lỗi lưu settings bằng fault harness. Save `.audit/refactor-sql-mvvm/R08/worker-6/scenario.png`. Pass when hiển thị giá trị đã khôi phục và báo lỗi đúng.
- [ ] Lane 7. Inject lỗi rollback runtime hoặc Registry. Save `.audit/refactor-sql-mvvm/R08/worker-7/scenario.png`. Pass when báo recovery chưa đầy đủ, không tuyên bố state đã đồng bộ.
- [ ] Lane 8. Kiểm tra update khi Settings mở và khi ẩn. Save `.audit/refactor-sql-mvvm/R08/worker-8/scenario.png`. Pass when thông báo đúng nơi, không tự mở Settings.
- [ ] Lane 9. Download hoặc giả lập update status Ready rồi retry lỗi. Save `.audit/refactor-sql-mvvm/R08/worker-9/scenario.png`. Pass when command availability đúng và không chạy trùng.
- [ ] Lane 10. Đóng theo CloseToTray bật và tắt. Save `.audit/refactor-sql-mvvm/R08/worker-10/scenario.png`. Pass when hide hoặc shutdown đúng cấu hình đã chấp nhận.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Startup-to-ready, settings apply, shutdown completion và idle CPU trên workload giống nhau.
- [ ] Probe. Dùng controllable fault workload và production desktop. Tách thời gian scheduler giả khỏi thời gian UI thực. Không đợi chu kỳ 15 phút trong unit checks. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** The operator reviews before merge.

- [ ] Copy lane 1, 2 và các lane đổi interaction vào `.audit/refactor-sql-mvvm/review/R08/`.
- [ ] Record a 30 to 60 second video của CLI hoặc desktop interaction liên quan. Lưu `.audit/refactor-sql-mvvm/review/R08/review.mp4`.
- [ ] Post the screenshots and the video in chat. Dừng ở merge-ready cho người dùng review.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R08 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Tách vòng đời ứng dụng và điều phối tác vụ (R09)

**Depends on.** R08.

**Files.**

- [ ] Tạo `src/Zea.Tweakr/Runtime/ApplicationRuntime.cs` và use cases cần thiết.
- [ ] Sửa `App.axaml.cs`, notification routing và completion lifecycle wiring.
- [ ] Tạo `scripts/RuntimeChecks/`, cập nhật test source links có liên quan.
- [ ] Giữ `AppUpdater.cs` nguyên vị trí nếu không cần di chuyển. Nếu di chuyển, cập nhật probe snapshot và hash trong portable smoke.

**Build.**

- [ ] Để App làm composition root và nối Avalonia lifetime. Runtime sở hữu hotkeys, tasks, token và shutdown.
- [ ] Giữ SQL format, convert log, completion commit và schema refresh không tranh quyền editor hoặc clipboard.
- [ ] Giữ settings window lazy, scheduler hoạt động khi không có settings window, kiểm tra update ban đầu và chu kỳ 15 phút.
- [ ] Giữ thông báo ready tối đa một lần cho một version và chọn đúng nơi hiển thị.
- [ ] Khi thoát, dừng nhận việc, hủy, đợi completion và cleanup rồi mới giải phóng những tài nguyên còn cần cho cleanup.
- [ ] Khi apply update thất bại, tạo lifetime token mới, khôi phục chức năng và scheduler đúng một lần.
- [ ] Dùng clock hoặc scheduler seam trong tests. Không chờ 15 phút thật để test schedule.

**You see.**

- [ ] Ứng dụng chạy nền và thoát đúng dù chưa mở Settings. Restart cập nhật thất bại vẫn cho phép dùng tiếp. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R09/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy `SettingsChecks`, `RuntimeChecks`, `UpdateChecks`, `StartupChecks` và nhóm integration.
- [ ] Kiểm tra stop lặp lại, callback đến muộn, pending SQL hoặc schema, completion commit và cancellation giữa cleanup.
- [ ] Kiểm tra failed restart khôi phục token, hotkeys, completion và schedule đúng một lần.
- [ ] Kiểm tra một notification mỗi version, manual check cạnh scheduled check và lazy window.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R09/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Start rồi exit cùng workload ở trunk và head. Save `.audit/refactor-sql-mvvm/R09/worker-1/scenario.png`. Pass when không còn tác vụ hoặc resource thuộc ứng dụng sau cleanup.
- [ ] Lane 2. Start bình thường không mở settings. Save `.audit/refactor-sql-mvvm/R09/worker-2/scenario.png`. Pass when ứng dụng sống ở tray, window được tạo khi cần.
- [ ] Lane 3. Start với --settings rồi close-to-tray. Save `.audit/refactor-sql-mvvm/R09/worker-3/scenario.png`. Pass when mở đúng một window và giữ runtime hoạt động.
- [ ] Lane 4. Giữ tác vụ format rồi gửi schema hoặc completion command. Save `.audit/refactor-sql-mvvm/R09/worker-4/scenario.png`. Pass when quyền editor không bị tranh.
- [ ] Lane 5. Thoát khi đang capture hoặc commit completion. Save `.audit/refactor-sql-mvvm/R09/worker-5/scenario.png`. Pass when đợi cleanup và restore native state.
- [ ] Lane 6. Thoát khi đang refresh schema. Save `.audit/refactor-sql-mvvm/R09/worker-6/scenario.png`. Pass when scratch context và clipboard được xử lý theo contract.
- [ ] Lane 7. Để Settings ẩn khi scheduled update hoàn tất. Save `.audit/refactor-sql-mvvm/R09/worker-7/scenario.png`. Pass when scheduler vẫn hoạt động và không tự mở window.
- [ ] Lane 8. Manual check cạnh scheduled check qua controllable scheduler. Save `.audit/refactor-sql-mvvm/R09/worker-8/scenario.png`. Pass when chỉ một updater operation có hiệu lực.
- [ ] Lane 9. Inject failed apply bằng runtime fault harness. Save `.audit/refactor-sql-mvvm/R09/worker-9/scenario.png`. Pass when app dùng tiếp được và scheduler được tạo lại đúng một lần.
- [ ] Lane 10. Gửi stop hoặc callback progress lặp khi đang dừng. Save `.audit/refactor-sql-mvvm/R09/worker-10/scenario.png`. Pass when không tạo tác vụ mới, không cập nhật window đã bỏ.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Startup-to-ready, settings apply, shutdown completion và idle CPU trên workload giống nhau.
- [ ] Probe. Dùng controllable fault workload và production desktop. Tách thời gian scheduler giả khỏi thời gian UI thực. Không đợi chu kỳ 15 phút trong unit checks. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** None. R09 is not review-gated.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R09 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Chuyển Settings và Updates sang MVVM (R10)

**Depends on.** R09.

**Files.**

- [ ] Tạo `SettingsViewModel.cs` và `UpdateViewModel.cs` trong `src/Zea.Tweakr/Features/`.
- [ ] Sửa `MainWindow.axaml`, `MainWindow.axaml.cs` và composition root.
- [ ] Tạo `scripts/PresentationChecks/` cho state và command behavior.

**Build.**

- [ ] Binding properties và commands có kiểu. ViewModel nhận coordinator hoặc use case, không đọc control, Registry hoặc file.
- [ ] Dùng AppUpdateStatus làm nguồn trạng thái. Giữ AppUpdater service và khả năng chặn operation đồng thời.
- [ ] Thể hiện busy, error và kết quả recovery incomplete. Không mở thêm UI flow kỹ thuật nếu không giúp người dùng quyết định.
- [ ] Giữ window close, hide, activate, toast rendering và dismissal trong View hoặc presentation adapter.
- [ ] Giữ sáu tùy chọn, layout và chính sách áp dụng ngay. Không thêm navigation framework hoặc generic service locator.
- [ ] Gỡ wiring thủ công đã được binding thay thế, gồm cờ chống lặp chỉ phục vụ mapping cũ.

**You see.**

- [ ] Settings và cập nhật hiển thị cùng hành vi hiện có, với ViewModel kiểm tra được mà không cần tạo Window. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R10/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy `PresentationChecks`, `SettingsChecks`, `RuntimeChecks`, `UpdateChecks` và `StartupChecks`.
- [ ] Kiểm tra property state, command enablement, no reentrant save, lỗi trả về và RecoveryIncomplete.
- [ ] Kiểm tra update Checking, Downloading, Ready, Error và retry không làm command chạy trùng.
- [ ] Build XAML và kiểm tra binding diagnostics. ViewModel không giữ Window hoặc controls.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R10/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Đổi cùng checkbox ở trunk và head. Save `.audit/refactor-sql-mvvm/R10/worker-1/scenario.png`. Pass when hiệu ứng bên ngoài khớp contract, trừ cải thiện báo RecoveryIncomplete đã duyệt.
- [ ] Lane 2. Mở Settings lần đầu rồi đóng và mở lại. Save `.audit/refactor-sql-mvvm/R10/worker-2/scenario.png`. Pass when nạp đúng sáu tùy chọn, không phát sinh ghi lúc nạp.
- [ ] Lane 3. Đổi từng tùy chọn chức năng. Save `.audit/refactor-sql-mvvm/R10/worker-3/scenario.png`. Pass when áp dụng ngay đúng một lần.
- [ ] Lane 4. Bật và tắt StartWithWindows trong profile thử nghiệm. Save `.audit/refactor-sql-mvvm/R10/worker-4/scenario.png`. Pass when Registry readback đúng, JSON không lưu trường này.
- [ ] Lane 5. Dùng JSON cũ và legacy INI trong profile thử nghiệm. Save `.audit/refactor-sql-mvvm/R10/worker-5/scenario.png`. Pass when giữ defaults và migration theo fixture.
- [ ] Lane 6. Inject lỗi lưu settings bằng fault harness. Save `.audit/refactor-sql-mvvm/R10/worker-6/scenario.png`. Pass when hiển thị giá trị đã khôi phục và báo lỗi đúng.
- [ ] Lane 7. Inject lỗi rollback runtime hoặc Registry. Save `.audit/refactor-sql-mvvm/R10/worker-7/scenario.png`. Pass when báo recovery chưa đầy đủ, không tuyên bố state đã đồng bộ.
- [ ] Lane 8. Kiểm tra update khi Settings mở và khi ẩn. Save `.audit/refactor-sql-mvvm/R10/worker-8/scenario.png`. Pass when thông báo đúng nơi, không tự mở Settings.
- [ ] Lane 9. Download hoặc giả lập update status Ready rồi retry lỗi. Save `.audit/refactor-sql-mvvm/R10/worker-9/scenario.png`. Pass when command availability đúng và không chạy trùng.
- [ ] Lane 10. Đóng theo CloseToTray bật và tắt. Save `.audit/refactor-sql-mvvm/R10/worker-10/scenario.png`. Pass when hide hoặc shutdown đúng cấu hình đã chấp nhận.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Startup-to-ready, settings apply, shutdown completion và idle CPU trên workload giống nhau.
- [ ] Probe. Dùng controllable fault workload và production desktop. Tách thời gian scheduler giả khỏi thời gian UI thực. Không đợi chu kỳ 15 phút trong unit checks. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** The operator reviews before merge.

- [ ] Copy lane 1, 2 và các lane đổi interaction vào `.audit/refactor-sql-mvvm/review/R10/`.
- [ ] Record a 30 to 60 second video của CLI hoặc desktop interaction liên quan. Lưu `.audit/refactor-sql-mvvm/review/R10/review.mp4`.
- [ ] Post the screenshots and the video in chat. Dừng ở merge-ready cho người dùng review.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R10 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.

## Tách trạng thái trình bày Completion và kiểm tra toàn hệ thống (R11)

**Depends on.** R10.

**Files.**

- [ ] Tạo `src/Zea.Tweakr/Features/Completion/CompletionPresentationViewModel.cs`.
- [ ] Sửa `Completion/SqlCompletionWindow.cs`, `SqlCompletionController.cs` và selection presentation wiring.
- [ ] Cập nhật `CompletionPredictionChecks`, `PresentationChecks`, tài liệu kiến trúc và release evidence.

**Build.**

- [ ] Đưa items, selected candidate, context và detail vào ViewModel có snapshot thống nhất.
- [ ] Giữ quyết định consume key đồng bộ trong native controller. Giữ Tab hoặc Enter key-up, generation, focus proof và cancellation.
- [ ] Giữ no-activate window, hit-testing, DPI, screen placement và scrolling trong View.
- [ ] Giữ selection continuity, pointer press-release identity và reset khi đổi completion site.
- [ ] Loại API presentation cũ sau khi migrate callers. Không đổi thuật toán ranking hoặc grammar trong PR này.
- [ ] Chạy acceptance toàn hệ thống và publish portable. Xác nhận tài liệu và danh sách công khai chỉ có hai dialect đã chấp nhận.

**You see.**

- [ ] Popup vẫn không chiếm focus, chèn đúng một lần và undo đúng. SQL Core, CLI, editor integration và MVVM có ranh giới đã kiểm chứng. Lưu acceptance report trong `.audit/refactor-sql-mvvm/R11/acceptance.json`.

**Verify, unit.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Chạy `./scripts/RefactorChecks/Run.ps1 -Group all -Configuration Release`.
- [ ] Kiểm tra VM selection, empty results, update batch, details và pointer release vào item khác.
- [ ] Chạy `CompletionPredictionChecks`, `CompletionPolicyChecks`, `CompletionHostChecks` và `NativeCompletionChecks`.
- [ ] Chạy publish và portable update smoke theo Appendix D. Kiểm tra schema cache và settings qua restart.
- [ ] Portable update probe không chứng minh production App recovery. Thu riêng bằng chứng runtime app, settings thực trong profile thử nghiệm và cache qua restart.
- [ ] Lưu lệnh thực tế, report, exit code và exact SHA vào `.audit/refactor-sql-mvvm/R11/unit/`.

**Verify, live.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked. Ten lanes on the configured `swarm workers` role at the PR head, per the boot recipe.

- [ ] Lane 1. Regression lane against trunk. Chọn cùng một completion ở trunk và head. Save `.audit/refactor-sql-mvvm/R11/worker-1/scenario.png`. Pass when SQL cuối cùng và vị trí caret theo contract.
- [ ] Lane 2. Gõ CTE rồi truy vấn CTE trong SSMS. Save `.audit/refactor-sql-mvvm/R11/worker-2/scenario.png`. Pass when đúng cột và không rò scope.
- [ ] Lane 3. Gõ recursive CTE hoặc lateral trong PostgreSQL. Save `.audit/refactor-sql-mvvm/R11/worker-3/scenario.png`. Pass when đúng visibility theo fixture.
- [ ] Lane 4. Gõ với hai bảng cùng basename. Save `.audit/refactor-sql-mvvm/R11/worker-4/scenario.png`. Pass when qualification phân biệt đúng nguồn.
- [ ] Lane 5. Gõ wildcard với nguồn chưa xác định. Save `.audit/refactor-sql-mvvm/R11/worker-5/scenario.png`. Pass when không expand làm mất cột chưa biết.
- [ ] Lane 6. Đổi catalog fixture trong cùng session. Save `.audit/refactor-sql-mvvm/R11/worker-6/scenario.png`. Pass when không giữ candidate thuộc catalog cũ.
- [ ] Lane 7. Nhấn Tab và Enter, giữ rồi nhả phím. Save `.audit/refactor-sql-mvvm/R11/worker-7/scenario.png`. Pass when commit đúng một lần sau gesture hợp lệ.
- [ ] Lane 8. Click item rồi release tại item khác hoặc đổi site. Save `.audit/refactor-sql-mvvm/R11/worker-8/scenario.png`. Pass when không commit item không còn hợp lệ.
- [ ] Lane 9. Di chuyển popup qua màn hình có DPI khác. Save `.audit/refactor-sql-mvvm/R11/worker-9/scenario.png`. Pass when đúng anchor, không lấy focus, scrolling đúng.
- [ ] Lane 10. Undo sau insertion rồi tắt completion và thoát. Save `.audit/refactor-sql-mvvm/R11/worker-10/scenario.png`. Pass when undo đúng và native completion được trả lại.

**Verify, perf.** Tests alone are not sufficient verification. A PR is verified only when its unit, live, and perf boxes are all checked.

- [ ] Metric. Thời gian format end-to-end, input-to-popup, schema refresh và shutdown, mỗi scenario báo riêng.
- [ ] Probe. Đo một fixture connection có cache warm và cold được tách. Schema query time báo riêng. Không coi tốc độ network là tốc độ binder. Đo trunk và head theo thứ tự xen kẽ, tối thiểu 7 trial sau warmup như Appendix C. Dùng helper đo được tạo và xác minh ở R00.
- [ ] Baseline. Record the trunk baseline first. Ghi môi trường và checksum trước khi đo head. Không điền số giả vào kế hoạch.
- [ ] Rule. Khóa budget từng metric tại R00 theo bảng Appendix C, gồm đơn vị và ngưỡng 20% cùng floor tuyệt đối. Fail nếu vượt bất kỳ budget bắt buộc nào, lặp lại và lớn hơn trial spread. Cleanup sai hoặc sai kết quả luôn fail. Thiếu baseline hoặc nhiễu thì INCONCLUSIVE.

**Review gate.** The operator reviews before merge.

- [ ] Copy lane 1, 2 và các lane đổi interaction vào `.audit/refactor-sql-mvvm/review/R11/`.
- [ ] Record a 30 to 60 second video của CLI hoặc desktop interaction liên quan. Lưu `.audit/refactor-sql-mvvm/review/R11/review.mp4`.
- [ ] Post the screenshots and the video in chat. Dừng ở merge-ready cho người dùng review.

**Merge.**

- [ ] Root có verdict sạch tại exact head SHA, review bot đã triage và mọi evidence link đọc được.
- [ ] Khi restack, ghi patch base, current landing SHA và trạng thái patch identity theo Shipping playbook. Không tự coi pass ở SHA cũ là pass ở SHA mới.
- [ ] Append R11 vào stack theo dependency. Người dùng merge, không tự merge hoặc publish.


## Close the program

- [ ] Mọi checkbox R00 đến R11 có evidence tại SHA phù hợp. Không đổi trạng thái chỉ vì code đã merge.
- [ ] Build `Zea.Tweakr.slnx` Release và chạy nhóm all trên snapshot cuối cùng.
- [ ] Chạy live acceptance T-SQL trên SSMS và PostgreSQL trên DBeaver. Ghi rõ version, connection fixture và capability thực sự đã kiểm tra.
- [ ] Chạy package checks, PostgreSQL published sample, portable update smoke và production App recovery riêng.
- [ ] Kiểm tra dependency cuối cùng. Core không phụ thuộc CLI, GUI hoặc native adapters. ViewModel không gọi controls, file hoặc Registry.
- [ ] Xóa API cũ đã migrate, source links hỏng và wiring trùng. Giữ license và recipe sinh grammar có thể chạy lại.
- [ ] Xác nhận README, CLI và driver detection chỉ công bố T-SQL và PostgreSQL cho khả năng đã chấp nhận.
- [ ] Ghi giới hạn validation PostgreSQL và capability schema theo editor. Không tuyên bố full grammar validation hoặc hỗ trợ mọi cặp editor-engine.
- [ ] Bàn giao danh sách PR, exact SHA, unit reports, live artifacts, perf verdict và known issues. Không tự publish release.

## Appendix A. Prototype evidence

Lượt lập kế hoạch không chạy prototype, không thay đổi production code và không đo hiệu năng.
Các khám phá dựa trên đọc code và test entry points. Chưa có branch prototype, prototype SHA hoặc screenshot runtime để dẫn.
Các lựa chọn dưới đây là checkpoint implementation, không phải kết quả đã chứng minh.

| Checkpoint | Giai đoạn | Phép thử phải làm trước khi tiếp tục | Quy tắc quyết định |
| --- | --- | --- | --- |
| Bộ kiểm tra thực sự phát hiện sai | R00 | Đưa fixture hoặc output sai có chủ đích vào bản sao tạm. Chạy cả oracle và runner. | Runner phải fail. Snapshot không tự cập nhật. |
| Core build portable | R02 | Build library độc lập và chạy cùng fixture qua CLI trước, sau extraction. Đối chiếu package graph và published licenses. | Không thêm Windows dependency vào Core. Không đổi SQL output. |
| PostgreSQL lexical có thể dùng chung phần nào | R04 | So protected spans, delimiter facts và raw reconstruction trên corpus chung, với complete và incomplete input. | Chỉ gom logic có parity. Giữ implementation PostgreSQL riêng khi chưa đạt. |
| Syntax không phụ thuộc catalog | R05 | Phân tích một nguồn rồi bind hai catalog khác nhau, gồm case thiếu nguồn hoặc quyền khác. | Không rò resolved columns hoặc candidate giữa các binding. |
| Tách transport mà vẫn cleanup đúng | R06 | Fault injection trước và sau dispatch, sau mở scratch, sau đọc result và trước cleanup. | Kết quả không trả success khi cleanup hoặc context verification thiếu. |
| Cache migration v1 | R07 | Đọc bản sao cache thật đã làm sạch thông tin nhạy cảm và fixtures lỗi. | Migrate có xác minh hoặc cache miss, không mất file cũ. |
| Binding không gây vòng lưu | R10 | Init, rollback và update settings từ coordinator, đếm hiệu ứng bên ngoài. | Không ghi lúc init hoặc rollback presentation. Mỗi user toggle chỉ một yêu cầu. |
| Một chủ sở hữu selection | R11 | Filter batch, key-up và click release cạnh nhau trên cùng completion site. | Mục hiển thị và mục commit là một candidate hợp lệ. |

Các checkpoint không đạt phải làm nhỏ lại phạm vi PR hoặc giữ adapter implementation hiện có.
Không thêm database thứ ba để chứng minh thiết kế trong chương trình này.
Không ước lượng số ngày như số đã đo. Sau R00, owner có thể cập nhật dự báo từ số lượng fixture và mức độ lỗi baseline.

## Appendix B. Alternatives rejected

Kiến trúc đích đề xuất có một thư viện Core mới, giữ các project ứng dụng và CLI hiện có.
Không tạo thêm assembly cho mọi interface hoặc mọi giai đoạn xử lý.

```text
src/
  Zea.Sql.Core/
    Dialects/
    Analysis/
    Parsing/
    Formatting/
    Postgres/
    Completion/
  Zea.SqlFormat/
    Program.cs
  Zea.SqlIntegration/
    Completion/
      Catalog/
      Host/
  Zea.SqlLogConvert/
  Zea.Explorer/
  Zea.Tweakr/
    Features/
      Settings/
      Updates/
      Completion/
    Runtime/
    Infrastructure/
```

Hướng phụ thuộc là CLI tới Core, SqlIntegration tới Core và Tweakr tới Core cùng adapters.
Core không biết HWND, Window, Registry, clipboard hoặc đường dẫn settings người dùng.
Tweakr tạo các implementation cụ thể tại composition root. Không dùng service locator toàn cục.
Tên folder là đề xuất. Không đổi tên mọi file trong cùng PR có thay đổi algorithm.

| Phương án | Quyết định và lý do |
| --- | --- |
| Chỉ làm MVVM trước | Không chọn. Nó giữ nguyên sự phân tán dialect và phụ thuộc engine vào executable. |
| Một AST cho mọi câu SQL và mọi consumer | Không chọn. Completion phải phục hồi input chưa hoàn chỉnh. Format có bảo đảm khác. |
| Viết lại toàn bộ parser | Không chọn. Giữ grammar, PostgreSQL lexical formatter và fallback đang có cho đến khi test chứng minh thay thế được. |
| Gom formatter vào GUI để dùng chung RAM | Không chọn trong đợt này. Giữ subprocess có timeout và process termination. Chia sẻ thư viện trước. |
| Plugin framework động cho database | Không chọn. Hai profile và provider đăng ký trực tiếp đủ cho phạm vi hiện tại. |
| Công bố database khi grammar có tên | Không chọn. Chỉ công bố sau acceptance test cho khả năng cụ thể. |
| Generic repository cho schema và settings | Không chọn. Identity, verification và failure semantics khác nhau. |
| Đưa native hook vào async command | Không chọn. Quyết định consume key phải trả đồng bộ. |
| Xóa mọi code-behind | Không chọn. Native window, focus, DPI và hit-testing thuộc View. |

Các nguyên tắc áp dụng đã được đọc trong phiên này.
Model the Domain dẫn tới dialect registry, kết quả settings và catalog identity có ý nghĩa.
Foundational Thinking dẫn tới định nghĩa snapshot trước khi chia sẻ thuật toán.
Laziness Protocol dẫn tới giữ implementation đang có và chỉ thêm một Core assembly.
Sequence Work into Verifiable Units dẫn tới R00 trước production changes và mỗi PR có gate riêng.
Test Behavior, Not Implementation dẫn tới assert SQL output, whole edit và effects thay vì gọi private helper.
Prove It Works dẫn tới kiểm tra artifact và production surface, không coi build thành công là hoàn thành.

## Appendix C. Risks

| Rủi ro | PR liên quan | Cách phát hiện và xử lý |
| --- | --- | --- |
| Coroutine hoặc worker còn chạy khi Dispose | R06, R09, R11 | Theo dõi tasks và cleanup events. Dừng gate nếu còn tác vụ sử dụng host đã hủy. |
| PostgreSQL lexical khác ANTLR | R04 | So raw spans và protected content theo cùng fixture. Không ép chia sẻ khi khác semantics. |
| Tolerant parse bị dùng làm validation format | R04, R05 | Typed operation và test malformed SQL. Ghi rõ mức validation của provider. |
| Giảm candidate để làm benchmark nhanh | R00 đến R11 | Đếm items, assert whole edits và checksum trước timing. Kết quả sai là fail. |
| Source-linked tests vẫn compile code cũ | R02, R08 đến R11 | Đối chiếu csproj links, source hashes và đường dẫn scripts. Test bản compiled source thực. |
| Corpora ignored hoặc Python dependencies thiếu | R00 | Báo BLOCKED. Không setup network hoặc database như tác dụng phụ của runner. |
| Cache identity đổi làm mất hoặc dùng nhầm dữ liệu | R07 | Migration trên bản sao, atomic write và tests collision theo engine và visibility. |
| Tự cập nhật expected để che defect | Mọi PR | Duyệt từng khác biệt cùng input, old output, new output và lý do từ contract. |
| UI lanes tranh cùng desktop | Mọi live gate | Chạy serial trên desktop hoặc VM tách biệt. Không chia sẻ clipboard và native preferences giữa lanes đồng thời. |
| Test script bị nhầm là live editor proof | R06, R09, R11 | Lưu riêng deterministic reports và live screenshots, insertion, undo, focus evidence. |
| Startup probe force-kill bị nhầm là graceful shutdown | R09 | Dùng probe startup đúng mục đích. Kiểm tra graceful exit bằng production app riêng. |
| Portable probe bị nhầm là production recovery | R09, R11 | Chạy production lifecycle acceptance ngoài update smoke. |
| Yêu cầu refactor bị biến thành mở rộng hỗ trợ DB | Mọi PR | Registry chỉ công khai hai dialect. Mọi database mới ngoài scope chương trình. |

Ngưỡng perf trong PR blocks là ngân sách đề xuất cho execution, không phải kết quả đo hiện tại.
Khóa phương pháp và ngân sách trước khi sửa algorithm. Nếu R00 cho thấy probe không phân biệt được thay đổi, sửa phép đo trước.
Đọc benchmark-checklist và principle-explain-the-number trước khi thực sự đo hoặc công bố số.

Bảng dưới đây áp dụng cho mọi metric được nêu trong PR blocks. B là trunk baseline cho cùng scenario.
Mức tăng cho phép là giá trị lớn hơn giữa tỷ lệ và floor, không phải tổng hai giá trị.
Mọi ngưỡng là đề xuất phải được xác minh và khóa ở R00, chưa phải số đo của hệ thống.

| Metric | Đơn vị và cách tính | Fail khi mức tăng của head lớn hơn |
| --- | --- | --- |
| Complete, Prepare, TryFilter | Median ms mỗi API call, báo từng API riêng | `max(20% B, 2 ms)` |
| Allocations của engine | Bytes mỗi completed operation, cùng cách accounting hai phía | `max(20% B, 65536 bytes)` |
| Format qua executable | Median ms mỗi fixture, cold và warm tách riêng | `max(20% B, 25 ms)` |
| Input-to-popup | P95 ms từ input được nhận đến result hợp lệ đã hiển thị | `max(20% B, 30 ms)` |
| Startup-to-ready | Median ms đến runtime nhận được command hợp lệ | `max(20% B, 100 ms)` |
| Settings apply | Median ms từ yêu cầu đến kết quả đã xác minh, I/O thường và injected failure báo riêng | `max(20% B, 10 ms)` |
| Shutdown completion | Median ms từ stop đến hết tracked work và resource cleanup | `max(20% B, 100 ms)` |
| Schema refresh | Median ms đến catalog committed và editor đã cleanup, cùng database fixture | `max(20% B, 250 ms)` |
| Idle CPU | CPU chuẩn hóa theo số logical processors, trung bình 30 giây sau 10 giây ổn định | `max(20% B, 1 percentage point)` |

Schema query time là metric chẩn đoán riêng, không có budget độc lập. Gate schema refresh vẫn áp dụng end-to-end.
Chỉ so schema timing trên cùng fixture với cùng trạng thái warm hoặc cold. Network không kiểm soát được thì báo INCONCLUSIVE.
Allocation counter phải giữ cùng phạm vi. Nếu counter gồm cả harness và checksum, ghi rõ đó là allocations của workload, không của riêng engine.
Nếu phát hiện mức tăng vượt ngưỡng trong ít nhất hai lần chạy độc lập và vượt trial spread, kết luận fail.
Nếu khác biệt nhỏ hơn độ nhiễu, không được kết luận speedup hoặc regression từ số đó.
Cleanup sai, process mồ côi hoặc SQL output sai vẫn fail bất kể mọi budget khác.

Trên cùng máy, cùng runtime, cùng fixture và cùng trạng thái cache, đo trunk baseline trước.
Giữ warmup, số cycle, lượng kết quả và checksum tương đương. Chạy ít nhất bảy trial theo thứ tự trunk-head rồi head-trunk luân phiên.
Báo engine Complete, Prepare, TryFilter riêng. Không dùng engine API median để khẳng định input-to-popup.
P95 input-to-popup cần ít nhất 100 gesture hợp lệ mỗi phía, có timestamp và xác nhận kết quả thật được hiển thị.
Báo cold process và warm session riêng. Mọi ratio chỉ áp dụng khi hai phía hoàn thành cùng công việc.

Nếu trunk không có probe mới, chạy cùng probe read-only từ R00 đối với trunk build.
Nếu trunk không có behavior mới, không dựng baseline giả. Bổ sung acceptance cho behavior mới và budget tuyệt đối khóa trước implementation.
Budget đề xuất cho phần mới là 50 ms mỗi settings coordination không có I/O chậm được cố ý inject, và 100 ms từ input hợp lệ đến popup trong fixture local đã warm.
Đo fault cleanup bằng workload có thời hạn cố định và trần 30 giây sau khi tất cả external operations đã nhận cancellation.
Các budget này chưa xác nhận khả thi. Nếu baseline không phù hợp thì sửa plan với evidence trước treatment, không đổi gate sau khi thấy head fail.
Mọi lần đổi budget cần ghi lý do, metric và artifact trong decision trail.

Các live editor driver được chọn ở execution theo plugin computer-use đang cài.
Chưa có scripted driver duy nhất đã chứng minh bao phủ mọi editor version trong lượt lập kế hoạch.
Không dùng thiếu driver làm lý do đánh dấu live gate hoàn thành. Ghi hạn chế và thu evidence ở surface được chỉ định.

## Appendix D. Links and reading list

Các đường dẫn trong phần này là source hoặc entry point đã đọc khi lập kế hoạch.
Các lệnh chạy từ repository root, trên Windows với .NET 10 và PowerShell 7.
Dùng Release cho deterministic checks. Debug SqlTrace có thể ghi log vào LocalAppData của người dùng.
Chỉ tạo thư mục evidence trong workspace hoặc profile thử nghiệm được cho phép.

Đọc [SQL tools](sql-tools.md), [desktop behavior](Zea.Tweakr.md), [releases](releases.md) và [licensing](licensing.md).
Đọc [formatter routing](../src/Zea.Sql.Core/SqlFormatter.cs), [completion port](../src/Zea.Sql.Core/Completion/PORTING.md) và [schema persistence](../src/Zea.SqlIntegration/Completion/Catalog/SqlEditorCatalogs.cs).
Sau R02, cập nhật links source bị di chuyển cùng PR.
Đọc [MainWindow](../src/Zea.Tweakr/MainWindow.axaml.cs), [application lifecycle](../src/Zea.Tweakr/App.axaml.cs) và [updater service](../src/Zea.Tweakr/AppUpdater.cs).

R04 đến R07 dùng how và architect trước thay đổi contracts.
Nếu thiết kế vẫn còn tranh luận sau bằng chứng, dùng interrogate trước khi hoàn tất implementation.
Mọi execution dài dùng show-me-your-work. Ghi append-only vào `.audit/refactor-sql-mvvm/decisions.tsv`.
Cột log là `ts, phase, decision, why, evidence, result`. Chưa tạo log execution trong lượt viết kế hoạch.

Build và deterministic checks hiện có.

```powershell
dotnet build Zea.Tweakr.slnx -c Release
dotnet run --project scripts/CompletionChecks -c Release
dotnet run --project scripts/CompletionGrammarChecks -c Release
dotnet run --project scripts/CompletionPolicyChecks -c Release
dotnet run --project scripts/CompletionPredictionChecks -c Release
dotnet run --project scripts/CompletionHostChecks -c Release
dotnet run --project scripts/CompletionSchemaChecks -c Release
dotnet run --project scripts/PostgreSqlSchemaChecks -c Release
dotnet run --project scripts/NativeCompletionChecks -c Release
dotnet run --project scripts/StartupChecks -c Release
dotnet run --project scripts/UpdateChecks -c Release
```

T-SQL regression dùng corpus hiện có. Nó bao gồm converter, CLI và formatter corpus.
Archive ignored `tests/Zea.SqlLogConvert/tsql/ConvertCorpus.log.gz` phải có trước khi chạy.

```powershell
pwsh -NoProfile -File tests/Zea.SqlFormat/tsql/Test-TsqlRegression.ps1
```

PostgreSQL formatter có focused CLI và corpus oracle riêng.
Chuẩn bị Python dependencies theo `tests/Zea.SqlFormat/postgres/tools/requirements.txt` trong môi trường test.
Resolve đường dẫn build bằng MSBuild, không hardcode framework output.

```powershell
dotnet build src/Zea.SqlFormat/Zea.SqlFormat.csproj -c Release -p:NuGetAudit=false
$formatter = dotnet msbuild src/Zea.SqlFormat/Zea.SqlFormat.csproj -nologo -p:Configuration=Release -getProperty:TargetPath
New-Item -ItemType Directory -Force -Path tests/reports/postgres-formatter | Out-Null
dotnet run --file tests/Zea.SqlFormat/postgres/RunPostgresFormatCorpus.cs -p:NuGetAudit=false -- $formatter --output tests/reports/postgres-formatter/formatted-postgres.sql --report tests/reports/postgres-formatter/format-corpus.json
pwsh -NoProfile -File tests/Zea.SqlFormat/postgres/Test-PostgresFormatCli.ps1 -FormatterPath $formatter -ReportPath tests/reports/postgres-formatter/format-cli.json
python tests/Zea.SqlFormat/postgres/tools/VerifyPostgresFormatting.py --candidate tests/reports/postgres-formatter/formatted-postgres.sql --formatter $formatter --report tests/reports/postgres-formatter/format-oracle.json
```

Desktop SQL script dưới đây kiểm tra integration và subprocess, không điều khiển editor thật.

```powershell
dotnet build src/Zea.Tweakr -c Release
$desktop = dotnet msbuild src/Zea.Tweakr -nologo -p:Configuration=Release -getProperty:TargetDir
pwsh -NoProfile -File tests/Zea.SqlIntegration/Test-DesktopSql.ps1 -Configuration Release -OutputDirectory $desktop
```

`Test-DesktopSqlClipboard.ps1 -UseDesktopClipboard` là probe riêng có ghi clipboard thật.
`NativeCompletionChecks/BackgroundProbe --restore` có thay đổi native preference và focus.
Không ghép hai probe này vào deterministic gate mặc định.
`Test-DesktopStartup.ps1` kiểm tra startup không có window và force-kill process ở cleanup.
Nó không chứng minh graceful shutdown.

Các runner execution corpus có thể chạy SQL rồi rollback, vẫn thay đổi database trong lúc chạy.
Không chạy setup, seed hoặc verify execution corpus trong lượt lập kế hoạch.
Chỉ thêm chúng vào execution gate khi fixture database cụ thể và quyền thực thi đã rõ.

Latency harness hiện có chỉ đo engine. Nó không đo keyboard hook, host capture hoặc popup.

```powershell
./scripts/CompletionLatencyChecks/Run.ps1 -Runs 7 -WarmupCycles 3 -TargetMilliseconds 200 -MaximumCycles 512
```

Các lệnh dưới đây là giao diện dự kiến, chỉ dùng sau khi R00 tạo và kiểm tra runner.

```powershell
./scripts/RefactorChecks/Run.ps1 -Group core -Configuration Release
./scripts/RefactorChecks/Run.ps1 -Group integration -Configuration Release
./scripts/RefactorChecks/Run.ps1 -Group runtime -Configuration Release
./scripts/RefactorChecks/Run.ps1 -Group all -Configuration Release
```

R00 phải ghi group membership cụ thể và fail khi project kiểm tra bắt buộc bị thiếu.
Sau R08, R09 và R10, bổ sung SettingsChecks, RuntimeChecks và PresentationChecks vào membership.
Runner all không tự chạy live database, native preference restore hoặc clipboard mutation.

Package validation dùng version test và thư mục mới để không trộn với artifacts cũ.
Lệnh này tạo package local, không publish hoặc deploy.

```powershell
dotnet tool restore
$validationSha = git rev-parse --short HEAD
$validationDirectory = Join-Path 'artifacts' ('refactor-validation-' + $validationSha + '-' + [guid]::NewGuid().ToString('N'))
./scripts/Build-Release.ps1 -Version 0.0.0 -OutputDirectory $validationDirectory
./scripts/update-smoke/Verify-PortableUpdate.ps1
```

Portable smoke dùng probe riêng liên kết AppUpdater production, real Velopack và sentinel trong thư mục test.
Nó không đọc production App lifecycle hoặc bảo đảm cache thực được load đúng.
Giữ production acceptance và portable acceptance thành hai bằng chứng riêng.

Kiểm tra cấu trúc tài liệu bằng script đã cài.

```powershell
node 'C:/Users/nguyentovan.dev/.codex/plugins/cache/open-pstack/pstack/1.21.0/skills/poteto-mode/scripts/check-plan.mjs' docs/refactor-sql-to-mvvm-plan.md
```
