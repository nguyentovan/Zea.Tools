# Đề xuất điều chỉnh điều kiện chuyển từ R00

Đã được người dùng chấp nhận trong session ngày 2026-11-29 bằng trả lời “Xử lý cho tôi. phần converter chưa cần cũng được” cho câu hỏi chấp nhận điều chỉnh gate và tiếp tục R01. Phạm vi vẫn chỉ gồm T-SQL và PostgreSQL.

R00 đã có runner và baseline trên bộ test chuẩn hiện có. Full converter corpus không thể chạy vì thiếu archive gốc mà người dùng xác nhận không có. Các phép đo API và smoke test editor đã có bằng chứng riêng, nhưng chưa đủ toàn bộ live và perf checklist của kế hoạch ban đầu.

Cho phép chuyển sang R01 khi build, các suite tự động hiện có, formatter corpus T-SQL/PostgreSQL, PostgreSQL oracle và runner controls đều qua. Giữ converter corpus là BLOCKED trong mọi báo cáo. Không đổi expected output hoặc tạo dữ liệu thay thế. Kết quả hai mẫu format trong editor được đối chiếu riêng với CLI và file đã lưu.

Giữ kiểm chứng theo phạm vi thay đổi ở từng giai đoạn.

- R01 đến R05 phải giữ các kiểm tra SQL và completion nêu trên qua. Kiểm tra lại entry point CLI và editor khi thay đổi dialect hoặc cách gọi executable. Đo lại các API bị ảnh hưởng và ghi rõ kết luận khi chưa đủ điều kiện so sánh.
- R06 và R07 phải kiểm tra editor, schema, cache và focus trước khi chấp nhận thay đổi tương ứng.
- R08 đến R11 phải kiểm tra Settings, lifecycle, hủy tác vụ, native preference restoration và MVVM theo từng luồng được chuyển. Đo trực tiếp latency và shutdown khi thay đổi luồng đó.
- Trước khi kết thúc toàn bộ chương trình, chạy acceptance tích hợp lại. Hạn chế thiếu converter corpus vẫn được công bố nếu archive chưa có.

Đây là thay đổi điều kiện chuyển giai đoạn, không phải xác nhận R00 đã qua toàn bộ checklist gốc. Các mục live/perf chưa làm tiếp tục để trống hoặc INCONCLUSIVE. Chưa cho phép publish, push hoặc merge.

Quyết định này thay điều kiện chuyển giai đoạn trong kế hoạch chính. R00 được chấp nhận làm baseline có giới hạn. R00 chưa đạt verdict VERIFIED theo checklist gốc, và không được báo converter corpus đã qua.
