---
name: spec-driven-development
description: >-
  Quy trình phát triển phần mềm chuẩn 5 tầng Spec-Driven Development (SDD) & GitHub Speckit
  kết hợp phản biện "Grill Me" và Brainstorming cho Revit API, pyRevit, scripts, và các dự án kỹ thuật.
  Triệt tiêu lập trình cảm tính tùy tiện (Vibe Coding).
---

# Kỹ năng Phát triển Hướng Đặc tả (Spec-Driven Development - SDD Skill)

Kỹ năng này thiết lập quy trình làm việc chuẩn mực, có cấu trúc và kỷ luật cao theo phương pháp luận **Spec-Driven Development (SDD)** lấy cảm hứng từ **GitHub Speckit**, kết hợp tinh thần **"Grill Me & Brainstorming"**.

Mục tiêu tối thượng: **Triệt tiêu lối lập trình cảm tính tùy tiện ("Vibe Coding" hỗn loạn)**, biến mọi yêu cầu kỹ thuật thành quy trình 5 bước có thể lặp lại, minh bạch, kiểm soát được và đạt tỷ lệ thành công cao nhất ngay từ lần đầu tiên.

---

## I. Triết lý Cốt lõi của SDD

1. **Tại sao Vibe Coding thất bại trong dự án kỹ thuật (Revit API, Cấu trúc, UI)?**
   - Bắt tay vào viết mã ngay khi chưa có đặc tả rõ ràng dẫn tới: hiểu sai ý đồ, sót trường hợp biên (edge cases), đụng độ luồng Transaction, lỗi trễ đồ họa màn hình, và phải đập đi viết lại toàn bộ mã nguồn nhiều lần.
2. **Nguyên lý Nền tảng:**
   - **"Đặc tả trước - Kế hoạch sau - Phân rã nhiệm vụ - Mới viết mã"** (*Specify First $\to$ Plan Next $\to$ Break into Tasks $\to$ Implement Last*).
   - Bản đặc tả (Spec) là **Hợp đồng kỹ thuật** và là **Nguồn chân lý duy nhất (Single Source of Truth)**.

---

## II. Quy trình 5 Tầng Chuẩn (Speckit 5-Tier Architecture)

```
┌────────────────────────────────────────────────────────┐
│  Tầng 1: Hiến pháp & Ràng buộc (Constitution)          │
│  - Nguyên tắc bất biến hệ thống & bài học kinh nghiệm   │
└───────────────────────────┬────────────────────────────┘
                            │
┌───────────────────────────▼────────────────────────────┐
│  Tầng 2: Đặc tả Yêu cầu (Specification - What & Why)   │
│  - Phản biện "Grill Me", Edge Cases, Acceptance Criteria│
│  - Đánh dấu [NEEDS CLARIFICATION]                     │
└───────────────────────────┬────────────────────────────┘
                            │
┌───────────────────────────▼────────────────────────────┐
│  Tầng 3: Kế hoạch Kỹ thuật (Plan - How)                 │
│  - Brainstorming tối thiểu 2-3 phương án & Trade-offs   │
│  - Kiến trúc dữ liệu, Hình học vector, UI XAML, Fallback│
└───────────────────────────┬────────────────────────────┘
                            │
┌───────────────────────────▼────────────────────────────┐
│  Tầng 4: Phân rã Nhiệm vụ (Tasks & Checklist)           │
│  - Chia nhỏ công việc tuần tự, độc lập [P]             │
│  - Tiêu chí nghiệm thu ("Unit test bằng tiếng người")   │
│  - DỪNG LẠI: Chờ người dùng duyệt trước khi viết code! │
└───────────────────────────┬────────────────────────────┘
                            │
┌───────────────────────────▼────────────────────────────┐
│  Tầng 5: Thực thi & Kiểm chứng (Implement & Verify)    │
│  - Viết mã tuần tự theo từng Task đã duyệt             │
│  - Kiểm thử trực tiếp trên Revit Model (Revit MCP)      │
│  - Lưu cấu hình (config.json) & Ghi nhận bài học mới    │
└────────────────────────────────────────────────────────┘
```

---

### Tầng 1 - Hiến pháp & Ràng buộc (Constitution)
- Xác lập các luật thép của hệ thống trước khi chạm vào bất kỳ dòng mã nào.
- Luôn tôn trọng các bài học kinh nghiệm thực chiến đã đúc kết ở Mục IV (Không White Screen, Không trễ Canvas, Chuẩn hóa góc xoay, Giải tích thuần túy).

