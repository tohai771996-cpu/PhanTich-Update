# Handoff: Tích hợp Drawing Register vào Assembly Manager & Đồng bộ GitHub

- **Ngày:** 2026-12-18
- **Người thực hiện:** Gemini / Antigravity
- **Mô hình kiểm thử:** Revit 2024 — Port `48884` (`261125_GWH - Hunter Precast_Solace_HAI`)

---

## 1. Task
1. Tích hợp **Drawing Register** (`ExportDrawingRegister.pushbutton`) làm **Tab 3 (`📜 Sổ Bản Vẽ (Drawing Register)`)** trong `Assembly Manager` trên nền tảng shared core `drawing_register_core.py`, tránh nhân bản code.
2. Hiển thị danh sách nhiều Revision trên từng Sheet theo thứ tự **mới nhất → cũ nhất** (giảm dần theo `SequenceNumber`) tại Tab 3 (`Ma Trận Revision`) và Tab 2 (`CloudRevisionsDisplay`, `ManualRevisionsDisplay`), đồng thời giữ thứ tự thời gian trái → phải khi xuất Excel/CSV Drawing Register.
3. Cập nhật, rà soát và đồng bộ toàn bộ thay đổi mới nhất của hai repository (`HT-Tool` và `PhanTich-Update`) lên GitHub `tohai771996-cpu`, kèm làm sạch PAT khỏi `.git/config` của `HT Tool.extension`.

## 2. File đã tạo / sửa
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Assembly.panel\shared_ui\drawing_register_core.py` *(Tạo mới — Shared core phân nhóm tầng, sort, lọc, format `RevHistoryDisplay`, Excel COM & CSV)*
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Assembly.panel\Assembly Manager.pushbutton\ui.xaml` *(Thêm Tab 3 `tabDrawingRegister`)*
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Assembly.panel\Assembly Manager.pushbutton\script.py` *(Điều phối Tab 3, dùng chung `_create_print_set_from_sheet_ids`, đồng bộ 3 tab sau mutation, sort Tab 2 mới → cũ, thêm `reload(DRC)`)*
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\HT Tool.Tab\Excel.panel\ExportDrawingRegister.pushbutton\script.py` *(Tái cấu trúc dùng chung `drawing_register_core` + `reload(reg_core)`)*
- `Z:\PROJECTS\HPCE\0001-REVIT FAMILY\pyHD\HT Tool.extension\.gitignore` *(Chặn `debug_log.txt` và `_icon_backup_normal/`)*
- `d:\PhânTích& Update\.gitignore` *(Chặn thư mục backup icon `backups/`)*
- `d:\PhânTích& Update\docs\handoffs\2026-12-18-drawing-register-and-github-sync.md` *(Handoff hiện tại)*

## 3. Quyết định kỹ thuật & Lý do
1. **Shared Core (`drawing_register_core.py`):** Gom toàn bộ logic đọc `ViewSheet`, `OST_TitleBlocks`, `AssemblyInstance`, phân nhóm tầng, lọc, sắp xếp và xuất Excel COM / CSV về một nơi duy nhất để Tab 3 của `Assembly Manager` và nút lẻ `ExportDrawingRegister` dùng chung không lệch nhau.
2. **Thứ tự Revision mới nhất → cũ nhất ở UI vs Excel:** Trong bảng UI (`format_rev_history_display(..., newest_first=True)`, `SheetCloudAuditRow`), liệt kê giảm dần theo `SequenceNumber` giúp đợt mới nhất luôn đứng đầu không bị cắt cụt bên mép phải. Trong Excel Drawing Register giữ nguyên thứ tự trái → phải tăng dần theo thời gian để công thức `LOOKUP` cột `Current Vision` hoạt động chính xác.
3. **Hot-reload module shared trong pyRevit (`reload(DRC)`):** Vì pyRevit giữ `sys.modules` qua các lần mở tool trong cùng phiên Revit, gọi `reload` khi mở tool đảm bảo nhận ngay cập nhật mới của `drawing_register_core.py`.
4. **An toàn credential Git (`HT-Tool`):** Xác nhận Windows Credential Manager của tài khoản `tohai771996-cpu` xác thực hợp lệ với URL sạch `https://github.com/tohai771996-cpu/HT-Tool.git` và gỡ token khỏi `.git/config` trên ổ mạng chung `Z:`.

## 4. Bằng chứng kiểm thử
- **Syntax, IronPython 2.7 & WPF XAML (`verify_all.ps1`):** `ui.xaml` không có BOM, kết thúc `</Window>`, `XamlReader.Load` và 24 `x:Name` mới của Tab 3 pass; `FILTER_WINDOW_XAML` parse pass; AST & IronPython 2.7 guard pass trên 3 file Python `HT-Tool`.
- **Unit test core (`test_drawing_register.py`):** `5/5` test pass (`determine_sheet_group`, `sort_sheet_items`, `filter_register_rows`, `resolve_active_revisions`/`parse_revision_date`/`format_rev_history_display`, `export_drawing_register_csv`).
- **Kiểm thử trực tiếp trên Revit 2024 (`Port 48884 — 261125_GWH - Hunter Precast_Solace_HAI`):**
  - `collect_drawing_register_data`: thu thập `258` Sheet (`60` Sheet thường, `198` Assembly, `20` đợt Rev hữu hiệu, `6` nhóm) trong `0.827s`.
  - Xuất Excel COM thật tạo file `.xlsx` tạm (`10559` bytes) và xuất CSV (`1089` bytes).
  - Khởi tạo `AssemblyManagerWindow`, kiểm tra lọc `Loại` / `Nhóm` / `Issue` / `Rev` / `Tìm kiếm` và bảo toàn dòng chọn sau đồng bộ.
  - Kiểm tra hiển thị mới → cũ trên `P201` (`K (18.12.26), J (15.12.26), ..., A (30.09.26)`) và `SheetCloudAuditRow`.
- **Test repo `PhanTich-Update`:** `HPCE_Engineering_Suite\tests\test_suite.py` (`4` modules OK, exit `0`), `test_renamer.py` (exit `0`), import `hpce_core.markup.consolidator` (`12` `TECH_TOPICS`) và AST các file sửa trong `HPCE_Markup_Consolidator` / `hpce_core/markup` pass.

## 5. Vấn đề mở
- Chưa bấm trực tiếp thao tác ghi Revit Transaction (`Tạo Set In`, `Mở Sheet`) qua chuột trên GUI thật đang mở (đã kiểm thử logic chuẩn bị dữ liệu và mở/đóng cửa sổ WPF trong IronPython Revit).
- Nên thu hồi/xoay vòng PAT từng được lưu trước đây trong `.git/config` của `HT Tool.extension` nếu ổ `Z:` có nhiều người truy cập.

## 6. Việc tiếp theo
- Sử dụng trực tiếp Tab 3 **Sổ Bản Vẽ (Drawing Register)** trong **Assembly Manager** trên Revit (nhấn `Làm mới` hoặc mở lại cửa sổ nếu đang mở phiên trước lúc thêm `reload`).
