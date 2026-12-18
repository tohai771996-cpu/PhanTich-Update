# Handoff: Xây dựng Tool `Copy Assembly Components` (3D Precast Cloner)

- **Ngày:** 2026-11-10
- **Người thực hiện:** Gemini / Antigravity
- **Mô hình kiểm thử:** Revit 2024 — Port `48886` (`261125_GWH - Hunter Precast_Solace_detached`)

---

## 1. Task
Xây dựng mới công cụ pyRevit **Copy Assembly Components** trong panel `Precast Model` để sao chép thông minh các cấu kiện phụ kiện 3D (`Cast-in Plate CP1`, `Lifter 10T`, `M20 Ferrule`, `Void Tube`, `Grout Tube - Dowel`, `Bracing Prop`, v.v.) từ một Precast Assembly nguồn sang một hoặc nhiều Precast Assembly đích có hướng xoay hoặc kích thước khác nhau, tự động thêm vào Assembly đích (`AddMemberIds`) và sao chép toàn bộ tham số Instance.

## 2. File đã tạo / sửa
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\Copy Assembly Components.pushbutton\script.py` *(Tạo mới)*
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\Copy Assembly Components.pushbutton\ui.xaml` *(Tạo mới)*
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\Copy Assembly Components.pushbutton\bundle.yaml` *(Tạo mới)*
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\Copy Assembly Components.pushbutton\icon.png` *(Tạo mới)*
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\bundle.yaml` *(Đăng ký button `Copy Assembly Components`)*
- `d:\PhânTích& Update\GEMINI.md` *(Bổ sung Bài học số 23 vào Mục II)*

## 3. Quyết định kỹ thuật & Lý do
1. **Trích xuất Pháp tuyến Mặt làm việc 3D Vạn năng (`el.GetTransform().BasisZ`):**
   - Khảo sát thực tế trên dự án Solace cho thấy cả 6 họ Family phụ kiện đều là `WorkPlaneBased`, nhưng một số cấu kiện bị mất liên kết Host (`Host = <not associated>`, `HostFace = None`) hoặc từng bị Mirror (`FacingFlipped = True` dù `CanFlipFacing = False`).
   - Sử dụng `n_s = el.GetTransform().BasisZ.Normalize()` giúp lấy chính xác vector pháp tuyến mặt làm việc trong mọi trường hợp, sau đó biến đổi sang hệ trục 3D tấm đích `n_d_target`, dò tìm `PlanarFace` tương ứng trên tấm tường đích, chiếu vuông góc `pt_proj = pt_d - n_f * face_dist` (Bài học 1) và đặt bằng `doc.Create.NewFamilyInstance(best_face.Reference, pt_proj, hand_d, sym)`. Cách này còn giúp tự động khôi phục liên kết `Host: Wall` cho các cấu kiện từng bị `<not associated>`.
2. **3 Chế độ Ánh xạ Tọa độ 3D (`Smart 9-Zone`, `Center-Relative`, `Bottom-Left Origin`):**
   - Mặc định dùng `Smart 9-Zone`: giữ nguyên khoảng cách đến mép biên gần nhất cho các phụ kiện nằm trong vùng $25\%$ biên (Lifter cạnh, Ferrule biên, Grout Tube chân tường) và giữ khoảng cách từ tâm cho vùng $50\%$ giữa.
3. **Bảo vệ Tên `AssemblyType` & `Mark` sau `AddMemberIds` (Bài học 13 & 14):**
   - Sau khi `Transaction.Commit()` hoàn tất việc gộp cấu kiện mới vào Assembly đích, thực hiện kiểm tra hậu kỳ để khôi phục tên `AssemblyType` nếu Revit tự sinh tên mới hoặc gán vào `ALL_MODEL_MARK` nếu hai Assembly trùng khít hình học.

## 4. Bằng chứng kiểm thử (Port 48886 - Job Solace)
- **Khởi tạo WPF UI:** Tải thành công `107` Precast Assemblies trong mô hình Solace, hiển thị chính xác `7` nhóm Family/Type của `GFP003` (`58` cấu kiện).
- **Test độ chính xác hình học 3D (`test_bb_local_match.py`):**
  - Khoảng cách sai số điểm đặt `PtErr = 0.0000 ft` và sai số tâm hộp bao 3D `BBErr = 0.0000 ft` trên toàn bộ các nhóm cấu kiện (`Bracing Prop`, `Cast-in Plate CP1`, `Void Tube`, `Lifter 10T`, `M20 Ferrule`, `Grout Tube`) khi copy từ `GFP003` (`Orient = (-1, 0)`) sang `GFP013` xoay góc $90^\circ$ (`Orient = (0, 1)`).
- **Test Batch Copy & Chống trùng lặp (`verify_tool_port_48886.py`):**
  - **Pass 1 (`GFP003` $\rightarrow$ `GFP006` & `GFP013`):** Tạo mới `50` cấu kiện trên `GFP006` (bỏ qua `8` cấu kiện trùng), tạo mới `54` cấu kiện trên `GFP013` (bỏ qua `4` cấu kiện trùng), tự động gộp vào Assembly đích (`GFP006: 46 -> 96`, `GFP013: 32 -> 86`).
  - **Pass 2 (Kiểm tra tính lũy đẳng / chống trùng `< 25mm`):** Chạy lại lần 2 trên cùng bộ đích: `created_total = 0`, `skipped_total = 116` (`100%` cấu kiện trùng được nhận diện và bỏ qua).
- **Test Tường Cong (`DB.Arc` / `CylindricalFace`) trên `L1P001`, `L1P002` và `L2P002`:**
  - Nâng cấp hệ trục tọa độ lên **Universal Curvilinear Coordinate Frame $(u, v, w)$** hỗ trợ tự động cả Tường Thẳng (`Line`) và Tường Cong (`Arc` với chiều dài cung $u = R_0\alpha$, độ dày hướng tâm $v = \pm(r - R_0)$, và hệ cơ sở động $(\vec{e}_u(\alpha), \vec{e}_v(\alpha), \vec{e}_w)$).
  - Kết hợp cơ chế đặt 3 tầng: `CylindricalFace` (kèm xoay bù quanh pháp tuyến mặt trụ) $\rightarrow$ `PlanarFace` $\rightarrow$ `EphemeralReferencePlane` (tạo mặt phẳng tham chiếu tạm thời tại đúng $(P_d, \vec{n}_d)$ rồi xóa ngay cho các phụ kiện nằm trong hốc âm `TB1` hoặc cạnh vát).
  - **Kết quả test `L1P001` (Thẳng, `738mm`) $\rightarrow$ `L2P002` (Cong, `R=1850mm, L=2906mm`):** Tạo mới `19/19` cấu kiện uốn theo mặt cong (`MaxPtErr = 0.0000 ft`, `MinHandDot = 1.0000`, `MinTrZDot = 1.0000`).
  - **Kết quả test & áp dụng thực tế `L1P002` (Cong, `R=1850mm, H=4300mm`, `29` comps) $\rightarrow$ `L2P002` (Cong, `R=1850mm, H=3180mm`):** Tạo mới `29/29` cấu kiện (`MaxPtErr = 0.0070 ft`, `MinHandDot = 0.9873`, `MinTrZDot = 0.9936`) và gộp vào Assembly `L2P002` thành công.

## 5. Vấn đề mở
- Không có.

## 6. Việc tiếp theo
- Người dùng có thể bấm **Reload** trên thanh công cụ pyRevit trong Revit để thấy nút **Copy Assembly Components** mới trong tab `HT Tool` $\rightarrow$ panel `Precast Model` và sử dụng trực tiếp trên dự án Solace.
