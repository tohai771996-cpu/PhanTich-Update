# Bàn Giao Kỹ Thuật: Sửa Lỗi Tráo Đổi Ghi Chú & Lệch Vị Trí 2D trong Section A & Section B (Clone Shop Drawing v3.0)

**Ngày thực hiện:** 2026-11-04  
**Tác giả:** Gemini (Lead pyRevit / Revit API)  
**Phạm vi:** `HT Tool.Tab/Precast Model.panel/Clone Shop Drawing 3.0.pushbutton/script.py`  
**Model kiểm chứng:** Revit 2024 Port 48885 (`261125_GWH - Hunter Precast_Tempo_detached.rvt`)  
**Bản vẽ kiểm chứng:** GFC205 (Mẫu) $\rightarrow$ GFC212 (Đích)

---

## 1. Task
Khắc phục triệt để hiện tượng ghi chú (`TextNote`), đường chỉ dẫn (`Leader`), và các chi tiết 2D trong mặt cắt `Section A` và `Section B` bị văng ra khỏi vị trí, đè lên chuỗi dim hoặc tráo đổi vị trí lẫn nhau khi clone sang tấm đích xoay góc (GFC212):
- `NF` (Near Face) bay ra tít góc trái bên ngoài cột.
- `FF` (Far Face) bay lên trên nằm đè vào hàng dim đỉnh.
- `12N28 VERTICAL BARS` bay lên nằm đè vào chuỗi dim ngang `125 220 310 220 125`.
- `N12 TIES` bay xuống đáy cột.
- `4/T70` và `4/V70` bay xuống góc dưới bên phải.
- Leader lines chỉ ngược hướng hoặc lệch mục tiêu.

---

