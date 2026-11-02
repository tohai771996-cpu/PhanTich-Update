# docs/

Tài liệu điều phối và đặc tả dùng chung cho mọi agent làm việc trong repo.

```
docs/
├── COORDINATION.md   # bảng claim file + trạng thái phase + xung đột
├── specs/            # đặc tả SDD 5 tầng (nguồn chân lý của từng task)
├── handoffs/         # bàn giao 6 mục sau mỗi task
└── lessons/          # mirror bài học từ GEMINI.md Mục II (chỉ đọc)
```

Quy tắc:
- Spec đặt tên `NNN-<slug>.md`, đánh số tăng dần.
- Handoff đặt tên `YYYY-MM-DD-<task>.md`.
- Không chứa token, mật khẩu, đường dẫn máy cá nhân trong tài liệu commit.
