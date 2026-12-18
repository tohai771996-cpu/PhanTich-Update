---
name: revit-clone-precast-shop-drawing
description: >-
  Tự động hóa nhân bản trọn gói bản vẽ chế tạo cấu kiện đúc sẵn (Precast Panel Shop Drawing) trong Revit từ một Sheet/View mẫu sang các Assembly mới chưa có View/Sheet hoặc các Sheet/View đích có sẵn. Hỗ trợ tổng hợp View theo hệ trục 3D của tấm tường nghiêng, đồng bộ CropBox/CutPlane, Legends, Schedules, TitleBlock flags, và tái tạo toàn bộ Dimensions (ngang, đứng, chéo, góc vát, đa tham chiếu bản mã, gộp nhịp Ferrule, định vị trọng tâm G), Spot Elevations, Independent Tags và cụm chi tiết 2D.
---

# Kỹ năng Nhân bản Bản vẽ Shop Drawing Precast A-Z (`Clone Shop Drawing`)

## 1. Vị trí Mã nguồn
- **Tool v3.0 (Phiên bản mới nhất - Nâng cấp Geometric 2D Match, Smart Rollback, Safe Detail Number & Local Log):** `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\Clone Shop Drawing 3.0.pushbutton\`
  - Logic chính: `script.py`
  - Giao diện WPF: `ui.xaml`
  - File log chẩn đoán cục bộ: `%LOCALAPPDATA%\HPCE\Logs\clone_v3_debug.log`
- **Tool v2.0 (Bản sao lưu có toggle Detail Number):** `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast.panel\Precast Tools.pulldown\Clone Shop Drawing 2.0.pushbutton\`
- **Tool v1.0 (Bản gốc giữ nguyên làm baseline):** `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast.panel\Precast Tools.pulldown\Clone Shop Drawing.pushbutton\`

---

## 2. Kiến trúc 6 Engine Cốt lõi trong `script.py`

### Engine 1: Trích xuất & Tái tạo Chuỗi Kích thước (`extract_dimensions_blueprint` & `recreate_dimensions_from_blueprint`)
1. **Phân loại Phương & Kiểu Dim (`axis_mode`):**
   - `ANGULAR`: Khi `dim.Curve` là `DB.Arc` (dim góc vát mép tường trên mặt cắt ngang `Section A`). Tái tạo bằng `DB.AngularDimension.Create(doc, view_dst, arc, refs, dim_style)`.
   - `DIAGONAL`: Khi $|\vec{d} \cdot \vec{R}| < 0.998$ và $|\vec{d} \cdot \vec{U}| < 0.998$ (bao gồm cả đường chéo cấu kiện cột mảnh $1000 \times 6500\text{ mm}$ có $dv = 0.9883$). Ưu tiên bắt trực tiếp 100% vào 2 đỉnh góc 3D của bức tường (`edge.GetEndPointReference(0)` / `edge.GetEndPointReference(1)` $\rightarrow$ hậu tố `:LINEAR/0` hoặc `:LINEAR/1`) thông qua hàm `_resolve_wall_corner_endpoint_ref`, kết hợp chiếu phẳng tuyệt đối đường `d_line` về mặt phẳng `view_dst.Origin` ($\vec{P}_{\text{plane}} = u\vec{R} + v\vec{U} + d_0\vec{V}_d$) để triệt tiêu lỗi `The direction of dimension is invalid`. Chỉ fallback sang 2 đoạn `DetailCurve` ẩn (`Invisible Lines`, `0.004 ft`) khi góc tấm tường bị khoét lỗ/vát cong không có đỉnh 3D. Đồng thời tự động loại bỏ các nét `DetailCurve` mồi ở góc từ bản vẽ mẫu trong `clone_2d_elements_with_9zone_anchor`.
   - `HORIZONTAL` (đo theo trục $U = \vec{R}$) và `VERTICAL` (đo theo trục $V = \vec{U}$), hỗ trợ bắt tham chiếu vào cả `DB.Wall`, `DB.FamilyInstance` (3D & 2D như `HPCE_CD REBAR DOT`) và `DB.DetailCurve` (kể cả các đoạn `DetailCurve` nằm bên trong `2D Detail Group` như `LIGS TYPE B` trên bản vẽ `REO`).
2. **Lọc Tham Chiếu Rác `:CUT_EDGE` & Bảo toàn Đa Tham Chiếu Trên 1 Phụ Kiện:**
   - Ưu tiên tuyệt đối `PlanarFace` (`:SURFACE`) cho 4 biên ngoài của tường (`left_ref`, `right_ref`, `bottom_ref`, `top_ref`) và loại bỏ mọi `stable_suffix` chứa `"CUT_EDGE"` trong `resolve_family_instance_ref` (để fallback về mặt phẳng chuẩn `CenterLeftRight` / `CenterFrontBack`), tránh lỗi Revit `NewDimension` phản xạ đường dim ra tọa độ $2 \times \text{Origin}$ làm phình khung `Viewport` trên Sheet.
   - Kiểm tra tọa độ thực của các `DimensionSegment` (`seg.Origin`, `seg.Value`) trong phạm vi `span` của tấm Panel mẫu. Loại bỏ các tham chiếu tường `:CUT_EDGE` ẩn trỏ về gốc `(0, 0, 0)` khi hai biên `min_c` / `max_c` đã có mặt phẳng `:SURFACE` đại diện.
   - Lưu danh sách có thứ tự các cặp `(sub_role, stable_suffix)` trên từng `ElementId` để bắt chuẩn cả 2 mép của cùng 1 bản mã (`CP1` -> chuỗi `605, 200, 50, 200, 1100, 200, 50, 200, 275`).
   - Chỉ đưa các mặt phẳng `PlanarFace` trực giao tuyệt đối (`abs(abs(n.DotProduct(axis)) - 1.0) < 1e-4`) vào `u_faces` / `v_faces` (loại trừ các mặt vát nghiêng `dot ~ 0.96` của rãnh âm để tránh lỗi `One or more dimension references are or have become invalid` khi `doc.Regenerate()`), và dùng ngưỡng biên `0.015 ft` (`4.5 mm`) để bảo toàn các chuỗi dim bậc rãnh `15–35 mm`.
   - Khi `band_fams` của phụ kiện trên hướng `"H"` / `"V"` rỗng (vd: tấm mẫu có Lifter cạnh bên `u_norm = 0.0` nhưng tấm đích chỉ có Lifter cạnh đỉnh `v_norm = 1.0`), không fallback sang dải vuông góc và tự động bỏ qua chuỗi dim phụ kiện nếu dải đó không tồn tại trên tấm đích.
   - Luôn kiểm tra `doc.Regenerate()` + `new_dim.IsValidObject` trong từng `SubTransaction` của từng chuỗi dim và gắn `SilentFailuresPreprocessor(DB.IFailuresPreprocessor)` vào `Transaction` chính để không bao giờ bật hộp thoại lỗi chặn hay rollback toàn bộ Sheet/View.
3. **Bắt Dim Ferrule Chọn lọc & Gộp Nhịp Đều (`10@400= 4000`):**
   - Đối chiếu tọa độ tương đối $\text{rel} \in [0, 1]$ để chỉ lấy đúng các phần tử trong nhóm Family được bắt dim trên bản vẽ mẫu.
   - Khi bản vẽ mẫu có đoạn dim gộp nhịp dạng `N@S= L` (regex `^\d+\s*@\s*\d+`), tự động lọc bỏ các tham chiếu trung gian có bước nhịp `S` ở giữa và gán lại `ValueOverride` = `{count}@{spacing}= {total}` cùng `Above` / `Below` / `Prefix` / `Suffix`.
4. **Định vị Ký hiệu Trọng tâm 2D (`G central panel`):**
   - Nhận diện các tham chiếu bám vào Family 2D `G central panel` (`ROLE_2D_DETAIL`), ánh xạ sang phần tử `G central panel` vừa được đặt tại tọa độ trọng tâm 3D thực (`ComputeCentroid`) của tấm đích (quan trọng: phải chạy `clone_2d_elements_with_9zone_anchor` **trước** `recreate_dimensions_from_blueprint`).

### Engine 2: Spot Elevations (`extract_spot_elevations_blueprint` & `recreate_spot_elevations`)
- Tái tạo cao độ đỉnh/đáy (`TOP`, `BOP`) tại đúng biên `top_ref` / `bottom_ref` của tấm đích với vị trí `bend_pt` và `end_pt` neo theo biên tương ứng.

### Engine 3: Independent Tags (`extract_tags_blueprint` & `recreate_tags_from_blueprint`)
- Ghép cặp phần tử đích theo `(Category, FamilyName, TypeName)` và khoảng cách chuẩn hóa $(\Delta\hat{u}, \Delta\hat{v})$, khôi phục `TagHeadPosition`, `LeaderEndCondition` và `LeaderElbow`.

### Engine 4: Sao chép Cụm Chi tiết 2D, Bảo toàn `DB.Group` & Khử Góc Xoay Mặt cắt (`clone_2d_elements_with_9zone_anchor`)
1. **Bảo toàn Nguyên vẹn `2D Detail Group` (`DB.Group`):**
   - Thu thập trực tiếp các đối tượng `DB.Group` thuộc view (`el.OwnerViewId == view_src.Id` hoặc `el.ViewSpecific`) vào danh sách copy, đồng thời bỏ qua mọi phần tử con có `el.GroupId != ElementId.InvalidElementId` để các nhóm 2D (như `**SECTION CP1_200`, `SECTION A-200`, `U-BAR PINK`) được giữ nguyên trạng thái Group trên view đích thay vì bị bung rời rạc.
2. **Khử Góc Xoay Lệch Trên Mặt Cắt Ngang (cho cả `DetailCurve` rời và `DB.Group`):**
   - Khi `ElementTransformUtils.CopyElements` dán phần tử 2D hoặc `DB.Group` vào mặt cắt ngang (`ViewDirection = (0, 0, -1)`) có `RightDirection` xoay chéo trong mặt phẳng XY, Revit dán theo trục World `(-1, 0, 0)` thay vì `view_dst.RightDirection`.
   - Đo góc lệch $\Delta\theta = \theta_s - \theta_d$ từ một đoạn `DetailCurve` độc lập **hoặc phần tử con `DetailCurve` đầu tiên bên trong `el.GetMemberIds()` của `DB.Group`** trong hệ `(RightDirection, UpDirection)` và gọi `ElementTransformUtils.RotateElements(doc, pasted_ids, Line.CreateUnbound(view_dst.Origin, view_dst.ViewDirection), delta_ang)`.
3. **Khung Bao 2D Bất Biến Góc Xoay & Chống Kéo Giãn Đoạn Thẳng Nối Đầu Mút:**
   - Tính khung bao 2D `(u0, u1, v0, v1)` của `DB.Group` bằng hợp (union) tọa độ chiếu `(vr, vu)` của các phần tử con `GetMemberIds()`, dùng `GeometryCurve.Tessellate()` cho `DetailCurve`, dùng `GetInstanceGeometry()` + `Location` cho `DB.FamilyInstance` 2D, và dùng `el.Coord` cho `DB.TextNote` để triệt tiêu hoàn toàn sai số phình khung AABB World khi clone từ cột/tấm xoay nghiêng (vd: $48.4^\circ$) sang cột/tấm thẳng ($0^\circ$).
   - Giữ mỗi `DB.FamilyInstance` 2D (như chấm thép `HPCE_CD REBAR DOT`, đai `N12 LIGS 2`) và mỗi `DB.Group` làm một đơn vị neo độc lập (không gộp chung với `TextNote` bên ngoài), đồng thời neo theo các mặt bậc/vai cột nội bộ (`v_faces`) khi chiều cao các đoạn thân cột thay đổi.
   - Gom các đoạn `DetailCurve` và `TextNote` chạm nhau (`touch_tol = 0.15 ft`) thành từng cụm liên thông (connected clusters) và gọi `ElementTransformUtils.MoveElements(doc, cluster_ids, move_vec)` đồng thời cho cả cụm theo quy tắc neo 9 vùng (9-Zone Bounding Box Anchor).
   - Riêng Family ký hiệu trọng tâm `G central panel` được tách riêng và đặt chính xác vào trọng tâm khối lượng 3D (`get_element_cg`) của tấm tường đích.

### Engine 5 & 6: Tổng hợp Bộ View & Sheet theo Hệ Trục Địa Phương 3D của Tấm Tường (`create_or_sync_assembly_sheet_from_template` & `pair_and_sync_sheet_views`)
1. **Hệ cơ sở trực chuẩn 3D của Tấm Tường $(\vec{W}_x, \vec{W}_y, \vec{W}_z)$ & Nhận diện Thông minh Mặt AS CAST:**
   - Chọn `DB.Wall` chính có chiều dài lớn nhất trong Assembly.
   - Chấm điểm độ lệch tâm `rel_d` của các phụ kiện gắn trên tấm (`bracing`, `prop`, `strongback`, `cast in plate`, `cp1`, `cip`, `recess` trọng số 5.0; `dowel`, `ferrule` trọng số 1.0) dọc theo $\vec{n}_0 = \text{wall.Orientation}.\text{Normalize()}$ để xác định chính xác vector pháp tuyến mặt đúc ngửa $\vec{W}_y$ (miễn nhiễm hoàn toàn với việc người vẽ model quên lật `wall.Orientation`). Nếu không có phụ kiện lệch tâm, fallback về $\vec{W}_y = -\vec{n}_0$.
   - $\vec{W}_z = (0, 0, 1)$
   - $\vec{W}_x = (\vec{W}_z \times \vec{W}_y).\text{Normalize()}$
2. **Tổng hợp View (`synthesize_assembly_detail_view`):**
   - Chiếu $(\vec{R}_s, \vec{U}_s, \vec{V}_s)$ của view mẫu lên $(\vec{W}_{x,s}, \vec{W}_{y,s}, \vec{W}_{z,s})$ và tái tạo $(\vec{R}_d, \vec{U}_d, \vec{V}_d)$ trong $(\vec{W}_{x,d}, \vec{W}_{y,d}, \vec{W}_{z,d})$.
   - Tạo `ViewSection` bằng `ElevationBottom` (khi $|\vec{V}_d \cdot \vec{Z}| > 0.85, V_{d,z} < 0$, như `A - ...`, `B - ...`) hoặc `ElevationFront` (khi nhìn ngang, như `PLAN - ...`, `REO - ...`), đổi `ViewFamilyType` sang `SECTION SHOP`, xoay và dịch chuyển phần tử `OST_Viewers` (`v.Id - 1`) để đặt đúng mặt phẳng cắt `v.Origin`, `FarClipOffset` và `CropBox`.
   - Với view toàn phần (`W_crop >= 70% span`): co giãn `CropBox` giữ nguyên lề quanh tấm. Với view trích chi tiết cục bộ (`W_crop < 70% span`, như `Section B` 1:10): giữ nguyên bề rộng cửa sổ crop và neo vào mép tương ứng.
3. **Đồng bộ Trọn gói & Tái Căn Chỉnh Viewport Sau Khi Clone 2D (`resync_sheet_viewport_positions`):**
   - Đặt tên View (`PLAN - <ASM>`, `REO - <ASM>`, `A - <ASM>`, `B - <ASM>`), `Detail Number`, `Title on Sheet`, đặt các **Legends**, tạo **Schedules** (`Part List`, `Wall Schedule`) kèm `ViewTemplateId` + bề rộng từng cột (`SetColumnWidth`), và sao chép các cờ tích chọn trên **TitleBlock** (`FOR APPROVAL`, `15 MPa`, `ALL FACE VISIBLE`, v.v.).
   - Sau khi `clone_single_view_pair` thêm xong toàn bộ Dimensions, Tags, Spot Elevations và 2D Details vào các View đích, luôn gọi lại `resync_sheet_viewport_positions` để cập nhật `vp_dst.SetBoxCenter(vp_src.GetBoxCenter())` và `vp_dst.LabelOffset = vp_src.LabelOffset`, đảm bảo việc thêm đối tượng 2D không bao giờ làm dịch chuyển vị trí Viewport trên Sheet.
