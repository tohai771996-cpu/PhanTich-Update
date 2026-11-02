# AGENTS.md — Luật làm việc trong repo này

Repo: `PhanTich-Update` (D:\PhânTích& Update)
Chủ sở hữu: Hai To (HPCE Pty Ltd)

## 1. Hiến pháp

`GEMINI.md` là hiến pháp kỹ thuật của dự án. Mọi agent (Gemini/Antigravity, OpenCode)
phải tuân thủ:

- Quy trình **Spec-Driven Development 5 tầng** (Constitution → Spec → Plan → Tasks → Implement & Verify).
- **Cổng chặn Tầng 4:** không viết code khi người dùng chưa duyệt Plan + Task List.
- 20 bài học thực chiến ở Mục II `GEMINI.md` (Revit API, pyRevit, WPF).

Chỉ Gemini/Antigravity được ghi thêm bài học vào Mục II `GEMINI.md`.
OpenCode đề xuất qua `docs/handoffs/`, không sửa trực tiếp.

## 2. Phân vai

| Vùng | Chủ trì |
| :--- | :--- |
| pyRevit tool `Z:\...\HT Tool.extension`, Revit MCP, AutoCAD MCP | Gemini |
| `GEMINI.md` Mục II, 7 skill Revit | Gemini |
| `HPCE_Engineering_Suite/` (core, gui, modules), test, build EXE | OpenCode |
| `CAD_Batch_PDF/`, `pdf_overlay_tool/`, `HPCE_Markup_Consolidator/` | OpenCode |
| `docs/specs`, `docs/handoffs`, `docs/COORDINATION.md`, git | OpenCode |

## 3. Luật phối hợp

1. **Một file — một người viết.** Claim trong `docs/COORDINATION.md` trước khi sửa.
2. **Spec trước, code sau.** Task > 30 phút phải có file trong `docs/specs/`.
3. **Nhánh riêng:** `oc/<task>` hoặc `gemini/<task>`; không commit thẳng `main`.
4. **Không nhân bản logic.** Code dùng chung nằm ở `hpce_core/` (Phase 1: `overlay/`, `cad/`, `markup/`).
5. **Definition of Done:** test xanh + bằng chứng + docs cập nhật + không lệch bản trùng.

## 4. Lệnh kiểm chứng

```powershell
cd HPCE_Engineering_Suite
py tests\test_suite.py
py tests\test_renamer.py
py tests\test_gui_init.py   # cần desktop, mở GUI thật
```

## 5. Bàn giao

Mỗi task kết thúc bằng một file `docs/handoffs/YYYY-MM-DD-<task>.md` gồm 6 mục:
Task / File đã sửa / Quyết định & lý do / Bằng chứng / Vấn đề mở / Việc tiếp theo.