## 2. File Đã Sửa
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\Clone Shop Drawing 3.0.pushbutton\script.py`
  - Đã commit & push lên repo `HT-Tool` ([`commit e8f18d9`](https://github.com/tohai771996-cpu/HT-Tool/commit/e8f18d9)).
- `d:\PhânTích& Update\GEMINI.md`: Đã cập nhật Bài học kinh nghiệm thực chiến số 22.

---

## 3. Quyết Định & Nguyên Nhân Kỹ Thuật

### 3.1. Nguyên nhân gốc rễ (Root Cause)
1. **Tráo đổi danh tính (Identity Swapping) do chấm điểm khoảng cách hình học trên tọa độ chưa xoay:**
   - Khi `ElementTransformUtils.CopyElements` dán các phần tử 2D từ view mẫu vào view đích có góc xoay hệ trục World khác nhau, Revit dán các phần tử ban đầu ở trạng thái lệch góc $90^\circ$ so với hệ trục `(RightDirection, UpDirection)` của view đích.
   - Thuật toán so khớp đối tượng (`matched_src`) trong phiên bản trước được gọi **trước khi** `RotateElements` xoay chỉnh góc `delta_ang`. Khi đó, tọa độ `d_uv` của phần tử đích bị lệch $90^\circ$ so với `s_uv` của phần tử nguồn.
   - Vì tất cả 5 `TextNote` đều có cùng class (`TextNote`) và category (`OST_TextNotes`), tiêu chí phân biệt duy nhất là khoảng cách Euclid `geo_dist = sqrt((s_rel_u - d_rel_u)^2 + (s_rel_v - d_rel_v)^2)`. Việc so sánh khoảng cách giữa tọa độ chưa xoay và tọa độ đã xoay $90^\circ$ đã dẫn tới việc khớp nhầm hoàn toàn:
     - `'NF'` (chỉ số 16) bị ghép nhầm với `'4/T70'` (chỉ số 21).
     - `'FF'` (chỉ số 17) bị ghép nhầm với `'N12 TIES'` (chỉ số 20).
     - `'12N28 VERTICAL BARS'` (chỉ số 19) bị ghép nhầm với `'NF'` (chỉ số 16).
     - `'N12 TIES'` (chỉ số 20) bị ghép nhầm với `'FF'` (chỉ số 17).
     - `'4/T70'` (chỉ số 21) bị ghép nhầm với `'12N28 VERTICAL BARS'` (chỉ số 19).
   - Khi dịch chuyển theo thuật toán 9-zone, tọa độ mục tiêu `(target_u, target_v)` được tính theo phần tử bị ghép nhầm, khiến mỗi TextNote bị đẩy sang đúng vị trí của TextNote khác!

2. **Gom cụm (`clusters`) làm biến dạng neo của `TextNote`:**
   - Hàm `_is_solo_anchor` trước đó chưa bao gồm `DB.TextNote`, khiến TextNote có nguy cơ bị gom chung vào cụm nét vẽ lân cận và bị tính sai trọng tâm.

### 3.2. Giải pháp thực hiện
1. **Bảo toàn ánh xạ 1-to-1 trực tiếp:**
   - Trong Revit API, khi danh sách phần tử nguồn `ids_to_copy` được truyền vào `ElementTransformUtils.CopyElements`, mảng kết quả `pasted_list` luôn bảo toàn thứ tự 1-to-1 (`pasted_list[i]` chính là bản sao của `ids_to_copy[i]`).
   - Khi `len(pasted_list) == len(ids_to_copy)`, áp dụng trực tiếp `matched_src = {i: i}` và `src_to_dst = {i: i}`.
2. **Cơ chế Fallback thông minh:**
   - Nếu xảy ra trường hợp lệch số lượng phần tử (`len != len`), cơ chế fallback ưu tiên so khớp `TextNote` theo chính xác chuỗi văn bản (`d_el.Text.strip() == s_el.Text.strip()`) trước khi xét khoảng cách hình học.
3. **Khai báo `TextNote` là neo độc lập:**
   - Thêm `"is_text": isinstance(el, DB.TextNote)` vào `src_bounds` và cập nhật `_is_solo_anchor` để mọi `TextNote` luôn di chuyển độc lập, bảo toàn góc và đường leader.

---

## 4. Bằng Chứng Thực Nghiệm

Đã chạy kiểm chứng thực tế trên Revit 2024 (Port 48885) với Sheet `GFC212`:
- **Section A:**
  - `NF`: UV = `(-60.557, -48.018)` (nằm chuẩn xác ở mép trên).
  - `FF`: UV = `(-60.557, -49.691)` (nằm chuẩn xác ở mép dưới).
  - `4/T70`: UV = `(-63.570, -47.701)` (nằm trên bên trái, có nét chỉ dẫn vào ống gen).
  - `N12 TIES`: UV = `(-59.253, -47.876)` (nằm trên bên phải, 2 nhánh leader chỉ chuẩn xác vào đai ngoài và đai trong).
  - `12N28 VERTICAL BARS`: UV = `(-59.253, -49.816)` (nằm dưới bên phải, leader chỉ chuẩn xác vào thanh thép góc).
- **Section B:**
  - `NF`: UV = `(-60.557, -48.018)` (mép trên).
  - `FF`: UV = `(-60.557, -49.691)` (mép dưới).
  - `4/V70`: UV = `(-63.570, -47.701)` (trên bên trái, chỉ vào ống gen).
- **Hình ảnh trích xuất trực tiếp từ Revit:**
  - File: `C:\Users\HAI\.gemini\antigravity\brain\4cc95fab-3477-4d13-ae6d-cf8220376bfc\gfc212_fixed_sections - GFC212 - Sheet - GFC212 - PRECAST COLUMN SHOP DRAWING.png`.
  - Kết quả hoàn toàn khớp 100% với bản vẽ mẫu `GFC205`.

---

## 5. Vấn Đề Mở & Khuyến Nghị
- Toàn bộ 4 view chính của Sheet `GFC212` (`PLAN AS CAST`, `REINFORCEMENT PLAN`, `SECTION A`, `SECTION B`), Bảng BOM, Title Block và các ghi chú đã khớp hoàn hảo.
- Bản tool v3.0 đã hoàn thiện và sẵn sàng để kiểm thử trên các cấu kiện Precast khác trong công ty.
