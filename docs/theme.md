# Theme của Zea.Tweakr

Zea.Tweakr dùng `Avalonia.Themes.Fluent`, cùng `AvaloniaVersion` trong `Directory.Packages.props`, hiện là 12.1.6. `App.axaml` nạp `FluentTheme` trước `Styles/MaterialControls.axaml`. `Styles/MaterialTokens.axaml` giữ bảng màu thương hiệu và các kích thước Material 3 do ứng dụng sở hữu.

## Nguồn và phạm vi

Role màu, kích thước, kiểu chữ và state layer dựa trên [Google material-web, commit 875a8b6, thư mục v0_192](https://github.com/material-components/material-web/tree/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192). Nguồn này là baseline light của Google Material 3 v0.192, không phải Material 3 Expressive. Zea.Tweakr thay màu baseline bằng bảng màu thương hiệu trắng, xám và đen lấy cảm hứng từ YouTube. Đây là lựa chọn của ứng dụng, không phải bộ token YouTube chính thức. Ứng dụng dùng Light và không sinh bảng màu từ seed. Các role error giữ nguyên giá trị M3.

Template và xử lý bàn phím thuộc [Fluent 12.1.6, commit cf8e564](https://github.com/AvaloniaUI/Avalonia/tree/cf8e564674700348947e93ab19105f27afe859a9/src/Avalonia.Themes.Fluent/Controls). Styles dùng `PART_ContentPresenter` của Button, `NormalRectangle`, `CheckGlyph`, `PART_Border` của CheckBox, `PART_LayoutRoot`, `PART_ContentPresenter`, `PART_SelectedPipe` của TabItem, và `PART_HeaderBar` của NotificationCard. Không sao chép template Fluent. Access key, toggle bằng Space, focus adorner và vòng đời notification giữ cơ chế Avalonia.

## Ánh xạ token

Mỗi role màu có một resource `Color` tên `Md3...` và một `SolidColorBrush` cùng tên thêm hậu tố `Brush`. Các tên role theo [system color](https://github.com/material-components/material-web/blob/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192/_md-sys-color.scss) và [reference palette](https://github.com/material-components/material-web/blob/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192/_md-ref-palette.scss) của M3. Bảng dưới ghi giá trị thương hiệu đang dùng trong ứng dụng.

| Role và resource | Giá trị light của Zea.Tweakr |
| --- | --- |
| `primary`, `Md3Primary` | `#0F0F0F` |
| `on-primary`, `Md3OnPrimary` | `#FFFFFF` |
| `secondary-container`, `Md3SecondaryContainer` | `#F2F2F2` |
| `on-secondary-container`, `Md3OnSecondaryContainer` | `#0F0F0F` |
| `surface`, `Md3Surface` | `#FFFFFF` |
| `on-surface`, `Md3OnSurface` | `#0F0F0F` |
| `on-surface-variant`, `Md3OnSurfaceVariant` | `#606060` |
| `surface-container`, `Md3SurfaceContainer` | `#F9F9F9` |
| `surface-container-high`, `Md3SurfaceContainerHigh` | `#F2F2F2` |
| `surface-container-highest`, `Md3SurfaceContainerHighest` | `#E5E5E5` |
| `outline`, `Md3Outline` | `#D9D9D9` |
| `outline-variant`, `Md3OutlineVariant` | `#E5E5E5` |
| `error`, `Md3Error` | `#B3261E` |
| `on-error`, `Md3OnError` | `#FFFFFF` |
| `error-container`, `Md3ErrorContainer` | `#F9DEDC` |
| `on-error-container`, `Md3OnErrorContainer` | `#410E0B` |

[Typescale](https://github.com/material-components/material-web/blob/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192/_md-sys-typescale.scss) dùng [Roboto, weight Regular 400 và Medium 500](https://github.com/material-components/material-web/blob/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192/_md-ref-typeface.scss). `Md3FontFamily` trỏ tới hai font tĩnh trong `Assets/Fonts`, lấy nguyên trạng từ [googlefonts/roboto-2, commit 38062f4](https://github.com/googlefonts/roboto-2/tree/38062f4b4a0be4346d07a928408da21602545e9e/src/hinted), phiên bản nhúng 2.001047. Font có các glyph tiếng Việt mà màn hình cài đặt sử dụng.

| Kiểu chữ | Cỡ, line height, tracking theo DIP | Weight |
| --- | --- | --- |
| `headline-small`, tiêu đề cài đặt | 24, 32, 0 | Regular |
| `body-large`, nhãn tùy chọn | 16, 24, 0.5 | Regular |
| `label-large`, nút và tiêu đề cửa sổ | 14, 20, 0.1 | Medium |

[Filled button](https://github.com/material-components/material-web/blob/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192/_md-comp-filled-button.scss), [outlined button](https://github.com/material-components/material-web/blob/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192/_md-comp-outlined-button.scss) và [filled tonal button](https://github.com/material-components/material-web/blob/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192/_md-comp-filled-tonal-button.scss) dùng các class `filled`, `outlined`, `tonal`. Chỉ nút hành động trong MainWindow có các class này.

| Thành phần | Ánh xạ |
| --- | --- |
| Nút | Cao cố định 40 DIP, rộng theo nội dung, `corner-full` 9999, padding ngang 24 DIP |
| Filled | Nền `primary`, chữ `on-primary` |
| Outlined | Nền trong suốt, chữ `primary`, viền `outline` dày 1 DIP, viền focus `primary` |
| Tonal | Nền `secondary-container`, chữ `on-secondary-container` |
| [Checkbox](https://github.com/material-components/material-web/blob/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192/_md-comp-checkbox.scss) | Indicator 18, radius 2, viền unchecked 2, state layer tròn 40, hàng tương tác 48 DIP |
| Checkbox selected | Nền `primary`, glyph `on-primary`, không viền, indeterminate là thanh 12 × 2 DIP |
| Nhóm cài đặt | Nền `surface`, viền `outline-variant` 1 DIP, `corner-medium` 12 DIP |

[State layer](https://github.com/material-components/material-web/blob/875a8b6b8827de2efdd51fc0c387c90b9954404a/tokens/versions/v0_192/_md-sys-state.scss) có opacity hover 0.08, focus và pressed 0.12. Nút filled trộn `on-primary` trên `primary`, cho `#222222` khi hover và `#2C2C2C` khi focus hoặc pressed. Tonal trộn `on-secondary-container` trên `secondary-container`, cho `#E0E0E0` và `#D7D7D7`. Giá trị kênh màu được làm tròn tới byte gần nhất. Outlined giữ brush `primary` với opacity tương ứng.

Checkbox unchecked dùng state layer `on-surface` khi hover và focus, `primary` khi pressed. Selected dùng `primary` khi hover và focus, `on-surface` khi pressed theo token v0.192. Nút disabled dùng `on-surface` opacity 0.12 cho nền hoặc viền, 0.38 cho chữ. Checkbox disabled dùng `on-surface` opacity 0.38 cho indicator hoặc viền, glyph `surface`. Các selector tương tác loại trừ disabled.

## Điều chỉnh cho desktop

Cửa sổ mặc định 760 × 480 DIP, tối thiểu 640 × 420 DIP và cho phép đổi kích thước. `SettingsNavigation` là `TabControl` Fluent có `TabStripPlacement="Left"`. Sidebar rộng 144 DIP, mục đang chọn có nền xám `secondary-container` và góc bo 12 DIP. Fluent giữ chọn trang, focus và điều hướng bàn phím. Ứng dụng không thêm navigation service hay sao chép template.

Trang **Chức năng** chứa các tùy chọn File Explorer, định dạng SQL và chuyển log thành SQL. Trang **Hệ thống** chứa khởi động cùng Windows, tùy chọn **Thu nhỏ xuống khay hệ thống khi đóng**, các nút cập nhật. Nhãn sidebar là tên trang nên nội dung không lặp lại tiêu đề đó. Nội dung các trang được khai báo trực tiếp trong XAML để codebehind có đủ named control ngay sau `InitializeComponent`, kể cả khi trang chưa được chọn. Mỗi trang có thanh cuộn dọc khi chiều cao cửa sổ không đủ.

Các nút hành động dùng `Height=40`, `HorizontalAlignment=Left` và padding ngang 24 DIP. Chiều rộng theo nhãn, không theo chiều rộng cửa sổ. Nhãn cập nhật có thể đổi theo trạng thái nên chiều rộng nút đó có thể đổi theo chữ. Nhóm nút cập nhật dùng `WrapPanel` để xuống dòng cả nút khi thiếu chỗ. Mỗi thay đổi checkbox áp dụng và lưu ngay. Nếu áp dụng hoặc lưu thất bại, ứng dụng khôi phục giá trị trước đó và hiện lỗi. Cửa sổ không có nhóm nút lưu hoặc ẩn ở cuối.

Tùy chọn **Thu nhỏ xuống khay hệ thống khi đóng** bật mặc định. Giá trị `CloseToTray` được lưu trong JSON và cấu hình cũ thiếu trường này vẫn nhận giá trị `true`. Khi bật, nút **X** ẩn cửa sổ vào khay. Khi tắt, nút **X** yêu cầu tắt ứng dụng qua cùng luồng với menu khay. Click vào biểu tượng khay mở cửa sổ cài đặt. Menu khay chỉ có **Thoát**. Mục **Thoát** luôn yêu cầu tắt ứng dụng, bất kể tùy chọn này. Quá trình shutdown của Avalonia vẫn đóng cửa sổ bình thường.

Lần đầu mở menu khay phải chạy nhiều mã Avalonia chưa dùng trước đó, nên JIT làm tăng thời gian chuẩn bị menu. `scripts/Build-Release.ps1` xuất bản Release self-contained `win-x64` với `PublishReadyToRun=true` cho cả ba ứng dụng. [ReadyToRun của .NET](https://learn.microsoft.com/en-us/dotnet/core/deploying/ready-to-run) biên dịch trước mã để giảm JIT khi dùng lần đầu. Cách này tăng thời gian publish và dung lượng bản phát hành. Một số phương thức vẫn cần JIT, còn menu vẫn phải tạo cửa sổ, đo bố cục và vẽ. Bản Debug chạy qua `dotnet run` không có tối ưu ReadyToRun này. `scripts/Test-Release.ps1` kiểm tra header ReadyToRun của Zea.Tweakr và các assembly Avalonia chính trong thư mục publish và ZIP portable.

Giá trị `px` của token web được dùng như Avalonia DIP. Giá trị `rem` dùng gốc 16 DIP. Avalonia áp dụng hệ số DPI của màn hình. Padding, khoảng cách giữa các nhóm và chiều cao hàng tương tác là bố cục của ứng dụng. Nội dung chữ áp dụng line height và tracking riêng thay vì chỉ đổi font size.

Fluent giữ cột indicator 20 DIP trong template CheckBox. Styles dịch nội dung 10 DIP, đặt state layer 40 DIP cùng tâm indicator, và dùng margin nhãn 18 DIP. Chữ bắt đầu ở 48 DIP mà không sửa template.

Đây là tùy biến một số control Fluent bằng tham số M3. Ứng dụng giữ focus adorner và glyph check của Fluent, không triển khai ripple, hệ thống elevation hay motion M3 đầy đủ. Nút hành động tắt hiệu ứng scale khi pressed của Fluent. Theme caption hiện có vẫn giữ vai trò minimize, maximize, restore và close của cửa sổ.

Notification dùng public properties của Fluent ở cả cửa sổ cài đặt và cửa sổ toast nền. Error dùng role M3 ở bảng trên. Information `#EAF3FF` với accent `#4D6A96`, success `#EAF7EE` với accent `#2F6B46`, và warning `#FFF6D6` với accent `#8A6900` là màu trạng thái riêng của ứng dụng. M3 không định nghĩa các role này. Các license và thông báo nguồn nằm trong [tài liệu giấy phép](licensing.md).

Mọi toast trong Zea.Tweakr dùng `ToastEntranceAnimation` do ứng dụng sở hữu trong `MaterialControls.axaml`. Toast trượt từ phải vào 400 DIP trong 300 ms với `QuadraticEaseOut`, đồng thời tăng opacity từ 0 lên 1. Vị trí dọc và kích thước giữ nguyên. `App.Initialize` thay collection animation mở của resource `NotificationCard` Fluent trước khi tạo toast. Cách này loại bỏ animation nảy mặc định, vì theme `BasedOn` vẫn chạy cả animation gốc sau khi animation tùy chỉnh kết thúc. Template và các style đóng của Fluent giữ nguyên, gồm trượt sang phải, thu chiều cao khi đã ra ngoài và cập nhật `IsClosed`. Quy tắc áp dụng cho mọi mức thông báo trong `SettingsToast` và `BackgroundToastWindow`.