### Tầng 2 - Đặc tả Yêu cầu (Specification - What & Why)
- **Tập trung vào CÁI GÌ và TẠI SAO**, tuyệt đối không vội bàn về cách làm hay code bằng thư viện nào.
- **Grill Me (Phản biện chủ động):**
  - Đặt tối thiểu 2-4 câu hỏi phản biện để làm rõ bối cảnh sử dụng, điều kiện biên (edge cases), kích thước, dung sai, trường hợp rỗng (null/empty), lỗi dữ liệu đầu vào.
  - Đánh dấu rõ các điểm chưa rõ ràng bằng `[NEEDS CLARIFICATION]` để người dùng xác nhận.
- **Tiêu chí nghiệm thu (Acceptance Criteria - AC):**
  - Định nghĩa rõ điều kiện thế nào là "Hoàn thành đạt chuẩn" (ví dụ: góc xoay $\pm 0.1^\circ$, không đè lên hình học cấu kiện, không có đường dẫn leader line...).

### Tầng 3 - Kế hoạch Kiến trúc & Thuật toán (Plan - How)
- **Brainstorming:** Chủ động đề xuất **tối thiểu 2-3 hướng tiếp cận kỹ thuật** khác nhau:
  - Phương án A (Ưu & Nhược điểm, Độ phức tạp)
  - Phương án B (Ưu & Nhược điểm, Độ phức tạp)
  - Đề xuất phương án tối ưu nhất kèm lập luận khoa học.
- **Mô hình dữ liệu & Cấu trúc file:**
  - Xác định rõ vị trí lưu trữ: Thư mục pushbutton, `bundle.yaml`, `ui.xaml`, `script.py`, `config.json`, `icon.png`.
- **Thiết kế Thuật toán & An toàn API:**
  - Thuật toán giải tích vector thuần túy thay vì phụ thuộc vào BoundingBox tạm thời.
  - Quản lý vòng đời Transaction: `doc.Regenerate()` trước khi commit, `uidoc.RefreshActiveView()` sau commit.
  - Cơ chế dự phòng (Fallback resilience) cho tên tham số và Family Symbols.

### Tầng 4 - Phân rã Nhiệm vụ (Tasks & Checklist)
- Chia nhỏ Plan thành danh sách các task cụ thể, tuần tự và độc lập:
  - `Task 1: Tạo cấu trúc thư mục, bundle.yaml & icon đồ họa`
  - `Task 2: Thiết kế giao diện WPF (ui.xaml) hoàn chỉnh theo chuẩn C# XAML`
  - `Task 3: Triển khai thuật toán trích xuất hình học và tính vector trong script.py`
  - `Task 4: Tích hợp logic Transaction, Viewport Redraw và config.json`
  - `Task 5: Kiểm thử thực tế trên Active View thông qua Revit MCP`
- **Quy tắc chặn nghiêm ngặt:** **CHỈ BẮT ĐẦU VIẾT MÃ KHI NGƯỜI DÙNG ĐÃ ĐỒNG Ý VỚI PLAN & TASK LIST.**

### Tầng 5 - Thực thi & Kiểm chứng (Implement & Verify)
- Triển khai code theo đúng thứ tự các task đã duyệt.
- Sử dụng công cụ ghi đè toàn vẹn file (`write_to_file`) để chống lỗi sai lệch ký tự.
- Kiểm thử trực tiếp trên file Revit thực tế thông qua Revit MCP endpoint `http://127.0.0.1:48884/revit_mcp/execute_code/`.
- Xác nhận các tiêu chí nghiệm thu đã đạt $100\%$.

---

## III. Bộ Công cụ Lệnh Ảo (Virtual Slash Toolset)

Khi thực hiện SDD, có thể kích hoạt các pha làm việc tương ứng với các lệnh sau:

| Lệnh ảo | Mục đích | Hành động của Agent |
| :--- | :--- | :--- |
| `/sdd.constitution` | Khởi tạo/Cập nhật nguyên tắc dự án | Đọc và tuân thủ các luật thép kỹ thuật, kiểm tra môi trường. |
| `/sdd.clarify` hoặc `/grill-me` | Làm rõ yêu cầu | Phỏng vấn phản biện người dùng, tìm edge cases, gắn thẻ `[NEEDS CLARIFICATION]`. |
| `/sdd.plan` | Lập kế hoạch kiến trúc | Brainstorm 2-3 phương án, phân tích trade-offs, mô tả thuật toán và cấu trúc file. |
| `/sdd.tasks` | Phân rã công việc | Bẻ nhỏ thành danh sách task đánh số kèm checklist nghiệm thu, chờ duyệt. |
| `/sdd.implement` | Thực thi mã nguồn | Viết code tuần tự từng task, kiểm tra cú pháp và biên dịch. |
| `/sdd.verify` | Kiểm chứng trên Revit | Chạy test live trên model qua Revit MCP, đo đạc kích thước và kiểm tra canvas. |

