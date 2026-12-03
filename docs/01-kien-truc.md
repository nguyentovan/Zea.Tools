# Kiến trúc Zea.Tools

Zea.Tools gồm ứng dụng Windows, hai CLI và thư viện SQL dùng chung. Formatter và completion hỗ trợ T-SQL và PostgreSQL. Converter chuyển log iBatis thành T-SQL.

<a id="thanh-phan-va-trach-nhiem"></a>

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

<a id="phan-tich-sql"></a>

## Phân tích SQL

`SqlDialectRegistry` tập trung tên chuẩn, alias và khả năng format, completion, schema, conversion của từng dialect. CLI và integration dùng registry này để từ chối dialect chưa hỗ trợ.

Formatter và completion dùng chung thư viện và grammar hiện có, nhưng giữ đường phân tích riêng. Formatter cần bảo toàn SQL và token theo từng chế độ. Completion phải xử lý SQL chưa hoàn chỉnh tại vị trí con trỏ, kết hợp ngữ cảnh với catalog và trả edit theo offset UTF-16 của buffer gốc. Không có một AST hoặc cache phân tích chung cho cả hai luồng.

T-SQL dùng lexer ANTLR, parser SELECT port từ SQLFluff, grammar DBeaver và layout Right Way. PostgreSQL dùng formatter riêng, giữ token và chỉ thay khoảng trắng được phép. Xem [tham chiếu CLI SQL](00-zea-tools.md#cong-cu-sql) và [thiết kế completion](../src/Zea.Sql.Core/Completion/PORTING.md).

<a id="tich-hop-editor"></a>

## Tích hợp editor

Luồng format đọc vùng chọn cùng ngữ cảnh editor, chạy CLI, rồi kiểm tra lại tab và vùng chọn trước khi dán kết quả. Mỗi CLI có timeout. Kết quả cũ không được áp dụng khi ngữ cảnh đã đổi.

`SqlCompletionController` điều phối request, lọc gợi ý, lựa chọn và chèn. Core tạo candidate và edit; host kiểm tra buffer, vùng thay thế, focus và danh tính editor trước khi áp dụng. `CompletionSelectionPolicy` xử lý lựa chọn bằng bàn phím và chuột. Popup không lấy native focus của editor khi mở hoặc click.

Schema được đọc bằng truy vấn metadata trong tab tạm của editor, xác minh kết quả rồi lưu cache. Các cặp được hỗ trợ là SSMS/T-SQL và DBeaver/PostgreSQL. Cache phân biệt endpoint/database và kiểm tra principal khi sử dụng. Tab tạm chỉ được chỉnh sửa hoặc đóng khi host xác nhận quyền sở hữu; trạng thái editor và clipboard được khôi phục theo lease hiện có.

SSMS có cơ chế lease cho native completion. Với DBeaver, tùy chọn auto activation được cấu hình thủ công theo [hướng dẫn Sql Completion](00-zea-tools.md#sql-completion).

<a id="settings-va-cap-nhat"></a>

## Settings và cập nhật

`MainWindowViewModel` cung cấp sáu tùy chọn, trạng thái cập nhật và ba command để kiểm tra cập nhật, khởi động lại và mở thư mục log. ViewModel giữ trạng thái trình bày, thông báo thay đổi và gọi callback nghiệp vụ.

`App` giữ điều phối vòng đời, áp dụng/lưu/khôi phục cấu hình và scheduling. `FeatureSettings` giữ dữ liệu cấu hình; `AppUpdater` giữ nghiệp vụ cập nhật. `SettingsDesignedWindow` render binding, xử lý close/hide và notifications. Completion giữ controller và selection policy riêng, không có completion ViewModel bổ sung.

<a id="theme-va-dependency-ui"></a>

## Theme và dependency UI

`Zea.Tweakr` tham chiếu `Zea.Core.Avalonia.Desktop`. Project này tham chiếu bộ UI portable `Zea.Core.Avalonia` và platform desktop Avalonia. `Zea.Explorer` và `Zea.SqlIntegration` tham chiếu bộ UI portable khi dùng API Avalonia. Các project Tools không khai báo package hay phiên bản Avalonia trực tiếp.

`ZeaCoreRoot` mặc định trỏ tới `../Zea.Core`, tính từ thư mục gốc `Zea.Tools`. Đặt hai repository cạnh nhau hoặc truyền `-p:ZeaCoreRoot=<đường-dẫn-Zea.Core>` cho lệnh `dotnet`. Core quản lý phiên bản runtime UI trong `src/Avalonia/Avalonia.Runtime.props` và lấy baseline Avalonia từ cấu hình package của Core. Designer cần runtime tương thích để preview project.

`App.axaml` nạp `FluentTheme` làm nền, sau đó nạp `Zea.AntDesign.AntTheme` và bố cục riêng của ứng dụng. Zea.Tweakr dùng nguyên `AntTheme` của Core, không định nghĩa palette, template Ant hoặc biến thể theme riêng.

<a id="control-va-bo-cuc"></a>

### Control và bố cục

`SettingsDesignedWindow.axaml` giữ hai tab, nội dung, tên control và binding nghiệp vụ. Checkbox, button, card, tab và progress dùng các class `zea-ant-*` từ catalog Core. Core cung cấp font hệ thống, Roboto dự phòng, palette, trạng thái tương tác và template.

`Styles/Layout.axaml` chỉ giữ khoảng cách sidebar, độ rộng mục điều hướng và hành vi ẩn sidebar. File này không thay màu, font, hình dạng hoặc template Ant.

Popup gợi ý SQL dùng `zea-ant-list-box`, `zea-ant-nonactivating` và `zea-ant-popup`. Core quản lý font, màu chữ phụ, nền, viền, bo góc và trạng thái hover, selection. Tools chỉ giữ dữ liệu gợi ý, bố cục, vị trí theo con trỏ và xử lý chọn. Modifier `zea-ant-nonactivating` giữ focus ở editor bên ngoài.

Cửa sổ cập nhật schema dùng cùng popup Core, typography và `zea-ant-progress-linear`. `NotificationCard` trong form và thông báo nền được `AntTheme` định kiểu bằng token Core. Cơ chế đóng, thời hạn hiển thị và callback vẫn do Avalonia quản lý. `zea-ant-overlay` cung cấp nền trong suốt cho cửa sổ chứa popup và thông báo.

Menu khay hệ thống dùng `NativeMenu` của Avalonia và được hệ điều hành vẽ. Các lời gọi Win32 và Windows UI Automation phục vụ tích hợp editor, vị trí cửa sổ và focus, không tạo control WPF riêng.

Core đưa giấy phép và thông báo nguồn UI của Core, Avalonia, Material và Roboto vào thư mục `licenses` của output và bản publish. Xem [giấy phép](licensing.md).

<a id="hop-dong-dialect"></a>

## Hợp đồng dialect

Capability trong `SqlDialectRegistry` xác định thao tác được phép cho từng dialect. Grammar có sẵn không tự tạo thành hỗ trợ cho một database. Formatter, completion và schema cần kiểm chứng riêng trước khi bật capability tương ứng.

<a id="cau-truc-repository"></a>

## Cấu trúc repository

| Thư mục | Nội dung |
| --- | --- |
| `src/` | Mã ứng dụng và thư viện. |
| `scripts/` | Build, đóng gói, các bộ checks cho CI và công cụ đo hiệu năng. |
| `tests/` | Bộ test và corpus cục bộ. Toàn bộ thư mục nằm ngoài Git. |
| `docs/` | Hướng dẫn sử dụng, kiến trúc, kiểm chứng và giấy phép. |
| `artifacts/` | Đầu ra kiểm thử, đo và đóng gói. Git bỏ qua. |
| `.worktrees/` | Checkout phụ do Git quản lý, được bỏ qua ở checkout chính. |

Các checks và fixture cần cho CI được theo dõi trong `scripts/`. Đầu ra được gom theo `artifacts/tests/`, `artifacts/performance/`, `artifacts/verification/` và `artifacts/releases/`. Dependency cục bộ dùng `artifacts/tools/`.

Xem [kiểm chứng thay đổi](02-kiem-chung.md) để chọn checks và thao tác trên ứng dụng thật.
