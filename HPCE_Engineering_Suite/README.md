# 🏛️ HPCE Engineering Suite

**HPCE Engineering Suite** là bộ ứng dụng Desktop toàn diện, kiến trúc mở (Plugin-based Architecture) phục vụ công tác thiết kế, biên tập bản vẽ CAD/BIM và rà soát ý kiến kỹ thuật cho các kỹ sư Hunter Precast / HPCE.

---

## 🌟 4 Module Tích Hợp Sẵn Trong Phiên Bản Hiện Tại

### 1. 📑 So Sánh Bản Vẽ (PDF Overlay Comparison - Bluebeam Style)
- Tự động ghép cặp bản vẽ Cũ / Mới theo ký hiệu Revision (`_RevA` vs `_RevB`, `[R1]` vs `[R2]`).
- Tự động nắn chỉnh hình học bằng **Computer Vision SIFT + RANSAC Affine Transform**.
- Nhuộm màu bản cũ **Đỏ (#FF0000) với Halftone 50%**, hòa trộn **Multiply Blend**.
- Tùy chọn xuất: **File lẻ**, **Gộp 1 file duy nhất (Combined)** có sẵn Bookmarks, hoặc **Cả hai**.

### 2. 🖨️ In CAD ra PDF Hàng Loạt (AutoCAD Batch Plotter)
- Tự động hóa qua **AutoCAD Core Console (`accoreconsole.exe`)** chạy song song đa luồng.
- Hỗ trợ chọn bảng nét in `.ctb` chuẩn dự án, máy in `.pc3`, tự nhận diện khổ giấy A1/A3.
- Tự động gộp toàn bộ các Layout thành 1 file PDF duy nhất có kèm mục lục Bookmarks.

### 3. 📋 Tổng Hợp & Đối Chiếu Ý Kiến (Review Markups Consolidator)
- Trích xuất tự động ý kiến từ PDF Bluebeam, Excel BAF/RFI, Word docx, email MSG.
- Gom nhóm các ý kiến trùng lặp giữa các bên tư vấn (BG&E, Hunter Precast, Main Contractor, HPCE).
- Phân loại theo cấu kiện (Panels, Columns, Dowel Plan) và xuất bảng ma trận **Excel Action Checklist** chuyên nghiệp.

### 4. 🏷️ Đổi Tên Bản Vẽ Hàng Loạt (Batch Drawing Renamer)
- Thêm **Tiền tố (Prefix)** ở đầu tên và **Hậu tố (Suffix)** ở cuối tên.
- **Tìm & Thay thế (Search & Replace)** chuỗi ký tự trong tên bản vẽ.
- **Tự động đọc Title Block PDF**: Tự bóc tách số hiệu bản vẽ (Drawing Number) và tiêu đề bản vẽ để đổi tên tự động theo chuẩn.
- **Xem trước trực tiếp (Real-time Preview)** trước khi bấm đổi tên, có tính năng **Hoàn tác (Undo)** an toàn.

---

## 🧩 Hướng Dẫn Thêm Tính Năng Mới Trong Tương Lai (Cực Kỳ Đơn Giản)

Ứng dụng được thiết kế theo cơ chế **Plugin Tự Động Nhận Diện (Auto-Discovery)**. Khi bạn muốn thêm bất kỳ tính năng mới nào trong tương lai:

1. Tạo một thư mục mới trong `modules/`, ví dụ: `modules/mod_revit_tools/`
2. Tạo file `modules/mod_revit_tools/module.py` với cấu trúc kế thừa từ `BaseModule`:
   ```python
   from core.base_module import BaseModule
   import customtkinter as ctk

   class MyNewToolModule(BaseModule):
       module_id = "my_new_tool"
       title = "Công Cụ Mới"
       icon = "⚡"
       description = "Mô tả tính năng mới..."
       order = 50

       def create_view(self, parent):
           frame = ctk.CTkFrame(parent)
           # Tạo giao diện của bạn tại đây...
           return frame
   ```
3. Khởi động lại App: **Tính năng mới sẽ tự động xuất hiện trên thanh Sidebar bên trái!** (Không cần phải sửa bất kỳ dòng code nào trong khung giao diện chính).

---

## 🚀 Khởi Chạy Ứng Dụng

- **Cách 1 (Nhanh nhất):** Mở biểu tượng **`HPCE Engineering Suite`** ngoài màn hình **Desktop**.
- **Cách 2:** Double-click file `Chay_HPCE_Suite.bat` tại thư mục gốc.
- **Cách 3:** Chạy file `.exe` độc lập tại `HPCE_Engineering_Suite\dist\HPCE_Engineering_Suite.exe`.
