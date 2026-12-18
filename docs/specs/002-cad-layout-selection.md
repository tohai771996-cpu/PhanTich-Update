# 002 — Chọn Layout & in đúng Layout (CAD Batch PDF)

| Trường | Giá trị |
| :--- | :--- |
| Trạng thái | **PROPOSED — chờ duyệt Tầng 4** |
| Chủ trì | OpenCode |
| Review | User (quyết định hành vi in), Gemini (logic CAD nếu cần) |
| Baseline | nhánh `oc/fix-cad-batch-plot`, commit `0542ce3` |
| Ngày | 2026-11-05 |
| Ước lượng | 2–3 giờ, 1 nhánh `oc/cad-layout-selection` |

---

## 0. Tóm tắt điều hành

Hiện tool in **tất cả layout không rỗng** của mỗi DWG, người dùng không chọn được layout nào.
Ngoài ra engine đang in bằng `Extents + Fit + Center`, nên bản in bị thu nhỏ / lệch khung dù
layout gốc là A1. Đã kiểm tra A-1010: DWG chỉ có **1 layout**, PDF có title block (không phải
Model), nhưng bị in theo extents nên trông như bản vẽ model bị cắt.

Đề xuất: thêm bộ chọn Layout theo từng DWG; in đúng Layout với plot area `Layout`, scale `1:1`,
offset `0,0`, khổ giấy lấy từ page setup của layout; luôn loại `Model`; cache kết quả quét layout.

---

## I. Tầng 1 — Constitution (ràng buộc)

