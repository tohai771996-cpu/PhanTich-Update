# COORDINATION — Bảng điều phối Gemini ↔ OpenCode

Cập nhật lần cuối: 2026-11-02
Trạng thái: **Phase 1 — `hpce_core` dùng chung hoàn tất (tag `v1.1-shared-core`)**

## 1. Bảng claim file (điền trước khi sửa)

| File / thư mục | Agent | Task | Trạng thái | Bắt đầu | Kết thúc |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `RevitAddins/HT.PrecastModel/`, `docs/specs/003-precast-model-csharp.md`, `docs/handoffs/2026-12-30-precast-model-csharp.md` | Gemini | Chuyển đổi tool `Precast Model` sang C# Revit Add-in | `done` | 2026-12-30 | 2026-12-30 |

Quy ước trạng thái: `claimed` → `in-progress` → `review` → `done`.

## 2. Vùng sở hữu

| Vùng | Chủ trì | Được đọc | Được ghi |
| :--- | :--- | :--- | :--- |
| `HPCE_Engineering_Suite/` | OpenCode | Gemini | OpenCode |
| `CAD_Batch_PDF/`, `pdf_overlay_tool/`, `HPCE_Markup_Consolidator/` | OpenCode | Gemini | OpenCode |
| `hpce_core/` (Phase 1) | OpenCode | Gemini | OpenCode |
| `GEMINI.md` (Mục II) | Gemini | OpenCode | Gemini |
| 7 skill Revit (`~/.gemini/config/skills`) | Gemini | OpenCode | Gemini |
| `docs/specs/`, `docs/handoffs/` | Cả hai | Cả hai | Người tạo spec/handoff |
| `AGENTS.md`, `.gitignore`, git tags | OpenCode | Gemini | OpenCode |

## 3. Trạng thái các phase

| Phase | Nội dung | Chủ trì | Trạng thái |
| :--- | :--- | :--- | :--- |
| 0 | Đóng băng baseline, gitignore, tách token | OpenCode | ✅ done |
| 1 | Tách `hpce_core/`, bỏ 8 file trùng | OpenCode | ✅ done (tag `v1.1-shared-core`) |
| 2 | Lấp lỗ hổng test (overlay, CAD plot, markup) | OpenCode | ⏳ |
| 3 | Track Revit: áp dụng rule 17–20 | Gemini | ⏳ |
| 4 | Module `mod_revit_bridge` gọi Revit MCP | Cả hai | ⏳ |
| 5 | Release, version, changelog | OpenCode | ⏳ |

## 4. Giao thức bàn giao

Mỗi task tạo `docs/handoffs/YYYY-MM-DD-<task>.md`:

```markdown
## Task
## File đã sửa
## Quyết định & lý do
## Bằng chứng (test log / ID Revit / ảnh)
## Vấn đề mở
## Việc tiếp theo
```

## 5. Xung đột đã biết

| Điểm nóng | Rủi ro | Cách xử lý |
| :--- | :--- | :--- |
| 8 file logic trùng giữa tool standalone và `modules/` | Sửa 1 bên, bên kia lệch | Đã gộp vào `hpce_core/` ở Phase 1 |
| `MainWindow.xaml` root vs `HPCE_Markup_Consolidator/` | Sửa nhầm bản stale | Đã xóa bản root ở Phase 0 |
| `GEMINI.md` Mục II | Hai agent cùng ghi → conflict | Chỉ Gemini ghi |
| `dist/`, `build/` (~382 MB) | Repo phình, push chậm | Đã ignore |
| Runtime config chứa đường dẫn cá nhân | Lộ thông tin máy | Đã ignore |
