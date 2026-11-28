# AutoGameKit — Kế hoạch

Framework tự động hoá game: game cửa sổ native trên Windows và game APK trên Android.
Nhận diện bằng ảnh (OpenCV, OCR, embedding) hoặc gọi hàm game qua DLL injection. Khi
xử lý ảnh không đủ thì dùng AI agent kết hợp RAG trên kho tình huống đã gặp.
Kịch bản viết bằng **sơ đồ kéo thả** thay cho script engine.

> Trạng thái (2026-11-29): thiết kế đã chốt, các quyết định nằm ở [mục 8](#8-quyết-định-đã-chốt-2026-11-28), [Câu hỏi còn mở](#9-câu-hỏi-còn-mở) đã trả lời hết.
> Code đã có project cho giai đoạn 1–5, chưa làm giai đoạn 6–7 (xem [Lộ trình](#6-lộ-trình)).

## 1. Phạm vi

**Có:**
- Chụp màn hình và gửi input cho cửa sổ Windows và thiết bị Android (ADB).
- Nhận diện: template matching, feature matching, OCR, embedding ảnh.
- DLL injection cho game không có anti-cheat (làm sau cùng): kit chỉ nạp DLL native viết riêng cho từng game, và nạp plugin C# của game đó để tương tác (xem [8.3](#83-dll-injection-làm-sau)).
- Trình soạn sơ đồ kéo thả hai cấp: sơ đồ module, trong mỗi module là sơ đồ lệnh.
- Phát hiện bị kẹt, tra RAG tìm cách xử lý cũ, không có thì hỏi AI và lưu lại thành mẫu.

## 2. Kiến trúc tổng quan

```mermaid
flowchart TB
    Editor["Editor<br/>(soạn sơ đồ kéo thả)"]
    Graph["Graph<br/>(mô hình sơ đồ + lưu file)"]
    Runtime["Runtime<br/>(chạy sơ đồ)"]
    Vision["Vision<br/>(OpenCV, OCR, embedding)"]
    RuntimeAgent["Runtime.Agent<br/>(xử lý kẹt, hạn mức AI)"]
    Agent["Agent<br/>(RAG + AI khi kẹt)"]
    Qdrant["Qdrant.Hosting<br/>(chạy Qdrant cục bộ)"]
    Device["Device<br/>(giao diện thiết bị chung)"]
    Windows["Windows<br/>(capture + input native)"]
    Android["Android<br/>(ADB, scrcpy)"]
    Inject["Inject (làm sau)<br/>(nạp DLL + plugin)"]

    Editor --> Graph
    Graph --> Runtime
    Runtime --> Vision
    Runtime --> Device
    Runtime --> RuntimeAgent
    RuntimeAgent --> Agent
    Agent --> Qdrant
    Device --> Windows
    Device --> Android
    Device --> Inject
```

| Module | Vai trò |
|---|---|
| `Core` | Kiểu dùng chung: ảnh, vùng, điểm, log, cấu hình, huỷ tác vụ. |
| `Device` | Giao diện chung `IDevice`: chụp màn hình, chạm/nhấn, gõ phím, đọc trạng thái. |
| `Windows` | Chụp cửa sổ (Windows Graphics Capture, `PrintWindow`), gửi input (`SendInput`, `PostMessage`). |
| `Android` | ADB: `screencap`/scrcpy để chụp, `input`/minitouch để chạm, quản lý nhiều máy. |
| `Inject` | Nạp DLL native của từng game vào tiến trình game, nạp plugin C# đi kèm (tương tác với DLL đã inject, khai báo thêm lệnh). Làm sau cùng. |
| `Vision` | Tìm ảnh, OCR, so khớp embedding, nhận diện "màn hình hiện tại là gì". |
| `Graph` | Mô hình sơ đồ (module, lệnh, cạnh, biến), lưu và đọc file JSON, kiểm lỗi sơ đồ. |
| `Runtime` | Thực thi sơ đồ, quản lý biến, timeout, retry, phát hiện kẹt, ghi lại lịch sử chạy. |
| `Agent` | Kho tình huống (vector DB), tra cứu mẫu cũ, gọi model vision, lưu kết quả thành mẫu mới. |
| `Runtime.Agent` | Nối `Runtime` với `Agent`: xử lý kẹt (`AgentStuckHandler`), đổi gợi ý của AI thành thao tác, giới hạn số lần gọi AI. |
| `Qdrant.Hosting` | Thư viện khởi động Qdrant cục bộ: tải `qdrant.exe`, mở/đóng tiến trình, nạp/xuất snapshot. Launcher khi debug và tool đều gọi lại (xem [8.1](#81-qdrant-khi-debug-và-khi-bật-tool)). |
| `Editor` | Ứng dụng soạn sơ đồ kéo thả, chạy thử, xem trực tiếp bước đang chạy. |

## 3. Sơ đồ kéo thả hai cấp

### 3.1 Cấp 1: sơ đồ module

Mỗi nút là một **module**, tức một cụm việc có nghĩa: "Đăng nhập", "Nhận quà ngày",
"Đánh boss". Cạnh nối module theo **kết quả trả ra**: `Thành công`, `Thất bại`, `Kẹt`,
hoặc kết quả tự đặt.

```mermaid
flowchart LR
    Start(["Bắt đầu"])
    Login["Đăng nhập"]
    Gift["Nhận quà ngày"]
    Boss["Đánh boss"]
    Recover["Khôi phục<br/>(khởi động lại game)"]
    Stop(["Kết thúc"])

    Start --> Login
    Login -->|Thành công| Gift
    Gift -->|Thành công| Boss
    Boss -->|Hết lượt| Stop
    Login -->|Thất bại| Recover
    Recover -->|Xong| Login
```

### 3.2 Cấp 2: sơ đồ lệnh trong module

Bấm đúp vào module để mở sơ đồ lệnh bên trong. Mỗi nút là một **lệnh**, cạnh nối theo
nhánh kết quả của lệnh (`Có`/`Không`, `Tìm thấy`/`Không thấy`, `Hết giờ`).

```mermaid
flowchart TB
    In(["Vào module"])
    Find["Tìm ảnh: nút Quà"]
    Tap["Chạm vào nút"]
    Wait["Chờ màn hình: Nhận quà"]
    Claim["Chạm: Nhận"]
    Ok(["Trả về: Thành công"])
    None(["Trả về: Không có quà"])

    In --> Find
    Find -->|Tìm thấy| Tap
    Find -->|Không thấy| None
    Tap --> Wait
    Wait -->|Đúng màn hình| Claim
    Claim --> Ok
```

Nhánh `Hết giờ` của lệnh `Chờ màn hình` không vẽ ra thì Runtime coi là **kẹt** và
chuyển sang luồng xử lý kẹt ở mục 4.

### 3.3 Nhóm lệnh dự kiến

| Nhóm | Lệnh |
|---|---|
| Nhận diện | Tìm ảnh, Tìm nhiều ảnh, Đọc chữ (OCR), Nhận diện màn hình, So màu điểm ảnh |
| Thao tác | Chạm, Chạm giữ, Vuốt, Gõ phím, Nhập chữ, Back/Home (Android) |
| Điều khiển | Chờ, Rẽ nhánh theo điều kiện, Lặp, Gọi module khác, Trả về kết quả |
| Dữ liệu | Gán biến, Tăng/giảm đếm, Ghi log |
| Inject | Do plugin C# của từng game khai báo (vd gọi hàm game, đọc máu, vị trí, túi đồ...) |
| Ứng dụng | Mở/đóng app hoặc game, Khởi động lại thiết bị ảo |
| AI | Hỏi AI (gửi ảnh + câu hỏi, nhận nhánh trả về) |

Mỗi lệnh là một plugin: khai báo tham số (hiện lên khung thuộc tính trong Editor), các
nhánh ra, và hàm thực thi. Bên thứ ba thêm lệnh mới mà không cần sửa Runtime.

### 3.4 Định dạng lưu

- Một dự án kịch bản là một thư mục, chứa mọi thứ đi kèm để chép sang máy khác là chạy được:
  - `project.json`: sơ đồ module, cấu hình dự án.
  - `modules/<tên>.json`: sơ đồ lệnh của từng module.
  - `assets/`: ảnh mẫu dùng để tìm.
  - `crops/`: dữ liệu crop của ảnh mẫu (ảnh gốc chụp từ thiết bị, vùng cắt, độ phân giải lúc chụp),
    để cắt lại hoặc chuẩn hoá lại khi đổi độ phân giải.
  - `qdrant/`: dữ liệu Qdrant của kho tình huống khi chạy chế độ cục bộ (mỗi dự án một kho riêng).
- File JSON dễ diff và dễ đưa vào git; ảnh mẫu và crop tham chiếu bằng đường dẫn tương đối.
- `qdrant/` là file nhị phân, Qdrant ghi liên tục nên để trong `.gitignore`. Muốn chia sẻ kho thì
  xuất snapshot của Qdrant ra `snapshots/` (file này đưa vào git hoặc gửi kèm được), máy khác mở dự án
  thì tool tự nạp snapshot nếu `qdrant/` còn trống.
- Một tiến trình Qdrant chỉ dùng một thư mục lưu, nên mở nhiều dự án cùng lúc ở chế độ cục bộ thì
  mỗi dự án một tiến trình Qdrant, cổng tự cấp phát.

## 4. Xử lý kẹt: Vision → RAG → AI

```mermaid
flowchart TB
    Stuck["Phát hiện kẹt<br/>(hết giờ, lặp vô hạn, màn hình lạ)"]
    Snap["Chụp ảnh + ngữ cảnh<br/>(module, lệnh, lịch sử gần nhất)"]
    Rag["Tra kho tình huống<br/>(embedding ảnh + ngữ cảnh)"]
    Replay["Chạy lại cách xử lý đã lưu"]
    Ai["Hỏi model vision"]
    Save["Lưu tình huống + cách xử lý"]
    Back["Quay lại sơ đồ"]
    Fail["Dừng + báo người dùng"]

    Stuck --> Snap
    Snap --> Rag
    Rag -->|Có mẫu đủ giống| Replay
    Rag -->|Không có| Ai
    Ai -->|Có hướng xử lý| Save
    Save --> Back
    Replay --> Back
    Ai -->|Bó tay| Fail
```

- **Kho tình huống:** mỗi bản ghi gồm ảnh, embedding, ngữ cảnh, chuỗi thao tác đã làm, và
  kết quả (thành công hay không). Mẫu xử lý thất bại nhiều lần thì giảm điểm hoặc loại.
- **Model vision:** ưu tiên gọi Claude API bằng API key. Không dùng gói đăng ký cá nhân
  cho bot chạy 24/7 hoặc nhiều máy.
- **Chi phí:** AI là tầng cuối. Mỗi lần AI xử lý thành công thì lưu thành mẫu, lần sau RAG
  tự giải quyết mà không cần gọi AI.
- Người dùng xem lại các mẫu do AI tạo trong Editor, duyệt hoặc chuyển thành module chính thức.

## 5. Cấu trúc thư mục

```
AutoGameKit/
├── docs/                 tài liệu, kế hoạch
├── src/
│   ├── AutoGameKit.slnx, AutoGameKit.slnLaunch, global.json, Directory.Build.*
│   ├── AutoGameKit.Core/
│   ├── AutoGameKit.Device/
│   ├── AutoGameKit.Windows/
│   ├── AutoGameKit.Android/
│   ├── AutoGameKit.Inject/          (chưa có, giai đoạn 6: loader + nạp plugin C#)
│   ├── AutoGameKit.Vision/
│   ├── AutoGameKit.Graph/
│   ├── AutoGameKit.Runtime/
│   ├── AutoGameKit.Runtime.Agent/   (nối Runtime với Agent khi kẹt)
│   ├── AutoGameKit.Agent/
│   ├── AutoGameKit.Qdrant.Hosting/  (thư viện chạy Qdrant cục bộ)
│   ├── AutoGameKit.Editor/
│   ├── tools/
│   │   ├── AutoGameKit.Qdrant.Launcher/
│   │   └── qdrant/                  (qdrant.exe tải về, bị .gitignore)
│   └── tests/                       (mỗi project một <Tên>.Tests)
├── README.md
└── .gitignore
```

## 6. Lộ trình

| Giai đoạn | Nội dung | Kết quả kiểm được | Tình trạng (2026-11-29) |
|---|---|---|---|
| 1. Nền | `Core`, `Device`, `Android`, `Windows` | Chụp ảnh và chạm được trên nhiều máy Android và nhiều cửa sổ cùng lúc | Đã có code + test |
| 2. Nhận diện | `Vision`: tìm ảnh, OCR | Tìm được nút trên ảnh mẫu, có test | Đã có code + test |
| 3. Sơ đồ + Runtime | `Graph`, `Runtime`, bộ lệnh cơ bản | Chạy được kịch bản viết tay bằng JSON trên nhiều thiết bị song song | Đã có code + test |
| 4. Editor | Kéo thả hai cấp, khung thuộc tính, chạy thử, tô sáng bước đang chạy + MCP server HTTP | Soạn và chạy kịch bản không cần sửa JSON | Đã có code + test, đang sửa lỗi MCP/Editor |
| 5. Xử lý kẹt | `Agent`, `Runtime.Agent`, `Qdrant.Hosting`: kho tình huống (Qdrant), embedding ONNX, RAG, gọi AI | Kịch bản tự thoát khỏi một popup lạ | Đã có code + test |
| 6. Inject (làm sau) | Loader nạp DLL native, nạp plugin C# của game, lệnh do plugin khai báo hiện trong Editor | Nạp được DLL + plugin mẫu vào một game test tự viết và gọi được một hàm | Chưa làm |
| 7. Hoàn thiện | Plugin lệnh bên thứ ba, đóng gói | Bản phát hành đầu tiên | Chưa làm |

## 7. Rủi ro

- **Editor kéo thả** là phần tốn công nhất. Nên dùng thư viện node editor có sẵn thay vì tự vẽ.
- **Ảnh mẫu phụ thuộc độ phân giải:** cần chuẩn hoá theo tỉ lệ màn hình hoặc tìm ảnh đa tỉ lệ.
- **Chi phí AI** tăng nhanh nếu kẹt thường xuyên: đặt hạn mức gọi theo giờ cho mỗi thiết bị.
- **Inject** phụ thuộc phiên bản game: địa chỉ hàm đổi sau mỗi bản cập nhật. Việc này thuộc DLL native của từng game, kit không xử lý.

## 8. Quyết định đã chốt (2026-11-28)

| Vấn đề | Quyết định |
|---|---|
| Ngôn ngữ chính | **C# .NET**. DLL native chạy trong game nằm ngoài kit, viết riêng cho từng game. |
| Editor | **WPF desktop**, dùng thư viện node editor (dự kiến Nodify). |
| Phiên bản .NET | **.NET 10 (LTS)**. |
| MCP server | **Chạy trong Editor**: chỉ hoạt động khi Editor đang mở, dùng chung tầng `Graph` với Editor. |
| Kho tình huống (RAG) | **Qdrant**, hai chế độ: (1) **cục bộ**: tool tự tải và chạy `qdrant.exe` riêng trên máy, không cần cài gì thêm; (2) **dùng chung**: tool nối thẳng tới một Qdrant trên server (API key + TLS), nhiều máy dùng chung một kho. **Không có server riêng của kit**: tool tự tạo embedding và tự gọi AI. Xem [8.1](#81-qdrant-khi-debug-và-khi-bật-tool). |
| Nhiều thiết bị | **Chạy song song ngay từ đầu**: các thiết bị chạy cùng game dùng chung **một sơ đồ**; mỗi thiết bị là một phiên chạy riêng của sơ đồ đó (trạng thái, biến, bước đang chạy tách riêng). Runtime quản lý danh sách thiết bị. |

Hệ quả:
- `Agent` gồm embedding ảnh (CLIP qua ONNX, chạy trong tool), client Qdrant và phần gọi model vision.
  Kho đặt sau interface (vd `ISituationStore`); sau này cần server riêng (giấu API key AI, quản hạn mức
  tập trung, phân quyền theo người dùng, kiểm mẫu trước khi lưu) thì thêm bản cài đặt mới, không sửa phần gọi.
- Giai đoạn 1 và 3 phải hỗ trợ nhiều thiết bị ngay, không để tới giai đoạn 7.
- Chế độ dùng chung kho cho nhiều máy, nên mẫu do một máy học được thì máy khác dùng lại ngay.
  Chế độ cục bộ thì mỗi máy một kho riêng, hợp với người dùng một máy.
- Debug và khi bật tool đều tự chạy được Qdrant, không cần Docker (xem [8.1](#81-qdrant-khi-debug-và-khi-bật-tool)).
- Có MCP server qua HTTP để AI agent đọc và sửa quy trình (xem [8.2](#82-mcp-server-qua-http-cho-agent-sửa-quy-trình)).

### 8.1 Qdrant khi debug và khi bật tool

Làm theo cách của dự án Krag (`Krag.Qdrant.Launcher`):
- Project tool `src/tools/AutoGameKit.Qdrant.Launcher`: kiểm tra `src/tools/qdrant/qdrant.exe`,
  chưa có thì tải đúng phiên bản Qdrant đã ghim (trùng bản Krag đang dùng), rồi mở tiến trình.
- File `.slnLaunch` có profile khởi động nhiều project: bấm F5 là chạy Qdrant + Editor.
- **Khi bật tool (bản phát hành):** tool có chế độ "Qdrant cục bộ" trong cài đặt. Bật chế độ này thì lúc
  khởi động, tool kiểm tra Qdrant đã chạy chưa; chưa thì tự tải (nếu thiếu) và mở `qdrant.exe` đi kèm,
  chờ tới khi Qdrant sẵn sàng rồi mới cho chạy quy trình. Tắt tool thì đóng tiến trình Qdrant do tool mở
  (không đóng Qdrant do người khác mở). Tắt chế độ này thì tool nối tới Qdrant theo
  địa chỉ cấu hình.
- Phần khởi động Qdrant viết thành thư viện dùng chung `AutoGameKit.Qdrant.Hosting`, launcher khi debug và tool đều gọi lại.
- Dữ liệu Qdrant khi debug nằm trong thư mục bị `.gitignore`. Qdrant dùng chung trên server
  thì cài riêng hoặc dùng Docker, tool cấu hình địa chỉ + API key qua `appsettings`.

### 8.2 MCP server qua HTTP cho agent sửa quy trình

Agent bên ngoài (Claude Code, Codex...) nối vào MCP server qua HTTP (Streamable HTTP) để đọc,
sửa và chạy thử quy trình thay người dùng.

Công cụ (tool) MCP dự kiến:

| Nhóm | Tool |
|---|---|
| Đọc | Liệt kê dự án/module/lệnh, đọc sơ đồ một module, liệt kê loại lệnh cùng tham số và nhánh ra |
| Sửa | Thêm/xoá/sửa module, thêm/xoá/sửa nút lệnh, nối/gỡ cạnh, gán tham số |
| Ảnh mẫu | Chụp màn hình thiết bị, cắt vùng làm ảnh mẫu, liệt kê ảnh mẫu |
| Kiểm | Kiểm lỗi sơ đồ (nhánh chưa nối, tham số thiếu, vòng lặp không lối ra) |
| Chạy thử | Chạy một module trên một thiết bị, đọc log và lịch sử bước, dừng |
| Kho tình huống | Tra các tình huống kẹt gần đây và cách đã xử lý |

Nguyên tắc:
- MCP và Editor dùng chung một tầng `Graph`: mọi thay đổi qua cùng một hàm kiểm lỗi, Editor đang mở
  thấy thay đổi ngay và có thể Undo.
- Mỗi lần sửa ghi lại ai sửa (người hay agent) để xem lại.
- MCP chỉ nghe `localhost` mặc định; mở ra mạng thì bắt buộc có API key.

### 8.3 DLL injection (làm sau)

Để sau cùng, sau khi phần nhận diện ảnh, sơ đồ, Runtime và xử lý kẹt đã chạy ổn.

- **DLL native viết riêng cho từng game**, nằm ngoài kit (repo riêng hoặc thư mục plugin của game đó).
  Kit không chứa code hook hay gọi hàm của game cụ thể nào.
- **Kit chỉ hỗ trợ nạp:** chọn tiến trình game (theo thiết bị hoặc cửa sổ), inject DLL native vào.
- **Plugin C# đi kèm mỗi game:** kit nạp DLL C# này vào tool. Plugin tự lo kênh giao tiếp với DLL đã
  inject (named pipe, shared memory...), và khai báo các lệnh riêng của game. Lệnh đó hiện trong Editor
  như lệnh bình thường, MCP cũng thấy.
- Kit định nghĩa một interface plugin ổn định trong `Core` (vd `IGamePlugin`: thông tin game, DLL native
  cần inject, danh sách lệnh, kết nối/ngắt kết nối). Plugin lệnh thường (mục 3.3) dùng chung cơ chế nạp này.

## 9. Câu hỏi còn mở

1. ~~**Vector DB trên server:** Qdrant hay PostgreSQL + pgvector?~~ Đã chốt Qdrant (chạy được cục bộ lẫn trên server).
2. ~~**Dịch vụ embedding ảnh**~~ Đã chốt: CLIP qua ONNX chạy trong tool.
3. ~~**Xác thực client với server**~~ Đã chốt: API key của Qdrant (chế độ dùng chung).
4. ~~**Ai gọi AI (model vision)?**~~ Đã chốt: mỗi máy tự gọi, chọn một trong hai cách trong cài đặt: (a) gọi API trực tiếp bằng API key của mình; (b) gọi CLI agent đã cài và đăng nhập sẵn trên máy (Claude Code `claude -p`, Codex `codex exec`), truyền ảnh chụp + ngữ cảnh, nhận kết quả JSON. Cả hai đặt sau một interface chung (vd `IVisionAdvisor`). Hạn mức theo giờ đặt trong tool.
5. ~~**Phiên bản .NET**~~ Đã chốt: .NET 10 (LTS).
6. ~~**MCP server đặt ở đâu?**~~ Đã chốt: chạy trong Editor, chỉ hoạt động khi Editor đang mở.
