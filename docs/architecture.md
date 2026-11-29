# Kiến trúc Zea.Tools

Zea.Tools gồm ứng dụng Windows, hai công cụ dòng lệnh và thư viện SQL dùng chung. Formatter và completion hỗ trợ T-SQL và PostgreSQL. Converter chuyển log iBatis thành T-SQL.

## Thành phần và trách nhiệm

| Thành phần | Trách nhiệm |
| --- | --- |
| `Zea.Sql.Core` | Formatter, completion, grammar và registry dialect. Thư viện portable, không phụ thuộc UI hoặc editor. |
| `Zea.SqlFormat` | CLI nhận SQL và tùy chọn, gọi Core, ghi kết quả và mã thoát. |
| `Zea.SqlLogConvert` | CLI thay tham số trong log iBatis theo quy tắc T-SQL. |
| `Zea.SqlIntegration` | Nhận diện editor, đọc vùng chọn, gọi CLI, áp dụng edit và quản lý schema/cache. |
| `Zea.Explorer` | Tích hợp tab File Explorer. |
| `Zea.Tweakr` | Khay hệ thống, hotkey, cửa sổ cài đặt và điều phối các tính năng. |

CLI và integration tham chiếu trực tiếp `Zea.Sql.Core`. Namespace SQL hiện có vẫn là `Zea.SqlFormat`.

## Phân tích SQL

`SqlDialectRegistry` tập trung tên chuẩn, alias và khả năng format, completion, schema, conversion của từng dialect. CLI và integration dùng registry này để từ chối dialect chưa hỗ trợ.

Formatter và completion dùng chung thư viện và grammar hiện có, nhưng giữ đường phân tích riêng. Formatter cần bảo toàn SQL và token theo từng chế độ. Completion phải xử lý SQL chưa hoàn chỉnh tại vị trí con trỏ, kết hợp ngữ cảnh với catalog và trả edit theo offset UTF-16 của buffer gốc. Không có một AST hoặc cache phân tích chung cho cả hai luồng.

T-SQL dùng lexer ANTLR, parser SELECT port từ SQLFluff, grammar DBeaver và layout Right Way. PostgreSQL dùng formatter riêng, giữ token và chỉ thay khoảng trắng được phép. Xem [công cụ SQL](sql-tools.md) và [thiết kế completion](../src/Zea.Sql.Core/Completion/PORTING.md).

## Tích hợp editor

Luồng format đọc vùng chọn cùng ngữ cảnh editor, chạy CLI, rồi kiểm tra lại tab và vùng chọn trước khi dán kết quả. Mỗi CLI có timeout. Kết quả cũ không được áp dụng khi ngữ cảnh đã đổi.

`SqlCompletionController` điều phối request, lọc gợi ý, lựa chọn và chèn. Core tạo candidate và edit; host kiểm tra buffer, vùng thay thế, focus và danh tính editor trước khi áp dụng. `CompletionSelectionPolicy` xử lý lựa chọn bằng bàn phím và chuột. Popup không lấy native focus của editor khi mở hoặc click.

Schema được đọc bằng truy vấn metadata trong tab tạm của editor, xác minh kết quả rồi lưu cache. Các cặp được hỗ trợ là SSMS/T-SQL và DBeaver/PostgreSQL. Cache phân biệt endpoint/database và kiểm tra principal khi sử dụng. Tab tạm chỉ được chỉnh sửa hoặc đóng khi host xác nhận quyền sở hữu; trạng thái editor và clipboard được khôi phục theo lease hiện có.

SSMS có cơ chế lease cho native completion. Với DBeaver, tùy chọn auto activation được cấu hình thủ công theo [hướng dẫn sử dụng](Zea.Tweakr.md#sql-completion).

## Settings và Updates

Settings và Updates dùng một `MainWindowViewModel` với sáu tùy chọn, trạng thái cập nhật và hai command. ViewModel giữ trạng thái trình bày, thông báo thay đổi và gọi callback nghiệp vụ.

`App` giữ điều phối vòng đời, áp dụng/lưu/khôi phục cấu hình và scheduling. `FeatureSettings` giữ dữ liệu cấu hình; `AppUpdater` giữ nghiệp vụ cập nhật. `MainWindow` render binding, xử lý close/hide và notifications. Completion giữ controller và selection policy riêng, không có completion ViewModel bổ sung.

## Mở rộng và bảo trì

Thêm dialect theo một luồng có thể kiểm chứng:

1. Cài đặt formatter hoặc completion cần thiết và bổ sung test hành vi với input/output cụ thể.
2. Kiểm tra CLI, quoted identifier, Unicode, SQL chưa hoàn chỉnh và bảo toàn token theo hợp đồng của tính năng.
3. Nếu hỗ trợ schema, kiểm tra protocol, cache identity và thao tác editor cho cặp host/dialect tương ứng.
4. Chỉ bật capability trong registry sau khi các kiểm thử chấp nhận của tính năng đó đạt.

Grammar có sẵn không tự tạo thành hỗ trợ cho một database. Giữ các hợp đồng hiện tại và ưu tiên thay đổi nhỏ theo trách nhiệm sẵn có.

Xem [phạm vi kiểm chứng](verification.md) để phân biệt hành vi đã kiểm tra với các giới hạn còn lại.
