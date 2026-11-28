# Backlog

Việc còn treo và việc nên làm của AutoGameKit. Mỗi mục: vấn đề, vị trí code, vì sao nên làm, ngày ghi.
Mục `[Cao]` xếp lên đầu.

### [Vừa] Co giãn toạ độ chưa xử lý DPI, xoay màn hình, letterbox, tỉ lệ khung khác

- **Vấn đề:** toạ độ đang co giãn tuyến tính theo từng trục, coi cả khung hình là vùng game:
  - điểm trong sơ đồ: [CommandContext.cs:124](../src/AutoGameKit.Runtime/CommandContext.cs#L124) (`ScaleToScreenAsync`, theo setting `resolution`);
  - điểm replay chuẩn hoá 0..1: [RunSession.cs:722](../src/AutoGameKit.Runtime/RunSession.cs#L722) (`ToPixel`).
- Chưa xét: DPI/scale của Windows (cửa sổ game trên màn hình 150%), thiết bị xoay ngang/dọc khác lúc thiết kế, game
  vẽ letterbox/pillarbox (viền đen) khi tỉ lệ khung khác, UI neo theo góc thay vì co giãn đều.
- **Vì sao:** chạy cùng một dự án trên nhiều thiết bị khác độ phân giải là mục tiêu chính (Plan mục 8); chạm lệch
  ở thiết bị khác tỉ lệ khung sẽ âm thầm làm kịch bản kẹt.
- Hướng làm: phát hiện vùng game thật trong khung hình (bỏ viền), co giãn đồng đều theo `ScaleMode` như Vision,
  đọc hướng màn hình từ thiết bị.
- Ngày ghi: 2026-11-28.

### [Vừa] Chưa có lệnh khởi động lại thiết bị ảo

- **Vấn đề:** khi game/giả lập treo hẳn, kịch bản chỉ đóng/mở được ứng dụng (`app.close`, `app.open`); chưa có lệnh
  khởi động lại máy ảo (LDPlayer/MuMu/AVD) rồi chờ kết nối lại.
- **Vì sao:** bước cứu cuối cùng của xử lý kẹt (Plan mục 4) khi đóng/mở ứng dụng không đủ; hiện phiên chỉ có thể
  kết thúc `Stuck` hoặc `DeviceLost`.
- Vị trí dự kiến: nhóm lệnh `Commands/Application` trong `src/AutoGameKit.Runtime`, cần API khởi động lại ở `AutoGameKit.Device`/`AutoGameKit.Android`.
- Ngày ghi: 2026-11-28.

### [Vừa] Editor/MCP chưa có công cụ ảnh mẫu (chụp màn hình, cắt vùng)

- **Vấn đề:** Plan 8.2 nhóm "Ảnh mẫu" (chụp màn hình thiết bị, cắt vùng làm ảnh mẫu, ghi `crops/`) chưa làm, cả trong
  Editor lẫn MCP. Tham số `template`/`region`/`point` trong khung thuộc tính hiện chỉ là ô chữ
  ([MainWindow.xaml](../src/AutoGameKit.Editor/MainWindow.xaml), [ParameterText.cs](../src/AutoGameKit.Editor/Helpers/ParameterText.cs)),
  chưa có chọn file, xem trước ảnh hay kéo vùng trên ảnh chụp. MCP chỉ có `list_assets`.
- **Vì sao:** soạn kịch bản nhận diện ảnh mà phải tự chụp, tự cắt bằng tool ngoài thì mục tiêu "không cần sửa JSON" của giai đoạn 4 chưa trọn.
- Ngày ghi: 2026-11-28.

### [Vừa] Editor/MCP chưa xem được kho tình huống

- **Vấn đề:** chưa có tool MCP "tra các tình huống kẹt gần đây và cách đã xử lý" (Plan 8.2) và chưa có màn duyệt mẫu do AI tạo
  (Plan 4: duyệt hoặc chuyển thành module chính thức). Kho Qdrant cục bộ chỉ mở trong lúc chạy thử
  ([AgentHandlerFactory.cs](../src/AutoGameKit.Editor/Agents/AgentHandlerFactory.cs)), chạy xong là đóng.
- **Vì sao:** mẫu AI tạo ra để ở trạng thái chờ duyệt, không có chỗ duyệt thì người dùng không kiểm soát được hành vi bot.
- Ngày ghi: 2026-11-28.

### [Thấp] `RunOptions` chưa đọc được từ setting của dự án

- **Vấn đề:** `RunOptions` chỉ truyền từ code ([RunSession.cs:74](../src/AutoGameKit.Runtime/RunSession.cs#L74),
  [RunCoordinator.cs:38](../src/AutoGameKit.Runtime/RunCoordinator.cs#L38)); dự án chỉ chỉnh được ngưỡng phát hiện
  kẹt qua setting `stuckDetection`. `StepTimeout`, `MaxStuckAttemptsPerNode`, `MaxStuckHandlerCalls`,
  `StuckHandlerTimeout`, `MaxCallDepth` chưa đặt được trong dự án.
- **Vì sao:** mỗi game cần ngưỡng khác (game chậm cần `StepTimeout` dài); người dùng Editor không sửa code được.
- Ngày ghi: 2026-11-28.

### [Thấp] Vòng lặp chỉ gồm lệnh tính toán chỉ bị bắt bởi `NoProgressTimeout`

- **Vấn đề:** lệnh dữ liệu, `control.if`, `control.loop` không tính vào chu trình lặp
  ([RunSession.cs:381](../src/AutoGameKit.Runtime/RunSession.cs#L381)), nên một vòng `data.set` → `control.if` → `data.set`
  vô hạn chạy hết CPU tới khi hết `NoProgressTimeout` (mặc định 10 phút) và làm đầy lịch sử bước.
- **Vì sao:** lỗi sơ đồ kiểu này dễ gặp khi soạn; nên chặn sớm bằng trần số bước tính toán liên tiếp không có lệnh tác động thiết bị.
- Ngày ghi: 2026-11-28.

### [Thấp] Editor còn thiếu vài thao tác soạn thảo

- **Vấn đề:** chưa sửa được biến (project/module), setting dự án, mô tả module trong UI (MCP cũng chưa có tool cho biến/setting);
  chưa copy/paste nút; chạy thử chỉ một thiết bị, chưa có Pause/Resume; log của Runtime (`ILogger`) chưa đổ vào khung log
  (chỉ có sự kiện bước/trạng thái, [RunController.cs](../src/AutoGameKit.Editor/Services/RunController.cs)).
- **Vì sao:** Plan 8 chốt chạy song song nhiều thiết bị; biến và setting hiện phải sửa JSON tay.
- Ngày ghi: 2026-11-28.

### [Thấp] MCP ghi tác giả chung là `agent:mcp`

- **Vấn đề:** mọi sửa đổi qua MCP ghi `EditAuthor.Agent("mcp")` ([GraphTools.cs](../src/AutoGameKit.Editor/Mcp/GraphTools.cs)),
  chưa phân biệt agent nào (server chạy stateless nên chưa lấy `ClientInfo`).
- **Vì sao:** Plan 8.2 "mỗi lần sửa ghi lại ai sửa"; nhiều agent cùng nối thì lịch sử không phân biệt được.
- Ngày ghi: 2026-11-28.

### [Thấp] Chưa có test giao diện WPF của Editor

- **Vấn đề:** test chỉ phủ ViewModel, MCP và RunController ([AutoGameKit.Editor.Tests](../src/tests/AutoGameKit.Editor.Tests));
  XAML (binding Nodify, kéo thả từ bảng lệnh, double-click vào module) chỉ được chạy thử tay một lần.
- **Vì sao:** lỗi binding XAML không làm hỏng build, chỉ lộ khi mở app.
- Ngày ghi: 2026-11-28.
