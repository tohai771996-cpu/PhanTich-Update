# Handoff — Fix treo "In CAD ra PDF (Batch)"

| Trường | Giá trị |
| :--- | :--- |
| Ngày | 2026-11-05 |
| Chủ trì | OpenCode |
| Module | `HPCE_Engineering_Suite/modules/mod_cad_batch_plot/module.py` |
| Loại | Bugfix P0 — luồng nền crash âm thầm, UI treo vĩnh viễn |
| Trạng thái | ✅ done — test xanh, đã in thử 1 DWG thật |

---

## 1. Task

Khắc phục hiện tượng bấm "BẮT ĐẦU XUẤT PDF HÀNG LOẠT" thì console chỉ hiện
`BẮT ĐẦU IN HÀNG LOẠT 62 FILE CAD...` rồi đứng mãi ở trạng thái "Đang in...",
không có log từng file, không có tiến độ.

Kết quả điều tra: **không phải in chậm** — luồng nền (`threading.Thread`) chết ngay
tại lệnh khởi tạo `AutoCADBatchPlotter` vì gọi sai chữ ký API. Exception không được
bắt nên UI không bao giờ được mở khóa.

---

## 2. File đã sửa

| File | Thay đổi |
| :--- | :--- |
| `HPCE_Engineering_Suite/modules/mod_cad_batch_plot/module.py` | Sửa cách gọi `AutoCADBatchPlotter` + `process_dwg_file`; bọc worker trong `try/except/finally`; reset UI trong `finally`; thêm log traceback và đếm file lỗi |
| `HPCE_Engineering_Suite/tests/test_suite.py` | Thêm TEST 3: bind thử chữ ký `AutoCADBatchPlotter.__init__` và `process_dwg_file` theo đúng kwargs module dùng |
| `docs/handoffs/2026-11-05-fix-cad-batch-plot-hang.md` | File này |

Ngoài repo:

- `HPCE_Engineering_Suite/dist/HPCE_Engineering_Suite.exe` — rebuild (không track git).
- `C:\Users\HAI\Desktop\HPCE_Engineering_Suite.exe` — thay bằng bản mới.
- Bản cũ đổi tên thành `HPCE_Engineering_Suite_OLD_2026-11-05.exe` (xóa được sau khi đóng app cũ).

---

## 3. Quyết định & lý do

### 3.1 Root cause

`module.py` (bản cũ) gọi:

```python
plotter = AutoCADBatchPlotter(
    ctb_file=ctb,
    pc3_device=pc3,
    paper_size_mode=paper,
    log_callback=self.console.log
)
...
res = plotter.process_dwg_file(dwg_path, out_dir)
```

Nhưng engine hiện tại (`hpce_core/cad/cad_com_engine.py`) chỉ có:

```python
def __init__(self, log_callback=None): ...
def process_dwg_file(self, dwg_path, temp_dir, file_index,
                     pc3_name, ctb_name, exclude_keywords,
                     paper_mode=..., stop_event=None): ...
```

→ `TypeError: __init__() got an unexpected keyword argument 'ctb_file'`.

Lỗi xảy ra **trước** vòng lặp, nằm ngoài `try/except` của từng file, trong một
`daemon=True` thread. Python in traceback ra stderr — nhưng EXE build bằng
`console=False` nên không ai thấy. UI giữ nguyên `is_processing = True`, nút bị
disable, progress = 0.

Đối chiếu lịch sử: lỗi có từ baseline `v1.0-baseline`, không phải do Phase 1.
Module này chưa từng chạy đúng.

### 3.2 Cách sửa

- Gọi đúng API hiện tại, dùng keyword arguments đầy đủ:
  `process_dwg_file(dwg_path=..., temp_dir=..., file_index=..., pc3_name=...,
  ctb_name=..., exclude_keywords=[], paper_mode=...)`.
- `exclude_keywords=[]` vì UI Suite chưa có ô lọc layout; engine vẫn tự bỏ `Model`
  và layout rỗng.
- `file_index` bắt đầu từ 1 để tên PDF giữ thứ tự `0001_001_...`.
- Bọc toàn bộ worker trong `try/except/finally`:
  - `except`: log `[LỖI NGHIÊM TRỌNG]` + traceback, toast error.
  - `finally`: luôn `is_processing = False`, mở lại 2 nút, kể cả khi crash trước vòng lặp.
- Đếm `failed_files` để cuối cùng báo `x/y file lỗi` thay vì luôn "Thành công".

### 3.3 Vì sao chưa thêm chạy song song