1. Tuân thủ `GEMINI.md`: Spec → Plan → Tasks → Implement; **chưa duyệt mục VII thì không sửa code**.
2. Không in `Model` trong mọi trường hợp, kể cả khi người dùng chọn nhầm.
3. Không sửa file DWG gốc; mọi thao tác chỉ đọc và xuất PDF.
4. Không phá API hiện tại: `process_dwg_file` phải tương thích ngược (tham số mới có mặc định `None`).
5. Không đụng `GEMINI.md` Mục II, pyRevit tool trên `Z:\`, hay module khác.
6. Test Suite phải xanh trước và sau; build EXE phải chạy được từ Desktop.
7. Không commit `dist/`, `build/`, EXE.

---

## II. Tầng 2 — Specification (What & Why)

### 2.1 Vấn đề hiện tại

| # | Hiện tượng | Nguyên nhân đã xác minh |
| :--- | :--- | :--- |
| P1 | Không chọn được layout | `process_dwg_file` luôn lấy toàn bộ layout hợp lệ; UI chỉ chọn DWG |
| P2 | Bản in bị thu nhỏ, nhiều khoảng trắng, giống “in model” | Engine dùng `-PLOT` plot area `Extents` + `Fit` + `Center` |
| P3 | Khổ giấy có thể sai | `_choose_paper_and_orientation` dựa trên `EXTMIN/EXTMAX` **của model space**, không phải page setup layout |
| P4 | Không biết file nào có layout gì trước khi in | UI không hiển thị tên layout / số đối tượng / khổ giấy |
| P5 | Quét layout lặp lại nhiều lần | Không có cache; mỗi lần in lại inspect lại toàn bộ |

### 2.2 Bằng chứng kiểm chứng (A-1010)

- DWG `25051_-_A-1010_Level_10_REV_M.dwg` chỉ có 1 layout:
  `25051 - A-1010 Level 10_REV M`, `entity_count=114`.
- Page setup của layout: `paper_width=841.0`, `paper_height=594.0`, `plot_type=5` (Layout),
  `plot_rotation=0`, margins 10 mm.
- PDF cũ (Extents+Fit): 841 × 594.1 mm, có title block (`General Arrangement Plans`, `A-1010`).
- PDF thử với plot area `Layout` + `1:1` + offset `0,0`: 841 × 594.1 mm, plan lớn hơn,
  không còn khoảng trắng lớn bên trái, title block vẫn ở mép phải.
- Kết luận: **không phải in Model**; lỗi cảm nhận đến từ plot area `Extents` + `Fit` và
  việc tool tự in mọi layout.

### 2.3 Mục tiêu

- Người dùng thấy danh sách layout của từng DWG và tick chọn layout muốn in.
- Mặc định chọn tất cả layout **không rỗng**; layout rỗng hiển thị mờ, không chọn được.
- `Model` luôn bị loại, không hiển thị như một lựa chọn.
- In đúng layout: plot area `Layout`, scale `1:1`, offset `0,0`, khổ giấy theo page setup.
- Có thể override khổ giấy thủ công; khi override khác page setup thì dùng `Extents + Fit`
  (hành vi cũ) và ghi log rõ.
- Cache kết quả quét layout theo `(path, mtime, size)` để không quét lại.
- Luồng nền không làm treo UI; có thể hủy giữa chừng.

### 2.4 Ngoài phạm vi (Non-goals)

- Không thêm in song song nhiều DWG (task tối ưu riêng).
- Không sửa page setup trong DWG.
- Không hỗ trợ layout có paper size custom ngoài các khổ ISO A0–A4 (fallback khổ gần nhất + log).
- Không đổi module Renamer / Overlay / Markup.
- Không sửa `CAD_Batch_PDF/app_gui.py` trong task này (chỉ `hpce_core` + Suite module).

### 2.5 User stories

| # | Là người dùng, tôi muốn… | Để… |
| :--- | :--- | :--- |
| US1 | Thấy mỗi DWG có những layout nào | Biết trước khi in |
| US2 | Tick/bỏ tick từng layout | Chỉ in bản vẽ cần in |
| US3 | Chọn tất cả / bỏ chọn tất cả nhanh | Làm việc với 62 file |
| US4 | Thấy layout rỗng hoặc lỗi | Không in nhầm file không có bản vẽ |
| US5 | In đúng tỉ lệ layout, không bị fit méo | Bản PDF dùng được để gửi đi |
| US6 | Hủy quá trình quét layout | Không phải đóng app |

### 2.6 Acceptance Criteria (đo được)

| AC | Tiêu chí | Cách đo |
| :--- | :--- | :--- |
| AC1 | `Model` không bao giờ được in | Test với DWG chỉ có Model → 0 PDF; log “không có layout hợp lệ” |
| AC2 | Chọn 1 layout trong DWG nhiều layout → chỉ ra 1 PDF | Test với DWG mẫu nhiều layout (tự tạo hoặc file thật) |
| AC3 | Bỏ chọn tất cả layout của 1 DWG → DWG đó không ra PDF | Test UI/worker |
| AC4 | Auto paper dùng đúng page setup | A-1010 → A1 841×594; layout A3 → A3 420×297 |
| AC5 | Plot area Layout 1:1 | PDF A-1010 có kích thước 841×594 mm và title block; không còn khoảng trắng lớn |
| AC6 | UI hiển thị đúng số layout / trạng thái | Ảnh chụp dialog sau khi quét |
| AC7 | Quét lại lần 2 dùng cache | Log “cache” và thời gian < 1s cho 62 file |
| AC8 | Hủy quét không treo UI | Bấm Hủy giữa chừng, dialog đóng, app vẫn dùng được |
| AC9 | API cũ vẫn chạy | Gọi `process_dwg_file` không truyền `selected_layouts` → in tất cả layout hợp lệ |
| AC10 | Test Suite xanh | `py tests\test_suite.py` → PASSED |
| AC11 | Build EXE chạy | Mở EXE Desktop, quét 1 thư mục nhỏ, chọn layout, in thử |

### 2.7 Grill Me — Edge cases

| # | Tình huống | Rủi ro | Cách xử lý |
| :--- | :--- | :--- | :--- |
| E1 | DWG chỉ có Model | Tool in nhầm model | Inspector đã loại `MODEL`; test riêng |
| E2 | Layout rỗng (0 đối tượng) | Tạo PDF trắng | Hiển thị “Trống”, disable checkbox, mặc định không chọn |
| E3 | Tên layout trùng / có ký tự đặc biệt | Lọc sai | So khớp exact + fallback case-insensitive; tên layout AutoCAD không chứa `|` |
| E4 | Người dùng chọn layout nhưng sau đó đổi thư mục | Cache/selection cũ | Key theo absolute path + mtime + size; bỏ selection không còn trong danh sách |
| E5 | File DWG đang mở trong AutoCAD | accoreconsole khóa file | Báo lỗi riêng cho file đó, tiếp tục file khác |
| E6 | accoreconsole không có | Không quét được | Dialog báo lỗi rõ, không treo |
| E7 | Quét 62 file lâu | Tưởng treo | Progress “x/y file”, log từng file, nút Hủy |
| E8 | Worker thread gọi Tkinter | Crash ngẫu nhiên | Worker → `queue.Queue`; main thread poll bằng `after(100)` |
| E9 | Người dùng chọn khổ giấy khác page setup | In sai tỉ lệ / cắt | Dùng `Extents+Fit` như cũ, log rõ “Fit theo khổ đã chọn” |
| E10 | Paper size custom (2785×940…) | Không có trong dropdown | Map về ISO gần nhất; log cảnh báo; vẫn in được |
| E11 | Layout name có dấu `\` hoặc `"` | Script LISP gãy | `_escape_lisp_str` đã có; thêm test |
| E12 | PDF cũ cùng tên còn trong output | Ghi đè / lẫn file | Xóa file đích trước khi plot như hiện tại |

