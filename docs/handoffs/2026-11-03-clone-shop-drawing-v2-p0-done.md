# Handoff — Clone Shop Drawing v2.0: Hoàn tất 5 Lỗi P0 & Kiểm chứng

| Trường | Giá trị |
| :--- | :--- |
| Ngày | 2026-11-03 |
| Người thực thi | Gemini / Antigravity |
| Người review ban đầu | OpenCode (`docs/handoffs/2026-11-03-clone-shop-drawing-p0.md`) |
| Tool gốc v1.0 (Giữ nguyên 100%) | `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast.panel\Clone Shop Drawing.pushbutton` |
| Tool mới v2.0 (Triển khai & Vá P0) | `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Precast Model.panel\Clone Shop Drawing 2.0.pushbutton` |
| Trạng thái | ✅ **Hoàn tất & Đã kiểm chứng (Pass AC-1 .. AC-7 + Open Log + Clone Detail Number)** |
| Git Commit HT-Tool | `13406d8` (Tạo v2.0), `e1c7826` (Vá P0), `e5c58b1` (Open Log), `ca4d2cf` (Clone Detail Number toggle) |

---

## 0. Quy tắc Bất biến
Theo chỉ đạo của người dùng: **Từ nay toàn bộ mọi nâng cấp và chỉnh sửa sẽ tập trung 100% trên bản v2.0** (`Precast Model.panel\Clone Shop Drawing 2.0.pushbutton`), giữ nguyên v1.0 làm baseline đối chứng.

---

## 1. Task & Quyết định Kiến trúc

Theo yêu cầu của người dùng:
1. **Bảo toàn 100% Tool cũ (v1.0)** tại `Precast.panel\Clone Shop Drawing.pushbutton`, không thay đổi bất kỳ ký tự nào.
2. **Nhân bản tạo Tool mới (v2.0)** tại `Precast Model.panel\Clone Shop Drawing 2.0.pushbutton`.
3. Khắc phục trọn gói **5 lỗi P0** theo đề xuất của OpenCode trong `docs/handoffs/2026-11-03-clone-shop-drawing-p0.md`.

---

## 2. Chi tiết 5 Lỗi P0 đã xử lý trên v2.0

### P0-1: Clean An toàn, Xác nhận 2 lớp & Rollback theo View
- **File:** `ui.xaml` và `script.py`
- **Xử lý:**
  - `chkCleanExisting` đổi mặc định `IsChecked="False"`.
  - Khi người dùng chủ động tick chọn, hiện `TaskDialog` xác nhận 2 lớp cảnh báo nguy cơ mất chú thích. Nếu bấm "No", hủy thao tác an toàn.
  - Mỗi cặp view (`clone_single_view_pair`) được bọc riêng trong `SubTransaction(doc)`. Nếu có lỗi xảy ra trong lúc `clean_existing=True`, SubTransaction tự động gọi `st_view.RollBack()`, giữ nguyên vẹn toàn bộ chú thích cũ trên view đích.
  - Bổ sung danh sách `failed_views` và tổng kết chi tiết ở hộp thoại cuối: `Thành công: X Views | Thất bại (Rollback): Y Views` kèm danh sách view fail và nguyên nhân lỗi.

### P0-2: Loại bỏ Triệt để Tự Động Xóa View "Orphan"
- **File:** `script.py`
- **Xử lý:**
  - Đã xóa hoàn toàn đoạn gọi `doc.Delete(List[DB.ElementId](orphan_vids))` trong `create_or_sync_assembly_sheet_from_template`.
  - Các view người dùng tạo dở hoặc view chưa đặt lên sheet được bảo toàn 100%.

### P0-3: Chống Gộp Sheet cho Các Instance Cùng Assembly Type
- **File:** `script.py`
- **Xử lý:**
  - Trong `find_existing_sheet_for_assembly`: kiểm tra tham biến `VIEW_ASSOCIATED_ASSEMBLY_INSTANCE_ID` của sheet và viewport theo đúng `asm_id_val` của instance.
  - Nhánh fallback `s.SheetNumber == asm_name` chỉ được chấp nhận khi sheet đó **chưa gắn với bất kỳ Assembly Instance nào khác** (`not has_other_asm`).

### P0-4: Ánh xạ 1-1 Chuẩn Xác sau `CopyElements` Cho Đồ họa 2D
- **File:** `script.py`
- **Xử lý:**
  - Thêm guard kiểm tra độ dài `len(pasted_list) != len(ids_to_copy)`.
  - Không dựa vào thứ tự index ngẫu nhiên của Revit. Xây dựng chữ ký phần tử `src_sigs` gồm `(cls, type_id, cat_id, u_mid, v_mid)` và thuật toán khớp điểm `matched_src: dst_idx -> src_idx` kết hợp ánh xạ ngược `src_to_dst: src_idx -> dst_idx`.
  - Nhận diện góc xoay `delta_ang` thông qua `target_d_idx = src_to_dst.get(ref_line_idx, -1)`.
  - Gom cụm và dịch chuyển tọa độ 2D chuẩn xác theo đúng bounds phần tử nguồn gốc.

