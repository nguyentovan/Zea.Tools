# Sử dụng, build và phát hành Zea.Tools

Chạy ứng dụng Windows `Zea.Tweakr` hoặc dùng riêng hai CLI để định dạng SQL và chuyển log iBatis thành T-SQL. Formatter và completion hỗ trợ T-SQL và PostgreSQL. Các CLI không cần kết nối cơ sở dữ liệu.

- [Tải và chạy bản portable](#tai-va-chay).
- [Cấu hình Sql Completion và schema](#sql-completion).
- [Chạy từ mã nguồn](#chay-tu-ma-nguon).
- [Dùng CLI SQL và cập nhật grammar](#cong-cu-sql).
- [Build bản portable](#build-mot-ban-portable) và [phát hành trên GitHub](#phat-hanh-tren-github).

<a id="tai-va-chay"></a>

## Tải và chạy

1. Mở [GitHub Releases](https://github.com/nguyentovan/Zea.Tools/releases/latest) và tải `Zea.Tweakr.App-stable-Portable.zip`.
2. Giải nén toàn bộ ZIP vào một thư mục có quyền ghi trên Windows x64.
3. Chạy `Zea.Tweakr.exe` ở thư mục gốc vừa giải nén.
4. Nhấp biểu tượng khay hệ thống để mở **Cài đặt**. Phiên bản hiện trên thanh tiêu đề.

Gói có sẵn .NET Runtime và hai CLI SQL. Giữ nguyên cấu trúc thư mục của ZIP.

```text
Zea.Tweakr/
├── Zea.Tweakr.exe
├── Update.exe
├── .portable
└── current/
    ├── Zea.Tweakr.exe
    ├── Zea.SqlFormat.exe
    ├── Zea.SqlLogConvert.exe
    ├── licenses/
    └── ...
```

File `Zea.Tweakr.exe` ở gốc là launcher ổn định. Dùng file này khi tạo shortcut hoặc cấu hình tự chạy cùng Windows. Thư mục `current` chứa chương trình đang dùng và được thay thế khi cập nhật. Velopack có thể tạo thêm thư mục `packages` để lưu gói cập nhật.

Cài đặt lưu tại `%LOCALAPPDATA%\Zea.Tweakr\settings.json`. Dữ liệu này giữ nguyên khi cập nhật hoặc di chuyển thư mục portable trên cùng tài khoản Windows.

<a id="phim-tat"></a>

## Phím tắt

Mở **Cài đặt** để bật hoặc tắt từng chức năng.

| Phím tắt | Thao tác |
| --- | --- |
| **Win+E** | Mở File Explorer hoặc thêm tab vào cửa sổ hiện có. |
| **Ctrl+K, Ctrl+Y** | Định dạng SQL đang chọn trong SSMS hoặc DBeaver. |
| **Ctrl+K, Ctrl+G** | Chuyển log iBatis đang chọn thành SQL. Định dạng kết quả nếu tính năng Format được bật. |
| **Ctrl+Space** | Mở gợi ý SQL khi Sql Completion được bật. |
| **Ctrl+K, Ctrl+R** | Cập nhật cache schema từ tab SSMS hoặc PostgreSQL trong DBeaver đang kết nối. |

Với phím tắt SQL hai bước, giữ **Ctrl**, nhấn **K**, rồi nhấn **Y**, **G** hoặc **R**. SSMS sử dụng dialect T-SQL. Với DBeaver, ứng dụng nhận diện dialect từ thông tin của tab.

<a id="sql-completion"></a>

## Sql Completion

1. Bật **Sql Completion** trong **Cài đặt**.
2. Đặt con trỏ trong tab SQL của SSMS hoặc DBeaver. Gõ hoặc nhấn **Ctrl+Space** để mở gợi ý.
3. Dùng **↑**, **↓** để chọn gợi ý.
4. Nhấn **Enter**, **Tab** hoặc nhấp chuột trái một lần để chèn. Nhấn **Esc** để đóng popup.

SQL được chèn tại vị trí con trỏ. Di chuột qua gợi ý không đổi lựa chọn.

<a id="cap-nhat-schema"></a>

### Cập nhật schema

1. Kết nối tab tới database để lấy gợi ý bảng, cột và routine.
2. Nhấn **Ctrl+K, Ctrl+R**.
3. Chờ tiến trình cập nhật hoàn tất trước khi tiếp tục gõ.

Zea chạy truy vấn metadata trong tab tạm rồi trở lại tab nguồn. Không cần cấu hình kết nối riêng trong Zea.

Schema lưu tại `%LOCALAPPDATA%\Zea.Tweakr\schema-cache\v1`. Server khác nhau có cache riêng dù database trùng tên. Tab khác cùng server và database có thể dùng lại cache nếu tài khoản phù hợp. Nhấn **Ctrl+K, Ctrl+R** để thay cache bằng schema mới nhất.

Popup ghi **database và script** khi có cache bảng. Zea kết hợp schema đã lưu với alias, CTE, biến và truy vấn con trong script. Khi chưa có cache bảng, popup ghi **gợi ý từ script**.

<a id="cau-hinh-dbeaver"></a>

### Cấu hình DBeaver

1. Mở **Window > Preferences > Editors > SQL Editor > Code Completion**.
2. Tắt **Enable auto activation**.
3. Nếu connection dùng cài đặt riêng, tắt tùy chọn này trong **Datasource settings** của connection đó.

Cài đặt **Sql Completion** của Zea chỉ bật hoặc tắt popup của Zea. Zea không thay đổi hoặc khôi phục cài đặt gợi ý của DBeaver.

Tên chèn có thể kèm schema khi bảng nằm ngoài schema mặc định. Ví dụ, tab PostgreSQL chọn `public` nhưng bảng thuộc `dbo` thì Zea chèn `dbo.ten_bang`.

<a id="tu-chay-cung-windows"></a>

## Tự chạy cùng Windows

1. Nhấp biểu tượng khay để mở **Cài đặt**.
2. Mở tab **Hệ thống**.
3. Chọn **Khởi động cùng Windows**.

Thay đổi được lưu ngay. Khi đăng nhập, ứng dụng chạy trong khay hệ thống. Tùy chọn mặc định tắt và áp dụng cho tài khoản Windows hiện tại, không cần quyền quản trị. Ứng dụng đăng ký launcher ở gốc thư mục portable.

Để tắt, bỏ chọn **Khởi động cùng Windows**. Nếu di chuyển thư mục portable, mở ứng dụng ở vị trí mới, bỏ chọn rồi chọn lại tùy chọn này để cập nhật đường dẫn. Nếu đã tạo shortcut thủ công trong `shell:startup`, xóa shortcut đó để tránh chạy hai lần.

<a id="cap-nhat"></a>

## Cập nhật

Ứng dụng kiểm tra GitHub Releases khi khởi động và mỗi 15 phút. Bản portable chỉ nhận bản stable mới hơn từ repository công khai và tự tải gói về nền. Chọn **Kiểm tra cập nhật** trong **Cài đặt** để kiểm tra ngay. Kết quả kiểm tra thủ công hiện trong toast.

Sau khi tải xong, phiên bản mới được áp dụng ở lần mở ứng dụng tiếp theo. Muốn dùng ngay, chọn **Cập nhật và khởi động lại**. Ứng dụng dừng tác vụ SQL và Explorer đang chạy trước khi áp dụng gói. Ứng dụng chỉ khởi động lại khi bạn chọn nút này hoặc chủ động mở lại ứng dụng.

Nếu mất mạng hoặc tải lỗi, phím tắt và biểu tượng khay tiếp tục hoạt động. Các lần kiểm tra nền sẽ thử lại theo lịch. Khi kiểm tra hoặc áp dụng cập nhật thủ công gặp lỗi, ứng dụng hiện toast để thử lại sau. Gói chưa tải xong hoặc không qua kiểm tra checksum sẽ không được áp dụng.

Bản chạy bằng `dotnet run`, file build thông thường hoặc thư mục publish thô cũng kiểm tra phiên bản, nhưng không tải hoặc áp dụng gói cập nhật. Khi có phiên bản mới, tải bản ZIP đầy đủ từ GitHub Releases để dùng tự cập nhật. Không chạy trực tiếp từ bên trong ZIP hoặc chỉ sao chép một file EXE ra ngoài.

<a id="chay-tu-ma-nguon"></a>

## Chạy từ mã nguồn

Chuẩn bị Windows, .NET 10 SDK và repository `Zea.Core` nằm cạnh `Zea.Tools`. Dùng PowerShell 7 cho các script. Project desktop tham chiếu `Zea.Core.Avalonia.Desktop` từ repository Core.

Chạy từ thư mục gốc `Zea.Tools`.

```powershell
dotnet build Zea.Tweakr.slnx
dotnet run --project src/Zea.Tweakr
```

Ứng dụng xuất hiện trong khay hệ thống. Nhấp biểu tượng khay để mở **Cài đặt**. Để mở cửa sổ ngay khi chạy, dùng lệnh sau.

```powershell
dotnet run --project src/Zea.Tweakr -- --settings
```

Nếu Core nằm ở vị trí khác, truyền `-p:ZeaCoreRoot=<đường-dẫn-Zea.Core>` cho lệnh `dotnet`. Xem [dependency UI](01-kien-truc.md#theme-va-dependency-ui) để biết project nào dùng Core.

<a id="cong-cu-sql"></a>

## Công cụ SQL

`Zea.SqlFormat` định dạng SQL theo dialect. `Zea.SqlLogConvert` chuyển một khối log iBatis thành T-SQL bằng cách thay giá trị tham số. Hai CLI đọc stdin và ghi kết quả ra stdout bằng UTF-8. Lỗi được ghi ra stderr.

<a id="build-va-chay-hai-cli"></a>

### Build và chạy hai CLI

Dùng PowerShell 7 và .NET 10 SDK. Chạy từ thư mục gốc repository.

```powershell
dotnet build src/Zea.SqlFormat -c Release
dotnet build src/Zea.SqlLogConvert -c Release
$format = './src/Zea.SqlFormat/bin/Release/net10.0/Zea.SqlFormat.dll'
$convert = './src/Zea.SqlLogConvert/bin/Release/net10.0/Zea.SqlLogConvert.dll'
```

Hai lệnh build phải trả mã `0` và tạo các DLL ở đường dẫn đã gán.

<a id="dinh-dang-sql"></a>

### Định dạng SQL

```powershell
dotnet $format --dialects
'select 1, 2;' | dotnet $format --dialect tsql
'select cast(''1'' as integer), ''1''::integer;' | dotnet $format --dialect postgres
```

Lệnh `--dialects` in hai dòng `postgres` và `tsql`. Hai lệnh còn lại ghi SQL đã định dạng ra stdout.

| Tùy chọn | Chức năng |
| --- | --- |
| `--dialect <name>` | Chọn `tsql` hoặc `postgres`, không phân biệt hoa thường. Tên thay thế của `tsql` là `sqlserver`, `mssql`, `t-sql`. Tên thay thế của `postgres` là `postgresql`, `pgsql`. |
| `--preserve-tokens` | Giữ token gốc khi căn khoảng trắng và xuống dòng. |
| `--validate` | Bật bước kiểm tra của formatter. Dùng sau `--preserve-tokens`. |
| `--require-right-way` | Yêu cầu layout từ Right Way. Dùng sau `--preserve-tokens`, thay cho `--validate`. |
| `--dialects` | Liệt kê đúng hai tên `postgres`, `tsql` theo thứ tự này. |
| `--help`, `-h` | Hiển thị hướng dẫn. |

```powershell
'select a,b from t where a=1;' | dotnet $format --dialect tsql --preserve-tokens --validate
```

Với PostgreSQL, cả chế độ mặc định và chế độ giữ token chỉ thay khoảng trắng được phép. Formatter giữ nguyên keyword, identifier, literal, comment, toán tử và cú pháp ép kiểu `CAST` hoặc `::`. Thân hàm và `DO` trong dollar-quote được giữ nguyên.

PostgreSQL `--validate` kiểm tra ranh giới token, dấu phân cách SQL và việc bảo toàn đầu ra. Tùy chọn này không kiểm tra toàn bộ cú pháp PostgreSQL hoặc kết quả thực thi trên database. Dữ liệu `COPY` nội tuyến và các khối lệnh psql không được định dạng lại.

Tên dialect rỗng, có khoảng trắng bao quanh hoặc ngoài danh sách trên bị từ chối với mã thoát `2` và stdout rỗng. Grammar có sẵn cho một dialect khác không có nghĩa công cụ hỗ trợ dialect đó.

<a id="chuyen-log-thanh-sql"></a>

### Chuyển log thành SQL

Converter nhận một khối `PreparedStatement` cùng metadata `Parameters` và `Types` nếu có.

```powershell
$log = @"
DEBUG - PreparedStatement : [select @param0, @param1]
DEBUG - Parameters: [@param0=[NAME,O'Brien], @param1=[ID,42]]
DEBUG - Types: [@param0=[String, System.String], @param1=[Int32, System.Int32]]
"@
$log | dotnet $convert | dotnet $format --dialect tsql
```

Ví dụ trên tạo câu SELECT có hai giá trị `N'O''Brien'` và `42`.

Converter đối chiếu tên tham số không phân biệt hoa thường, xử lý dấu nháy theo kiểu dữ liệu và giữ token trong chuỗi hoặc comment. Nếu thiếu metadata kiểu hoặc kiểu chưa được hỗ trợ, converter giữ giá trị trong metadata. Nếu parser báo lỗi cú pháp T-SQL, converter trả câu lệnh gốc.

Converter chỉ có quy tắc chuyển giá trị cho T-SQL. Đổi dialect của formatter không chuyển câu lệnh sang một hệ quản trị khác.

<a id="ma-thoat"></a>

### Mã thoát

| Mã | Ý nghĩa |
| --- | --- |
| `0` | Thành công, hiển thị hướng dẫn hoặc liệt kê dialect. |
| `1` | Lỗi đọc hoặc xử lý input. |
| `2` | Đối số không hợp lệ hoặc dialect không được hỗ trợ. |

<a id="su-dung-trong-ung-dung-windows"></a>

### Sử dụng trong ứng dụng Windows

**Ctrl+K, Ctrl+Y** chạy formatter ở chế độ giữ token và kiểm tra. **Ctrl+K, Ctrl+G** chạy converter, rồi formatter nếu tính năng Format được bật.

Ứng dụng kiểm tra lại vùng chọn và tab trước khi dán kết quả. Nếu công cụ báo lỗi hoặc vùng chọn đã đổi, ứng dụng dừng xử lý. Mỗi CLI có thời hạn 20 giây.

Formatter, completion và schema hỗ trợ T-SQL và PostgreSQL. Schema giữ cặp SSMS/T-SQL và DBeaver/PostgreSQL. DBeaver trả tên chuẩn `postgres` cho driver PostgreSQL và từ chối driver chưa được hỗ trợ trước khi lấy vùng chọn qua clipboard. Completion không trả gợi ý cho dialect chưa được hỗ trợ.

<a id="cap-nhat-grammar"></a>

### Cập nhật grammar

Source có sẵn lexer và parser C# được sinh tự động. Để tạo lại parser, cài Java và đặt biến môi trường `ANTLR_JAR` trỏ tới file JAR ANTLR 4.13.1. Chạy từ thư mục gốc repository.

```powershell
Push-Location src/Zea.Sql.Core/Parsing
java -jar $env:ANTLR_JAR -Dlanguage=CSharp -package Zea.SqlFormat.Parsing -no-listener -o Generated SQLStandardLexer.g4 SQLStandardParser.g4
./Update-TsqlPredicateMetadata.ps1
Pop-Location
```

Kiểm tra các file C# trong `src/Zea.Sql.Core/Parsing/Generated`, rồi chạy [grammar checks](../scripts/CompletionGrammarChecks/README.md). Xem [kiến trúc SQL](01-kien-truc.md#phan-tich-sql) và [nguồn gốc thành phần](licensing.md).

<a id="build-mot-ban-portable"></a>

## Build một bản portable

Dùng Windows x64, PowerShell 7, .NET 10 SDK và repository `Zea.Core` nằm cạnh `Zea.Tools`. Từ thư mục gốc `Zea.Tools`, chạy bộ kiểm tra hành vi rồi đóng gói.

```powershell
dotnet run --project scripts/UpdateChecks -c Release
./scripts/Build-Release.ps1 -Version 0.1.0
```

Script khôi phục CLI Velopack đã ghim phiên bản, publish self-contained ba chương trình, chạy mẫu SQL trên chính EXE đã publish rồi tạo ZIP và feed cập nhật. Script kiểm tra phiên bản, runtimeconfig, license, cấu trúc ZIP và checksum gói trước khi báo thành công.

Sau khi build, kiểm tra thay phiên bản và khởi động lại trong thư mục thử riêng.

```powershell
./scripts/update-smoke/Verify-PortableUpdate.ps1
```

Script kiểm tra gói lỗi, mất mạng, tải bản mới và giữ nguyên dữ liệu thử. Xem [hướng dẫn kiểm tra portable](../scripts/update-smoke/README.md).

Khi thành công, script build in `Portable release validated:` cùng đường dẫn `artifacts/releases/0.1.0/Releases`. Mỗi lần build cần thư mục đầu ra mới để tránh trộn gói. Chọn thư mục mới bằng `-OutputDirectory` nếu cần.

| File | Mục đích |
| --- | --- |
| `Zea.Tweakr.App-stable-Portable.zip` | Người dùng tải, giải nén và chạy. |
| `*-full.nupkg` | Gói mà ứng dụng tải để cập nhật. |
| `releases.stable.json` | Feed phiên bản, kích thước và checksum cho kênh stable. |
| Các file metadata khác do Velopack tạo | Giữ cùng bộ artifact khi phát hành. |

SDK và CLI cùng ghim Velopack `1.2.161`. Package ID là `Zea.Tweakr.App`, runtime `win-x64`, kênh `stable`. Package ID khác thư mục cấu hình `Zea.Tweakr` để giữ dữ liệu người dùng ngoài phần chương trình được cập nhật.

<a id="phat-hanh-tren-github"></a>

## Phát hành trên GitHub

Workflow [release.yml](../.github/workflows/release.yml) chạy khi đẩy tag dạng `vMAJOR.MINOR.PATCH`, chẳng hạn `v0.1.0`. Phiên bản phải lớn hơn bản stable đang phát hành. Không dùng hậu tố prerelease cho workflow này.

Repository và artifact cần tải phải công khai. Bộ cập nhật truy cập release bằng yêu cầu không xác thực. Môi trường build của workflow phải có repository Core tại đường dẫn `ZeaCoreRoot` trước bước đóng gói. Workflow hiện chưa có bước checkout Core.

Sau khi hoàn tất thay đổi và commit, tạo rồi đẩy tag.

```powershell
git tag v0.1.0
git push origin v0.1.0
```

Workflow kiểm tra bộ điều khiển cập nhật và startup, build và xác minh artifact trên Windows, rồi chạy portable update probe. Sau đó CLI tải đầy đủ artifact lên GitHub và mới công khai release. Token chỉ lấy từ `GITHUB_TOKEN` của workflow với quyền `contents: write`; ứng dụng người dùng không chứa token. Các lần phát hành kênh stable chạy tuần tự.

Để build thử, mở **Actions > Release Zea.Tweakr > Run workflow** và nhập `0.1.0`. Lần chạy thủ công chỉ lưu artifact trong Actions, không tạo GitHub Release.

Nếu bước upload thất bại, kiểm tra log và release draft cùng tag trước khi chạy lại. Giữ ZIP, gói full và feed trong cùng một release. Không chỉ tải ZIP lên riêng vì ứng dụng cần feed và gói full để cập nhật.

Với bản cần sửa sau phát hành, phát hành phiên bản cao hơn. Giữ tag trỏ đúng mã nguồn đã build và các thông báo giấy phép trong gói. Xem [phạm vi giấy phép](licensing.md).
