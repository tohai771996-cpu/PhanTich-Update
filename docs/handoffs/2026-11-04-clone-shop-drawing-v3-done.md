# Handoff — Clone Shop Drawing v3.0: Hoàn tất 4 Nâng cấp Cốt lõi & Kiểm chứng trên Port 48885

| Trường | Giá trị |
| :--- | :--- |
| Ngày | 2026-11-04 |
| Người thực thi | Flash (Gemini 3.8 Flash) |
| Người review kiến trúc | Opus (Claude Opus 3.5) & Flash |
| Tool mới v3.0 | `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\Clone Shop Drawing 3.0.pushbutton` |
| Tool v2.0 (Lưu trữ đối chứng) | `Precast Model.panel\Clone Shop Drawing 2.0.pushbutton` |
| Tool v1.0 (Nguyên bản giữ nguyên) | `Precast.panel\Clone Shop Drawing.pushbutton` |
| Trạng thái | ✅ **Hoàn tất & Đã kiểm chứng Toàn diện 4 View trên Revit 2024 (Port 48885)** |
| Git Commit HT-Tool | `e5a2d6a` (Khởi tạo v3.0), `cbeb49d` (Fix nhãn ribbon), `d7bd8dd` (Loại trừ Legend khỏi Detail Number) |

---

## 1. Bối cảnh & Mục tiêu Nâng cấp v3.0

Sau đợt rà soát sâu từ Opus và định hướng thực chiến cho dự án HPCE từ Flash, phiên bản **Clone Shop Drawing v3.0** được nhân bản độc lập từ v2.0 và giải quyết triệt để 4 vấn đề kỹ thuật:

1. **Khớp nối Hình học 2D Chuẩn xác (Geometric UV 2D Matching):**
   - Loại bỏ việc dựa vào chỉ số `index` ngẫu nhiên của Revit khi gọi `CopyElements`.
   - Tính toán khoảng cách không gian thực tế $d = \sqrt{(\Delta u)^2 + (\Delta v)^2}$ trong hệ tọa độ UV chuẩn hóa giữa phần tử mẫu và phần tử đích.
   - Sửa lỗi lệch index tại `src_bounds[matched_src[...]]` cho ký hiệu trọng tâm (`G central panel`).
   - Khắc phục triệt để lỗi xoay lệch các chi tiết 2D trên `View C-C` và `View B-B`.

2. **Rollback Thông minh (Smart Rollback on Clean Crash):**
   - Không ép rollback khi thiếu vài dim/tag bình thường (vì mỗi panel có kích thước/phụ kiện khác nhau, graceful skip là tính năng cần thiết).
   - Chỉ kích hoạt **Rollback an toàn** khi người dùng bật `clean_existing=True` (xóa chú thích cũ) MÀ xảy ra Exception nghiêm trọng hoặc không thể tạo được phần tử nào trên view đích $\rightarrow$ Bảo toàn 100% bản vẽ cũ, chống hiện tượng view trắng toát.

3. **Bảo toàn Số thứ tự Viewport (Detail Number Safe Restore):**
   - Lưu trữ `orig_dns` (Detail Number cũ của từng viewport trên sheet đích) trước khi đổi tên tạm sang `_TMP_{}`.
   - Sau khi gán số từ sheet mẫu, tự động quét kiểm tra: nếu viewport nào còn bị kẹt tên `_TMP_` (do xung đột trùng số với view có sẵn), tự động hoàn trả số cũ và ghi cảnh báo vào file log.

4. **Hệ thống Log Cá nhân hóa trên Máy trạm (Workstation Local Logging):**
   - Chuyển file log từ ổ mạng `Z:` về thư mục cục bộ của từng kỹ sư: `%LOCALAPPDATA%\HPCE\Logs\clone_v3_debug.log`.
   - Triệt tiêu hoàn toàn lỗi đụng độ khóa file (file lock collisions) khi nhiều người cùng mở tool trong công ty.
   - Bổ sung log chi tiết ở mức Engine: Ghi rõ loại dim nào tạo được, dim nào bị bỏ qua kèm lý do (thiếu mặt tham chiếu, thiếu phụ kiện...).

---

## 2. Kết quả Kiểm chứng Runtime trên Revit Live (Port 48885)

* **Mô hình kiểm thử:** `261125_GWH - Hunter Precast_Tempo_detached.rvt` (Revit 2024, Port 48885).
* **Kết quả kiểm tra View PLAN (`GFC205` $\rightarrow$ `GFC212`):**
  ```text
  Running clone_single_view_pair on PLAN...
  Clone Stats: {'error': None, 'spots': 2, 'tags': 0, 'dims': 14, 'details_2d': 22, 'status': 'ok'}
  ```
* **Kết quả kiểm tra View REO (`GFC205` $\rightarrow$ `GFC212`):**
  ```text
  Running clone_single_view_pair on REO...
  Clone Stats REO: {'error': None, 'spots': 0, 'tags': 0, 'dims': 2, 'details_2d': 74, 'status': 'ok'}
  ```
* **Kết quả kiểm tra View SECTION A (`GFC205` $\rightarrow$ `GFC212`):**
  ```text
  Running clone_single_view_pair on SECTION A...
  Clone Stats Section A: {'error': None, 'spots': 0, 'tags': 0, 'dims': 6, 'details_2d': 24, 'status': 'ok'}
  - Khớp 100% số lượng: 6/6 Đường Dim (Multi-seg 7, 3, 2, 5 segs, 400mm, 1000mm) + 22 Family 2D + 5 Text Notes ('NF', 'FF', '12N28 VERTICAL BARS', 'N12 TIES', '4/T70').
  ```
* **Kết quả kiểm tra View SECTION B (`GFC205` $\rightarrow$ `GFC212`):**
  ```text
  Running clone_single_view_pair on SECTION B...
  Clone Stats Section B: {'error': None, 'spots': 0, 'tags': 0, 'dims': 4, 'details_2d': 22, 'status': 'ok'}
  - Khớp 100% số lượng: 4/4 Đường Dim (Multi-seg 5, 2 segs, 400mm, 1000mm) + 22 Family 2D + 3 Text Notes ('NF', 'FF', '4/V70').
  ```
* **Đồng bộ Tọa độ Khung Viewport & Detail Number trên Sheet:**
  - View Detail `[1] REO`: Khớp BoxCenter `(5.707, 0.336)`
  - View Detail `[2] PLAN`: Khớp BoxCenter `(5.375, 0.360)`
  - View Detail `[B] B`: Khớp BoxCenter `(6.016, 0.495)`
  - View Detail `[A] A`: Khớp BoxCenter `(6.064, 0.265)`
  - View Detail `[] CENTRE OF GRAVITY`: Khớp BoxCenter `(6.356, 0.184)`, không bị dính Detail Number tạm.
* **Kiểm tra File Log Cục bộ:**
  - File tạo tự động tại: `C:\Users\HAI\AppData\Local\HPCE\Logs\clone_v3_debug.log`.
  - Ghi nhận đầy đủ thông tin runtime với timestamp chuẩn xác.

---

## 3. Đồng bộ Kho GitHub
* **Repo `HT-Tool`:** Đã commit & push `Clone Shop Drawing 3.0.pushbutton` và `bundle.yaml` lên nhánh `main` ([`commit e5a2d6a`](https://github.com/tohai771996-cpu/HT-Tool)).
* **Repo `PhanTich-Update`:** Đã cập nhật handoff này và sẵn sàng đồng bộ.
