# Handoff — Phase 0: Đóng băng baseline

Ngày: 2026-11-02
Agent: OpenCode

## Task
Đóng băng toàn bộ mã nguồn hiện có thành baseline có thể rollback; dọn rác build;
tách token GitHub khỏi remote; thiết lập giao thức phối hợp với Gemini.

## File đã sửa
- `.gitignore` — chặn `build/`, `dist/`, `*.exe` (trừ 2 launcher nhỏ), `*.log`,
  `suite_config.json`, `CAD_Batch_PDF/config.json`, output overlay.
- `AGENTS.md` — luật chung, phân vai, cổng SDD Tầng 4.
- `docs/README.md`, `docs/COORDINATION.md` — bảng claim + trạng thái phase.
- Xóa `MainWindow.xaml` ở root (bản stale, khác bản trong `HPCE_Markup_Consolidator/`).

## Quyết định & lý do
- **Suite là nguồn chân lý**, 3 tool standalone sẽ chuyển sang import `shared/hpce_core/`
  ở Phase 1 — loại bỏ 8 file trùng byte-for-byte.
- **Runtime config không commit** vì chứa đường dẫn máy cá nhân và bị test ghi đè.
- **Giữ 2 launcher `.exe` 40 KB** để các file `.bat` vẫn chạy sau khi clone.
- **Remote sạch token**: đổi về URL HTTPS thường. Chưa push vì token cũ cần rotate.

## Bằng chứng
- `git status` sạch; 83 file tracked; blob lớn nhất 40.5 KB.
- `git ls-files` không còn `dist/`, `build/`, log hay config cá nhân.
- `py tests\test_suite.py` → `SUITE ARCHITECTURE VERIFICATION PASSED!` (4 module).
- `py tests\test_renamer.py` → `PASSED 100%`.
- Tag: `v1.0-baseline`.

## Vấn đề mở
- ⚠️ Token GitHub cũ từng nằm plaintext trong `.git/config` → **phải rotate trên GitHub**.
- Chưa push baseline (chờ token mới / `gh auth login`).
- `test_gui_init.py` chưa chạy trong phiên này (cần desktop tương tác).

## Việc tiếp theo
1. User rotate token + `gh auth login`, sau đó `git push origin main --tags`.
2. Viết `docs/specs/001-shared-core.md` (Phase 1) trình duyệt Tầng 4.
3. Phase 2: test overlay / CAD dry-run / markup fixtures.
