# -*- coding: utf-8 -*-
"""
app.py - Giao diện Desktop chuyên nghiệp bằng CustomTkinter
cho ứng dụng so sánh Overlay PDF phong cách Bluebeam Revu.
"""
import os
import threading
import time
from tkinter import filedialog, messagebox
import customtkinter as ctk

from core.matcher import find_drawing_pairs
from core.engine import process_single_pair, combine_pdf_files


class PDFOverlayApp(ctk.CTk):
    def __init__(self):
        super().__init__()

        # Thiết lập cửa sổ
        self.title("Bluebeam-Style PDF Batch Overlay Comparison Tool")
        self.geometry("1100, 780")
        self.minsize(950, 650)
        ctk.set_appearance_mode("System")
        ctk.set_default_color_theme("blue")

        # Trạng thái dữ liệu
        self.old_folder = ""
        self.new_folder = ""
        self.output_folder = ""
        self.pairs_data = []  # List of dicts
        self.pair_checkboxes = []  # List of CTkCheckBox variables
        self.is_processing = False

        self._build_ui()

    def _build_ui(self):
        # Header Banner
        header_frame = ctk.CTkFrame(self, corner_radius=10, fg_color=("gray85", "gray17"))
        header_frame.pack(fill="x", padx=15, pady=(12, 8))

        title_label = ctk.CTkLabel(
            header_frame, 
            text="📑 BỘ SO SÁNH BẢN VẼ HÀNG LOẠT (BLUEBEAM OVERLAY ENGINE)", 
            font=ctk.CTkFont(size=18, weight="bold")
        )
        title_label.pack(anchor="w", padx=15, pady=(8, 2))

        sub_label = ctk.CTkLabel(
            header_frame,
            text="Tự động căn chỉnh điểm khớp (SIFT Auto-Align) • Nhuộm Đỏ Halftone 50% bản vẽ cũ • Hòa trộn Multiply",
            font=ctk.CTkFont(size=12),
            text_color=("gray40", "gray70")
        )
        sub_label.pack(anchor="w", padx=15, pady=(0, 8))

        # Main Content Layout: 2 cột (Trái: Cấu hình & Bảng ghép cặp, Phải: Tùy chọn & Log)
        main_paned = ctk.CTkFrame(self, fg_color="transparent")
        main_paned.pack(fill="both", expand=True, padx=15, pady=5)
        main_paned.grid_columnconfigure(0, weight=6)
        main_paned.grid_columnconfigure(1, weight=4)
        main_paned.grid_rowconfigure(0, weight=1)

        # CỘT TRÁI: Chọn Thư mục & Bảng danh sách ghép cặp
        left_col = ctk.CTkFrame(main_paned, corner_radius=10)
        left_col.grid(row=0, column=0, sticky="nsew", padx=(0, 6), pady=0)
        left_col.grid_rowconfigure(2, weight=1)
        left_col.grid_columnconfigure(0, weight=1)

        # 1. Thư mục chọn
        folder_card = ctk.CTkFrame(left_col, fg_color="transparent")
        folder_card.pack(fill="x", padx=12, pady=10)

        # Folder Cũ
        lbl_old = ctk.CTkLabel(folder_card, text="Thư mục Bản vẽ CŨ (Old Revision):", font=ctk.CTkFont(weight="bold"))
        lbl_old.grid(row=0, column=0, sticky="w", pady=(2, 2))
        self.entry_old = ctk.CTkEntry(folder_card, placeholder_text="Chọn thư mục chứa bản vẽ đợt trước...")
        self.entry_old.grid(row=1, column=0, sticky="ew", padx=(0, 6), pady=(0, 6))
        btn_browse_old = ctk.CTkButton(folder_card, text="Duyệt...", width=80, command=self._browse_old_folder)
        btn_browse_old.grid(row=1, column=1, pady=(0, 6))

        # Folder Mới
        lbl_new = ctk.CTkLabel(folder_card, text="Thư mục Bản vẽ MỚI (New Revision):", font=ctk.CTkFont(weight="bold"))
        lbl_new.grid(row=2, column=0, sticky="w", pady=(2, 2))
        self.entry_new = ctk.CTkEntry(folder_card, placeholder_text="Chọn thư mục chứa bản vẽ đợt mới phát hành...")
        self.entry_new.grid(row=3, column=0, sticky="ew", padx=(0, 6), pady=(0, 6))
        btn_browse_new = ctk.CTkButton(folder_card, text="Duyệt...", width=80, command=self._browse_new_folder)
        btn_browse_new.grid(row=3, column=1, pady=(0, 6))

        # Folder Đầu ra
        lbl_out = ctk.CTkLabel(folder_card, text="Thư mục Lưu Kết Quả (Overlay Output):", font=ctk.CTkFont(weight="bold"))
        lbl_out.grid(row=4, column=0, sticky="w", pady=(2, 2))
        self.entry_out = ctk.CTkEntry(folder_card, placeholder_text="Mặc định: thư mục con _OVERLAY_OUTPUT trong folder mới...")
        self.entry_out.grid(row=5, column=0, sticky="ew", padx=(0, 6), pady=(0, 6))
        btn_browse_out = ctk.CTkButton(folder_card, text="Duyệt...", width=80, command=self._browse_out_folder)
        btn_browse_out.grid(row=5, column=1, pady=(0, 6))

        folder_card.grid_columnconfigure(0, weight=1)

        # Nút Quét & Ghép Cặp
        btn_scan = ctk.CTkButton(
            folder_card, 
            text="🔍 QUÉT & TỰ ĐỘNG GHÉP CẶP BẢN VẼ", 
            height=32,
            font=ctk.CTkFont(weight="bold"),
            fg_color="#107C41", hover_color="#0B5A2F",
            command=self._scan_and_match
        )
        btn_scan.grid(row=6, column=0, columnspan=2, sticky="ew", pady=(8, 4))

        # 2. Danh sách bản vẽ đã ghép cặp
        pair_header_frame = ctk.CTkFrame(left_col, fg_color="transparent")
        pair_header_frame.pack(fill="x", padx=12, pady=(4, 2))
        self.lbl_pair_summary = ctk.CTkLabel(
            pair_header_frame, 
            text="Danh sách bản vẽ: Chưa quét", 
            font=ctk.CTkFont(size=12, weight="bold")
        )
        self.lbl_pair_summary.pack(side="left")

        btn_select_all = ctk.CTkButton(
            pair_header_frame, text="Chọn tất cả", width=70, height=22, 
            font=ctk.CTkFont(size=11), command=self._toggle_select_all
        )
        btn_select_all.pack(side="right")

        self.table_scroll = ctk.CTkScrollableFrame(left_col, label_text="Các Cặp Bản Vẽ Sẽ Xử Lý")
        self.table_scroll.pack(fill="both", expand=True, padx=12, pady=(0, 10))

        # CỘT PHẢI: Tùy chọn nâng cao & Console Log
        right_col = ctk.CTkFrame(main_paned, corner_radius=10)
        right_col.grid(row=0, column=1, sticky="nsew", padx=(6, 0), pady=0)
        right_col.grid_rowconfigure(2, weight=1)
        right_col.grid_columnconfigure(0, weight=1)

        # Options Card
        opt_card = ctk.CTkFrame(right_col, fg_color="transparent")
        opt_card.pack(fill="x", padx=12, pady=10)

        lbl_settings = ctk.CTkLabel(opt_card, text="⚙️ TÙY CHỌN XỬ LÝ", font=ctk.CTkFont(weight="bold"))
        lbl_settings.pack(anchor="w", pady=(0, 6))

        # Switch Auto-Align
        self.sw_auto_align = ctk.CTkSwitch(
            opt_card, 
            text="Tự động căn chỉnh điểm khớp (Auto-Align SIFT)", 
            font=ctk.CTkFont(size=12)
        )
        self.sw_auto_align.select()
        self.sw_auto_align.pack(anchor="w", pady=4)

        # DPI Option
        lbl_dpi = ctk.CTkLabel(opt_card, text="Độ phân giải (DPI):", font=ctk.CTkFont(size=12))
        lbl_dpi.pack(anchor="w", pady=(6, 2))
        self.seg_dpi = ctk.CTkSegmentedButton(opt_card, values=["150 (Nhanh)", "200 (Chuẩn)", "300 (Ultra Nét)"])
        self.seg_dpi.set("200 (Chuẩn)")
        self.seg_dpi.pack(fill="x", pady=(0, 6))

        # Old Drawing Halftone Slider
        self.lbl_opacity = ctk.CTkLabel(opt_card, text="Độ mờ bản vẽ cũ (Halftone): 50%", font=ctk.CTkFont(size=12))
        self.lbl_opacity.pack(anchor="w", pady=(4, 2))
        self.slider_opacity = ctk.CTkSlider(opt_card, from_=0.2, to=0.8, number_of_steps=12, command=self._on_opacity_change)
        self.slider_opacity.set(0.5)
        self.slider_opacity.pack(fill="x", pady=(0, 6))

        # New Drawing Color Mode
        lbl_new_mode = ctk.CTkLabel(opt_card, text="Chế độ màu bản vẽ mới:", font=ctk.CTkFont(size=12))
        lbl_new_mode.pack(anchor="w", pady=(4, 2))
        self.seg_new_mode = ctk.CTkSegmentedButton(opt_card, values=["Màu gốc (Black/Original)", "Xanh lục (Bluebeam Cyan)"])
        self.seg_new_mode.set("Màu gốc (Black/Original)")
        self.seg_new_mode.pack(fill="x", pady=(0, 6))

        # Output Mode: File lẻ hoặc Combine
        lbl_export_mode = ctk.CTkLabel(opt_card, text="Định dạng xuất kết quả:", font=ctk.CTkFont(size=12))
        lbl_export_mode.pack(anchor="w", pady=(4, 2))
        self.seg_export_mode = ctk.CTkSegmentedButton(
            opt_card, 
            values=["File lẻ (Từng bản vẽ)", "Gộp 1 file (Combined)", "Cả hai (Lẻ + Gộp)"],
            command=self._on_export_mode_change
        )
        self.seg_export_mode.set("File lẻ (Từng bản vẽ)")
        self.seg_export_mode.pack(fill="x", pady=(0, 6))

        # Tên file gộp nếu chọn Combine
        self.frame_combined_name = ctk.CTkFrame(opt_card, fg_color="transparent")
        lbl_comb_name = ctk.CTkLabel(self.frame_combined_name, text="Tên file gộp:", font=ctk.CTkFont(size=11))
        lbl_comb_name.pack(side="left", padx=(0, 4))
        self.entry_combined_name = ctk.CTkEntry(self.frame_combined_name, height=26, font=ctk.CTkFont(size=11))
        self.entry_combined_name.insert(0, "_ALL_OVERLAY_COMBINED.pdf")
        self.entry_combined_name.pack(side="left", fill="x", expand=True)

        # Action Button: BẮT ĐẦU CHẠY
        self.btn_run = ctk.CTkButton(
            right_col, 
            text="🚀 BẮT ĐẦU CHẠY OVERLAY", 
            height=40,
            font=ctk.CTkFont(size=14, weight="bold"),
            fg_color="#0066CC", hover_color="#0052A3",
            command=self._start_processing
        )
        self.btn_run.pack(fill="x", padx=12, pady=(6, 6))

        # Progress bar & Status
        self.progress_bar = ctk.CTkProgressBar(right_col)
        self.progress_bar.set(0)
        self.progress_bar.pack(fill="x", padx=12, pady=(2, 4))

        self.lbl_status = ctk.CTkLabel(right_col, text="Trạng thái: Sẵn sàng", font=ctk.CTkFont(size=11), text_color=("gray40", "gray70"))
        self.lbl_status.pack(anchor="w", padx=12, pady=(0, 4))

        # Console Log Box
        lbl_log = ctk.CTkLabel(right_col, text="Nhật ký xử lý (Log Console):", font=ctk.CTkFont(size=12, weight="bold"))
        lbl_log.pack(anchor="w", padx=12, pady=(6, 2))

        self.txt_log = ctk.CTkTextbox(right_col, font=ctk.CTkFont(family="Consolas", size=11), wrap="word")
        self.txt_log.pack(fill="both", expand=True, padx=12, pady=(0, 8))

        # Bottom Bar: Nút mở thư mục kết quả
        self.btn_open_folder = ctk.CTkButton(
            right_col, text="📂 Mở Thư Mục Kết Quả", height=28, 
            state="disabled", command=self._open_result_folder
        )
        self.btn_open_folder.pack(fill="x", padx=12, pady=(0, 12))

    # --- SỰ KIỆN GIAO DIỆN ---

    def _browse_old_folder(self):
        f = filedialog.askdirectory(title="Chọn thư mục chứa bản vẽ CŨ")
        if f:
            self.old_folder = os.path.normpath(f)
            self.entry_old.delete(0, "end")
            self.entry_old.insert(0, self.old_folder)
            self._auto_set_output_folder()

    def _browse_new_folder(self):
        f = filedialog.askdirectory(title="Chọn thư mục chứa bản vẽ MỚI")
        if f:
            self.new_folder = os.path.normpath(f)
            self.entry_new.delete(0, "end")
            self.entry_new.insert(0, self.new_folder)
            self._auto_set_output_folder()

    def _browse_out_folder(self):
        f = filedialog.askdirectory(title="Chọn thư mục lưu kết quả Overlay")
        if f:
            self.output_folder = os.path.normpath(f)
            self.entry_out.delete(0, "end")
            self.entry_out.insert(0, self.output_folder)

    def _auto_set_output_folder(self):
        if self.new_folder and not self.entry_out.get().strip():
            self.output_folder = os.path.join(self.new_folder, "_OVERLAY_OUTPUT")
            self.entry_out.delete(0, "end")
            self.entry_out.insert(0, self.output_folder)

    def _on_opacity_change(self, val):
        pct = int(round(val * 100))
        self.lbl_opacity.configure(text=f"Độ mờ bản vẽ cũ (Halftone): {pct}%")

    def _on_export_mode_change(self, val):
        if "Gộp" in val or "Cả hai" in val:
            self.frame_combined_name.pack(fill="x", pady=(0, 6))
        else:
            self.frame_combined_name.pack_forget()

    def _log(self, message):
        timestamp = time.strftime("[%H:%M:%S] ")
        self.after(0, self._append_log_text, timestamp + message + "\n")

    def _append_log_text(self, text):
        self.txt_log.insert("end", text)
        self.txt_log.see("end")

    def _toggle_select_all(self):
        if not self.pair_checkboxes:
            return
        # Nếu bất kỳ cái nào chưa chọn thì chọn hết, ngược lại bỏ chọn hết
        any_unselected = any(var.get() == 0 for var, _ in self.pair_checkboxes)
        new_val = 1 if any_unselected else 0
        for var, _ in self.pair_checkboxes:
            var.set(new_val)

    def _scan_and_match(self):
        old_dir = self.entry_old.get().strip()
        new_dir = self.entry_new.get().strip()

        if not old_dir or not os.path.isdir(old_dir):
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn Thư mục Bản vẽ Cũ hợp lệ!")
            return
        if not new_dir or not os.path.isdir(new_dir):
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn Thư mục Bản vẽ Mới hợp lệ!")
            return

        self._auto_set_output_folder()
        self._log(f"Bắt đầu quét bản vẽ giữa:\n  Cũ: {old_dir}\n  Mới: {new_dir}")

        pairs, unmatched_old, unmatched_new = find_drawing_pairs(old_dir, new_dir)
        self.pairs_data = pairs
        self._populate_pairs_table(pairs, unmatched_old, unmatched_new)

    def _populate_pairs_table(self, pairs, unmatched_old, unmatched_new):
        # Dọn dẹp table cũ
        for widget in self.table_scroll.winfo_children():
            widget.destroy()
        self.pair_checkboxes = []

        total_pairs = len(pairs)
        self.lbl_pair_summary.configure(
            text=f"Tìm thấy: {total_pairs} cặp | Cũ chưa ghép: {len(unmatched_old)} | Mới chưa ghép: {len(unmatched_new)}"
        )

        if total_pairs == 0:
            lbl_empty = ctk.CTkLabel(
                self.table_scroll, 
                text="Không tìm thấy cặp bản vẽ nào phù hợp.\n(Hãy kiểm tra lại tên file hoặc định dạng PDF)",
                text_color="gray"
            )
            lbl_empty.pack(pady=20)
            self._log("Không tìm thấy cặp bản vẽ nào phù hợp.")
            return

        self._log(f"Đã ghép thành công {total_pairs} cặp bản vẽ.")
        if unmatched_old:
            self._log(f"Các file cũ chưa có cặp: {', '.join(unmatched_old)}")
        if unmatched_new:
            self._log(f"Các file mới chưa có cặp: {', '.join(unmatched_new)}")

        # Render danh sách
        for idx, p in enumerate(pairs):
            row_frame = ctk.CTkFrame(self.table_scroll, fg_color=("gray95", "gray20"), corner_radius=6)
            row_frame.pack(fill="x", padx=4, pady=3)

            var = ctk.IntVar(value=1)
            self.pair_checkboxes.append((var, p))

            chk = ctk.CTkCheckBox(row_frame, text="", variable=var, width=24)
            chk.pack(side="left", padx=(8, 4), pady=6)

            info_text = f"[{p['match_type']}]  {p['base_name']}\nCũ: {p['old_file']}  ➔  Mới: {p['new_file']}"
            lbl_info = ctk.CTkLabel(row_frame, text=info_text, justify="left", font=ctk.CTkFont(size=11))
            lbl_info.pack(side="left", padx=4, pady=4, fill="x", expand=True)

    def _open_result_folder(self):
        out_dir = self.entry_out.get().strip()
        if os.path.isdir(out_dir):
            os.startfile(out_dir)
        else:
            messagebox.showwarning("Thông báo", "Thư mục kết quả chưa tồn tại.")

    # --- TIẾN TRÌNH XỬ LÝ NỀN (BACKGROUND WORKER) ---

    def _start_processing(self):
        if self.is_processing:
            return

        # Lấy danh sách các cặp được tích chọn
        selected_pairs = [p for var, p in self.pair_checkboxes if var.get() == 1]

        if not selected_pairs:
            messagebox.showwarning("Cảnh báo", "Vui lòng chọn ít nhất 1 cặp bản vẽ để xử lý!")
            return

        out_dir = self.entry_out.get().strip()
        if not out_dir:
            messagebox.showwarning("Cảnh báo", "Vui lòng chỉ định Thư mục Lưu Kết Quả!")
            return

        # Đọc tùy chọn
        auto_align = self.sw_auto_align.get() == 1
        dpi_str = self.seg_dpi.get()
        if "150" in dpi_str:
            dpi = 150
        elif "300" in dpi_str:
            dpi = 300
        else:
            dpi = 200

        opacity = round(self.slider_opacity.get(), 2)
        mode_str = self.seg_new_mode.get()
        new_mode = "cyan" if "Cyan" in mode_str or "Xanh" in mode_str else "original"

        # Định dạng xuất
        export_mode_str = self.seg_export_mode.get()
        if "Gộp" in export_mode_str:
            export_mode = "combined"
        elif "Cả hai" in export_mode_str:
            export_mode = "both"
        else:
            export_mode = "separate"

        comb_name = self.entry_combined_name.get().strip()
        if not comb_name:
            comb_name = "_ALL_OVERLAY_COMBINED.pdf"
        elif not comb_name.lower().endswith(".pdf"):
            comb_name += ".pdf"

        # Khóa nút bấm
        self.is_processing = True
        self.btn_run.configure(state="disabled", text="⏳ Đang xử lý...")
        self.btn_open_folder.configure(state="disabled")
        self.progress_bar.set(0)

        # Chạy trong luồng riêng để không đơ UI
        worker_thread = threading.Thread(
            target=self._run_batch_worker,
            args=(selected_pairs, out_dir, dpi, auto_align, opacity, new_mode, export_mode, comb_name),
            daemon=True
        )
        worker_thread.start()

    def _run_batch_worker(self, pairs, out_dir, dpi, auto_align, opacity, new_mode, export_mode, comb_name):
        total = len(pairs)
        self._log(f"\n==========================================")
        self._log(f"BẮT ĐẦU XỬ LÝ {total} CẶP BẢN VẼ (DPI={dpi}, Halftone={int(opacity*100)}%)")
        self._log(f"Chế độ xuất: {export_mode.upper()} {'(' + comb_name + ')' if export_mode != 'separate' else ''}")
        self._log(f"==========================================")

        success_count = 0
        error_count = 0
        generated_items = []

        for i, p in enumerate(pairs):
            idx = i + 1
            base_name = p["base_name"].replace(" ≈ ", "_VS_")
            # Tên file xuất ra: <BaseName>_OVERLAY.pdf
            clean_out_name = f"{base_name}_OVERLAY.pdf"
            output_file = os.path.join(out_dir, clean_out_name)

            self.after(0, lambda curr=idx, tot=total, name=p['old_file']: 
                       self.lbl_status.configure(text=f"Đang xử lý [{curr}/{tot}]: {name}"))
            self._log(f"[{idx}/{total}] Đang xử lý: {p['old_file']} & {p['new_file']}")

            try:
                process_single_pair(
                    old_pdf_path=p["old_path"],
                    new_pdf_path=p["new_path"],
                    output_pdf_path=output_file,
                    dpi=dpi,
                    auto_align=auto_align,
                    old_opacity=opacity,
                    new_mode=new_mode,
                    log_callback=self._log
                )
                success_count += 1
                generated_items.append((output_file, base_name))
            except Exception as e:
                error_count += 1
                self._log(f"  [LỖI]: Không thể xử lý cặp này. Chi tiết: {str(e)}")

            # Cập nhật thanh tiến trình
            progress = (idx / float(total)) * (0.85 if export_mode != "separate" else 1.0)
            self.after(0, lambda val=progress: self.progress_bar.set(val))

        # Xử lý Gộp file (Combine) nếu người dùng chọn
        if export_mode in ("combined", "both") and generated_items:
            self._log(f"\n------------------------------------------")
            self._log(f"Đang tiến hành GỘP (Combine) {len(generated_items)} bản vẽ vào 1 file duy nhất...")
            comb_out_path = os.path.join(out_dir, comb_name)
            try:
                combine_pdf_files(generated_items, comb_out_path, log_callback=self._log)
                self._log(f"  -> File gộp đã tạo: {comb_name} (Đã đính kèm mục lục Bookmarks)")
            except Exception as ce:
                self._log(f"  [LỖI GỘP FILE]: {str(ce)}")

            # Nếu chỉ chọn "Gộp 1 file" (combined), dọn dẹp các file lẻ tạm thời
            if export_mode == "combined":
                self._log(f"  -> Đang dọn dẹp các file lẻ theo yêu cầu chỉ giữ lại 1 file gộp...")
                for fpath, _ in generated_items:
                    try:
                        if os.path.isfile(fpath):
                            os.remove(fpath)
                    except Exception:
                        pass

            self.after(0, lambda: self.progress_bar.set(1.0))

        self._log(f"\n==========================================")
        self._log(f"HOÀN THÀNH TẤT CẢ! Thành công: {success_count}/{total} | Lỗi: {error_count}")
        self._log(f"Thư mục lưu file: {out_dir}")
        self._log(f"==========================================\n")

        # Mở khóa UI
        self.after(0, self._on_finish_batch, success_count, total)

    def _on_finish_batch(self, success_count, total):
        self.is_processing = False
        self.btn_run.configure(state="normal", text="🚀 BẮT ĐẦU CHẠY OVERLAY")
        self.btn_open_folder.configure(state="normal")
        self.lbl_status.configure(text=f"Hoàn thành: {success_count}/{total} bản vẽ thành công.")
        messagebox.showinfo("Thành công", f"Đã hoàn thành so sánh {success_count}/{total} cặp bản vẽ!\nKết quả đã lưu trong thư mục đầu ra.")


def main():
    app = PDFOverlayApp()
    app.mainloop()


if __name__ == "__main__":
    main()
