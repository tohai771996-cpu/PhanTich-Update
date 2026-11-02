# -*- coding: utf-8 -*-
"""
module.py - Module Tổng Hợp & Đối Chiếu Ý Kiến Markup cho HPCE Engineering Suite.
Trích xuất ý kiến từ PDF Bluebeam, Excel, Word, MSG và tạo Action Checklist.
"""
import os
import threading
from tkinter import messagebox
import customtkinter as ctk

from core.base_module import BaseModule
from gui.widgets import FolderPicker, ConsoleLog, CardFrame, StatusBadge
from gui.theme import Theme
from .parsers import scan_review_folder
from .consolidator import consolidate_markups
from .excel_exporter import export_consolidation_to_excel

class MarkupConsolidatorModule(BaseModule):
    module_id = "markup_consolidator"
    title = "Tổng Hợp Ý Kiến (Review)"
    icon = "📋"
    description = "Trích xuất & đối chiếu ý kiến từ PDF Bluebeam, Excel, Word, MSG và xuất Action Checklist"
    order = 30

    def __init__(self, app_context):
        super().__init__(app_context)
        self.doc_files = []
        self.doc_checkboxes = []
        self.is_processing = False

    def create_view(self, parent):
        self.main_frame = ctk.CTkFrame(parent, fg_color="transparent")
        self.main_frame.grid_columnconfigure(0, weight=6)
        self.main_frame.grid_columnconfigure(1, weight=4)
        self.main_frame.grid_rowconfigure(0, weight=1)

        # CỘT TRÁI: Thư mục & Danh sách file tài liệu
        left_col = ctk.CTkFrame(self.main_frame, corner_radius=Theme.RADIUS_CARD, fg_color=Theme.BG_CARD, border_color=Theme.BORDER, border_width=1)
        left_col.grid(row=0, column=0, sticky="nsew", padx=(0, 8), pady=0)
        left_col.grid_rowconfigure(2, weight=1)
        left_col.grid_columnconfigure(0, weight=1)

        # 1. Chọn thư mục
        folder_card = CardFrame(left_col, title="THƯ MỤC TÀI LIỆU REVIEW", subtitle="Quét ghi chú từ Bluebeam PDF, Excel BAF/RFI, Word docx, email MSG", fg_color="transparent", border_width=0)
        folder_card.pack(fill="x", padx=14, pady=(10, 4))

        self.picker_docs = FolderPicker(
            folder_card,
            label_text="Thư mục chứa tài liệu Review:",
            placeholder="Chọn thư mục chứa tài liệu...",
            on_change=self._on_docs_folder_changed
        )
        self.picker_docs.pack(fill="x", pady=3)

        self.picker_out = FolderPicker(
            folder_card,
            label_text="Thư mục Lưu Báo Cáo Excel:",
            placeholder="Mặc định: Thư mục tài liệu..."
        )
        self.picker_out.pack(fill="x", pady=3)

        btn_scan = ctk.CTkButton(
            folder_card, 
            text="🔍 QUÉT CÁC FILE TÀI LIỆU REVIEW", 
            height=36,
            corner_radius=Theme.RADIUS_BTN,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"), 
            fg_color=Theme.SUCCESS, 
            hover_color=Theme.SUCCESS_HOVER,
            command=self._scan_docs
        )
        btn_scan.pack(fill="x", pady=(10, 6))

        # 2. Danh sách file
        doc_header = ctk.CTkFrame(left_col, fg_color="transparent")
        doc_header.pack(fill="x", padx=14, pady=(6, 4))

        self.lbl_doc_summary = ctk.CTkLabel(
            doc_header, 
            text="Danh sách tài liệu: Chưa quét", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
            text_color=Theme.TEXT_MAIN
        )
        self.lbl_doc_summary.pack(side="left")

        btn_toggle = ctk.CTkButton(
            doc_header, 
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

        # CỘT PHẢI: Tùy chọn Báo Cáo & Console
        right_col = ctk.CTkFrame(self.main_frame, corner_radius=Theme.RADIUS_CARD, fg_color=Theme.BG_CARD, border_color=Theme.BORDER, border_width=1)
        right_col.grid(row=0, column=1, sticky="nsew", padx=(8, 0), pady=0)
        right_col.grid_rowconfigure(3, weight=1)
        right_col.grid_columnconfigure(0, weight=1)

        # Options Card
        opt_card = CardFrame(right_col, title="CẤU HÌNH XUẤT EXCEL", subtitle="Thiết lập tên báo cáo và phân loại cấu kiện", fg_color="transparent", border_width=0)
        opt_card.pack(fill="x", padx=14, pady=(10, 4))

        lbl_excel_name = ctk.CTkLabel(opt_card, text="Tên file Excel kết quả:", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_excel_name.pack(anchor="w", pady=(2, 2))
        self.entry_excel_name = ctk.CTkEntry(opt_card, height=32, corner_radius=Theme.RADIUS_INPUT, border_color=Theme.BORDER, font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12))
        self.entry_excel_name.insert(0, "HPCE_Consolidated_Review_Checklist.xlsx")
        self.entry_excel_name.pack(fill="x", pady=(0, 6))

        self.sw_include_topics = ctk.CTkSwitch(opt_card, text="Phân loại theo Chuyên đề kỹ thuật Hunter Precast", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12))
        self.sw_include_topics.select()
        self.sw_include_topics.pack(anchor="w", pady=4)

        self.sw_auto_open = ctk.CTkSwitch(opt_card, text="Tự động mở file Excel sau khi tổng hợp xong", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12))
        self.sw_auto_open.select()
        self.sw_auto_open.pack(anchor="w", pady=4)

        # Nút Chạy
        self.btn_run = ctk.CTkButton(
            right_col, 
            text="🚀 BẮT ĐẦU TỔNG HỢP & XUẤT EXCEL", 
            height=42,
            corner_radius=Theme.RADIUS_BTN,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=13, weight="bold"), 
            fg_color=Theme.PRIMARY, 
            hover_color=Theme.PRIMARY_HOVER,
            command=self._start_consolidating
        )
        self.btn_run.pack(fill="x", padx=14, pady=(8, 4))

        self.progress_bar = ctk.CTkProgressBar(right_col, height=8, corner_radius=4)
        self.progress_bar.set(0)
        self.progress_bar.pack(fill="x", padx=14, pady=(2, 8))

        # Console Log
        self.console = ConsoleLog(right_col, height=180)
        self.console.pack(fill="both", expand=True, padx=14, pady=(0, 8))

        self.btn_open_out = ctk.CTkButton(
            right_col, 
            text="📂 Mở Thư Mục Báo Cáo", 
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

        return self.main_frame

    def _on_docs_folder_changed(self, f):
        if not self.picker_out.get_path():
            self.picker_out.set_path(f)

    def _toggle_select_all(self):
        if not self.doc_checkboxes: return
        any_unsel = any(var.get() == 0 for var, _ in self.doc_checkboxes)
        new_val = 1 if any_unsel else 0
        for var, _ in self.doc_checkboxes:
            var.set(new_val)

    def _scan_docs(self):
        doc_dir = self.picker_docs.get_path()
        if not os.path.isdir(doc_dir):
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn thư mục chứa tài liệu hợp lệ!")
            return

        if not self.picker_out.get_path():
            self.picker_out.set_path(doc_dir)

        valid_exts = (".pdf", ".xlsx", ".xls", ".docx", ".doc", ".msg")
        files = []
        for root, _, fs in os.walk(doc_dir):
            for f in fs:
                if f.lower().endswith(valid_exts) and not f.startswith("~$"):
                    files.append(os.path.join(root, f))

        self.doc_files = files
        for w in self.table_scroll.winfo_children():
            w.destroy()
        self.doc_checkboxes = []

        self.lbl_doc_summary.configure(text=f"Tìm thấy: {len(files)} tài liệu")
        if not files:
            ctk.CTkLabel(self.table_scroll, text="Không tìm thấy tài liệu phù hợp (PDF, Excel, Word, MSG).", text_color="gray").pack(pady=20)
            return

        self.console.log(f"-> Đã phát hiện {len(files)} tài liệu review.")
        for fpath in files:
            fname = os.path.basename(fpath)
            ext = os.path.splitext(fname)[1].upper()
            row = ctk.CTkFrame(
                self.table_scroll, 
                fg_color=Theme.BG_CARD, 
                border_color=Theme.BORDER, 
                border_width=1, 
                corner_radius=6
            )
            row.pack(fill="x", padx=4, pady=3)

            var = ctk.IntVar(value=1)
            self.doc_checkboxes.append((var, fpath))

            chk = ctk.CTkCheckBox(row, text="", variable=var, width=22)
            chk.pack(side="left", padx=(10, 4), pady=8)

            badge_type = "danger" if ext == ".PDF" else ("success" if "XLS" in ext else ("primary" if "DOC" in ext else "warning"))
            badge = StatusBadge(row, text=ext.replace(".", ""), badge_type=badge_type)
            badge.pack(side="left", padx=(0, 6))

            lbl = ctk.CTkLabel(
                row, 
                text=fname, 
                justify="left", 
                font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"),
                text_color=Theme.TEXT_MAIN
            )
            lbl.pack(side="left", padx=4, pady=4, fill="x", expand=True)

    def _start_consolidating(self):
        if self.is_processing: return
        selected = [fp for var, fp in self.doc_checkboxes if var.get() == 1]
        if not selected:
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn ít nhất 1 tài liệu để tổng hợp!")
            return
        out_dir = self.picker_out.get_path()
        if not out_dir:
            messagebox.showwarning("Cảnh báo", "Vui lòng chỉ định thư mục lưu file Excel!")
            return

        excel_name = self.entry_excel_name.get().strip() or "HPCE_Consolidated_Review_Checklist.xlsx"
        if not excel_name.lower().endswith(".xlsx"): excel_name += ".xlsx"
        auto_open = self.sw_auto_open.get() == 1

        self.is_processing = True
        self.btn_run.configure(state="disabled", text="⏳ Đang tổng hợp...")
        self.btn_open_out.configure(state="disabled")
        self.progress_bar.set(0)

        threading.Thread(
            target=self._worker,
            args=(selected, out_dir, excel_name, auto_open),
            daemon=True
        ).start()

    def _worker(self, file_paths, out_dir, excel_name, auto_open):
        total = len(file_paths)
        self.console.log(f"\nBẮT ĐẦU TRÍCH XUẤT Ý KIẾN TỪ {total} TÀI LIỆU...")
        excel_path = os.path.join(out_dir, excel_name)

        doc_dir = self.picker_docs.get_path()
        excel_path = os.path.join(out_dir, excel_name)

        try:
            # 1. Trích xuất
            self.ctx.show_status("Đang phân tích các tài liệu...")
            self.console.log(f"Đang quét toàn bộ tài liệu review trong: {doc_dir}")
            parsed_items = scan_review_folder(doc_dir, exclude_authors=["HAI"])
            self.console.log(f"-> Tìm thấy {len(parsed_items)} ghi chú/markup hợp lệ.")
            self.progress_bar.set(0.5)

            if not parsed_items:
                self.console.log("-> Không tìm thấy markup nào phù hợp trong các tài liệu.")
                messagebox.showwarning("Thông báo", "Không tìm thấy markup nào phù hợp trong thư mục.")
                return

            # 2. Gom nhóm & Đối chiếu
            self.ctx.show_status("Đang gom nhóm và đối chiếu ý kiến...")
            self.console.log(f"-> Đang gom nhóm các cấu kiện và đối chiếu chuyên đề Hunter Precast...")
            consolidated_data = consolidate_markups(parsed_items)
            self.progress_bar.set(0.8)

            # 3. Xuất file Excel
            self.ctx.show_status("Đang tạo bảng Action Checklist Excel...")
            export_consolidation_to_excel(consolidated_data, excel_path)
            self.progress_bar.set(1.0)

            self.console.log(f"-> Đã xuất thành công: {excel_path}")
            self.ctx.show_status(f"Hoàn thành! Đã xuất {excel_name}")
            self.btn_open_out.configure(state="normal")

            if auto_open and os.path.isfile(excel_path):
                os.startfile(excel_path)

            self.ctx.show_toast("Tổng Hợp Thành Công!", f"Đã xuất báo cáo: {excel_name}", bar_type="success")

        except Exception as e:
            self.console.log(f"  [LỖI TỔNG HỢP]: {e}")
            messagebox.showerror("Lỗi", f"Có lỗi xảy ra trong quá trình xử lý: {str(e)}")

        finally:
            self.is_processing = False
            self.btn_run.configure(state="normal", text="🚀 BẮT ĐẦU TỔNG HỢP & XUẤT EXCEL")

    def _open_output(self):
        p = self.picker_out.get_path()
        if os.path.isdir(p): os.startfile(p)