Bản standalone `CAD_Batch_PDF/app_gui.py` dùng `ThreadPoolExecutor`. Bản Suite đang
chạy tuần tự. Thêm song song cần:

- khóa (`threading.Lock`) cho `ConsoleLog.log` vì Tkinter không thread-safe;
- marshalling `progress_bar.set` / `show_status` về main thread bằng `after(0, ...)`;
- chọn số worker an toàn với accoreconsole (license + RAM).

Đây là tối ưu hiệu năng, không phải nguyên nhân treo. Tách thành task riêng để
không trộn với bugfix P0.

---

## 4. Bằng chứng

### 4.1 Static checks

```text
py -m py_compile HPCE_Engineering_Suite\modules\mod_cad_batch_plot\module.py
→ py_compile OK

inspect.signature(AutoCADBatchPlotter.__init__).bind(None, log_callback=print)
inspect.signature(AutoCADBatchPlotter.process_dwg_file).bind(None, dwg_path=..., ...)
→ API bind OK
```

### 4.2 Test suite

```text
py tests\test_suite.py
→ TEST 1 ConfigStore OK
→ TEST 2 nạp đủ 4 module
→ TEST 3 API CAD Batch Plot khớp với module.py
→ SUITE ARCHITECTURE VERIFICATION PASSED!
```

### 4.3 In thử 1 DWG thật

- File: `25051_-_A-1023_Level_23_-_Communal_Rooftop_REV_M.dwg` (743.808 bytes)
- CTB: `monochrome.ctb`
- PC3: `DWG To PDF.pc3`
- Paper: Auto → `ISO full bleed A1 (841.00 x 594.00 MM)`, ngang
- Kết quả: 1 layout, PDF **660.193 bytes**, đường dẫn
  `C:\Users\HAI\AppData\Local\Temp\opencode\cad_plot_test\0001_001_...pdf`

### 4.4 Build EXE

```text
py -m PyInstaller --clean --noconfirm HPCE_Engineering_Suite.spec
→ Build complete (29.6s)

dist\HPCE_Engineering_Suite.exe
Size   : 99.319.989 bytes
Time   : 2026-11-05 07:56:45
SHA256 : F9836351C64C040D469603248E2E7F7820026FAE4497C363D9EC81E06CF4DCDA
```

Đã copy đè lên `C:\Users\HAI\Desktop\HPCE_Engineering_Suite.exe`; bản cũ đổi tên
thành `HPCE_Engineering_Suite_OLD_2026-11-05.exe`.

---

## 5. Vấn đề mở

| # | Vấn đề | Ảnh hưởng |
| :--- | :--- | :--- |
| 1 | 62 file chạy tuần tự, mỗi file 2 lần gọi accoreconsole (inspect + plot) | Có thể mất 15–30 phút; không còn "treo" nhưng vẫn chậm |
| 2 | `ConsoleLog.log` ghi trực tiếp vào Text widget từ worker thread | Tkinter không thread-safe; hiện chạy được nhưng là rủi ro tiềm ẩn |
| 3 | `progress_bar.set` / `show_status` gọi từ worker thread | Cùng rủi ro trên |
| 4 | Khi bật "Gộp PDF", các PDF lẻ vẫn nằm trong thư mục output | Rác output; có thể chuyển sang thư mục tạm và chỉ giữ file gộp |
| 5 | Không có nút Stop/Cancel | 62 file muốn dừng phải đóng app |
| 6 | Engine không cache kết quả inspect layout | Mỗi lần chạy lại phải inspect lại toàn bộ |

---

## 6. Việc tiếp theo

1. **Người dùng:** đóng app cũ (đang treo), chạy `HPCE_Engineering_Suite.exe` mới trên Desktop,
   quét lại thư mục và chạy. Lần này log sẽ hiện `[1/62]`, `[2/62]`… và progress tăng.
2. Xóa `HPCE_Engineering_Suite_OLD_2026-11-05.exe` sau khi xác nhận bản mới chạy tốt.
3. Task tối ưu (đề xuất, chưa làm):
   - thêm `ThreadPoolExecutor` 3–4 worker + lock log + `after(0, ...)` cho UI;
   - gộp inspect + plot vào 1 lần accoreconsole;
   - thêm nút Stop dùng `stop_event` (engine đã có sẵn tham số).
4. Nếu cần in 62 file ngay mà không muốn chờ: dùng bản standalone
   `CAD_Batch_PDF` (đã có chạy song song) cho lô lớn, bản Suite dùng cho lô nhỏ.
