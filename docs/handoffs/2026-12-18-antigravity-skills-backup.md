# Handoff: Backup & Đồng bộ Custom Antigravity Skills lên `PhanTich-Update`

- **Ngày:** 2026-12-18
- **Người thực hiện:** Gemini / Antigravity
- **Nhánh:** `gemini/antigravity-skills-backup`

---

## 1. Task
Đưa toàn bộ custom rules, standalone skills và các bản nâng cấp chọn lọc của plugin skills trong `C:\Users\HAI\.gemini\config\` lên GitHub thông qua repo Private `PhanTich-Update` theo cách an toàn (chỉ lưu nội dung skill/rules + script sync/restore 1-click, loại bỏ hoàn toàn file runtime và thông tin nhạy cảm).

## 2. File đã tạo / sửa
- `d:\PhânTích& Update\tools\antigravity_skills_backup\README.md` *(Hướng dẫn sync & restore)*
- `d:\PhânTích& Update\tools\antigravity_skills_backup\sync_backup.ps1` *(Đồng bộ `97` file từ `$env:USERPROFILE\.gemini\config` vào repo, bỏ qua `__pycache__` / `*.pyc`)*
- `d:\PhânTích& Update\tools\antigravity_skills_backup\restore.ps1` *(Khôi phục về `$env:USERPROFILE\.gemini\config`, hỗ trợ `-WhatIf` và tự điều chỉnh user path trong `ui-ux-pro-max/SKILL.md`)*
- `d:\PhânTích& Update\tools\antigravity_skills_backup\rules\` *(2 files: `AGENTS.md`, `SOUL.md`)*
- `d:\PhânTích& Update\tools\antigravity_skills_backup\skills\` *(13 standalone skills: `revit-*`, `archive-old-revisions`, `spec-driven-development`, `ponytail*`, `doubt-driven-development`, `source-driven-development`, `interview-me`)*
- `d:\PhânTích& Update\tools\antigravity_skills_backup\plugin_overrides\` *(Bản nâng cấp `ui-ux-pro-max` 23 stacks & 6 skill Superpowers `v7.1.0`)*
- `d:\PhânTích& Update\docs\handoffs\2026-12-18-antigravity-skills-backup.md` *(Handoff này)*

## 3. Quyết định & Lý do
- Không biến `C:\Users\HAI\.gemini\config\` thành git repo trực tiếp vì có `5,352` file (`82.28 MB`) gồm `config.json`, `mcp_config.json`, `projects/`, `sidecars/`, `node_modules/` và gần 20 plugin Marketplace mặc định.
- Chỉ đưa `97` file custom/override (~`3.67 MB` trước nén) kèm script PowerShell để di chuyển máy mượt mà trong một thao tác.

## 4. Bằng chứng kiểm thử
- Secret scan regex (`ghp_`, `sk-`, `AIza`, `xoxb-`) trên toàn bộ `97` file nguồn và thư mục backup: `0` phát hiện rò rỉ.
- Chạy `sync_backup.ps1`: sao chép sạch `97` file vào `tools/antigravity_skills_backup/`.
- Chạy `restore.ps1 -ConfigRoot <temp_dir>`: khôi phục đủ `97` file, tự động cập nhật đường dẫn user profile mới (`ADAPTED_PATH=True`).
- Chạy `HPCE_Engineering_Suite\tests\test_suite.py` và `test_renamer.py`: pass (`exit 0`).

## 5. Vấn đề mở
- Khi sang máy mới cần cài trước `antigravity-kit-plugin` và `elite-workflows-and-taste` từ Plugins Manager trước khi chạy `restore.ps1` (hoặc script cảnh báo rõ nếu chưa cài).

## 6. Việc tiếp theo
- Mỗi khi thêm/sửa skill dưới `C:\Users\HAI\.gemini\config\`, chạy `.\tools\antigravity_skills_backup\sync_backup.ps1` rồi commit & push nhánh lên GitHub.
