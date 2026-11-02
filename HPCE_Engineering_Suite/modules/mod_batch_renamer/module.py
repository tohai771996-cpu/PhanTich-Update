# -*- coding: utf-8 -*-
"""
module.py - Module Đổi Tên Bản Vẽ Hàng Loạt (Batch Drawing Renamer) cho HPCE Engineering Suite.
Hỗ trợ: Prefix, Suffix, Tìm & Thay thế nội dung, và Tự động trích xuất thông tin từ Title Block PDF.
"""
import os
import re
import shutil
from tkinter import messagebox
import customtkinter as ctk

from core.base_module import BaseModule
from gui.widgets import FolderPicker, ConsoleLog, CardFrame, StatusBadge
from gui.theme import Theme
from .title_block_extractor import extract_title_block_info

class BatchRenamerModule(BaseModule):
    module_id = "batch_renamer"
    title = "Đổi Tên Bản Vẽ (Renamer)"
    icon = "🏷️"
    description = "Đổi tên bản vẽ hàng loạt: Thêm Prefix, Suffix, Tìm & Thay thế, Trích xuất Title Block PDF"
    order = 40

    def __init__(self, app_context):
        super().__init__(app_context)
        self.files_data = []  # List of dicts: {'path', 'orig_name', 'ext', 'new_name', 'extracted_no', 'extracted_title'}
        self.file_checkboxes = []
        self.rename_history = []  # Lưu lịch sử để Undo: [(old_path, new_path), ...]

    def create_view(self, parent):
        self.main_frame = ctk.CTkFrame(parent, fg_color="transparent")
        self.main_frame.grid_columnconfigure(0, weight=6)
        self.main_frame.grid_columnconfigure(1, weight=4)
        self.main_frame.grid_rowconfigure(0, weight=1)

        # CỘT TRÁI: Thư mục & Bảng xem trước đổi tên
        left_col = ctk.CTkFrame(self.main_frame, corner_radius=Theme.RADIUS_CARD, fg_color=Theme.BG_CARD, border_color=Theme.BORDER, border_width=1)
        left_col.grid(row=0, column=0, sticky="nsew", padx=(0, 8), pady=0)
        left_col.grid_rowconfigure(2, weight=1)
        left_col.grid_columnconfigure(0, weight=1)

        # 1. Chọn thư mục
        folder_card = CardFrame(left_col, title="THƯ MỤC BẢN VẼ", subtitle="Chọn thư mục chứa các bản vẽ cần đổi tên", fg_color="transparent", border_width=0)
        folder_card.pack(fill="x", padx=14, pady=(10, 4))

        self.picker_dir = FolderPicker(
            folder_card,
            label_text="Thư mục bản vẽ (PDF, DWG,...):",
            placeholder="Chọn thư mục chứa bản vẽ...",
            on_change=lambda _: self._scan_files()
        )
        self.picker_dir.pack(fill="x", pady=3)

        # Lọc đuôi file
        filter_row = ctk.CTkFrame(folder_card, fg_color="transparent")
        filter_row.pack(fill="x", pady=4)
        lbl_filt = ctk.CTkLabel(filter_row, text="Định dạng quét:", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_filt.pack(side="left", padx=(0, 8))
        self.seg_filter = ctk.CTkSegmentedButton(filter_row, values=["*.pdf", "*.dwg", "Tất cả file"], corner_radius=6, command=lambda _: self._scan_files())
        self.seg_filter.set("*.pdf")
        self.seg_filter.pack(side="left", fill="x", expand=True)

        btn_scan = ctk.CTkButton(
            folder_card, 
            text="🔍 QUÉT BẢN VẼ TRONG THƯ MỤC", 
            height=36,
            corner_radius=Theme.RADIUS_BTN,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"), 
            fg_color=Theme.SUCCESS, 
            hover_color=Theme.SUCCESS_HOVER,
            command=self._scan_files
        )
        btn_scan.pack(fill="x", pady=(10, 6))

        # 2. Bảng xem trước tên mới trực tiếp
        header_table = ctk.CTkFrame(left_col, fg_color="transparent")
        header_table.pack(fill="x", padx=14, pady=(6, 4))

        self.lbl_summary = ctk.CTkLabel(
            header_table, 
            text="Danh sách file: Chưa quét", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
            text_color=Theme.TEXT_MAIN
        )
        self.lbl_summary.pack(side="left")

        btn_toggle = ctk.CTkButton(
            header_table, 
            text="Chọn tất cả", 
            width=75, 
            height=24, 
            corner_radius=4,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11), 
            fg_color=Theme.BG_SIDEBAR_HOVER,
            hover_color=Theme.BORDER,
            text_color=Theme.TEXT_MAIN,
            command=self._toggle_select_all
        )
        btn_toggle.pack(side="right")

        self.table_scroll = ctk.CTkScrollableFrame(
            left_col, 
            fg_color=Theme.BG_CARD_INNER,
            corner_radius=6
        )
        self.table_scroll.pack(fill="both", expand=True, padx=14, pady=(0, 14))

        # CỘT PHẢI: Quy tắc đổi tên & Thực thi
        right_col = ctk.CTkFrame(self.main_frame, corner_radius=Theme.RADIUS_CARD, fg_color=Theme.BG_CARD, border_color=Theme.BORDER, border_width=1)
        right_col.grid(row=0, column=1, sticky="nsew", padx=(8, 0), pady=0)
        right_col.grid_rowconfigure(3, weight=1)
        right_col.grid_columnconfigure(0, weight=1)

        # Rules Card
        rules_card = CardFrame(right_col, title="QUY TẮC ĐỔI TÊN", subtitle="Thiết lập tiền tố, hậu tố và chuỗi thay thế", fg_color="transparent", border_width=0)
        rules_card.pack(fill="x", padx=14, pady=(10, 4))

        # Tiền tố (Prefix)
        lbl_pfx = ctk.CTkLabel(rules_card, text="Thêm Tiền Tố (Prefix ở đầu tên):", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_pfx.pack(anchor="w", pady=(2, 1))
        self.entry_prefix = ctk.CTkEntry(rules_card, placeholder_text="Ví dụ: HPCE_  hoặc  REV-B_", height=30, corner_radius=Theme.RADIUS_INPUT, border_color=Theme.BORDER, font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12))
        self.entry_prefix.pack(fill="x", pady=(0, 6))
        self.entry_prefix.bind("<KeyRelease>", lambda _: self._update_preview())

        # Hậu tố (Suffix)
        lbl_sfx = ctk.CTkLabel(rules_card, text="Thêm Hậu Tố (Suffix ở cuối tên):", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_sfx.pack(anchor="w", pady=(2, 1))
        self.entry_suffix = ctk.CTkEntry(rules_card, placeholder_text="Ví dụ: _APPROVED  hoặc  _FINAL", height=30, corner_radius=Theme.RADIUS_INPUT, border_color=Theme.BORDER, font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12))
        self.entry_suffix.pack(fill="x", pady=(0, 6))
        self.entry_suffix.bind("<KeyRelease>", lambda _: self._update_preview())

        # Tìm & Thay thế (Search & Replace)
        lbl_rep = ctk.CTkLabel(rules_card, text="Tìm & Thay Thế Trong Tên:", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_rep.pack(anchor="w", pady=(6, 2))

        find_row = ctk.CTkFrame(rules_card, fg_color="transparent")
        find_row.pack(fill="x", pady=2)
        ctk.CTkLabel(find_row, text="Tìm chuỗi:", width=75, anchor="w", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11), text_color=Theme.TEXT_MUTED).pack(side="left")
        self.entry_find = ctk.CTkEntry(find_row, placeholder_text="Chuỗi cần thay thế...", height=28, corner_radius=Theme.RADIUS_INPUT, border_color=Theme.BORDER, font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11))
        self.entry_find.pack(side="left", fill="x", expand=True)
        self.entry_find.bind("<KeyRelease>", lambda _: self._update_preview())

        rep_row = ctk.CTkFrame(rules_card, fg_color="transparent")
        rep_row.pack(fill="x", pady=2)
        ctk.CTkLabel(rep_row, text="Đổi thành:", width=75, anchor="w", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11), text_color=Theme.TEXT_MUTED).pack(side="left")
        self.entry_replace = ctk.CTkEntry(rep_row, placeholder_text="Chuỗi mới (để trống nếu muốn xóa)...", height=28, corner_radius=Theme.RADIUS_INPUT, border_color=Theme.BORDER, font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11))
        self.entry_replace.pack(side="left", fill="x", expand=True)
        self.entry_replace.bind("<KeyRelease>", lambda _: self._update_preview())

        # Trích xuất Title Block PDF
        self.sw_tb = ctk.CTkSwitch(
            rules_card, 
            text="Tự động đọc số hiệu từ Title Block PDF",
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12),
            command=self._on_title_block_toggle
        )
        self.sw_tb.pack(anchor="w", pady=(8, 4))

        # Chữ hoa / chữ thường
        lbl_case = ctk.CTkLabel(rules_card, text="Định dạng chữ:", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_case.pack(anchor="w", pady=(4, 1))
        self.seg_case = ctk.CTkSegmentedButton(
            rules_card, 
            values=["Giữ nguyên", "IN HOA", "in thường"], 
            corner_radius=6,
            command=lambda _: self._update_preview()
        )
        self.seg_case.set("Giữ nguyên")
        self.seg_case.pack(fill="x", pady=(0, 6))

        # Nút Đổi tên & Nút Undo
        action_row = ctk.CTkFrame(right_col, fg_color="transparent")
        action_row.pack(fill="x", padx=14, pady=(8, 4))

        self.btn_run = ctk.CTkButton(
            action_row, 
            text="🚀 BẮT ĐẦU ĐỔI TÊN HÀNG LOẠT", 
            height=42,
            corner_radius=Theme.RADIUS_BTN,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=13, weight="bold"), 
            fg_color=Theme.PRIMARY, 
            hover_color=Theme.PRIMARY_HOVER,
            command=self._execute_rename
        )
        self.btn_run.pack(side="left", fill="x", expand=True, padx=(0, 6))

        self.btn_undo = ctk.CTkButton(
            action_row, 
            text="↩️ Hoàn tác (Undo)", 
            width=130, 
            height=42,
            corner_radius=Theme.RADIUS_BTN,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"), 
            fg_color=Theme.WARNING, 
            hover_color=Theme.WARNING_HOVER,
            state="disabled", 
            command=self._execute_undo
        )
        self.btn_undo.pack(side="right")

        # Console Log
        self.console = ConsoleLog(right_col, height=180)
        self.console.pack(fill="both", expand=True, padx=14, pady=(4, 14))

        return self.main_frame

    def _toggle_select_all(self):
        if not self.file_checkboxes: return
        any_unsel = any(var.get() == 0 for var, _ in self.file_checkboxes)
        new_val = 1 if any_unsel else 0
        for var, _ in self.file_checkboxes:
            var.set(new_val)

    def _scan_files(self):
        target_dir = self.picker_dir.get_path()
        if not os.path.isdir(target_dir):
            return

        filt = self.seg_filter.get()
        if "*.pdf" in filt:
            valid_exts = (".pdf",)
        elif "*.dwg" in filt:
            valid_exts = (".dwg",)
        else:
            valid_exts = None

        files = []
        for f in os.listdir(target_dir):
            if f.startswith("~$"): continue
            fp = os.path.join(target_dir, f)
            if os.path.isfile(fp):
                ext = os.path.splitext(f)[1].lower()
                if valid_exts is None or ext in valid_exts:
                    name_no_ext, _ = os.path.splitext(f)
                    files.append({
                        "path": fp,
                        "orig_name": f,
                        "base_name": name_no_ext,
                        "ext": ext,
                        "new_name": f,
                        "tb_no": "",
                        "tb_title": ""
                    })

        self.files_data = files
        self.console.log(f"Đã quét thư mục: Tìm thấy {len(files)} bản vẽ.")
        self.lbl_summary.configure(text=f"Tìm thấy: {len(files)} bản vẽ")

        # Đọc Title block nếu switch đang bật
        if self.sw_tb.get() == 1:
            self._read_title_blocks()

        self._update_preview()

    def _on_title_block_toggle(self):
        if self.sw_tb.get() == 1:
            self._read_title_blocks()
        self._update_preview()

    def _read_title_blocks(self):
        self.console.log("Đang đọc Title Block từ các file PDF...")
        for item in self.files_data:
            if item["ext"] == ".pdf" and not item["tb_no"]:
                s_no, s_title = extract_title_block_info(item["path"])
                item["tb_no"] = s_no
                item["tb_title"] = s_title
                if s_no:
                    self.console.log(f"  -> {item['orig_name']}: Tìm thấy số hiệu '{s_no}'")

    def _compute_new_name(self, item):
        prefix = self.entry_prefix.get()
        suffix = self.entry_suffix.get()
        find_str = self.entry_find.get()
        replace_str = self.entry_replace.get()
        use_tb = self.sw_tb.get() == 1
        case_mode = self.seg_case.get()

        # Nếu dùng Title Block và có tìm thấy số hiệu
        if use_tb and item.get("tb_no"):
            base = item["tb_no"]
            if item.get("tb_title"):
                base = f"{base} - {item['tb_title']}"
        else:
            base = item["base_name"]

        # Tìm & thay thế
        if find_str:
            base = base.replace(find_str, replace_str)

        # Ghép Prefix & Suffix
        new_base = f"{prefix}{base}{suffix}"

        # Chữ hoa / thường
        if case_mode == "IN HOA":
            new_base = new_base.upper()
        elif case_mode == "in thường":
            new_base = new_base.lower()

        return f"{new_base}{item['ext']}"

    def _update_preview(self):
        for w in self.table_scroll.winfo_children():
            w.destroy()
        self.file_checkboxes = []

        if not self.files_data:
            ctk.CTkLabel(self.table_scroll, text="Chưa có bản vẽ nào được chọn.", text_color="gray").pack(pady=20)
            return

        for item in self.files_data:
            new_name = self._compute_new_name(item)
            item["new_name"] = new_name

            row = ctk.CTkFrame(self.table_scroll, fg_color=("gray95", "gray20"), corner_radius=6)
            row.pack(fill="x", padx=4, pady=3)

            var = ctk.IntVar(value=1)
            self.file_checkboxes.append((var, item))

            ctk.CTkCheckBox(row, text="", variable=var, width=24).pack(side="left", padx=(8, 4), pady=6)

            # Màu sắc cảnh báo nếu tên thay đổi
            is_changed = (new_name != item["orig_name"])
            change_color = ("#0066CC", "#4DA3FF") if is_changed else ("gray40", "gray70")

            info = f"{item['orig_name']}\n➔ {new_name}"
            lbl = ctk.CTkLabel(row, text=info, justify="left", font=ctk.CTkFont(size=11, weight="bold" if is_changed else "normal"), text_color=change_color)
            lbl.pack(side="left", padx=4, pady=4, fill="x", expand=True)

    def _execute_rename(self):
        selected = [item for var, item in self.file_checkboxes if var.get() == 1]
        if not selected:
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn ít nhất 1 file để đổi tên!")
            return

        # Lọc các file có tên mới khác tên cũ
        to_rename = [item for item in selected if item["orig_name"] != item["new_name"]]
        if not to_rename:
            messagebox.showinfo("Thông báo", "Tên mới giống hệt tên cũ, không có file nào cần đổi.")
            return

        ans = messagebox.askyesno("Xác nhận", f"Bạn có chắc chắn muốn đổi tên {len(to_rename)} bản vẽ?")
        if not ans:
            return

        self.console.log(f"\nBẮT ĐẦU ĐỔI TÊN {len(to_rename)} BẢN VẼ...")
        success = 0
        current_history = []

        for item in to_rename:
            old_p = item["path"]
            dir_name = os.path.dirname(old_p)
            new_p = os.path.join(dir_name, item["new_name"])

            try:
                # Kiểm tra nếu trùng file đã có
                if os.path.exists(new_p) and old_p != new_p:
                    self.console.log(f"  [BỎ QUA]: File đích đã tồn tại: {item['new_name']}")
                    continue

                os.rename(old_p, new_p)
                current_history.append((old_p, new_p))
                self.console.log(f"  [OK]: {item['orig_name']} ➔ {item['new_name']}")
                success += 1
            except Exception as e:
                self.console.log(f"  [LỖI]: Không thể đổi {item['orig_name']}: {e}")

        self.rename_history = current_history
        if current_history:
            self.btn_undo.configure(state="normal")

        self.console.log(f"HOÀN TẤT ĐỔI TÊN: Thành công {success}/{len(to_rename)} file.\n")
        self.ctx.show_status(f"Đã đổi tên {success} bản vẽ.")
        self.ctx.show_toast("Đổi Tên Thành Công!", f"Đã đổi tên {success} bản vẽ.", bar_type="success")

        # Quét lại thư mục
        self._scan_files()

    def _execute_undo(self):
        if not self.rename_history:
            return

        ans = messagebox.askyesno("Xác nhận Hoàn tác", f"Bạn có muốn hoàn tác lại tên cũ cho {len(self.rename_history)} bản vẽ vừa đổi?")
        if not ans:
            return

        self.console.log(f"\nBẮT ĐẦU HOÀN TÁC (UNDO) {len(self.rename_history)} BẢN VẼ...")
        undo_count = 0
        for old_p, new_p in reversed(self.rename_history):
            try:
                if os.path.isfile(new_p):
                    os.rename(new_p, old_p)
                    self.console.log(f"  [ĐÃ HOÀN TÁC]: {os.path.basename(new_p)} ➔ {os.path.basename(old_p)}")
                    undo_count += 1
            except Exception as e:
                self.console.log(f"  [LỖI HOÀN TÁC]: {e}")

        self.rename_history = []
        self.btn_undo.configure(state="disabled")
        self.console.log(f"HOÀN TẤT HOÀN TÁC: Đã khôi phục {undo_count} file.\n")
        self.ctx.show_status(f"Đã khôi phục {undo_count} bản vẽ.")
        self.ctx.show_toast("Hoàn Tác Thành Công!", f"Đã khôi phục lại tên ban đầu cho {undo_count} bản vẽ.", bar_type="warning")
        self._scan_files()
