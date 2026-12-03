# Kiểm tra gợi ý từ grammar

Kiểm tra các từ grammar và nhóm identifier do `CompletionGrammarInspector.Inspect` trả về.

<a id="chuan-bi"></a>

## Chuẩn bị

Dùng .NET 10 SDK. Chạy lệnh từ thư mục gốc repository. Không cần database hoặc tiến trình editor.

<a id="chay-checks"></a>

## Chạy checks

```powershell
dotnet run --project scripts/CompletionGrammarChecks/CompletionGrammarChecks.csproj
```

Sau lần restore đầu tiên, thêm `--no-restore` để dùng lại các package đã khôi phục.

Lần chạy thành công in `Passed <count> grammar inspection checks.` và trả mã `0`. Assertion thất bại có dialect, tình huống, cờ và các từ mong đợi.

<a id="kiem-tra-tien-to-sql"></a>

## Kiểm tra tiền tố SQL

Đánh dấu con trỏ bằng `|` và truyền SQL sau `--`.

```powershell
dotnet run --project scripts/CompletionGrammarChecks/CompletionGrammarChecks.csproj -- --postgres 'SELECT * FROM person ORDER |'
```

Đầu ra chẩn đoán có các cờ kiểm tra và từ mong đợi `BY`. Bỏ `--postgres` để kiểm tra T-SQL.

<a id="pham-vi-kiem-tra"></a>

## Phạm vi kiểm tra

Checks bao phủ T-SQL và PostgreSQL. Các ca kiểm tra từ mong đợi, nhóm identifier, trở về từ rule lồng nhau, comment, chuỗi, tính độc lập với hậu tố, CRLF, tên UTF-16, chạy lặp có kết quả xác định, gọi đồng thời nhiều dialect, hủy request, input sai định dạng và giới hạn công việc. Lệnh formatter từ assembly riêng kiểm tra việc phân tích grammar giữ nguyên hành vi formatter.

Xem [kiến trúc kiểm tra grammar](../../src/Zea.Sql.Core/Completion/PORTING.md#kiem-tra-grammar) để tra cách duyệt, hợp đồng độ tin cậy, giới hạn tài nguyên và ánh xạ source DBeaver.
