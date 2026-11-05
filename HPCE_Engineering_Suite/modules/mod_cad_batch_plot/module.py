# -*- coding: utf-8 -*-
"""
module.py - Module In Bản Vẽ AutoCAD Layout Hàng Loạt cho HPCE Engineering Suite.
Tích hợp AutoCAD Core Console (accoreconsole.exe) siêu tốc đa nhân.
"""
import os
import threading
import traceback
from tkinter import messagebox
import customtkinter as ctk

from core.base_module import BaseModule
from gui.widgets import FolderPicker, ConsoleLog, CardFrame, StatusBadge
from gui.theme import Theme
from hpce_core.cad import (
    AutoCADBatchPlotter,
    find_accoreconsole_exe,
    list_available_ctb_files,
    list_available_pc3_files,
    list_paper_size_modes,
    merge_pdfs_with_bookmarks,
)

class CADBatchPlotModule(BaseModule):
    module_id = "cad_batch_plot"
    title = "In CAD ra PDF (Batch)"
    icon = "🖨️"
    description = "Xuất Layout hàng loạt siêu tốc bằng AutoCAD Core Console đa nhân, tự động gộp Bookmarks"
    order = 20

    def __init__(self, app_context):
        super().__init__(app_context)
        self.dwg_files = []
        self.dwg_checkboxes = []
        self.is_processing = False
        self.plotter = None

    def create_view(self, parent):
        self.main_frame = ctk.CTkFrame(parent, fg_color="transparent")
        self.main_frame.grid_columnconfigure(0, weight=6)
        self.main_frame.grid_columnconfigure(1, weight=4)
        self.main_frame.grid_rowconfigure(0, weight=1)

        # CỘT TRÁI: Thư mục & Danh sách file DWG
        left_col = ctk.CTkFrame(self.main_frame, corner_radius=Theme.RADIUS_CARD, fg_color=Theme.BG_CARD, border_color=Theme.BORDER, border_width=1)
        left_col.grid(row=0, column=0, sticky="nsew", padx=(0, 8), pady=0)
        left_col.grid_rowconfigure(2, weight=1)
        left_col.grid_columnconfigure(0, weight=1)

        # 1. Chọn thư mục
        folder_card = CardFrame(left_col, title="THƯ MỤC BẢN VẼ AUTOCAD", subtitle="Chọn thư mục chứa file .dwg cần xuất layout", fg_color="transparent", border_width=0)
        folder_card.pack(fill="x", padx=14, pady=(10, 4))

        self.picker_cad = FolderPicker(
            folder_card, 
            label_text="Thư mục chứa file DWG:", 
            placeholder="Chọn thư mục bản vẽ CAD...", 
            on_change=self._on_cad_folder_changed
        )
        self.picker_cad.pack(fill="x", pady=3)

        self.picker_out = FolderPicker(
            folder_card, 
            label_text="Thư mục Lưu file PDF xuất ra:", 
            placeholder="Mặc định: Thư mục con _EXPORT_PDF..."
        )
        self.picker_out.pack(fill="x", pady=3)

        btn_scan = ctk.CTkButton(
            folder_card, 
            text="🔍 QUÉT BẢN VẼ DWG TRONG THƯ MỤC", 
            height=36,
            corner_radius=Theme.RADIUS_BTN,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"), 
            fg_color=Theme.SUCCESS, 
            hover_color=Theme.SUCCESS_HOVER,
            command=self._scan_dwg_files
        )
        btn_scan.pack(fill="x", pady=(10, 6))

        # 2. Danh sách file DWG
        dwg_header = ctk.CTkFrame(left_col, fg_color="transparent")
        dwg_header.pack(fill="x", padx=14, pady=(6, 4))

        self.lbl_dwg_summary = ctk.CTkLabel(
            dwg_header, 
            text="Danh sách file: Chưa quét", 
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
            text_color=Theme.TEXT_MAIN
        )
        self.lbl_dwg_summary.pack(side="left")

        btn_toggle = ctk.CTkButton(
            dwg_header, 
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

        # CỘT PHẢI: Cấu hình In ấn & Console
        right_col = ctk.CTkFrame(self.main_frame, corner_radius=Theme.RADIUS_CARD, fg_color=Theme.BG_CARD, border_color=Theme.BORDER, border_width=1)
        right_col.grid(row=0, column=1, sticky="nsew", padx=(8, 0), pady=0)
        right_col.grid_rowconfigure(3, weight=1)
        right_col.grid_columnconfigure(0, weight=1)

        # Settings Card
        opt_card = CardFrame(right_col, title="CẤU HÌNH IN ẤN AUTOCAD", subtitle="Thiết lập nét in CTB, máy in PC3 và khổ giấy", fg_color="transparent", border_width=0)
        opt_card.pack(fill="x", padx=14, pady=(10, 4))

        # CTB Style
        ctb_list = list_available_ctb_files()
        lbl_ctb = ctk.CTkLabel(opt_card, text="Bảng nét in (Plot Style .CTB):", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_ctb.pack(anchor="w", pady=(2, 2))
        self.opt_ctb = ctk.CTkOptionMenu(opt_card, values=ctb_list if ctb_list else ["monochrome.ctb", "acad.ctb"], corner_radius=Theme.RADIUS_INPUT)
        if "monochrome.ctb" in ctb_list:
            self.opt_ctb.set("monochrome.ctb")
        self.opt_ctb.pack(fill="x", pady=(0, 6))

        # PC3 Plotter
        pc3_list = list_available_pc3_files()
        lbl_pc3 = ctk.CTkLabel(opt_card, text="Máy in ảo (.PC3):", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_pc3.pack(anchor="w", pady=(2, 2))
        self.opt_pc3 = ctk.CTkOptionMenu(opt_card, values=pc3_list if pc3_list else ["DWG To PDF.pc3"], corner_radius=Theme.RADIUS_INPUT)
        self.opt_pc3.set("DWG To PDF.pc3" if "DWG To PDF.pc3" in pc3_list else (pc3_list[0] if pc3_list else "DWG To PDF.pc3"))
        self.opt_pc3.pack(fill="x", pady=(0, 6))

        # Khổ giấy Paper Size
        paper_modes = list_paper_size_modes()
        lbl_paper = ctk.CTkLabel(opt_card, text="Khổ giấy in (Paper Size):", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11, weight="bold"), text_color=Theme.TEXT_MUTED)
        lbl_paper.pack(anchor="w", pady=(2, 2))
        self.opt_paper = ctk.CTkOptionMenu(opt_card, values=paper_modes, corner_radius=Theme.RADIUS_INPUT)
        self.opt_paper.set("Auto (Tự nhận diện theo khung A1/A3)")
        self.opt_paper.pack(fill="x", pady=(0, 6))

        # Merge Combined PDF option
        self.sw_merge = ctk.CTkSwitch(opt_card, text="Gộp tất cả Layout vào 1 file PDF tổng hợp", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12), command=self._on_merge_toggle)
        self.sw_merge.select()
        self.sw_merge.pack(anchor="w", pady=6)

        self.frame_merge_name = ctk.CTkFrame(opt_card, fg_color="transparent")
        self.frame_merge_name.pack(fill="x", pady=(0, 4))
        lbl_mname = ctk.CTkLabel(self.frame_merge_name, text="Tên file gộp:", font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11), text_color=Theme.TEXT_MUTED)
        lbl_mname.pack(side="left", padx=(0, 6))
        self.entry_merge_name = ctk.CTkEntry(self.frame_merge_name, height=28, corner_radius=Theme.RADIUS_INPUT, border_color=Theme.BORDER, font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=11))
        self.entry_merge_name.insert(0, "_ALL_SHEETS_COMBINED.pdf")
        self.entry_merge_name.pack(side="left", fill="x", expand=True)

        # Action Button: BẮT ĐẦU IN
        self.btn_run = ctk.CTkButton(
            right_col, 
            text="🚀 BẮT ĐẦU XUẤT PDF HÀNG LOẠT", 
            height=42,
            corner_radius=Theme.RADIUS_BTN,
            font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=13, weight="bold"), 
            fg_color=Theme.PRIMARY, 
            hover_color=Theme.PRIMARY_HOVER,
            command=self._start_plotting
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

        # Kiểm tra accoreconsole khi khởi tạo
        accore = find_accoreconsole_exe()
        if accore:
            self.console.log(f"AutoCAD Engine sẵn sàng: {accore}")
        else:
            self.console.log("[CẢNH BÁO]: Không tìm thấy accoreconsole.exe trên máy. Vui lòng cài AutoCAD 2021-2025.")

        return self.main_frame

    def _on_cad_folder_changed(self, f):
        if not self.picker_out.get_path():
            self.picker_out.set_path(os.path.join(f, "_EXPORT_PDF"))

    def _on_merge_toggle(self):
        if self.sw_merge.get() == 1:
            self.frame_merge_name.pack(fill="x", pady=(0, 4))
        else:
            self.frame_merge_name.pack_forget()

    def _toggle_select_all(self):
        if not self.dwg_checkboxes: return
        any_unsel = any(var.get() == 0 for var, _ in self.dwg_checkboxes)
        new_val = 1 if any_unsel else 0
        for var, _ in self.dwg_checkboxes:
            var.set(new_val)

    def _scan_dwg_files(self):
        cad_dir = self.picker_cad.get_path()
        if not os.path.isdir(cad_dir):
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn thư mục chứa file DWG hợp lệ!")
            return

        if not self.picker_out.get_path():
            self.picker_out.set_path(os.path.join(cad_dir, "_EXPORT_PDF"))

        self.console.log(f"Đang quét các file .dwg trong: {cad_dir}")
        files = [os.path.join(cad_dir, f) for f in os.listdir(cad_dir) if f.lower().endswith(".dwg") and not f.startswith("~$")]
        self.dwg_files = files

        for w in self.table_scroll.winfo_children():
            w.destroy()
        self.dwg_checkboxes = []

        self.lbl_dwg_summary.configure(text=f"Tìm thấy: {len(files)} file DWG")
        if not files:
            ctk.CTkLabel(self.table_scroll, text="Không tìm thấy file .dwg nào trong thư mục.", text_color="gray").pack(pady=20)
            return

        self.console.log(f"-> Đã tìm thấy {len(files)} bản vẽ DWG.")
        for fpath in files:
            fname = os.path.basename(fpath)
            row = ctk.CTkFrame(
                self.table_scroll, 
                fg_color=Theme.BG_CARD, 
                border_color=Theme.BORDER, 
                border_width=1, 
                corner_radius=6
            )
            row.pack(fill="x", padx=4, pady=3)

            var = ctk.IntVar(value=1)
            self.dwg_checkboxes.append((var, fpath))

            chk = ctk.CTkCheckBox(row, text="", variable=var, width=22)
            chk.pack(side="left", padx=(10, 4), pady=8)

            badge = StatusBadge(row, text="DWG", badge_type="primary")
            badge.pack(side="left", padx=(0, 6))

            lbl = ctk.CTkLabel(
                row, 
                text=fname, 
                justify="left", 
                font=ctk.CTkFont(family=Theme.FONT_FAMILY, size=12, weight="bold"),
                text_color=Theme.TEXT_MAIN
            )
            lbl.pack(side="left", padx=4, pady=4, fill="x", expand=True)

    def _start_plotting(self):
        if self.is_processing: return
        selected = [fp for var, fp in self.dwg_checkboxes if var.get() == 1]
        if not selected:
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn ít nhất 1 file DWG để in!")
            return
        out_dir = self.picker_out.get_path()
        if not out_dir:
            messagebox.showwarning("Cảnh báo", "Vui lòng chỉ định thư mục lưu file PDF!")
            return

        ctb = self.opt_ctb.get()
        pc3 = self.opt_pc3.get()
        paper = self.opt_paper.get()
        merge = self.sw_merge.get() == 1
        mname = self.entry_merge_name.get().strip() or "_ALL_SHEETS_COMBINED.pdf"
        if not mname.lower().endswith(".pdf"): mname += ".pdf"

        self.is_processing = True
        self.btn_run.configure(state="disabled", text="⏳ Đang in...")
        self.btn_open_out.configure(state="disabled")
        self.progress_bar.set(0)

        threading.Thread(
            target=self._plot_worker,
            args=(selected, out_dir, ctb, pc3, paper, merge, mname),
            daemon=True
        ).start()

    def _plot_worker(self, files, out_dir, ctb, pc3, paper, merge, mname):
        total = len(files)
        self.console.log(f"\nBẮT ĐẦU IN HÀNG LOẠT {total} FILE CAD...")
        os.makedirs(out_dir, exist_ok=True)

        all_pdf_results = []
        failed_files = 0
        fatal_error = None

        try:
            # API hiện tại của hpce_core.cad.AutoCADBatchPlotter:
            # - __init__ chỉ nhận log_callback
            # - process_dwg_file nhận pc3_name / ctb_name / exclude_keywords / paper_mode
            plotter = AutoCADBatchPlotter(log_callback=self.console.log)
            plotter.connect()

            for i, dwg_path in enumerate(files, start=1):
                fname = os.path.basename(dwg_path)
                self.ctx.show_status(f"Đang in [{i}/{total}]: {fname}")
                self.console.log(f"[{i}/{total}] Đang xử lý: {fname}")

                try:
                    res = plotter.process_dwg_file(
                        dwg_path=dwg_path,
                        temp_dir=out_dir,
                        file_index=i,
                        pc3_name=pc3,
                        ctb_name=ctb,
                        exclude_keywords=[],
                        paper_mode=paper,
                    )
                    all_pdf_results.extend(res)
                except Exception as e:
                    failed_files += 1
                    self.console.log(f"  [LỖI]: {e}")

                self.progress_bar.set((i / float(total)) * (0.85 if merge else 1.0))

            if merge and all_pdf_results:
                self.console.log(f"\nĐang gộp {len(all_pdf_results)} bản vẽ PDF vào: {mname}...")
                comb_path = os.path.join(out_dir, mname)
                try:
                    merge_pdfs_with_bookmarks(all_pdf_results, comb_path, log_callback=self.console.log)
                    self.console.log("-> Gộp PDF thành công!")
                except Exception as ce:
                    self.console.log(f"  [LỖI GỘP PDF]: {ce}")

            self.progress_bar.set(1.0)
            summary = f"HOÀN THÀNH IN HÀNG LOẠT! Tổng số trang: {len(all_pdf_results)}"
            if failed_files:
                summary += f" | {failed_files}/{total} file lỗi"
            self.console.log(summary + "\n")
            self.ctx.show_status(f"In hoàn tất: {len(all_pdf_results)} trang PDF.")
        except Exception as e:
            fatal_error = e
            self.console.log(f"\n[LỖI NGHIÊM TRỌNG]: {e}")
            self.console.log(traceback.format_exc())
            self.ctx.show_status("In thất bại — xem log để biết chi tiết.")
        finally:
            # Luôn mở khóa UI, kể cả khi luồng nền crash trước khi vào vòng lặp.
            self.is_processing = False
            self.btn_run.configure(state="normal", text="🚀 BẮT ĐẦU XUẤT PDF HÀNG LOẠT")
            self.btn_open_out.configure(state="normal")
            if fatal_error is None:
                msg = f"Đã xuất thành công {len(all_pdf_results)} trang PDF."
                if failed_files:
                    msg += f" ({failed_files} file lỗi, xem log)"
                self.ctx.show_toast("In AutoCAD Hoàn Tất!", msg, bar_type="success")
            else:
                self.ctx.show_toast("In AutoCAD Thất Bại", str(fatal_error), bar_type="error")

    def _open_output(self):
        p = self.picker_out.get_path()
        if os.path.isdir(p): os.startfile(p)