### P0-5a & P0-5b: Thay Tên Panel trong `VIEW_DESCRIPTION` & Gom Target Toàn Pool
- **File:** `script.py`
- **Xử lý:**
  - Trong `_sync_view_and_viewport_properties`: truyền `src_asm_name` và `dst_asm_name`. Khi gán `VIEW_DESCRIPTION`, tự động thay thế chuỗi tên panel nguồn thành tên panel đích.
  - Trong `CloneShopDrawingWindow`: thêm hàm `_get_target_pool(self)`. Lấy danh sách targets từ toàn bộ pool dữ liệu (`all_assemblies`, `all_sheets`, `all_views`) thay vì chỉ lấy từ `filtered_targets`. Khi người dùng lọc tìm kiếm bằng từ khóa, các target đã tick trước đó không bị mất.

---

### 2.5 Tính năng Bổ sung: Real-time Diagnostic Logger & Nút "Mở Log" (Open Log)
- **Nhu cầu:** Giúp người dùng theo dõi chi tiết từng bước tool chạy (từng view, số lượng dim tạo/bỏ qua, thời gian thực thi, lỗi nếu có).
- **Triển khai:**
  - File log lưu trực tiếp tại `clone_v2_debug.log` trong thư mục tool (tự động fallback `%TEMP%` nếu ổ mạng bị khóa ghi).
  - Giao diện `ui.xaml`: Thêm nút `[📄 Mở Log]` (`btnOpenLog`) ở Footer cạnh nút Đóng.
  - Hộp thoại kết thúc: Tích hợp Command Link `[📄 Mở File Log Chi Tiết]` cho phép mở file log ngay bằng Notepad chỉ với 1 click.
  - Tự động ghi chép timestamp `[YYYY-MM-DD HH:MM:SS] [INFO/WARN/ERROR]` cho từng Assembly, từng Sheet, từng cặp View, các lỗi bị rollback và thời gian thực thi (giây).

### 2.6 Tùy chọn Bổ sung: Bật/Tắt Clone Detail Number (`chkCloneDetailNumber`)
- **Nhu cầu:** Khi clone sheet, người dùng muốn có tùy chọn linh hoạt giữ nguyên số thứ tự chi tiết (Detail Number: `A`, `B`, `1`, `2`...) hiện hữu trên sheet đích hoặc đồng bộ chính xác từ sheet mẫu.
- **Triển khai:**
  - Giao diện `ui.xaml`: Thêm CheckBox `chkCloneDetailNumber` ("Đồng bộ Số thứ tự View trên Sheet (Detail Number: A, B, 1, 2...)") mặc định `True`.
  - Logic `script.py`: Bọc khối lệnh đổi tên tạm `_TMP_` và gán Detail Number trong `create_or_sync_assembly_sheet_from_template` (Assembly Mode) và `pair_and_sync_sheet_views` (Sheet Mode) theo cờ `clone_detail_number`.
  - Khi tắt: Giữ nguyên vẹn Detail Number của Viewport đích, tránh hoàn toàn nguy cơ xung đột trùng số ngoài ý muốn.

---

## 3. Bằng chứng Kiểm chứng (Definition of Done)

### 3.1 Kiểm tra Cú pháp & Tương thích
- `py -m py_compile script.py` $\rightarrow$ Exit Code 0 (Hoàn toàn sạch lỗi cú pháp IronPython 2.7 / Python 3).

### 3.2 Kiểm tra 7 Tiêu chí Nghiệm thu (Automated Test AC-1 .. AC-7)
```
[PASS] AC-1: chkCleanExisting default False + 2-tier confirm
[PASS] AC-2: No orphan views deletion
[PASS] AC-3: Instance-bound Sheet lookup
[PASS] AC-4: Per-view SubTransaction rollback
[PASS] AC-5: Final failure report in TaskDialog
[PASS] AC-6: VIEW_DESCRIPTION asm name replacement
[PASS] AC-7: Full pool target collection

OVERALL RESULT: ALL PASS
```

### 3.3 Kiểm tra Nạp Runtime trên Revit Live (Revit MCP Port 48885)
- Document: `261125_GWH - Hunter Precast_Tempo_HAI` (Revit 2024).
- Import module `Clone Shop Drawing 2.0.pushbutton\script.py` thành công 100% trong tiến trình Revit.
- Cả 3 hàm lõi `find_existing_sheet_for_assembly`, `clone_single_view_pair`, `clone_2d_elements_with_9zone_anchor` đều sẵn sàng hoạt động.

### 3.4 Đồng bộ Git
- Kho `HT-Tool`: Đã commit và push nhánh `main` (`commit e1c7826`).
- Kho `PhanTich-Update`: Đã bổ sung file handoff này và sẵn sàng commit.