---

## III. Tầng 3 — Plan (How)

### 3.1 Kiến trúc

```
UI (module.py)
 ├─ Quét DWG (hiện có)
 ├─ Nút "Chọn Layout…" → LayoutSelectionDialog (Toplevel)
 │    ├─ đọc cache trong bộ nhớ
 │    ├─ worker thread: AutoCADBatchPlotter.inspect_layouts(path)
 │    └─ queue.Queue → after(100) cập nhật checkbox
 ├─ self.layout_selection: dict[path, list[layout_name]]
 └─ _plot_worker: truyền selected_layouts vào engine

Engine (hpce_core/cad/cad_com_engine.py)
 ├─ _inspect_layouts_via_accore: trả thêm paper_width/height, plot_type, margins…
 ├─ inspect_layouts(path) → public wrapper
 ├─ _select_layouts_to_plot(...) → lọc Model/rỗng/exclude/selected
 ├─ _choose_paper_and_orientation: ưu tiên paper_width/height
 └─ process_dwg_file(..., selected_layouts=None)
      ├─ Auto/khớp page setup → -PLOT Layout 1:1 offset 0,0
      └─ Override khác page setup → -PLOT Extents Fit Center (như cũ)
```

### 3.2 Thay đổi engine

1. **Inspector** (`_inspect_layouts_via_accore`):
   - Thêm `(setvar "TILEMODE" 0)` trước khi đo extents để lấy paper-space extents.
   - In thêm các trường:
     `paper_width` (group 44), `paper_height` (45), `paper_units` (72),
     `plot_rotation` (73), `plot_type` (74), `plot_scale_type` (75),
     `margin_left/bottom/right/top` (40–43).
   - Parse với default an toàn; giữ nguyên các key cũ (`name`, `tab_order`, `entity_count`,
     `width`, `height`, `saved_plotter`, `saved_media`).
   - Không đổi format dòng log `HPCE_LAY_INFO` theo cách phá parser cũ; chỉ append thêm trường.

2. **Public API**:
   ```python
   def inspect_layouts(self, dwg_path):
       self.connect()
       return self._inspect_layouts_via_accore(dwg_path)
   ```

3. **Lọc layout**:
   ```python
   def _select_layouts_to_plot(self, all_layouts, exclude_keywords, selected_layouts=None):
       # luôn bỏ Model + rỗng + exclude
       # nếu selected_layouts is not None: chỉ giữ tên được chọn
       # trả về (valid_layouts, skipped_info)
   ```
   `process_dwg_file` dùng helper này. `selected_layouts=[]` → không in gì (khác `None`).

4. **Chọn khổ giấy**:
   - `_choose_paper_and_orientation` ưu tiên `paper_width/paper_height`.
   - Map ISO:
     A0 1189×841, A1 841×594, A2 594×420, A3 420×297, A4 297×210.
   - Orientation `_L` nếu `paper_width >= paper_height`, ngược lại `_P`.
   - Fallback extents như hiện tại nếu không có paper.
   - Trả thêm cờ `paper_from_layout` để quyết định chế độ plot.

5. **Plot mode**:
   - Nếu `paper_mode` bắt đầu bằng `Auto` **hoặc** khổ chọn khớp page setup (±2 mm):
     ```
     plot_area = "_L"
     scale = "1:1"
     offset = "0,0"
     ```
   - Ngược lại (override khác page setup):
     ```
     plot_area = "_E"
     scale = "_F"
     offset = "_C"
     ```
   - Log rõ: `In đúng Layout 1:1 (A1)` hoặc `Fit nội dung vào A3 (override)`.
   - `-PLOT` sequence giữ nguyên các prompt còn lại; chỉ thay 3 giá trị trên.

