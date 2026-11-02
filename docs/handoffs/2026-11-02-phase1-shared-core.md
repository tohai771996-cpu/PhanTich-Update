# Handoff — Phase 1: `hpce_core` dùng chung

| Trường | Giá trị |
| :--- | :--- |
| Ngày | 2026-11-02 |
| Chủ trì | OpenCode |
| Spec | `docs/specs/001-shared-core.md` (đã duyệt Tầng 4) |
| Baseline | tag `v1.0-baseline` (commit `852013a`) |
| Kết thúc | tag `v1.1-shared-core` |
| Trạng thái | ✅ done — 12/12 AC xanh |

---

## 1. Task

Gộp 8 file logic bị nhân bản byte-for-byte giữa 3 tool standalone và 4 module
trong Suite thành một package `hpce_core/` duy nhất, chia 3 namespace
`overlay/`, `cad/`, `markup/`. Chỉ move file + đổi import + sửa build; không đổi
logic, API, UI, không đụng Revit/pyRevit.

Kết quả: **4.034 dòng trùng → 2.017 dòng một bản**.

---

## 2. File đã sửa

### Di chuyển (giữ blame bằng `git mv`)

| Từ | Đến |
| :--- | :--- |
| `pdf_overlay_tool/core/matcher.py` | `hpce_core/overlay/matcher.py` |
| `pdf_overlay_tool/core/aligner.py` | `hpce_core/overlay/aligner.py` |
| `pdf_overlay_tool/core/engine.py` | `hpce_core/overlay/engine.py` |
| `CAD_Batch_PDF/cad_com_engine.py` | `hpce_core/cad/cad_com_engine.py` |
| `CAD_Batch_PDF/pdf_merger.py` | `hpce_core/cad/pdf_merger.py` |
| `HPCE_Markup_Consolidator/parsers.py` | `hpce_core/markup/parsers.py` |
| `HPCE_Markup_Consolidator/consolidator.py` | `hpce_core/markup/consolidator.py` |
| `HPCE_Markup_Consolidator/excel_exporter.py` | `hpce_core/markup/excel_exporter.py` |

### Tạo mới

- `hpce_core/__init__.py`
- `hpce_core/overlay/__init__.py` — re-export API overlay
- `hpce_core/cad/__init__.py` — re-export API CAD
- `hpce_core/markup/__init__.py` — re-export API markup

### Xóa hẳn (không giữ shim)

- `pdf_overlay_tool/core/` (4 file)
- 8 file trùng trong `HPCE_Engineering_Suite/modules/mod_*/`
- `HPCE_Engineering_Suite/modules/mod_cad_batch_plot/config.json` — untrack khỏi git
  (chứa đường dẫn máy cá nhân), thêm pattern vào `.gitignore`

### Sửa import + bootstrap `REPO_ROOT`

- `HPCE_Engineering_Suite/main.py`
- `HPCE_Engineering_Suite/tests/test_suite.py`
- `HPCE_Engineering_Suite/tests/test_renamer.py`
- `HPCE_Engineering_Suite/tests/test_gui_init.py`
- `HPCE_Engineering_Suite/modules/mod_pdf_overlay/module.py`
- `HPCE_Engineering_Suite/modules/mod_cad_batch_plot/module.py`
- `HPCE_Engineering_Suite/modules/mod_markup_consolidator/module.py`
- `pdf_overlay_tool/run_app.py`
- `pdf_overlay_tool/test_overlay.py`
- `pdf_overlay_tool/gui/app.py`
- `CAD_Batch_PDF/app_gui.py`
- `HPCE_Markup_Consolidator/main.py`
- `HPCE_Markup_Consolidator/app_gui.py`

### Build

- `HPCE_Engineering_Suite/HPCE_Engineering_Suite.spec` — `pathex=[REPO_ROOT]`,
  `collect_submodules('hpce_core')`
- `pdf_overlay_tool/PDF_Overlay_Tool.spec` — tương tự
- `HPCE_Engineering_Suite/build_suite_exe.bat` — gọi `.spec` với `--clean --noconfirm`
- `pdf_overlay_tool/build_exe.bat` — gọi `.spec` với `--clean --noconfirm`

### Docs

- `AGENTS.md` — `shared/hpce_core/` → `hpce_core/`
- `docs/COORDINATION.md` — vùng sở hữu, trạng thái Phase 1, xung đột đã biết
- `docs/specs/001-shared-core.md` — đánh dấu DONE + tick toàn bộ task/duyệt
- `docs/handoffs/2026-11-02-phase1-shared-core.md` — file này

---

## 3. Quyết định & lý do

1. **`hpce_core/` top-level** thay vì `shared/hpce_core/`: chỉ cần một entry
   `sys.path` là repo root; `pathex` PyInstaller gọn; không thêm tầng namespace.
2. **Không giữ shim tương thích**: mọi caller đều nằm trong repo và đã liệt kê đủ;
   shim sẽ tạo lại bản trùng mới.
3. **Build lại 2 EXE ngay trong Phase 1**: đây là chỗ dễ vỡ nhất khi tách package;
   phát hiện sớm rẻ hơn để sang Phase 5.
