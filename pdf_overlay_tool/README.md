# 📑 Tool So Sánh Bản Vẽ Hàng Loạt (Bluebeam-Style PDF Overlay Tool)

Ứng dụng Desktop độc lập mô phỏng tính năng **Overlay Pages** của Bluebeam Revu, hỗ trợ so sánh bản vẽ hàng loạt giữa 2 đợt phát hành (Revisions) với thuật toán tự động căn chỉnh hình học bằng Computer Vision.

---

## 🌟 Điểm nổi bật
1. **Tự động Căn chỉnh Hình học (Auto-Align SIFT):**
   - Tự động tìm kiếm hàng ngàn điểm tương đồng giữa 2 bản vẽ bằng thuật toán **OpenCV SIFT**.
   - Dùng **RANSAC Affine Transform** để phát hiện độ lệch tọa độ $(\Delta X, \Delta Y)$, độ nghiêng hoặc co dãn in ấn, tự động nắn bản vẽ cũ đè khớp khít tuyệt đối lên bản vẽ mới.
2. **Chuẩn hiệu ứng Màu sắc & Halftone Bluebeam:**
   - Bản vẽ cũ được nhuộm màu **Đỏ (#FF0000)** với chế độ **Halftone 50%** (nền trắng giữ nguyên trắng).
   - Hòa trộn với bản vẽ mới bằng chế độ **Multiply Blend**:
     - *Nét giữ nguyên:* Màu sẫm/đen tự nhiên.
     - *Nét bị xóa:* Nổi bật màu đỏ nhạt (50% halftone).
     - *Nét thêm mới:* Nổi bật màu gốc/đen của bản vẽ mới.
3. **Ghép cặp Tự động Thông minh (Smart Revision Pairing):**
   - Tự động bóc tách các ký hiệu phiên bản: `_RevA`, `-Rev02`, `_R1`, `[Rev B]`, `_v2`, v.v.
   - Bảng xem trước danh sách cặp ghép với tính năng chọn/bỏ chọn linh hoạt trước khi chạy.
4. **Hiệu năng cao & Chống đơ giao diện:**
   - Xử lý đa luồng (`threading`), thanh tiến trình thời gian thực và console log chi tiết.
   - Xuất file PDF chất lượng cao (150 - 300 DPI tùy chọn), giữ nguyên kích thước khung in gốc (A1, A0, A3).

---

## 🚀 Cách sử dụng

### Cách 1: Chạy trực tiếp qua file BAT (Nhanh nhất)
Double click vào file:
```
Chay_Tool_Overlay_PDF.bat
```
ngay tại thư mục gốc của dự án.

### Cách 2: Chạy từ dòng lệnh Python
```bash
cd pdf_overlay_tool
py run_app.py
```

### Cách 3: Đóng gói thành file EXE độc lập
Chạy file:
```
pdf_overlay_tool\build_exe.bat
```
File EXE sau khi build sẽ nằm trong thư mục `pdf_overlay_tool\dist\PDF_Overlay_Tool.exe`, có thể copy sang máy tính khác chạy trực tiếp không cần cài Python.

---

## 🛠️ Cấu trúc dự án
```
pdf_overlay_tool/
│
├── core/
│   ├── matcher.py         # Regex phân tích tên file, ghép cặp bản vẽ Cũ / Mới
│   ├── aligner.py         # Thuật toán SIFT + RANSAC Affine tự khớp bản vẽ
│   └── engine.py          # Render PDF, nhuộm Red Halftone 50%, blend Multiply
│
├── gui/
│   └── app.py             # Desktop GUI bằng CustomTkinter hiện đại
│
├── test_overlay.py        # Kịch bản kiểm thử tự động
├── run_app.py             # Điểm khởi chạy ứng dụng
├── build_exe.bat          # Script tự động build file .exe với PyInstaller
└── requirements.txt       # Danh sách thư viện cần thiết
```