6. **Signature**:
   ```python
   def process_dwg_file(self, dwg_path, temp_dir, file_index, pc3_name, ctb_name,
                        exclude_keywords, paper_mode="Auto ...", selected_layouts=None,
                        stop_event=None):
   ```
   Tham số mới đặt trước `stop_event` để không phá caller cũ dùng positional? Các caller hiện
   dùng keyword; nhưng để an toàn, đặt `selected_layouts=None` **sau** `stop_event`:
   ```python
   ..., paper_mode=..., stop_event=None, selected_layouts=None
   ```
   Khi đó caller cũ truyền positional 7 tham số vẫn đúng.

### 3.3 Thay đổi UI

1. **Nút mới** dưới nút quét:
   - `🧾 CHỌN LAYOUT CẦN IN…`
   - Disable khi chưa quét DWG hoặc đang in.
   - Mở `LayoutSelectionDialog`.

2. **Dialog** (`CTkToplevel`, ~900×700):
   - Header + summary: `Đã quét x/y file · z layout được chọn`.
   - Scrollable frame: mỗi DWG là 1 group:
     - Checkbox chọn/bỏ tất cả layout của DWG.
     - Tên file + badge trạng thái (`Đang quét…`, `1 layout`, `3 layout`, `Lỗi`, `Không có layout`).
     - Các dòng layout: checkbox + tên layout + badge khổ giấy (`A1`) + số đối tượng.
     - Layout rỗng: checkbox disabled, text mờ, badge `Trống`.
   - Nút: `Chọn tất cả`, `Bỏ chọn tất cả`, `Hủy`, `Lưu lựa chọn`.
   - Quét tự động khi mở dialog (chỉ các DWG đang được tick ở danh sách chính).
   - Worker thread + `queue.Queue`; main thread poll `after(100)`.
   - Hủy: set `stop_event`, đóng dialog sau khi worker dừng; không block UI.

3. **Cache**:
   - `self.layout_cache: dict[(abspath, mtime, size), list[dict]]`.
   - Dialog dùng cache trước; nếu có thì hiện ngay, không gọi accoreconsole.
   - Sau khi quét xong, lưu vào cache.
   - Không persist ra đĩa trong task này (tránh ghi vào `_MEIPASS` của EXE).

4. **Main list**:
   - Mỗi dòng DWG có thêm label nhỏ bên phải: `Tất cả layout` (mặc định) hoặc `2/3 layout`.
   - Sau khi lưu dialog, cập nhật label và `self.layout_selection`.
   - Khi quét lại thư mục: giữ selection cho path còn tồn tại; bỏ path không còn.

5. **Worker in**:
   - Với mỗi DWG:
     ```python
     sel = None
     if self.layout_selection is not None:
         sel = self.layout_selection.get(dwg_path)
         if sel is not None and len(sel) == 0:
             log("bỏ qua vì không chọn layout")
             continue
     plotter.process_dwg_file(..., selected_layouts=sel)
     ```
   - `self.layout_selection is None` = chưa mở dialog → in tất cả (tương thích cũ).

### 3.4 Phương án đã cân nhắc

| PA | Mô tả | Ưu | Nhược | Kết luận |
| :--- | :--- | :--- | :--- | :--- |
| **A** | Dialog 1 lần, checklist theo DWG, cache | Làm 1 lần cho 62 file; dễ hủy; không đổi layout chính | Cần thêm ~250 dòng UI | **Chọn** |
| B | Cây 2 cấp ngay trong danh sách chính | Trực quan | CTk không có TreeView; 62 group × layout dễ rối; khó cuộn | Loại |
| C | Mỗi DWG 1 nút “Chọn layout” | Đơn giản | 62 file = 62 lần bấm; không có cái nhìn tổng thể | Loại |
| D | Lọc theo từ khóa layout | Nhanh | Không đáp ứng “chọn layout cụ thể” | Loại |

### 3.5 Data model

