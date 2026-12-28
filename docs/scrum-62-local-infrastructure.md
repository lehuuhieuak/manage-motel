# SCRUM-62 Chuẩn bị hạ tầng phát triển local

Task tiếp theo là **Provision local SQL Server, PostgreSQL and RabbitMQ dependencies**. SCRUM-61 đã Done và là điều kiện tiên quyết của task này. Hoàn thành SCRUM-62 sẽ mở đường cho các task schema của năm service, CI (SCRUM-63) và story chạy toàn hệ thống local bằng một lệnh (SCRUM-15). [SCRUM-61](https://lehuuhieu-manage-motel.atlassian.net/browse/SCRUM-61) · [SCRUM-62](https://lehuuhieu-manage-motel.atlassian.net/browse/SCRUM-62) · [SCRUM-15](https://lehuuhieu-manage-motel.atlassian.net/browse/SCRUM-15)

Branch coding là `task/SCRUM-62-provision-local-infrastructure`, tạo từ `dev` sau khi merge SCRUM-61. AppHost hiện khởi động các ứng dụng và đã có health check HTTP cho các project .NET. Điểm bắt đầu là bổ sung tài nguyên hạ tầng và nối chúng với các service trong [AppHost.cs](../src/ManageMotel.AppHost/AppHost.cs).

## Việc cần làm

- [ ] Thêm các tích hợp hosting cho SQL Server, PostgreSQL và RabbitMQ vào [project AppHost](../src/ManageMotel.AppHost/ManageMotel.AppHost.csproj). Khai báo ba tài nguyên trong AppHost và bảo đảm lần chạy đầu tự tạo đủ năm database bên dưới. Kiểm tra từng database mở được kết nối trước khi dùng trạng thái của nó để quyết định readiness.
- [ ] Truyền cấu hình kết nối vào từng service qua AppHost. Với .NET, dùng cấu hình `ConnectionStrings` tại API hoặc Infrastructure. Với Go, đọc cấu hình từ biến môi trường qua package `internal/infrastructure/config`. Mỗi service chỉ nhận kết nối database của mình và nhận cấu hình RabbitMQ nếu có phụ thuộc vào broker.
- [ ] Thiết lập thông tin đăng nhập phát triển qua cấu hình local hoặc Aspire secret parameters. Cấp quyền ứng dụng trong database tương ứng và giữ quyền quản trị ở bước provision. Kiểm tra tài khoản ứng dụng không truy cập được database của service khác. Giữ migration EF Core hoặc Goose trong service sở hữu schema.
- [ ] Thêm health check cho SQL Server, PostgreSQL và RabbitMQ. Cấu hình AppHost chờ các tài nguyên cần thiết trước khi khởi động service phụ thuộc. Nối kiểm tra kết nối thực tế vào `/health/ready` của các service .NET và Go để readiness phản ánh cả trường hợp dependency mất kết nối sau khi startup. Giữ `/health/live` phản ánh tiến trình và dùng timeout cho các probe kết nối.
- [ ] Chọn volume local cho dữ liệu cần giữ qua restart. Ghi rõ trạng thái nào được giữ, gồm dữ liệu database và trạng thái RabbitMQ nếu dùng lưu trữ bền vững. Ghi rõ cách reset môi trường local để chạy lại từ đầu.
- [ ] Cập nhật [README](../README.md) với điều kiện chạy, cách cấp cấu hình, cách khởi động bằng Aspire, cách xem sức khỏe tài nguyên trên Dashboard và các bước stop, restart, reset. Docker Compose là phương án dự phòng tùy chọn. Nếu cung cấp phương án này, ghi cả cách tạo database, health check và cách truyền cấu hình khi dùng tài nguyên ngoài AppHost.

| Service | Engine | Database |
| --- | --- | --- |
| Identity | SQL Server | `identity_db` |
| Rental | SQL Server | `rental_db` |
| Billing | SQL Server | `billing_db` |
| Metering | PostgreSQL | `metering_db` |
| Payment | PostgreSQL | `payment_db` |

## Kiểm tra trước khi đóng task

- [ ] **Khởi động sạch.** Khi chạy AppHost với trạng thái hạ tầng mới, cả ba tài nguyên lên healthy, năm database tồn tại, từng service kết nối được database của mình và readiness chỉ thành công sau khi dependency tương ứng sẵn sàng.
- [ ] **Dependency ngừng hoạt động.** Khi dừng một database hoặc RabbitMQ, kiểm tra service phụ thuộc không báo ready, Dashboard hoặc log cho biết dependency gặp lỗi, và readiness phục hồi khi kết nối trở lại. Kiểm tra liveness khi tiến trình vẫn chạy.
- [ ] **Restart và reset.** Ghi dữ liệu thử, khởi động lại và đối chiếu trạng thái còn lại với README. Sau đó thử quy trình reset local và xác nhận AppHost tự tạo lại các tài nguyên và database.
- [ ] **Kiểm tra trước khi mở PR.** Chạy build và các test liên quan, rà soát cấu hình và log để tránh lộ thông tin đăng nhập, rồi lưu kết quả startup sạch, mất dependency và restart vào PR.

### Kết quả kiểm chứng local

- **Khởi động sạch:** dùng ba volume kiểm thử riêng. AppHost tạo đủ năm database, cả năm provisioner hoàn tất. Sau khi bổ sung probe Identity, `/health/live` và `/health/ready` của cả năm API đều trả HTTP `200` trong lần chạy sạch với volume riêng.
- **Mất kết nối và phục hồi:** đã kiểm tra readiness của các API khi database dừng và chạy lại. Readiness chuyển `200 → 503 → 200`, liveness vẫn trả `200` khi API còn chạy. Khi dừng RabbitMQ, kiểm tra trạng thái broker trên Dashboard và xác nhận broker phục hồi sau khi chạy lại.
- **Restart:** một bản ghi mẫu trong SQL Server, một bản ghi mẫu trong PostgreSQL và một virtual host mẫu trong RabbitMQ đều còn sau khi dừng rồi chạy lại AppHost.
- **Reset:** xóa ba volume kiểm thử sau khi Docker dọn xong container. Lần chạy sau tạo lại hạ tầng, bốn API trở về HTTP `200` và cả ba dữ liệu mẫu đều biến mất.
- **Build và test:** `bash scripts/build.sh` thành công ở cấu hình Release, `go test -count=1 ./...` thành công ở cả Metering và Payment.

- **Cấu hình local:** mật khẩu được cấp qua cấu hình local của AppHost. Lần chạy kiểm thử không ghi mật khẩu thử vào log khởi động được kiểm tra.
