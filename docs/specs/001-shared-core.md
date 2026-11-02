# 001 — Tách `hpce_core` dùng chung (Phase 1)

| Trường | Giá trị |
| :--- | :--- |
| Trạng thái | **DONE — hoàn tất Phase 1, tag `v1.1-shared-core`** |
| Chủ trì | OpenCode |
| Review | Gemini (logic CAD/PDF), User (quyết định phạm vi) |
| Baseline | tag `v1.0-baseline` (commit `852013a`) |
| Ngày | 2026-11-02 |
| Ước lượng | 2–3 giờ, 5 commit |

---

## 0. Tóm tắt điều hành

Hiện có **8 file logic bị nhân bản byte-for-byte** giữa 3 tool standalone và 4 module
trong Suite: **2.017 dòng × 2 bản = 4.034 dòng** phải bảo trì song song. Phase 1 gom
thành một package `hpce_core/` duy nhất, chia 3 namespace `overlay`, `cad`, `markup`.

**Nguyên tắc:** chỉ **di chuyển file + đổi import + sửa đường dẫn build**. Không đổi
logic, không đổi tên hàm, không đổi UI, không đụng Revit.

---

## I. Tầng 1 — Constitution (ràng buộc bất biến)

1. Tuân thủ `GEMINI.md`: Spec → Plan → Tasks → Implement; **chưa duyệt spec này thì không sửa code**.
2. Không thay đổi hành vi nghiệp vụ: kết quả overlay, PDF merge, Excel export phải giữ nguyên.
3. Không đụng `GEMINI.md` Mục II, không đụng pyRevit tool trên `Z:\`.
4. Mọi thay đổi phải rollback được về `v1.0-baseline`.
5. Không commit binary, log, config cá nhân (đã có `.gitignore` từ Phase 0).
6. Test hiện có phải xanh trước và sau mỗi commit.

---

## II. Tầng 2 — Specification (What & Why)

### 2.1 Vấn đề

| File logic | Bản standalone | Bản Suite | MD5 |
| :--- | :--- | :--- | :--- |
| `matcher.py` | `pdf_overlay_tool/core/` | `modules/mod_pdf_overlay/` | giống |
| `aligner.py` | `pdf_overlay_tool/core/` | `modules/mod_pdf_overlay/` | giống |
| `engine.py` | `pdf_overlay_tool/core/` | `modules/mod_pdf_overlay/` | giống |
| `cad_com_engine.py` | `CAD_Batch_PDF/` | `modules/mod_cad_batch_plot/` | giống |
| `pdf_merger.py` | `CAD_Batch_PDF/` | `modules/mod_cad_batch_plot/` | giống |
| `parsers.py` | `HPCE_Markup_Consolidator/` | `modules/mod_markup_consolidator/` | giống |
| `consolidator.py` | `HPCE_Markup_Consolidator/` | `modules/mod_markup_consolidator/` | giống |
| `excel_exporter.py` | `HPCE_Markup_Consolidator/` | `modules/mod_markup_consolidator/` | giống |

Hệ quả: sửa 1 bên thì bên kia lệch ngay; test chỉ phủ một nhánh; Gemini và OpenCode
rất dễ sửa nhầm bản. Đây là rủi ro số 1 trong `docs/COORDINATION.md`.

### 2.2 Mục tiêu

- Một bản logic duy nhất cho mỗi module, dùng chung bởi Suite + tool standalone.
- Giữ nguyên API công khai để GUI/test không phải sửa logic.
- Giữ nguyên khả năng đóng gói EXE onefile của cả 2 ứng dụng.
- Giảm 4.034 dòng trùng xuống 2.017 dòng.

### 2.3 Ngoài phạm vi (Non-goals)

- Không refactor thuật toán SIFT/RANSAC, không tối ưu tốc độ.
- Không đổi tên hàm, tham số, format Excel/PDF.
- Không gộp GUI (CustomTkinter vs Tkinter) — Phase sau.
- Không chuyển test sang `tests/` gốc — Phase 2.
- Không sửa `AppWpf.cs`, XAML, launcher `.exe`.
- Không đụng Revit/pyRevit.

### 2.4 Hiện trạng kỹ thuật (đã kiểm chứng)

- 8 file không có side effect đường dẫn: không dùng `__file__`, `sys.path`, `_MEIPASS`.
- Chỉ có 1 import nội bộ: `engine.py` → `from .aligner import align_drawings` (giữ nguyên khi move).
- Import hiện tại:
  - Overlay standalone: `from core.matcher`, `from core.engine`.
  - Overlay Suite: `from .matcher`, `from .engine`.
  - CAD standalone: `from cad_com_engine`, `from pdf_merger`.
  - CAD Suite: `from .cad_com_engine`, `from .pdf_merger`.
  - Markup standalone: `from parsers`, `from consolidator`, `from excel_exporter`.
  - Markup Suite: `from .parsers`, `from .consolidator`, `from .excel_exporter`.
- 2 spec PyInstaller đang để `pathex=[]`.
- 2 file `.bat` build dùng CLI, không dùng `.spec`.
- `HPCE_Markup_Consolidator.exe` là **launcher C# gọi `py main.py --cli`**, không nhúng logic Python → không cần rebuild khi refactor.
- Suite nạp module động bằng `importlib`; `modules/` được PyInstaller thêm dạng **data**, nên import `hpce_core` bên trong module **sẽ không được Analysis phát hiện** nếu không khai báo `hiddenimports`.

### 2.5 Grill Me — Edge cases & câu hỏi phản biện

| # | Tình huống | Rủi ro | Cách xử lý trong plan |
| :--- | :--- | :--- | :--- |
| E1 | Chạy `py main.py` trong `HPCE_Engineering_Suite/` | Repo root không có trong `sys.path` → `ModuleNotFoundError: hpce_core` | Bootstrap thêm `REPO_ROOT` ở `main.py` + 3 test |
| E2 | Chạy `py run_app.py` từ thư mục tool | `sys.path[0]` là tool dir, không phải repo root | Bootstrap thêm `REPO_ROOT` |
| E3 | Chạy `.bat` với `cd /d %~dp0tool` | CWD = tool dir, không phải repo root | Bootstrap theo `__file__`, không theo CWD |
| E4 | Chạy EXE onefile từ Desktop | Không có source tree | `hpce_core` phải được bundle; thêm `hiddenimports`/`collect_submodules` |
| E5 | Suite nạp module động | PyInstaller không thấy import trong `modules/*.py` (data) | `collect_submodules('hpce_core')` + `pathex` repo root |
| E6 | Còn sót `pdf_overlay_tool/core/` | Python có thể import nhầm package cũ | Xóa hẳn thư mục, không để shim |
| E7 | Đường dẫn chứa tiếng Việt + dấu cách `D:\PhânTích& Update` | PyInstaller/pathex lỗi | Dùng `os.path.abspath`, test build thật |
| E8 | `test_overlay.py` tạo `_test_env/` | Bẩn repo | Thêm `_test_env/` vào `.gitignore` |
| E9 | Git mất blame khi move | Khó truy vết | Dùng `git mv`, không copy-paste |
| E10 | EXE cũ trong `dist/` | Test nhầm bản cũ | Build `--clean --noconfirm`, xóa `dist/` trước |
| E11 | Hai bản `main.py` cùng tên (Suite/Markup) | Sửa nhầm file | Ghi rõ đường dẫn tuyệt đối trong task |
| E12 | `cad_com_engine` gọi `accoreconsole` | Move file đổi `__file__`? | Không dùng `__file__`; đường dẫn lấy từ config/AutoCAD registry |

### 2.6 Acceptance Criteria (đo được)

| AC | Tiêu chí | Cách đo |
| :--- | :--- | :--- |
| AC1 | Mỗi file logic chỉ còn **1 bản** | `Get-ChildItem -Recurse -Filter matcher.py` → chỉ `hpce_core\overlay\matcher.py` |
| AC2 | Không còn import cũ | `rg "from (core\.(matcher|engine)|cad_com_engine|pdf_merger|parsers|consolidator|excel_exporter) import"` → 0 kết quả ngoài `hpce_core` |
| AC3 | Test Suite xanh | `py tests\test_suite.py` → PASSED, đủ 4 module |
| AC4 | Test Renamer xanh | `py tests\test_renamer.py` → PASSED |
| AC5 | Test Overlay xanh | `py pdf_overlay_tool\test_overlay.py` → 2 cặp, 2 overlay, 1 combined, bookmark đúng |
| AC6 | Import smoke từ 3 CWD | Chạy lệnh import từ repo root, `HPCE_Engineering_Suite\`, `pdf_overlay_tool\` đều OK |
| AC7 | GUI Suite render 4 tab | `py tests\test_gui_init.py` (desktop) → 4 view, không exception |
| AC8 | Build EXE Suite | `build_suite_exe.bat` → `dist\HPCE_Engineering_Suite.exe` chạy, mở 4 tab |
| AC9 | Build EXE Overlay | `build_exe.bat` → `dist\PDF_Overlay_Tool.exe` chạy trên `samples\` |
| AC10 | Không đổi hành vi overlay | Cùng input: số trang, số bookmark, dung lượng ±2% so với baseline |
| AC11 | Repo sạch | `git status --short` rỗng; không có `_test_env/`, `dist/`, `build/` |
| AC12 | Docs khớp | `AGENTS.md` + `docs/COORDINATION.md` trỏ `hpce_core/`, không còn `shared/hpce_core/` |

### 2.7 [NEEDS CLARIFICATION]

| # | Câu hỏi | Đề xuất | Ảnh hưởng |
| :--- | :--- | :--- | :--- |
| Q1 | Đặt package ở `hpce_core/` (top-level) hay `shared/hpce_core/`? | **`hpce_core/` top-level** — chỉ cần 1 entry `sys.path` là repo root; PyInstaller `pathex` gọn; không cần namespace `shared` | Cấu trúc repo, docs |
| Q2 | Có giữ shim tương thích `pdf_overlay_tool/core/*.py` re-export? | **Không** — mọi caller đều trong repo, đã liệt kê đủ; shim chỉ tạo bản trùng mới | Độ sạch, thời gian |
| Q3 | Build EXE ngay trong Phase 1 hay để Phase 5? | **Ngay** — đây là chỗ dễ vỡ nhất khi tách package; phát hiện sớm rẻ hơn | +30 phút |
| Q4 | Có chuyển `test_overlay.py` vào `tests/` gốc? | **Không** — để Phase 2 gộp runner | Phạm vi |
| Q5 | Có đổi tên `cad_com_engine.py` → `engine.py` cho gọn? | **Không** — đổi tên làm mất blame, không có giá trị | Phạm vi |

---

## III. Tầng 3 — Plan (How)

### 3.1 Cấu trúc đích

```
D:\PhânTích& Update\
├── hpce_core\
│   ├── __init__.py
│   ├── overlay\
│   │   ├── __init__.py        # re-export API
│   │   ├── matcher.py         # ← pdf_overlay_tool/core/matcher.py
│   │   ├── aligner.py         # ← pdf_overlay_tool/core/aligner.py
│   │   └── engine.py          # ← pdf_overlay_tool/core/engine.py
│   ├── cad\
│   │   ├── __init__.py
│   │   ├── cad_com_engine.py  # ← CAD_Batch_PDF/cad_com_engine.py
│   │   └── pdf_merger.py      # ← CAD_Batch_PDF/pdf_merger.py
│   └── markup\
│       ├── __init__.py
│       ├── parsers.py         # ← HPCE_Markup_Consolidator/parsers.py
│       ├── consolidator.py    # ← HPCE_Markup_Consolidator/consolidator.py
│       └── excel_exporter.py  # ← HPCE_Markup_Consolidator/excel_exporter.py
├── HPCE_Engineering_Suite\    # module.py import hpce_core.*
├── CAD_Batch_PDF\             # app_gui.py import hpce_core.cad
├── pdf_overlay_tool\          # gui/app.py import hpce_core.overlay
└── HPCE_Markup_Consolidator\  # main.py + app_gui.py import hpce_core.markup
```

Sau khi move, các file sau bị **xóa hẳn**:
- `pdf_overlay_tool/core/` (4 file, gồm `__init__.py`)
- `CAD_Batch_PDF/cad_com_engine.py`, `CAD_Batch_PDF/pdf_merger.py`
- `HPCE_Markup_Consolidator/parsers.py`, `consolidator.py`, `excel_exporter.py`
- 8 file tương ứng trong `HPCE_Engineering_Suite/modules/mod_*/`

### 3.2 Hợp đồng API công khai

`hpce_core/overlay/__init__.py`:
```python
from .matcher import clean_drawing_name, find_drawing_pairs
from .aligner import align_drawings
from .engine import process_single_pair, combine_pdf_files
```

`hpce_core/cad/__init__.py`:
```python
from .cad_com_engine import (
    AutoCADBatchPlotter, find_accoreconsole_exe, get_autocad_plot_styles_dir,
    get_autocad_plotters_dir, list_available_ctb_files, list_available_pc3_files,
    list_paper_size_modes, ensure_custom_ctb_installed, should_skip_layout,
)
from .pdf_merger import merge_pdfs_with_bookmarks
```

`hpce_core/markup/__init__.py`:
```python
from .parsers import scan_review_folder
from .consolidator import consolidate_markups
from .excel_exporter import export_consolidation_to_excel
```

Không export `_escape_lisp_str` (private).

### 3.3 Bảng đổi import

| File | Cũ | Mới |
| :--- | :--- | :--- |
| `pdf_overlay_tool/gui/app.py` | `from core.matcher import find_drawing_pairs` | `from hpce_core.overlay import find_drawing_pairs` |
| `pdf_overlay_tool/gui/app.py` | `from core.engine import process_single_pair, combine_pdf_files` | `from hpce_core.overlay import process_single_pair, combine_pdf_files` |
| `pdf_overlay_tool/test_overlay.py` | `from core.matcher ...`, `from core.engine ...` | `from hpce_core.overlay import ...` |
| `HPCE_Engineering_Suite/modules/mod_pdf_overlay/module.py` | `from .matcher`, `from .engine` | `from hpce_core.overlay import ...` |
| `CAD_Batch_PDF/app_gui.py` | `from cad_com_engine import (...)`, `from pdf_merger import ...` | `from hpce_core.cad import (...)` |
| `HPCE_Engineering_Suite/modules/mod_cad_batch_plot/module.py` | `from .cad_com_engine`, `from .pdf_merger` | `from hpce_core.cad import ...` |
| `HPCE_Markup_Consolidator/main.py` | `from parsers ...`, `from consolidator ...`, `from excel_exporter ...` | `from hpce_core.markup import ...` |
| `HPCE_Markup_Consolidator/app_gui.py` | như trên | `from hpce_core.markup import ...` |
| `HPCE_Engineering_Suite/modules/mod_markup_consolidator/module.py` | `from .parsers`, `from .consolidator`, `from .excel_exporter` | `from hpce_core.markup import ...` |

### 3.4 Bootstrap đường dẫn (thêm vào entry point)

Mẫu chung, đặt **trước** mọi import nội bộ:

```python
REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if REPO_ROOT not in sys.path:
    sys.path.insert(0, REPO_ROOT)