```python
layout = {
    "name": str,
    "tab_order": int,
    "entity_count": int,
    "width": float,          # paper-space extents (sau khi TILEMODE=0)
    "height": float,
    "saved_plotter": str,
    "saved_media": str,
    "paper_width": float,    # group 44
    "paper_height": float,   # group 45
    "paper_units": int,      # 72
    "plot_rotation": int,    # 73
    "plot_type": int,        # 74 (5 = Layout)
    "plot_scale_type": int,  # 75
    "margin_left": float, "margin_bottom": float,
    "margin_right": float, "margin_top": float,
}

self.layout_selection = {
    r"C:\...\A-1010.dwg": ["25051 - A-1010 Level 10_REV M"],
    r"C:\...\A-1023.dwg": [],   # người dùng bỏ chọn hết → skip
}
```

---

## IV. Tầng 4 — Tasks & Checklist

> **Cổng chặn:** chỉ bắt đầu T1 khi mục VII được duyệt.

### T1 — Engine: inspector mở rộng + public API

- [ ] Thêm `TILEMODE=0` khi đo extents paper space.
- [ ] In thêm paper_width/height, plot_type, margins… trong `HPCE_LAY_INFO`.
- [ ] Parse an toàn, giữ key cũ.
- [ ] Thêm `inspect_layouts(dwg_path)`.
- [ ] Test inspector trên A-1010: `paper_width=841`, `paper_height=594`,
      `entity_count=114`, `plot_type=5`.

**Nghiệm thu:** “Gọi `inspect_layouts` trên A-1010 trả đúng 1 layout, có paper A1,
không có Model.”

### T2 — Engine: lọc layout + selected_layouts

- [ ] Tách `_select_layouts_to_plot`.
- [ ] Thêm `selected_layouts=None` vào `process_dwg_file` (sau `stop_event`).
- [ ] `None` → tất cả; `[]` → không in; list → chỉ tên trong list.
- [ ] Luôn loại Model/rỗng/exclude.
- [ ] Log danh sách bỏ qua.

**Nghiệm thu:** “DWG 1 layout, truyền `selected_layouts=[]` → 0 PDF; truyền đúng tên →
1 PDF; truyền tên sai → 0 PDF + log.”

### T3 — Engine: page setup + plot mode

- [ ] `_choose_paper_and_orientation` ưu tiên paper_width/height.
- [ ] Map ISO A0–A4, orientation theo paper.
- [ ] Auto/khớp → `_L` + `1:1` + `0,0`.
- [ ] Override khác → `_E` + `_F` + `_C`.
- [ ] Log mode rõ ràng.
- [ ] Test A-1010: PDF 841×594 mm; test layout A3 nếu có.

**Nghiệm thu:** “A-1010 ra PDF 841×594 mm, plan lớn đúng tỉ lệ, title block vẫn còn;
không còn khoảng trắng lớn bên trái.”

### T4 — UI: nút + dialog + cache

- [ ] Thêm nút `CHỌN LAYOUT CẦN IN…`.
- [ ] Tạo `LayoutSelectionDialog` trong `module.py`.
- [ ] Quét các DWG đang tick; hiển thị group + checkbox layout.
- [ ] Layout rỗng disable; badge khổ giấy + số đối tượng.
- [ ] Chọn tất cả / bỏ chọn / hủy / lưu.
- [ ] Worker + queue + `after(100)`; không gọi Tk từ worker.
- [ ] Cache theo path+mtime+size.

**Nghiệm thu:** “Mở dialog, thấy đủ layout của 62 file (hoặc file đang tick), tick/bỏ tick,
lưu, đóng dialog; UI không treo.”

### T5 — UI: trạng thái main list + truyền selection

- [ ] Label `Tất cả layout` / `x/y layout` trên mỗi dòng DWG.
- [ ] `self.layout_selection` cập nhật sau khi lưu.
- [ ] `_plot_worker` truyền `selected_layouts`; file có list rỗng bị skip + log.
- [ ] Khi chưa mở dialog → `None` (in tất cả).
- [ ] Khi quét lại thư mục → giữ selection cho path còn tồn tại.

**Nghiệm thu:** “Bỏ chọn 1 layout, bấm in → PDF không có layout đó; các layout khác vẫn ra.”

### T6 — Test

- [ ] Thêm TEST 4 vào `tests/test_suite.py`:
      - bind chữ ký mới với `selected_layouts`;
      - `_choose_paper_and_orientation` với paper 841×594 → A1 `_L`;
      - paper 297×420 → A3 `_P`;
      - `_select_layouts_to_plot` với Model/rỗng/selected.
