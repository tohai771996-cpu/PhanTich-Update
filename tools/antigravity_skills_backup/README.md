# Antigravity Custom Skills & Rules Backup

Thư mục này lưu bản sao sạch (không chứa `config.json`, `mcp_config.json`, `projects/`, `node_modules/` hay plugin mặc định từ Marketplace) cho toàn bộ custom rules & skills của Antigravity tại `C:\Users\HAI\.gemini\config\`:

- `rules/` — `AGENTS.md`, `SOUL.md`
- `skills/` — Toàn bộ **13 standalone skills** (`revit-*`, `archive-old-revisions`, `spec-driven-development`, `ponytail*`, `doubt-driven-development`, `source-driven-development`, `interview-me`)
- `plugin_overrides/` — Bản nâng cấp chọn lọc của:
  - `antigravity-kit-plugin/skills/ui-ux-pro-max` (bản mới 23 stacks gồm `wpf.csv`, `pyside6-qss.csv`)
  - `elite-workflows-and-taste/skills/` (`brainstorming`, `subagent-driven-development`, `executing-plans`, `writing-plans`, `finishing-a-development-branch`, `using-git-worktrees` bản Superpowers `v7.1.0`)

## Cách dùng

- **Cập nhật backup từ máy hiện tại:**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\antigravity_skills_backup\sync_backup.ps1
  ```
- **Khôi phục sang máy mới (chạy thử bằng `-WhatIf` trước nếu muốn kiểm tra):**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\antigravity_skills_backup\restore.ps1 -WhatIf
  powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\antigravity_skills_backup\restore.ps1
  ```
  *(Lưu ý: với 2 thư mục trong `plugin_overrides/`, hãy cài plugin `antigravity-kit-plugin` và `elite-workflows-and-taste` trên máy mới trước khi chạy `restore.ps1`.)*