4. **Bootstrap bằng `__file__`, không dùng `os.getcwd()`**: chạy `.bat` với
   `cd /d %~dp0` vẫn tìm đúng repo root.
5. **`collect_submodules('hpce_core')`**: Suite nạp `modules/*.py` bằng
   `importlib`, còn `modules/` là PyInstaller *data* → Analysis không thấy import
   `hpce_core` bên trong. Thiếu bước này EXE build xong nhưng crash khi mở tab.
6. **Giữ `test_overlay.py` tại chỗ**: gộp runner để Phase 2.
7. **Không đổi tên file logic**: giữ blame và giảm phạm vi.

---

## 4. Bằng chứng

### Commit (theo thứ tự, mỗi commit đều xanh)

```
a964aaa refactor(core): bootstrap repo root on all entry points
3619c84 refactor(overlay): move logic to hpce_core.overlay
09e9ad2 refactor(cad): move logic to hpce_core.cad
05ad8f4 refactor(markup): move logic to hpce_core.markup
742707e build: bundle hpce_core into suite and overlay executables
v1.1-shared-core docs: record Phase 1 shared core migration
```

### Test

| Test | Kết quả |
| :--- | :--- |
| `py tests\test_suite.py` | `SUITE ARCHITECTURE VERIFICATION PASSED!` — 4 module |
| `py tests\test_renamer.py` | `Batch Renamer Logic Test PASSED 100%!` |
| `py pdf_overlay_tool\test_overlay.py` | 2 cặp, 2 overlay, 1 combined, bookmark `[[1,'ARCH-101',1],[1,'STR-200',2]]` |
| `py tests\test_gui_init.py` | 4 view render + InfoBar OK |
| Import smoke từ repo root / Suite / Overlay | OK cả 3 CWD |

### AC10 — không đổi hành vi overlay

`_ALL_OVERLAY_COMBINED.pdf` = **234.486 bytes**, khớp chính xác baseline
(trước và sau refactor).

### AC1/AC2 — không còn bản trùng / import cũ

- 8 file logic chỉ còn dưới `hpce_core/`.
- Grep import cũ (`from core.matcher`, `from cad_com_engine`, `from parsers`, …)
  ngoài `hpce_core/`: **0 kết quả**.

### AC8/AC9 — EXE

| EXE | Kích thước | Kết quả |
| :--- | ---: | :--- |
| `HPCE_Engineering_Suite/dist/HPCE_Engineering_Suite.exe` | 94,72 MB | Chạy, cửa sổ `HPCE Engineering Suite  Windows 11 Fluent Toolkit` |
| `pdf_overlay_tool/dist/PDF_Overlay_Tool.exe` | 94,39 MB | Chạy, không crash |

Xác minh frozen (build console tạm, đã xóa):

- `hpce_core imports OK`
- `module OK: modules.mod_pdf_overlay.module`
- `module OK: modules.mod_cad_batch_plot.module`
- `module OK: modules.mod_markup_consolidator.module`
- `module OK: modules.mod_batch_renamer.module`
- `FROZEN VERIFY OK`
- Chạy `test_overlay.py` trong EXE frozen: PASS, combined **234.486 bytes**.

### Repo

`git status --short` sạch sau commit docs; `dist/`, `build/`, `_test_env/` đều
đã ignore.

---

## 5. Vấn đề mở

1. **Chưa push GitHub**: token cũ từng nằm plaintext trong `.git/config`; cần
   rotate token và `gh auth login` trước khi push `v1.0-baseline` +
   `v1.1-shared-core`.
2. **EXE không nằm trong git** (đúng thiết kế). Bản build hiện có trong
   `HPCE_Engineering_Suite/dist/` và `pdf_overlay_tool/dist/`; muốn phát hành
   phải copy thủ công hoặc làm release asset.
3. **CAD chưa test end-to-end**: cần AutoCAD/accoreconsole để in thật; Phase 1
   chỉ kiểm tra import + GUI.
4. **Handoff Phase 0** còn câu "sẽ chuyển sang `shared/hpce_core/`" — là ghi chép
   lịch sử, đã được quyết định Q1 (top-level) thay thế.
5. **GUI vẫn trùng** giữa Suite và tool standalone (CustomTkinter vs Tkinter) —
   ngoài phạm vi Phase 1.
6. **`hpce_core` bị bundle toàn bộ vào cả 2 EXE** (overlay EXE chứa cả cad/markup
   do `collect_submodules`). Hoạt động đúng; nếu muốn giảm dung lượng thì Phase
   sau siết còn `hpce_core.overlay` cho EXE overlay.

---

## 6. Việc tiếp theo

1. Rotate GitHub token, `gh auth login`, push `main` + 2 tag.
2. Phase 2: lấp lỗ hổng test (CAD plot, markup export), gộp runner test.
3. Cân nhắc siết `collect_submodules` cho từng EXE để giảm dung lượng.
4. Cập nhật README từng tool nếu còn nhắc `core/` hoặc import cũ.