- [ ] `py tests\test_suite.py` PASS.
- [ ] Test thật A-1010 với `selected_layouts=[tên]` → 1 PDF, 841×594.
- [ ] Test thật A-1010 với `selected_layouts=[]` → 0 PDF.
- [ ] Test thật 1 file facade (A-2202) → PDF 841×594, có nội dung.

**Nghiệm thu:** “Test xanh + 3 log in thử thật.”

### T7 — Build & deploy

- [ ] `py -m PyInstaller --clean --noconfirm HPCE_Engineering_Suite.spec`.
- [ ] Ghi lại size + SHA256.
- [ ] Copy đè `C:\Users\HAI\Desktop\HPCE_Engineering_Suite.exe` (sau khi user đóng app cũ).
- [ ] Giữ bản cũ để rollback.

**Nghiệm thu:** “EXE Desktop mở, tab In CAD có nút Chọn Layout, quét và in thử được.”

### T8 — Docs & handoff

- [ ] Cập nhật `docs/specs/002-cad-layout-selection.md` → DONE.
- [ ] Tạo `docs/handoffs/2026-11-05-cad-layout-selection.md` đủ 6 mục.
- [ ] Cập nhật `docs/COORDINATION.md` nếu cần.
- [ ] Commit trên nhánh `oc/cad-layout-selection`.
- [ ] `git status` sạch (ngoài `dist/`, `build/`).

---

## V. Tầng 5 — Verify & Rollback

### Lệnh kiểm chứng

```powershell
cd "D:\PhânTích& Update\HPCE_Engineering_Suite"
py tests\test_suite.py

# Test engine trực tiếp (A-1010)
py -c "..."   # script test selected_layouts / paper size

# Build
py -m PyInstaller --clean --noconfirm HPCE_Engineering_Suite.spec
```

### Bằng chứng phải lưu

- Log `test_suite.py` (4 test).
- PDF A-1010 trước/sau: kích thước, dung lượng, ảnh render.
- Ảnh chụp dialog chọn layout.
- Log in thử 1 file có 2 layout (nếu có) hoặc test giả lập.
- `Get-FileHash` EXE mới.

### Rollback

| Mức | Cách làm |
| :--- | :--- |
| 1 commit | `git revert <sha>` |
| Toàn task | Quay lại `oc/fix-cad-batch-plot` commit `0542ce3` |
| EXE | Dùng lại `HPCE_Engineering_Suite_OLD_2026-11-05.exe` trên Desktop |

---

## VI. Rủi ro

| Rủi ro | Xác suất | Tác động | Giảm thiểu |
| :--- | :--- | :--- | :--- |
| Quét 62 file lâu, user tưởng treo | Cao | Bỏ ngang | Progress + log từng file + nút Hủy |
| Tkinter thread-safety | Trung bình | Crash ngẫu nhiên | queue + after(100), không gọi Tk từ worker |
| `-PLOT Layout` khác phiên bản AutoCAD | Thấp | Không ra PDF | Test thật trên AutoCAD 2024; fallback Extents nếu lỗi |
| Paper size custom | Trung bình | Sai khổ | Map ISO gần nhất + log; user override |
| Layout name đặc biệt | Thấp | Script gãy | Escape LISP + test |
| Cache stale | Thấp | Thiếu layout mới | Key theo mtime+size; nút quét lại |
| EXE build thiếu file mới | Thấp | Crash khi mở dialog | `datas=('modules','modules')` đã copy cả folder; test EXE thật |

---

## VII. Duyệt (Tầng 4 gate)

Đánh dấu để tôi bắt đầu code:

- [ ] **Q1:** Dùng dialog checklist theo DWG (PA A) — không dùng cây inline.
- [ ] **Q2:** Auto paper lấy theo page setup layout; override thủ công giữ `Extents+Fit`.
- [ ] **Q3:** In đúng Layout `1:1` cho Auto/khớp page setup.
- [ ] **Q4:** Cache trong bộ nhớ, không persist ra đĩa.
- [ ] **Q5:** Không thêm in song song trong task này.
- [ ] **Duyệt toàn bộ Task T1–T8 và thứ tự commit.**

Sau khi duyệt, tôi thực thi T1 → T8, dừng báo kết quả sau mỗi nhóm task.