```

Áp dụng cho:
- `HPCE_Engineering_Suite/main.py` (đã có `BASE_DIR` = suite → thêm parent)
- `HPCE_Engineering_Suite/tests/test_suite.py`, `test_renamer.py`, `test_gui_init.py`
- `pdf_overlay_tool/run_app.py`, `pdf_overlay_tool/test_overlay.py`
- `CAD_Batch_PDF/app_gui.py`
- `HPCE_Markup_Consolidator/main.py`, `HPCE_Markup_Consolidator/app_gui.py`

Lưu ý: dùng `__file__`, **không** dùng `os.getcwd()` (E3).

### 3.5 PyInstaller

**Spec Suite** (`HPCE_Engineering_Suite.spec`):
```python
import os
from PyInstaller.utils.hooks import collect_all, collect_submodules

REPO_ROOT = os.path.abspath(os.path.join(SPECPATH, '..'))
hiddenimports += collect_submodules('hpce_core')

a = Analysis(['main.py'], pathex=[REPO_ROOT], ...)
```

**Spec Overlay** (`PDF_Overlay_Tool.spec`): tương tự, `pathex=[REPO_ROOT]`.

**Hai file `.bat`** thêm:
```
--paths ".." --collect-submodules hpce_core
```
(Suite bắt buộc vì `modules/` là data; Overlay thêm để chắc chắn.)

### 3.6 Phương án đã cân nhắc

| PA | Mô tả | Ưu | Nhược | Kết luận |
| :--- | :--- | :--- | :--- | :--- |
| **A** | `hpce_core/` top-level + subpackage, sửa import, xóa bản trùng | 1 bản duy nhất; PyInstaller đơn giản; không shim | Phải sửa ~10 file import | **Chọn** |
| B | `shared/hpce_core/` (namespace lồng) | Khớp docs cũ | Thêm 1 tầng path; `shared` là tên chung dễ đụng | Loại |
| C | Giữ file tại chỗ + script sync sinh bản copy | Không sửa import | Vẫn có 2 bản trên đĩa; dễ sửa nhầm; sync trước mỗi build | Loại |
| D | Symlink/junction | Không copy | Windows cần quyền; git không bảo toàn; PyInstaller phức tạp | Loại |

### 3.7 Quyết định

Chọn **PA A**. Lý do: loại bỏ hẳn nguồn lỗi "sửa nhầm bản", không thêm cơ chế sinh
code, và đường đóng gói EXE rõ ràng nhất. Chi phí chỉ là sửa import một lần.

---

## IV. Tầng 4 — Tasks & Checklist

> **Cổng chặn:** chỉ bắt đầu T1 khi mục VII được duyệt.

### T0 — Bootstrap đường dẫn (không đổi logic)

- [x] Thêm `REPO_ROOT` vào 9 entry point như mục 3.4.
- [x] Thêm `_test_env/` vào `.gitignore`.
- [x] Chạy lại 3 test cũ → phải vẫn xanh (chưa move gì).

**Nghiệm thu bằng tiếng người:** "Mở app bằng 3 cách (Suite, Overlay, Markup) vẫn chạy
y như trước; git không thấy file lạ."

### T1 — Overlay → `hpce_core/overlay/`

- [x] `git mv pdf_overlay_tool/core/{matcher,aligner,engine}.py hpce_core/overlay/`
- [x] Tạo `hpce_core/__init__.py`, `hpce_core/overlay/__init__.py` (API mục 3.2).
- [x] Xóa `pdf_overlay_tool/core/__init__.py` + thư mục rỗng.
- [x] Sửa import: `gui/app.py`, `test_overlay.py`, `modules/mod_pdf_overlay/module.py`.
- [x] Xóa 3 file trùng trong `modules/mod_pdf_overlay/`.
- [x] Chạy `test_overlay.py` + `test_suite.py`.

**Nghiệm thu:** "Chạy overlay trên 2 PDF mẫu ra đúng 2 file đỏ + 1 file gộp có bookmark;
Suite vẫn nạp module Overlay."

### T2 — CAD → `hpce_core/cad/`

- [x] `git mv CAD_Batch_PDF/{cad_com_engine,pdf_merger}.py hpce_core/cad/`
- [x] Tạo `hpce_core/cad/__init__.py`.
- [x] Sửa import: `CAD_Batch_PDF/app_gui.py`, `modules/mod_cad_batch_plot/module.py`.
- [x] Xóa 2 file trùng trong `modules/mod_cad_batch_plot/`.
- [x] Import smoke + mở tab CAD trong Suite.

**Nghiệm thu:** "Mở tab In CAD, danh sách `.ctb`/`.pc3` vẫn hiện đúng; không cần AutoCAD
để test import."

### T3 — Markup → `hpce_core/markup/`

- [x] `git mv HPCE_Markup_Consolidator/{parsers,consolidator,excel_exporter}.py hpce_core/markup/`
- [x] Tạo `hpce_core/markup/__init__.py`.
- [x] Sửa import: `main.py`, `app_gui.py`, `modules/mod_markup_consolidator/module.py`.
- [x] Xóa 3 file trùng trong `modules/mod_markup_consolidator/`.
- [x] Chạy `py main.py --help` và import smoke.

**Nghiệm thu:** "Launcher `.exe` cũ vẫn gọi được `main.py --cli`; tab Tổng hợp ý kiến
vẫn render."

### T4 — Build & đóng gói

- [x] Cập nhật 2 `.spec` (`pathex`, `collect_submodules`).
- [x] Cập nhật 2 `.bat` (`--paths ".." --collect-submodules hpce_core`).
- [x] Xóa `dist/`, `build/`; build `--clean --noconfirm` cả 2.
- [x] Chạy EXE Suite (4 tab) + EXE Overlay (samples).

**Nghiệm thu:** "EXE trên Desktop mở được, không lỗi `ModuleNotFoundError`."

### T5 — Docs & chốt

- [x] Cập nhật `AGENTS.md`, `docs/COORDINATION.md`: `shared/hpce_core/` → `hpce_core/`.
- [x] Ghi handoff `docs/handoffs/2026-11-02-phase1-shared-core.md`.
- [x] `git status` sạch; tag `v1.1-shared-core`.

### Thứ tự commit (mỗi commit phải xanh)

1. `refactor(core): bootstrap repo root on all entry points`
2. `refactor(overlay): move logic to hpce_core.overlay`
3. `refactor(cad): move logic to hpce_core.cad`
4. `refactor(markup): move logic to hpce_core.markup`
5. `build: bundle hpce_core into suite and overlay executables`
6. `docs: record Phase 1 shared core migration`

---

## V. Tầng 5 — Verify & Rollback

### Lệnh kiểm chứng

```powershell
# 1. Import smoke từ 3 CWD
cd "D:\PhânTích& Update"
py -c "from hpce_core.overlay import find_drawing_pairs, process_single_pair, combine_pdf_files; from hpce_core.cad import AutoCADBatchPlotter, merge_pdfs_with_bookmarks; from hpce_core.markup import scan_review_folder, consolidate_markups, export_consolidation_to_excel; print('imports OK')"

