# Kiểm thử và phạm vi kiểm chứng

## Checks tự động

Chạy từ thư mục gốc repository trên Windows với PowerShell 7 và .NET 10 SDK:

```powershell
./scripts/RefactorChecks/Run.ps1 -Group all -Check @('format-fixtures', 'completion', 'grammar', 'policy', 'prediction', 'host', 'schema', 'postgres-schema', 'native', 'presentation', 'startup', 'updater')
./scripts/RefactorChecks/Test-Harness.ps1
```

Bộ này dùng các project và fixture trong `scripts/`, chạy được từ checkout mới và không cần corpus trong `tests/`. Startup checks chỉ tạo và xóa Registry subkey thử nghiệm riêng. Xem [runner và điều kiện PASS/BLOCKED/FAIL](../scripts/RefactorChecks/README.md).

Toàn bộ `tests/` là dữ liệu và công cụ cục bộ bị Git bỏ qua. Corpus gates cần đúng bộ dữ liệu gốc; thiếu input phải ghi BLOCKED. Không tạo corpus hoặc thay expected output để biến một gate thiếu dữ liệu thành PASS.

Đầu ra kiểm thử nằm dưới `artifacts/tests/`. Kết quả đo dùng `artifacts/performance/`; bằng chứng kiểm chứng dùng `artifacts/verification/`. Các thư mục này không được Git theo dõi.

## Trạng thái refactor SQL và MVVM

Phần triển khai SQL Core, registry hai dialect, dọn trùng input và Settings/Updates MVVM đã tích hợp vào `master` qua [PR #1](https://github.com/nguyentovan/Zea.Tools/pull/1), merge commit `6505fa9`, ngày 2026-11-29. Phạm vi triển khai được mô tả trong [kiến trúc](architecture.md).

Các kiểm chứng dưới đây là kết quả của đợt refactor, không phải bảo đảm cho các thay đổi mã về sau.

| Phạm vi | Kết quả và giới hạn |
| --- | --- |
| Formatter T-SQL và PostgreSQL | Corpus sẵn có và fixture hồi quy đã qua. SQL PostgreSQL có lỗi nguồn được phân loại riêng, không tính là format thành công. |
| Completion, grammar, schema và presentation | Các bộ kiểm tra tự động đã qua, cùng checks cho startup, updater và native lease logic. |
| Tính tương đương CLI | Kiểm chứng độc lập trước merge so sánh 66 trường hợp giữa base và head, gồm ba chế độ trên 22 mẫu SQL; đầu ra khớp byte và format lặp ổn định. |
| Settings và đóng gói | Binding Settings/Updates đã kiểm tra trong cửa sổ thật. Local self-contained/R2R publish và portable package đã qua gate. |
| Completion trong editor | Click trên bản Release không có trace chèn đúng SQL trong SSMS và DBeaver. Một undo trả lại đúng SQL ban đầu ở cả hai editor. Lượt cuối không xác minh lại offset PostgreSQL khi trường caret bị ẩn. |
| Refresh schema PostgreSQL | Đã kiểm tra tạo tab tạm, đọc metadata, retry khi UI Automation chưa sẵn sàng và trở lại tab nguồn. |
| CI trước merge | Checks tự động và runner/fixture mutation controls đã qua tại head của PR. |

## Giới hạn còn lại

- Full converter regression chưa chạy vì thiếu archive gốc `ConvertCorpus.log.gz`. Kiểm tra converter chọn lọc không thay thế corpus đầy đủ.
- Chưa đủ bằng chứng cho toàn bộ metric performance ban đầu, gồm rendered-popup P95, thời gian sẵn sàng thực hiện SQL, apply settings, shutdown và schema qua mạng. Không suy ra tăng tốc từ việc tách thư viện.
- Chưa kiểm chứng đầy đủ fault injection cho compensation khi áp dụng settings hoặc restart thật của toàn bộ ứng dụng. Portable updater probe dùng executable thử nghiệm riêng, không thay thế kiểm chứng UI/vòng đời ứng dụng thật.
- Kết quả khôi phục clipboard chỉ xác minh Unicode text trong các lượt live liên quan. Không khẳng định mọi định dạng clipboard hoặc toàn bộ dữ liệu trong tab gốc đã được đối chiếu.

Nhật ký thao tác, ảnh, manifest và kế hoạch thử nghiệm lịch sử được lưu cục bộ trong `artifacts/verification/`. Các báo cáo chỉ có giá trị trong phạm vi input, source snapshot và artifact mà chúng ghi nhận. Khi đổi luồng có liên quan, chạy lại kiểm chứng tương ứng.
