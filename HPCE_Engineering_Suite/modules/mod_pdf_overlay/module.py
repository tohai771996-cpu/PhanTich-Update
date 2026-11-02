# -*- coding: utf-8 -*-
"""
module.py - Module So Sánh Bản Vẽ PDF (Bluebeam Style Overlay) cho HPCE Engineering Suite.
"""
import os
import threading
from tkinter import messagebox
import customtkinter as ctk

from core.base_module import BaseModule
from gui.widgets import FolderPicker, ConsoleLog, CardFrame, StatusBadge
from gui.theme import Theme
from .matcher import find_drawing_pairs
from .engine import process_single_pair, combine_pdf_files

class PDFOverlayModule(BaseModule):
    module_id = "pdf_overlay"
    title = "So Sánh Bản Vẽ (Overlay)"
    icon = "📑"
    description = "Tự động căn chỉnh hình học SIFT, nhuộm Đỏ 50% Halftone, xuất file lẻ hoặc Combine"
    order = 10

    def __init__(self, app_context):
        super().__init__(app_context)
        self.pairs_data = []
        self.pair_checkboxes = []
        self.is_processing = False

    def create_view(self, parent):
        self.main_frame = ctk.CTkFrame(parent, fg_color="transparent")
        self.main_frame.grid_columnconfigure(0, weight=6)
        self.main_frame.grid_columnconfigure(1, weight=4)
        self.main_frame.grid_rowconfigure(0, weight=1)

        # CỘT TRÁI: Thư mục & Bảng danh sách ghép cặp
        left_col = ctk.CTkFrame(self.main_frame, corner_radius=Theme.RADIUS_CARD, fg_color=Theme.BG_CARD, border_color=Theme.BORDER, border_width=1)
        left_col.grid(row=0, column=0, sticky="nsew", padx=(0, 8), pady=0)
        left_col.grid_rowconfigure(2, weight=1)
        left_col.grid_columnconfigure(0, weight=1)

        # 1. Chọn thư mục
        folder_card = CardFrame(left_col, title="THƯ MỤC BẢN VẼ", subtitle="Chọn thư mục chứa bản vẽ đợt trước và đợt mới phát hành", fg_color="transparent", border_width=0)
        folder_card.pack(fill="x", padx=14, pady=(10, 4))

        self.picker_old = FolderPicker(folder_card, label_text="Bản vẽ CŨ (Old Revision):", placeholder="Chọn thư mục đợt trước...")
        self.picker_old.pack(fill="x", pady=3)

        self.picker_new = FolderPicker(folder_card, label_text="Bản vẽ MỚI (New Revision):", placeholder="Chọn thư mục đợt mới...", on_change=self._on_new_folder_changed)
        self.picker_new.pack(fill="x", pady=3)

        self.picker_out = FolderPicker(folder_card, label_text="Thư mục Lưu Kết Quả:", placeholder="Thư mục lưu file so sánh...")
        self.picker_out.pack(fill="x", pady=3)

        btn_scan = ctk.CTkButton(
            folder_card, 
            text="🔍 QUÉT & GHÉP CẶP BẢN VẼ TỰ ĐỘNG", 
            height=36,
            corner_radius=Theme.RADIUS_BTN,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"), 
            fg_color=Theme.SUCCESS, 
            hover_color=Theme.SUCCESS_HOVER,
            command=self._scan_and_match
        )
        btn_scan.pack(fill="x", pady=(10, 6))

        # 2. Danh sách bản vẽ ghép cặp
        pair_header = ctk.CTkFrame(left_col, fg_color="transparent")
        pair_header.pack(fill="x", padx=14, pady=(6, 4))

        self.lbl_summary = ctk.CTkLabel(
            pair_header, 
            text="Danh sách: Chưa quét", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
            text_color=Theme.TEXT_MAIN
        )
        self.lbl_summary.pack(side="left")

        btn_toggle_all = ctk.CTkButton(
            pair_header, 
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
        btn_toggle_all.pack(side="right")

        self.table_scroll = ctk.CTkScrollableFrame(
            left_col, 
            fg_color=Theme.BG_CARD_INNER,
            corner_radius=6
        )
        self.table_scroll.pack(fill="both", expand=True, padx=14, pady=(0, 14))

        # CỘT PHẢI: Tùy chọn, Thực thi & Nhật ký Console
        right_col = ctk.CTkFrame(self.main_frame, corner_radius=Theme.RADIUS_CARD, fg_color=Theme.BG_CARD, border_color=Theme.BORDER, border_width=1)
        right_col.grid(row=0, column=1, sticky="nsew", padx=(8, 0), pady=0)
        right_col.grid_rowconfigure(3, weight=1)
        right_col.grid_columnconfigure(0, weight=1)

        # Options Card
        opt_card = CardFrame(right_col, title="TÙY CHỌN OVERLAY", subtitle="Cấu hình căn chỉnh hình học và định dạng file", fg_color="transparent", border_width=0)
        opt_card.pack(fill="x", padx=14, pady=(10, 4))

        self.sw_align = ctk.CTkSwitch(
            opt_card, 
            text="Tự động căn chỉnh hình học (SIFT Auto-Align)",
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12)
        )
        self.sw_align.select()
        self.sw_align.pack(anchor="w", pady=4)

        lbl_dpi = ctk.CTkLabel(opt_card, text="Độ phân giải (DPI):", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_dpi.pack(anchor="w", pady=(6, 2))
        self.seg_dpi = ctk.CTkSegmentedButton(opt_card, values=["150 (Nhanh)", "200 (Chuẩn)", "300 (Ultra Nét)"], corner_radius=6)
        self.seg_dpi.set("200 (Chuẩn)")
        self.seg_dpi.pack(fill="x", pady=(0, 6))

        # Export Mode (File lẻ vs Combine)
        lbl_export = ctk.CTkLabel(opt_card, text="Định dạng xuất kết quả:", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_export.pack(anchor="w", pady=(4, 2))
        self.seg_export = ctk.CTkSegmentedButton(
            opt_card, 
            values=["File lẻ", "Gộp 1 file", "Cả hai (Lẻ + Gộp)"],
            corner_radius=6,
            command=self._on_export_mode_changed
        )
        self.seg_export.set("File lẻ")
        self.seg_export.pack(fill="x", pady=(0, 6))

        self.frame_comb = ctk.CTkFrame(opt_card, fg_color="transparent")
        lbl_cname = ctk.CTkLabel(self.frame_comb, text="Tên file gộp:", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11), text_color=Theme.TEXT_MUTED)
        lbl_cname.pack(side="left", padx=(0, 6))
        self.entry_comb = ctk.CTkEntry(self.frame_comb, height=28, corner_radius=Theme.RADIUS_INPUT, border_color=Theme.BORDER, font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11))
        self.entry_comb.insert(0, "_ALL_OVERLAY_COMBINED.pdf")
        self.entry_comb.pack(side="left", fill="x", expand=True)

        # Nút Chạy
        self.btn_run = ctk.CTkButton(
            right_col, 
            text="🚀 BẮT ĐẦU CHẠY OVERLAY", 
            height=42,
            corner_radius=Theme.RADIUS_BTN,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=13, weight="bold"), 
            fg_color=Theme.PRIMARY, 
            hover_color=Theme.PRIMARY_HOVER,
            command=self._start_processing
        )
        self.btn_run.pack(fill="x", padx=14, pady=(8, 4))

        self.progress_bar = ctk.CTkProgressBar(right_col, height=8, corner_radius=4)
        self.progress_bar.set(0)
        self.progress_bar.pack(fill="x", padx=14, pady=(2, 8))

        # Console Log Box
        self.console = ConsoleLog(right_col, height=180)
        self.console.pack(fill="both", expand=True, padx=14, pady=(0, 8))

        self.btn_open_out = ctk.CTkButton(
            right_col, 
            text="📂 Mở Thư Mục Kết Quả", 
            height=30, 
            corner_radius=Theme.RADIUS_BTN,
            fg_color=Theme.BG_SIDEBAR_HOVER,
            hover_color=Theme.BORDER,
            text_color=Theme.TEXT_MAIN,
            state="disabled", 
            command=self._open_output
        )
        self.btn_open_out.pack(fill="x", padx=14, pady=(0, 14))

        return self.main_frame

    def _on_new_folder_changed(self, new_f):
        if not self.picker_out.get_path():
            self.picker_out.set_path(os.path.join(new_f, "_OVERLAY_OUTPUT"))

    def _on_export_mode_changed(self, val):
        if "Gộp" in val or "Cả hai" in val:
            self.frame_comb.pack(fill="x", pady=(0, 6))
        else:
            self.frame_comb.pack_forget()

    def _toggle_select_all(self):
        if not self.pair_checkboxes: return
        any_unsel = any(var.get() == 0 for var, _ in self.pair_checkboxes)
        new_val = 1 if any_unsel else 0
        for var, _ in self.pair_checkboxes:
            var.set(new_val)

    def _scan_and_match(self):
        old_dir = self.picker_old.get_path()
        new_dir = self.picker_new.get_path()
        if not os.path.isdir(old_dir) or not os.path.isdir(new_dir):
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn cả 2 thư mục Cũ và Mới hợp lệ!")
            return

        if not self.picker_out.get_path():
            self.picker_out.set_path(os.path.join(new_dir, "_OVERLAY_OUTPUT"))

        self.console.log(f"Quét bản vẽ giữa:\n  Cũ: {old_dir}\n  Mới: {new_dir}")
        pairs, un_old, un_new = find_drawing_pairs(old_dir, new_dir)
        self.pairs_data = pairs

        for w in self.table_scroll.winfo_children():
            w.destroy()
        self.pair_checkboxes = []

        self.lbl_summary.configure(text=f"Tìm thấy: {len(pairs)} cặp | Cũ lẻ: {len(un_old)} | Mới lẻ: {len(un_new)}")
        if not pairs:
            ctk.CTkLabel(self.table_scroll, text="Không tìm thấy cặp bản vẽ nào phù hợp.", text_color="gray").pack(pady=20)
            return

        self.console.log(f"-> Đã ghép thành công {len(pairs)} cặp bản vẽ.")
        for p in pairs:
            row = ctk.CTkFrame(
                self.table_scroll, 
                fg_color=Theme.BG_CARD, 
                border_color=Theme.BORDER, 
                border_width=1, 
                corner_radius=6
            )
            row.pack(fill="x", padx=4, pady=3)

            var = ctk.IntVar(value=1)
            self.pair_checkboxes.append((var, p))

            chk = ctk.CTkCheckBox(row, text="", variable=var, width=22)
            chk.pack(side="left", padx=(10, 4), pady=8)

            content_box = ctk.CTkFrame(row, fg_color="transparent")
            content_box.pack(side="left", fill="x", expand=True, padx=4, pady=4)

            # Header row: Base name + Badge
            top_line = ctk.CTkFrame(content_box, fg_color="transparent")
            top_line.pack(fill="x", anchor="w")

            lbl_name = ctk.CTkLabel(
                top_line, 
                text=p["base_name"], 
                font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
                text_color=Theme.TEXT_MAIN
            )
            lbl_name.pack(side="left", padx=(0, 8))

            badge_type = "success" if "Exact" in p["match_type"] else ("primary" if "Revision" in p["match_type"] else "warning")
            badge = StatusBadge(top_line, text=p["match_type"], badge_type=badge_type)
            badge.pack(side="left")

            # Detail row: Old -> New
            sub_text = f"Cũ: {p['old_file']}   ➔   Mới: {p['new_file']}"
            lbl_sub = ctk.CTkLabel(
                content_box, 
                text=sub_text, 
                font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11),
                text_color=Theme.TEXT_MUTED
            )
            lbl_sub.pack(anchor="w", pady=(2, 0))

    def _start_processing(self):
        if self.is_processing: return
        selected = [p for var, p in self.pair_checkboxes if var.get() == 1]
        if not selected:
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn ít nhất 1 cặp bản vẽ!")
            return
        out_dir = self.picker_out.get_path()
        if not out_dir:
            messagebox.showwarning("Cảnh báo", "Vui lòng chỉ định thư mục lưu kết quả!")
            return

        align = self.sw_align.get() == 1
        dpi = 150 if "150" in self.seg_dpi.get() else (300 if "300" in self.seg_dpi.get() else 200)
        exp_mode = "combined" if "Gộp" in self.seg_export.get() else ("both" if "Cả hai" in self.seg_export.get() else "separate")
        comb_name = self.entry_comb.get().strip() or "_ALL_OVERLAY_COMBINED.pdf"
        if not comb_name.lower().endswith(".pdf"): comb_name += ".pdf"

        self.is_processing = True
        self.btn_run.configure(state="disabled", text="⏳ Đang xử lý...")
        self.btn_open_out.configure(state="disabled")
        self.progress_bar.set(0)

        threading.Thread(
            target=self._worker, 
            args=(selected, out_dir, dpi, align, exp_mode, comb_name), 
            daemon=True
        ).start()

    def _worker(self, pairs, out_dir, dpi, align, exp_mode, comb_name):
        total = len(pairs)
        self.console.log(f"\nBẮT ĐẦU XỬ LÝ {total} CẶP (DPI={dpi}, Chế độ: {exp_mode.upper()})")
        success = 0
        generated = []

        for i, p in enumerate(pairs):
            idx = i + 1
            base = p["base_name"].replace(" ≈ ", "_VS_")
            out_pdf = os.path.join(out_dir, f"{base}_OVERLAY.pdf")
            self.ctx.show_status(f"Đang xử lý [{idx}/{total}]: {p['old_file']}")
            self.console.log(f"[{idx}/{total}] {p['old_file']} & {p['new_file']}")

            try:
                process_single_pair(
                    old_pdf_path=p["old_path"], new_pdf_path=p["new_path"],
                    output_pdf_path=out_pdf, dpi=dpi, auto_align=align,
                    old_opacity=0.5, new_mode="original",
                    log_callback=self.console.log
                )
                success += 1
                generated.append((out_pdf, base))
            except Exception as e:
                self.console.log(f"  [LỖI]: {str(e)}")

            self.progress_bar.set((idx / float(total)) * (0.85 if exp_mode != "separate" else 1.0))

        if exp_mode in ("combined", "both") and generated:
            self.console.log(f"\nĐang Gộp (Combine) {len(generated)} bản vẽ vào 1 file...")
            comb_path = os.path.join(out_dir, comb_name)
            try:
                combine_pdf_files(generated, comb_path, log_callback=self.console.log)
                self.console.log(f"-> Gộp thành công: {comb_name} (Có sẵn Bookmarks)")
            except Exception as ce:
                self.console.log(f"  [LỖI GỘP]: {ce}")

            if exp_mode == "combined":
                for fpath, _ in generated:
                    try:
                        if os.path.isfile(fpath): os.remove(fpath)
                    except Exception: pass

        self.progress_bar.set(1.0)
        self.console.log(f"HOÀN TẤT! Thành công: {success}/{total}\n")
        self.ctx.show_status(f"Hoàn thành: {success}/{total} bản vẽ.")
        self.is_processing = False
        self.btn_run.configure(state="normal", text="🚀 BẮT ĐẦU CHẠY OVERLAY")
        self.btn_open_out.configure(state="normal")
        self.ctx.show_toast("So Sánh Hoàn Tất!", f"Đã xử lý thành công {success}/{total} cặp bản vẽ.", bar_type="success")

    def _open_output(self):
        p = self.picker_out.get_path()
        if os.path.isdir(p): os.startfile(p)