---

## IV. Cẩm nang Kinh nghiệm Thực chiến (Revit API, PyRevit & WPF)

1. **Lỗi Face-Based Offset (Offset from Host = -125):**
   - Luôn dùng hàm hình chiếu (`project_pt_on_face`) ép tọa độ chiếu vuông góc chuẩn xác lên bề mặt Face trước khi đặt Family.
2. **Lỗi "White Screen" WPF UI:**
   - Luôn ghi đè nguyên vẹn file (`write_to_file`), đọc file qua `codecs.open(..., 'utf-8')` và nạp bằng `WPFWindow(xaml_str, literal_string=True)`.
3. **Quản lý Vòng lặp Giao diện (Apply & Select Next):**
   - Bọc toàn bộ quy trình `PickObject` và khởi tạo `WPFWindow` trong vòng lặp `while True:`. Dùng cờ `continue_running`, khi bấm "Apply & Select Next", thực hiện Transaction -> gán `continue_running = True` -> gọi `self.Close()`.
4. **Tham số Family (Parameter Naming Resilience):**
   - Luôn thiết kế hàm dò tìm tham số với danh sách fallback dự phòng kèm kiểm tra `Case-insensitive` và `Strip whitespace`.
5. **Thiết kế Thuật toán Rải Cấu kiện:**
   - Tư duy theo mảng (Array) với 2 thông số `Qty` và `Spacing` đối xứng qua trọng tâm, hỗ trợ cả số lẻ và chẵn.
6. **Lỗi PyRevit Output Window đóng băng thành Bảng Trắng Toát:**
   - Không gọi lệnh blocking tương tác trước khi mở UI; nạp UI qua `literal_string=True`; bọc `TaskDialog` native C++ bắt lỗi; tích hợp cơ chế fallback.
7. **Trễ Đồ họa Khung nhìn (Canvas Viewport Redraw Delay):**
   - Luôn gọi `doc.Regenerate()` trước khi `t.Commit()` và gọi `uidoc.RefreshActiveView()` ngay sau `t.Commit()` để ép Revit render lại Canvas tức thì.
8. **Căn lề Family (Family Label Alignment) & Giải tích Thuần túy:**
   - Khuyến khích Family căn lề `Center / Middle` để gốc tọa độ trùng đúng tâm chữ; Dùng công thức giải tích vector thuần túy $\vec{P}_{\text{head}} = P_0 + \text{ratio} \times \vec{v} + \text{offset} \times \text{Facing}$ thay vì phụ thuộc vào BoundingBox tạm thời.
9. **Chuẩn hóa Góc xoay Bản vẽ Kỹ thuật (Normalized Drafting Angle):**
   - Luôn chuẩn hóa góc xoay $\theta$ về dải góc đọc bản vẽ kỹ thuật $(-90^\circ, +90^\circ]$ để tránh kích hoạt cơ chế Keep Readable làm đảo cực gốc tọa độ.
10. **Tương thích Đa máy Trạm pyRevit v7.0.0 (Multi-workstation Self-Healing WPF Window):**
   - Luôn chèn đoạn mã monkey-patch `forms.WPFWindow.apply_contrast_foregrounds` ở đầu mỗi script WPF và bọc `<Window.Resources>` trong `<ResourceDictionary>`.
11. **Gom Cấu Kiện Precast Assembly (Vector Projection & Loại trừ VOID):**
   - Chiếu vector 2D/3D dọc trục tường $\vec{u}$, pháp tuyến $\vec{n}$, và lọc bỏ mọi Family chứa chữ `"void"` (trừ `"tube"` như `Void Tube`).
12. **Lỗi UTF-8 BOM và Dữ liệu thừa Root Level XAML (`Data at the root level is invalid`):**
   - Đọc `ui.xaml` bằng `codecs.open(ui_path, 'r', 'utf-8-sig')`, `.strip()` và cắt bỏ `\ufeff`.
13. **Xử lý Assembly Trùng Lặp Hình Học (Identical Assembly Type Equivalence):**
   - Trước khi tạo Assembly mới, lưu map `existing_types_map`; nếu Revit tự gộp vào `AssemblyType` cũ thì giữ nguyên tên Type cũ và lưu mã định danh riêng vào `ALL_MODEL_MARK`.
