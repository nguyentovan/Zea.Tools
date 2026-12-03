# Giấy phép

`Zea.Sql.Core` và CLI `Zea.SqlFormat` được cấp phép theo [GNU Affero General Public License v3.0](../LICENSE). Formatter sử dụng mã Right Way SQL Formatter, dựa trên Poor Man's T-SQL Formatter của Tao Klerks.

Phạm vi cấp phép trên áp dụng cho `Zea.Sql.Core` và `Zea.SqlFormat`. Các project khác chưa có tuyên bố cấp phép riêng cho mã tự viết. Giấy phép của thành phần bên thứ ba được giữ theo upstream.

## Thành phần bên thứ ba

| Thành phần | Sử dụng | Giấy phép |
| --- | --- | --- |
| [Right Way SQL Formatter](https://github.com/BadMonkeySoftware/right-way-sql-formatter) | Renderer, tokenizer và parser T-SQL | [AGPL v3](../src/Zea.Sql.Core/Formatters/RightWay/LICENSE.txt) |
| [DBeaver](https://github.com/dbeaver/dbeaver) | Grammar SQL | [Apache 2.0](../src/Zea.Sql.Core/Parsing/LICENSE.DBeaver.txt) |
| [ANTLR](https://github.com/antlr/antlr4) | Runtime và lexer, parser sinh tự động | [BSD 3-Clause](../src/Zea.Sql.Core/Parsing/LICENSE.Antlr.txt) |
| [SQLFluff](https://github.com/sqlfluff/sqlfluff/tree/4.5.0) | Grammar SELECT, JOIN và WITH port sang C# | [MIT](../src/Zea.Sql.Core/licenses/SQLFluff.txt) |
| [Microsoft ScriptDom](https://github.com/microsoft/SqlScriptDOM) | Phân tích T-SQL | [MIT](../src/Zea.Sql.Core/licenses/ScriptDom.txt) |
| [Velopack](https://github.com/velopack/velopack) | Đóng gói portable và cập nhật ứng dụng | [MIT](../src/Zea.Tweakr/licenses/Velopack.txt) |
| [Avalonia và Avalonia.Themes.Fluent 12.1.6](https://github.com/AvaloniaUI/Avalonia/tree/12.1.6) | UI và template Fluent chính thức | MIT; thông báo do Core cung cấp trong `licenses/Avalonia-MIT.txt` |
| [Ant Design 6.7.2](https://github.com/ant-design/ant-design/tree/6.7.2) | Nguồn token Light/Dark và style component cho theme Ant trong Core | MIT; thông báo do Core cung cấp trong `licenses/Ant-Design-MIT.txt` |
| [Google Material 3 v0.192](https://github.com/material-components/material-web/tree/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192) | Nguồn lịch sử và ghi nhận bản quyền được Core giữ lại; không phải theme đang dùng | Apache 2.0; thông báo do Core cung cấp trong `licenses/Google-Material-Apache-2.0.txt` |
| [Roboto Regular và Medium](https://github.com/googlefonts/roboto-2/tree/38062f4b4a0be4346d07a928408da21602545e9e/src/hinted) | Font tĩnh được nhúng, phiên bản 2.001047 | Apache 2.0; thông báo do Core cung cấp trong `licenses/Roboto.txt` và `licenses/Roboto.NOTICE.txt` |

Bảng liệt kê các thành phần có file license lưu trong source. Các package NuGet khác có giấy phép riêng. Xem [phiên bản dependency](../Directory.Packages.props) và các `.csproj` để tra package đang dùng.

Theme, font và thông báo nguồn của UI do `Zea.Core.Avalonia` sở hữu. Core đưa giấy phép và thông báo upstream vào output và bản publish; Tools chỉ giữ giấy phép riêng của các dependency còn lại. Xem [tài liệu theme](01-kien-truc.md).

## Nguồn gốc mã nguồn

Grammar SELECT, JOIN và WITH được chuyển từ ANSI dialect của [SQLFluff 4.5.0](https://github.com/sqlfluff/sqlfluff/tree/4.5.0). Grammar DBeaver được chuyển từ `plugins/org.jkiss.dbeaver.model.lsm/grammar` trong [DBeaver](https://github.com/dbeaver/dbeaver).

Renderer, tokenizer và parser T-SQL được lấy từ Right Way SQL Formatter, dựa trên Poor Man's T-SQL Formatter của Tao Klerks. Tokenizer và parser sử dụng [commit 5ebd5d6](https://github.com/BadMonkeySoftware/right-way-sql-formatter/tree/5ebd5d6328a6a22fdbf3aa954024991e99cbe258). Các file được giữ thông báo upstream.

## Phân phối

Giữ các file license, thông báo bản quyền và thông báo sửa đổi áp dụng cho thành phần được phân phối. Các project SQL chép license liên quan vào thư mục build và publish.

Khi phân phối bản thực thi thuộc AGPL, cung cấp mã nguồn tương ứng theo điều 6. Mã nguồn cần khớp phiên bản phát hành và bao gồm các file cần để build, cài đặt, chạy và sửa chương trình theo định nghĩa của giấy phép.

Với phiên bản AGPL đã sửa đổi có hỗ trợ tương tác từ xa qua mạng, điều 13 yêu cầu cung cấp cho người dùng tương tác cơ hội nhận mã nguồn tương ứng miễn phí.

Xem [toàn văn GNU AGPL](https://www.gnu.org/licenses/agpl-3.0.html) để biết các điều kiện đầy đủ.
