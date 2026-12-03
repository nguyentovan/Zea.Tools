# Chạy kiểm tra engine gợi ý SQL

Chạy các tình huống engine có kết quả xác định, không cần database hoặc tiến trình editor.

<a id="chuan-bi"></a>

## Chuẩn bị

Dùng .NET 10 SDK. Chạy lệnh từ thư mục gốc repository.

<a id="chay-checks"></a>

## Chạy checks

```powershell
dotnet run --project scripts/CompletionChecks/CompletionChecks.csproj
```

Sau lần restore đầu tiên, thêm `--no-restore` để dùng lại các package đã khôi phục.

Lần chạy thành công in `Completion engine checks: <passed>/<total> passed.` với hai số bằng nhau và trả mã `0`. Assertion thất bại chỉ ra tình huống cùng candidate bị thiếu hoặc không mong đợi, rồi trả mã khác `0`.

<a id="pham-vi-kiem-tra"></a>

## Phạm vi kiểm tra

Mỗi fixture đánh dấu con trỏ bằng `|`. Checks so sánh loại candidate, tên, nội dung chèn, vùng thay thế, `ExpectedText` và toàn bộ SQL sau khi sửa. Các ca phủ định yêu cầu những symbol không thể truy cập phải vắng mặt.

Các tình huống kiểm tra những hành vi sau.

- Tiền tố catalog và schema, tên có dấu trích dẫn, CTE, bảng dẫn xuất, tham chiếu truy vấn ngoài, che khuất tên và cách ly truy vấn ngang cấp.
- Mở rộng wildcard, danh sách alias cột chưa đầy đủ, mức đầy đủ của bộ cột và các nguồn có cùng tên cuối.
- Search path PostgreSQL, chữ hoa/thường của identifier, phạm vi đệ quy, tham chiếu lateral, ép kiểu, literal được bảo vệ, hàm và kiểu dự phòng.
- So khớp, xếp hạng có kết quả xác định, gợi ý tiếp mệnh đề theo grammar, vị trí con trỏ trong hàm, ranh giới UTF-16, offset không hợp lệ và hủy request.

Dùng [CompletionGrammarChecks](../CompletionGrammarChecks/README.md) để kiểm tra trực tiếp bộ kiểm tra grammar có giới hạn tài nguyên. Dùng [checklist editor thật](../../docs/02-kiem-chung.md#kiem-tra-completion-trong-editor) để kiểm tra đọc SQL, chèn, focus và undo.

Xem [kiến trúc và hợp đồng API completion](../../src/Zea.Sql.Core/Completion/PORTING.md) để tra ánh xạ source, hợp đồng edit và cú pháp chưa hỗ trợ.
