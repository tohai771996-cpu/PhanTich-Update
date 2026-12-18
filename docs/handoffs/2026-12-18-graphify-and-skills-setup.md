# Handoff: Cài đặt Graphify cho `PhanTich-Update` & Chọn lọc Skill từ GitHub

- **Ngày:** 2026-12-18
- **Người thực hiện:** Gemini / Antigravity
- **Nhánh:** `gemini/graphify-and-skills-setup`

---

## 1. Task
1. Khảo sát 5 repo mã nguồn mở (`DietrichGebert/ponytail`, `nextlevelbuilder/ui-ux-pro-max-skill`, `Graphify-Labs/graphify`, `addyosmani/agent-skills`, `obra/superpowers`) và chỉ lấy đúng phần bổ trợ thực chất, không gây trùng lặp skill hay đè `GEMINI.md`.
2. Cấu hình **`graphifyy` (`0.9.130`)** ở phạm vi dự án (`--project`) cho `PhanTich-Update`, loại trừ `graphify-out/` khỏi Git và build thử đồ thị AST local (0 LLM token).

## 2. File đã tạo / sửa
- `d:\PhânTích& Update\.gitignore` *(Thêm `graphify-out/`)*
- `d:\PhânTích& Update\.agents\skills\graphify\...` *(Cài bằng `graphify install --project --platform antigravity-windows`)*
- `d:\PhânTích& Update\docs\handoffs\2026-12-18-graphify-and-skills-setup.md` *(Handoff này)*
- *(Ngoài repo, lưu ở cấu hình Antigravity máy local `C:\Users\HAI\.gemini\config\`):*
  - Cài thêm 6 skill lẻ vào `skills/`: `ponytail`, `ponytail-audit`, `ponytail-review`, `doubt-driven-development`, `source-driven-development`, `interview-me`.
  - Nâng cấp tại chỗ trong `plugins/antigravity-kit-plugin/skills/`: `ui-ux-pro-max` (bổ sung `wpf.csv`, `pyside6-qss.csv`, 23 stacks).
  - Nâng cấp tại chỗ 6 skill Superpowers trong `plugins/elite-workflows-and-taste/skills/`: `brainstorming`, `subagent-driven-development`, `executing-plans`, `writing-plans`, `finishing-a-development-branch`, `using-git-worktrees`.

## 3. Quyết định & Lý do
- Dùng `graphify extract . --code-only` + `graphify cluster-only . --no-label` chỉ cho `PhanTich-Update` vì kiến trúc nhiều lớp (`HPCE_Engineering_Suite` → `hpce_core`, `CAD_Batch_PDF`, `HPCE_Markup_Consolidator`); giữ `graphify-out/` local trong `.gitignore` để không tạo diff rác trên GitHub.
- Không bật `graphify` cho `HT Tool.extension` (IronPython 2.7 / XAML động ít kết nối AST tĩnh).
- Không cài đè plugin full từ `addyosmani/agent-skills` hay `obra/superpowers` để tránh trùng tên `spec-driven-development` và 12 skill đã có sẵn.

## 4. Bằng chứng kiểm thử
- `graphify extract . --code-only` + `cluster-only . --no-label` trên `PhanTich-Update`: quét `46` file code → `445` nodes, `937` edges (`92%` EXTRACTED / `8%` INFERRED), `20` communities (`0` LLM token); `graphify benchmark` đo giảm `18.4x` token/query.
- `HPCE_Engineering_Suite\tests\test_suite.py` & `test_renamer.py`: pass (`exit 0`).

## 5. Vấn đề mở
- Các skill toàn cục dưới `C:\Users\HAI\.gemini\config\` không nằm trong git repo (chỉ lưu local trên máy).

## 6. Việc tiếp theo
- Chạy `graphify update .` trong `d:\PhânTích& Update` sau mỗi đợt sửa code để làm mới đồ thị local.
- Mở phiên chat Antigravity mới để nạp danh sách skill mới & các skill vừa nâng cấp.