cd HPCE_Engineering_Suite
py -c "import sys; sys.path.insert(0, '..'); from hpce_core.overlay import find_drawing_pairs; print('suite cwd OK')"
py tests\test_suite.py
py tests\test_renamer.py

cd ..\pdf_overlay_tool
py test_overlay.py
```

### Bằng chứng phải lưu

- Log 3 test (Suite, Renamer, Overlay).
- Output `Get-FileHash` so sánh overlay trước/sau (AC10).
- Ảnh chụp 4 tab Suite + EXE chạy từ Desktop.
- Danh sách file sau move (`git status`, `git log --stat`).

### Rollback

| Mức | Cách làm |
| :--- | :--- |
| 1 commit | `git revert <sha>` |
| Toàn Phase | `git reset --hard v1.0-baseline` (đã có tag) |
| Chỉ EXE | Dùng lại `dist/` cũ; source không đổi |

---

## VI. Rủi ro

| Rủi ro | Xác suất | Tác động | Giảm thiểu |
| :--- | :--- | :--- | :--- |
| PyInstaller không thấy `hpce_core` trong module động | Cao | EXE crash | `collect_submodules` + build test (T4) |
| Sót import cũ | Trung bình | `ModuleNotFoundError` | `rg` toàn repo (AC2) + test |
| Move làm mất blame | Thấp | Khó truy vết | `git mv` |
| Đường dẫn Unicode làm hỏng build | Thấp | Build fail | Test build thật tại `D:\PhânTích& Update` |
| Test overlay chậm/lâu | Trung bình | Mất thời gian | DPI 150, samples nhỏ |
| Sửa nhầm `main.py` (2 file cùng tên) | Trung bình | Hỏng launcher | Dùng đường dẫn tuyệt đối trong task |

---

## VII. Duyệt (Tầng 4 gate)

Đánh dấu để tôi bắt đầu code:

- [x] **Q1:** Dùng `hpce_core/` top-level (thay vì `shared/hpce_core/`).
- [x] **Q2:** Không giữ shim tương thích, xóa hẳn bản cũ.
- [x] **Q3:** Build lại 2 EXE ngay trong Phase 1.
- [x] **Q4:** Giữ `test_overlay.py` tại chỗ, gộp runner ở Phase 2.
- [x] **Q5:** Không đổi tên file logic.
- [x] **Duyệt toàn bộ Task T0–T5 và thứ tự commit.**

Sau khi duyệt, tôi thực thi đúng thứ tự T0 → T5, dừng lại báo kết quả sau mỗi commit.