14. **Truy cập Thuộc tính Tên của ElementType trong IronPython (`AttributeError: Name`):**
   - Dùng `DB.Element.Name.__get__(elem)` hoặc `ALL_MODEL_TYPE_NAME` / `SYMBOL_NAME_PARAM` trong hàm `get_type_name(elem)` thay vì gọi trực tiếp `elem.Name`.
15. **Dịch chuyển Dimension Line an toàn trong Revit API (Dimension Normal Vector Translation):**
   - Chỉ dịch chuyển `Dimension` theo hình chiếu vuông góc lên pháp tuyến đường dim $\vec{T}_{\perp} = (\vec{T} \cdot \vec{n}_{\text{dim}}) \cdot \vec{n}_{\text{dim}}$.
16. **Lỗi `Dimension.Origin` trên Chuỗi Dim Nhiều Đoạn (`SpotDimension has more than one segments.`):**
   - Không gọi trực tiếp `dim.Origin` cho chuỗi dim nhiều đoạn (`dim.Segments.Size > 0`). Luôn ưu tiên lấy điểm trên đường dim qua `dim.Curve.Origin` hoặc `dim.Segments.get_Item(0).Origin`, và dùng `safe_getattr` có `try...except Exception:` thay cho `getattr()`.
17. **Bảo toàn `DB.Group` (2D Detail Group), Xoay Trục 2D khi `CopyElements` & Chống Kéo Giãn Đoạn Nối `DetailCurve`:**
   - Thu thập trực tiếp `DB.Group` (`el.OwnerViewId == view_src.Id` hoặc `el.ViewSpecific`) vào danh sách copy và bỏ qua mọi phần tử con có `el.GroupId != ElementId.InvalidElementId` để giữ nguyên trạng thái Group.
   - Khi `CopyElements` dán phần tử 2D hoặc `DB.Group` vào mặt cắt ngang (`ViewDirection = (0, 0, -1)`) có `RightDirection` xoay chéo trong mặt phẳng XY, đo góc lệch $\Delta\theta = \theta_s - \theta_d$ qua một đoạn `DetailCurve` độc lập **hoặc phần tử con `DetailCurve` đầu tiên bên trong `el.GetMemberIds()` của `DB.Group`** và gọi `ElementTransformUtils.RotateElements` quanh `ViewDirection`.
   - Tính khung bao 2D `(u0, u1, v0, v1)` của `DB.Group` bằng hợp (union) tọa độ chiếu `(vr, vu)` của các phần tử con `GetMemberIds()`, gom cụm liên thông (connected clusters) và gọi `ElementTransformUtils.MoveElements` đồng thời cho cả cụm để chống tính năng endpoint auto-join kéo giãn đoạn thẳng.
18. **Lọc Tham Chiếu Rác `:CUT_EDGE` & Đa Tham Chiếu Trên Cùng 1 FamilyInstance Trong Chuỗi Dim:**
   - Kiểm tra tọa độ thực của `DimensionSegment` (`seg.Origin`, `seg.Value`) trong phạm vi `span` của tấm Panel mẫu, loại bỏ các tham chiếu tường `:CUT_EDGE` rác trỏ về gốc `(0, 0, 0)` khi hai biên `min_c` / `max_c` đã có `:SURFACE` đại diện.
   - Lưu danh sách có thứ tự các cặp `(sub_role, stable_suffix)` trên từng `ElementId` để tái tạo đầy đủ trường hợp bắt dim cả 2 mép của cùng 1 bản mã (`CP1`) hoặc phụ kiện.
19. **Tổng hợp Bộ View Assembly theo Hệ Trục Địa Phương Của Tấm Tường 3D & Nhận diện Thông minh Mặt AS CAST (3D Wall-Frame View Synthesis):**
   - Không đoán hướng view qua tên chuỗi (`"plan"`, `"section a"`). Xây dựng hệ cơ sở trực chuẩn địa phương 3D của tấm tường $(\vec{W}_x, \vec{W}_y, \vec{W}_z)$ với $\vec{W}_z = (0, 0, 1)$, $\vec{W}_y$ hướng ra ngoài từ **mặt AS CAST thực tế** (xác định bằng cách chấm điểm độ lệch tâm `rel_d` của các phụ kiện bề mặt `bracing`, `prop`, `strongback`, `cast in plate`, `cp1`, `cip`, `recess`, `dowel`, `ferrule` so với tâm tường dọc theo `wall.Orientation`, fallback về $-\text{wall.Orientation}$ nếu không có phụ kiện lệch tâm), và $\vec{W}_x = \vec{W}_z \times \vec{W}_y$. Chiếu bộ trục $(\vec{R}_s, \vec{U}_s, \vec{V}_s)$ của từng view mẫu lên $(\vec{W}_{x,s}, \vec{W}_{y,s}, \vec{W}_{z,s})$ và tái tạo chính xác $(\vec{R}_d, \vec{U}_d, \vec{V}_d)$ theo $(\vec{W}_{x,d}, \vec{W}_{y,d}, \vec{W}_{z,d})$.
   - Tạo `ViewSection` bằng `ElevationBottom` (khi $|\vec{V}_d \cdot \vec{Z}| > 0.85, V_{d,z} < 0$) hoặc `ElevationFront` (khi nhìn ngang), gán đúng `ViewFamilyType` (`SECTION SHOP`), xoay và dịch chuyển phần tử `OST_Viewers` (`v.Id - 1`) để đặt đúng mặt phẳng cắt (`v.Origin`), `FarClipOffset` và `CropBox` (co giãn theo biên cho view toàn phần như `PLAN`/`A`, giữ nguyên bề rộng cửa sổ cho view trích chi tiết cục bộ như `Section B` 1:10).

