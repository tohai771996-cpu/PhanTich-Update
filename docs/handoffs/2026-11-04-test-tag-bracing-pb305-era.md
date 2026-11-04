# Bàn Giao Kỹ Thuật: Nâng Cấp & Kiểm Thử Tag Bracing trên Sheet PB305 (Dự Án ERA)

**Ngày thực hiện:** 2026-11-04  
**Tác giả:** Gemini (Lead pyRevit / Revit API)  
**Phạm vi:** `HT Tool.Tab/Precast Model.panel/TagBracing.pushbutton`  
**Model kiểm chứng:** Revit 2024 Port 48884 (`261140_GWH_Era Apartment-CEN_HAI.rvt`)  
**Bản vẽ kiểm chứng:** Sheet `PB305` (`TOWER B - PRECAST MARKING PLAN - LEVEL 5 Copy 1`) $\rightarrow$ View `TOWER B - PRECAST BRACING PLAN`

---

## 1. Yêu Cầu Người Dùng
Kiểm thử và vận hành công cụ `TagBracing.pushbutton` (`Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\TagBracing.pushbutton`) trên Sheet `PB305` của dự án **ERA**.

---

## 2. Các Vấn Đề Phát Hiện & Nâng Cấp Kỹ Thuật

### 2.1. Lỗi bắt nhầm đường 3D thẳng đứng (Vertical Line) thay vì thân cây chống 2D:
- **Hiện tượng:** Trong hàm `get_prop_geom_info`, đoạn mã cũ duyệt geometry và chọn dòng `elif iobj.Length > 1.0: target_line = iobj`. Trong Family `HPCE_FERRULE-PROP W BRACING_V3`, Revit trả về đường dựng 3D thẳng đứng `vec=(0, 0, -9.06)` đầu tiên. Vì vậy, hình chiếu vector trên mặt bằng có chiều dài bằng $0$, dẫn tới:
  - Tọa độ tag không dịch chuyển ra giữa thân cây chống mà bị neo chết tại gốc $p_0$ ở mép tường.
  - Góc xoay `norm_ang` luôn trả về $0.0^\circ$ (nằm ngang) cho mọi cây chống, kể cả cây chống dọc theo phương đứng!
- **Khắc phục:**
  - Lọc chiều dài hình chiếu 2D trong mặt phẳng view: `len_2d = sqrt((d.DotProduct(vr))^2 + (d.DotProduct(vu))^2)`.
  - Chỉ nhận các đường có `len_2d > 1.0 ft` (loại bỏ tuyệt đối các đường thẳng đứng vuông góc với mặt bằng).
  - Chiếu vector chỉ phương $v$ vào mặt phẳng view `(vr, vu)`.
  - Chuẩn hóa góc xoay drafting $(-90^\circ, +90^\circ]$ an toàn với dung sai $\pm 10^{-6}$.

### 2.2. Hỗ trợ tự động nhận diện Mặt bằng khi người dùng đang mở Sheet:
- **Hiện tượng:** Trước đây nếu người dùng đang đứng ở Sheet `PB305` và bấm nút "Tag Bracing", tool sẽ hiện thông báo chặn: `"Công cụ này chỉ hoạt động trên Mặt bằng (Plan View)... Vui lòng kích hoạt một mặt bằng trước khi chạy"`.
- **Khắc phục:** Tự động quét các Viewport trên Sheet:
  - Nếu Sheet chỉ có 1 mặt bằng (như `PB305` chứa `TOWER B - PRECAST BRACING PLAN`), tool tự động nhận diện và xử lý trực tiếp view đó mà không cần người dùng phải chuyển tab.
  - Nếu Sheet có nhiều view, tool ưu tiên view có chữ `BRACING` hoặc mở hộp thoại cho người dùng chọn nhanh.

### 2.3. Phòng chống lỗi `AttributeError: Name` trên `FamilySymbol`:
- Áp dụng Bài học số 14 của `GEMINI.md`, truy xuất tên Type an toàn qua `BuiltInParameter.SYMBOL_NAME_PARAM` hoặc `Element.Name.__get__`.

---

## 3. Kết Quả Kiểm Thử Thực Tế trên Dự Án ERA (Sheet PB305)

- **Tổng số cây chống (Bracing Props) được quét:** 98 cây (`HPCE_FERRULE-PROP W BRACING_V3`, Type: `FOR WALL`).
- **Phân loại hướng:**
  - 57 cây nằm ngang $\rightarrow$ Góc xoay $0.0^\circ$.
  - 39 cây nằm dọc $\rightarrow$ Góc xoay $90.0^\circ$.
  - 2 cây góc nghiêng $\rightarrow$ Xoay song song theo đúng hướng cây chống.
- **Kết quả gắn tag:**
  - Đã gắn mới và căn giữa chính xác: **98/98 cây (Thất bại: 0)**.
  - Loại Tag sử dụng: `TAG PROP_V3 : TAG PROP - MINI` (Id: `29805752`).
  - Vị trí: Đặt chính xác tại trung điểm $50\%$ chiều dài cây chống.
  - Khoảng cách: Cách thân cây chống $200\text{ mm}$ vào phía trong phòng.
- **Bằng chứng hình ảnh:**
  - Toàn bộ bản vẽ Sheet PB305 đã được xuất kiểm chứng tại:
    `C:\Users\HAI\.gemini\antigravity\brain\4cc95fab-3477-4d13-ae6d-cf8220376bfc\pb305_tagged - Sheet - PB305 - TOWER B - PRECAST MARKING PLAN - LEVEL 5 Copy 1.png`.
  - Ảnh phóng to chi tiết các cụm cây chống:
    `C:\Users\HAI\.gemini\antigravity\brain\4cc95fab-3477-4d13-ae6d-cf8220376bfc\pb305_crop_props.png`.

---

## 4. Trạng Thái Git
- Repo `HT-Tool`: Đã commit và push [`commit a22220c`](https://github.com/tohai771996-cpu/HT-Tool/commit/a22220c).
