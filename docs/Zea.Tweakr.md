# Zea.Tweakr

Ứng dụng Windows của [Zea.Tools](../README.md), chạy ở khay hệ thống và cung cấp phím tắt cho File Explorer, SSMS và DBeaver.

Tải ZIP portable từ [GitHub Releases](https://github.com/nguyentovan/Zea.Tools/releases/latest), giải nén toàn bộ và chạy `Zea.Tweakr.exe` ở gốc. Xem [hướng dẫn portable và cập nhật](releases.md) để biết cấu trúc thư mục và cách phát hành.

## Sử dụng

| Phím tắt | Thao tác |
| --- | --- |
| **Win+E** | Mở File Explorer hoặc thêm tab vào cửa sổ hiện có. |
| **Ctrl+K, Ctrl+Y** | Định dạng SQL đang chọn. |
| **Ctrl+K, Ctrl+G** | Chuyển log iBatis đang chọn thành SQL. Định dạng kết quả nếu tính năng Format được bật. |
| **Ctrl+Space** | Mở gợi ý SQL khi Sql Completion được bật. |
| **Ctrl+K, Ctrl+R** | Cập nhật cache schema từ tab SSMS hoặc PostgreSQL trong DBeaver đang kết nối. |

Mở **Cài đặt** từ biểu tượng khay để bật hoặc tắt từng chức năng. Giữ **Ctrl**, nhấn **K**, rồi nhấn **Y**, **G** hoặc **R** để dùng phím tắt SQL hai bước.

SSMS sử dụng dialect T-SQL. Với DBeaver, ứng dụng nhận diện dialect từ thông tin của tab. Xem [công cụ SQL](sql-tools.md) để chạy formatter và converter độc lập.

## Sql Completion

Bật **Sql Completion** trong cài đặt. Đặt con trỏ trong tab SQL của SSMS hoặc DBeaver, rồi gõ hoặc nhấn **Ctrl+Space** để mở gợi ý. Dùng **↑**, **↓** để chọn, **Enter**, **Tab** hoặc một lần nhấp chuột trái để chèn, và **Esc** để đóng popup. Di chuột qua gợi ý không đổi lựa chọn.

Để có gợi ý bảng, cột và routine, kết nối tab tới database rồi nhấn **Ctrl+K, Ctrl+R**. Zea dùng editor để chạy truy vấn metadata trong tab tạm và hiển thị tiến trình cập nhật. Chờ thao tác hoàn tất trước khi tiếp tục gõ. Không cần cấu hình kết nối riêng trong Zea.

Schema lưu tại `%LOCALAPPDATA%\Zea.Tweakr\schema-cache\v1`. Server khác nhau có cache riêng dù database trùng tên. Tab khác cùng server và database có thể dùng lại cache nếu tài khoản phù hợp. Nhấn **Ctrl+K, Ctrl+R** để thay cache bằng schema mới nhất.

Popup ghi **database và script** khi có cache bảng. Zea kết hợp schema đã lưu với alias, CTE, biến và truy vấn con trong script. Khi chưa có cache bảng, popup ghi **gợi ý từ script**.

Với DBeaver, mở **Window > Preferences > Editors > SQL Editor > Code Completion** và tắt **Enable auto activation** một lần. Nếu connection dùng cài đặt riêng, tắt tùy chọn này trong **Datasource settings** của connection đó. Cài đặt **Sql Completion** của Zea chỉ bật hoặc tắt popup của Zea. Zea không mở **Preferences**, thay đổi hay khôi phục cài đặt gợi ý của DBeaver.

Tên chèn có thể kèm schema khi bảng nằm ngoài schema mặc định. Ví dụ, tab PostgreSQL chọn `public` nhưng bảng thuộc `dbo` thì Zea chèn `dbo.ten_bang`. `dbo` cũng có thể là schema hợp lệ trong PostgreSQL.

## Tự chạy cùng Windows

Mở **Cài đặt** từ biểu tượng khay và chọn **Khởi động cùng Windows**. Thay đổi được lưu ngay. Tùy chọn mặc định tắt và chỉ áp dụng cho tài khoản Windows hiện tại, không cần quyền quản trị. Khi đăng nhập, ứng dụng chạy trong khay hệ thống.

Để tắt, bỏ chọn **Khởi động cùng Windows**. Nếu di chuyển thư mục portable, mở ứng dụng ở vị trí mới, bỏ chọn rồi chọn lại tùy chọn này để cập nhật đường dẫn. Nếu đã tạo shortcut thủ công trong `shell:startup`, xóa shortcut đó để tránh chạy hai lần.