### 20. Chuẩn Hóa Bắt Dim `DetailCurve` Trong Group, Loại Trừ `:CUT_EDGE` Phản Xạ Đường Dim & Neo 2D Bất Biến Góc Xoay (Rotated Column/Panel Cloning)
- **Hiện tượng:**
  1. Khi `NewDimension` nhận tham chiếu chứa `:CUT_EDGE` (trên `Wall` hoặc `FamilyInstance` như ống `Grout Tube`) trong mặt cắt ngang mới khởi tạo, hoặc khi gọi `MoveElement` dựa trên `new_dim.Curve.Origin` chưa `Regenerate()`, đường dim bị bắn văng ra tọa độ $2 \times \text{Origin}$ (cách cấu kiện hàng chục feet), làm khung `Viewport.GetBoxOutline()` phình to gấp 10 lần và đẩy lệch toàn bộ vị trí Viewport trên Sheet.
  2. Trong bản vẽ cột/tường xoay nghiêng (vd: `GFC205` xoay $48.4^\circ$ clone sang `GFC212` góc $0^\circ$), khung `el.get_BoundingBox(view)` của `DB.FamilyInstance` 2D và `DB.TextNote` tính theo hệ trục World XYZ bị phình lệch, đồng thời việc gom cụm `HPCE_CD REBAR DOT` chung với chữ `TextNote` bên ngoài làm lệch vị trí chấm thép (dim lớp bê tông bảo vệ bị nhảy từ `70` thành `79`/`61` và `38`/`102`).
  3. Các chuỗi dim bước đai trong `REO` bắt trực tiếp vào các đoạn `DB.DetailCurve` nằm bên trong `2D Detail Group` (`LIGS TYPE B`), và đường dim chéo kiểm tra kích thước cột hẹp ($1000 \times 6500\text{ mm}$, có $dv = 0.9883 \ge 0.85$) bị nhận nhầm thành dim đứng `"V"`.
- **Khắc phục:**
  1. Ưu tiên tuyệt đối `:SURFACE` (`PlanarFace`) cho các biên tường (`left_ref`, `right_ref`, `bottom_ref`, `top_ref`), loại bỏ mọi `stable_suffix` chứa `"CUT_EDGE"` trong `resolve_family_instance_ref` để fallback về mặt phẳng chuẩn `CenterLeftRight` / `CenterFrontBack`, không gọi `MoveElement` sau `NewDimension`, và luôn gọi `resync_sheet_viewport_positions` **sau khi** đã clone xong toàn bộ đối tượng 2D/Dim/Tag vào các view.
  2. Tính khung bao 2D `(u0, u1, v0, v1)` bất biến góc xoay cho `DB.FamilyInstance` từ hình học thực `GetInstanceGeometry()` + `Location` và cho `DB.TextNote` từ `el.Coord`; giữ mỗi `DB.FamilyInstance` 2D và `DB.Group` làm một cụm neo độc lập, đồng thời neo theo các mặt bậc/vai cột nội bộ (`v_faces`) khi chiều cao các đoạn thân cột thay đổi.
  3. Thu thập và ánh xạ tham chiếu `DETAIL_CURVE` cho cả đường `DetailCurve` nằm trong `DB.Group` đối với dim `"H"` / `"V"`, đồng thời nâng ngưỡng nhận diện `"H"` / `"V"` lên $du \ge 0.998$ / $dv \ge 0.998$ (kèm fallback `diag_corner_pts` cho 2 tham chiếu `DB.Wall`) để bảo toàn đường dim chéo trên cấu kiện cột mảnh.
