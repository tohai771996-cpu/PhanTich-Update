# -*- coding: utf-8 -*-
"""
Module: app_gui.py
Mục đích: Giao diện Desktop trực quan (Tkinter GUI) cho công cụ HPCE Review Markups Consolidator.
"""

import os
import sys
import threading
import subprocess
import tkinter as tk
from tkinter import ttk, filedialog, messagebox

# Đảm bảo in Unicode tiếng Việt mượt mà trên Windows Console
try:
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(encoding='utf-8')
    if hasattr(sys.stderr, 'reconfigure'):
        sys.stderr.reconfigure(encoding='utf-8')
except Exception:
    pass

# Thêm repo root (chứa hpce_core) vào sys.path
BASE_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(BASE_DIR)
if REPO_ROOT not in sys.path:
    sys.path.insert(0, REPO_ROOT)

# Import core engines
from parsers import scan_review_folder
from consolidator import consolidate_markups
from excel_exporter import export_consolidation_to_excel


class MarkupConsolidatorApp:
    def __init__(self, root):
        self.root = root
        self.root.title("HPCE - Bộ Công Cụ Tổng Hợp Review Markup (Precast)")
        self.root.geometry("860x680")
        self.root.minsize(800, 600)
        self.root.configure(bg="#F8FAFC")

        # Cài đặt style giao diện
        self.setup_styles()

        # Biến điều khiển
        self.folder_path_var = tk.StringVar(value=r"C:\Users\HAI\HPCE Pty Ltd\Projects - Documents\HPCE\261125_GWH - Hunter Precast\ACAD\Incoming\Hunter Precast\Solace\3.Shop Drawing\Ground Floor\16.10.26 Review GF\Hai Comments")
        self.exclude_authors_var = tk.StringVar(value="HAI")
        self.project_name_var = tk.StringVar(value="Solace Apartment (Hunter Precast / GWH)")
        self.output_filename_var = tk.StringVar(value="Tong_Hop_Markup_GF_Review_Auto.xlsx")

        self.chk_pdf_var = tk.BooleanVar(value=True)
        self.chk_msg_var = tk.BooleanVar(value=True)
        self.chk_eml_var = tk.BooleanVar(value=True)
        self.chk_txt_var = tk.BooleanVar(value=True)

        self.last_output_path = None

        # Khởi tạo các thành phần giao diện
        self.create_widgets()

    def setup_styles(self):
        style = ttk.Style()
        style.theme_use("clam")

        # Màu sắc chủ đạo HPCE
        self.c_navy = "#1E293B"
        self.c_blue = "#2563EB"
        self.c_blue_hover = "#1D4ED8"
        self.c_bg = "#F8FAFC"
        self.c_card = "#FFFFFF"
        self.c_border = "#E2E8F0"

        style.configure("Card.TFrame", background=self.c_card, relief="solid", borderwidth=1)
        style.configure("Header.TLabel", font=("Calibri", 15, "bold"), background=self.c_navy, foreground="#FFFFFF")
        style.configure("SubHeader.TLabel", font=("Calibri", 9, "italic"), background=self.c_navy, foreground="#94A3B8")

        style.configure("CardTitle.TLabel", font=("Calibri", 11, "bold"), background=self.c_card, foreground=self.c_navy)
        style.configure("CardBody.TLabel", font=("Calibri", 9.5), background=self.c_card, foreground="#475569")

        style.configure("Primary.TButton", font=("Calibri", 11, "bold"), background=self.c_blue, foreground="#FFFFFF")
        style.map("Primary.TButton", background=[("active", self.c_blue_hover)])

        style.configure("Action.TButton", font=("Calibri", 9.5, "bold"), background="#0F766E", foreground="#FFFFFF")
        style.map("Action.TButton", background=[("active", "#115E59")])

        style.configure("Secondary.TButton", font=("Calibri", 9.5), background="#E2E8F0", foreground="#1E293B")

    def create_widgets(self):
        # 1. HEADER BANNER
        header_frame = tk.Frame(self.root, bg=self.c_navy, height=70)
        header_frame.pack(fill="x", side="top")

        lbl_title = ttk.Label(header_frame, text="🏗️  HPCE - REVIEW MARKUPS CONSOLIDATOR", style="Header.TLabel")
        lbl_title.pack(anchor="w", padx=20, pady=(12, 2))

        lbl_sub = ttk.Label(header_frame, text="Tự động trích xuất PDF/Email/Text ➔ Gom nhóm cấu kiện ➔ Đối chiếu chéo tư vấn ➔ Xuất Excel 5 Sheet chuẩn điều hành", style="SubHeader.TLabel")
        lbl_sub.pack(anchor="w", padx=20, pady=(0, 10))

        # Main Container
        main_container = tk.Frame(self.root, bg=self.c_bg)
        main_container.pack(fill="both", expand=True, padx=20, pady=15)

        # 2. CARD 1: CHỌN THƯ MỤC
        card_dir = tk.LabelFrame(main_container, text=" 📂 Thư Mục Chứa Hồ Sơ Review ", font=("Calibri", 10.5, "bold"),
                                 bg=self.c_card, fg=self.c_navy, padx=12, pady=10)
        card_dir.pack(fill="x", pady=(0, 10))

        dir_box = tk.Frame(card_dir, bg=self.c_card)
        dir_box.pack(fill="x")

        entry_dir = ttk.Entry(dir_box, textvariable=self.folder_path_var, font=("Calibri", 9.5))
        entry_dir.pack(side="left", fill="x", expand=True, padx=(0, 8))

        btn_browse = ttk.Button(dir_box, text="Chọn Thư Mục...", style="Secondary.TButton", command=self.on_browse_folder)
        btn_browse.pack(side="right")

        # 3. CARD 2: CẤU HÌNH BỘ LỌC & THÔNG TIN DỰ ÁN
        card_config = tk.LabelFrame(main_container, text=" ⚙️ Cấu Hình Lọc & Nguồn Dữ Liệu ", font=("Calibri", 10.5, "bold"),
                                    bg=self.c_card, fg=self.c_navy, padx=12, pady=10)
        card_config.pack(fill="x", pady=(0, 10))

        # Row 1: Exclude Author + Output filename
        row1 = tk.Frame(card_config, bg=self.c_card)
        row1.pack(fill="x", pady=2)

        lbl_author = ttk.Label(row1, text="Loại trừ Tác giả (cách nhau dấu phẩy):", style="CardBody.TLabel")
        lbl_author.grid(row=0, column=0, sticky="w", padx=(0, 8))
        entry_author = ttk.Entry(row1, textvariable=self.exclude_authors_var, width=18, font=("Calibri", 9.5))
        entry_author.grid(row=0, column=1, sticky="w", padx=(0, 20))

        lbl_out = ttk.Label(row1, text="Tên file Excel kết xuất:", style="CardBody.TLabel")
        lbl_out.grid(row=0, column=2, sticky="w", padx=(0, 8))
        entry_out = ttk.Entry(row1, textvariable=self.output_filename_var, width=32, font=("Calibri", 9.5))
        entry_out.grid(row=0, column=3, sticky="w")

        # Row 2: Project Name
        row2 = tk.Frame(card_config, bg=self.c_card)
        row2.pack(fill="x", pady=(6, 4))
        lbl_proj = ttk.Label(row2, text="Tên Dự Án:", style="CardBody.TLabel")
        lbl_proj.pack(side="left", padx=(0, 8))
        entry_proj = ttk.Entry(row2, textvariable=self.project_name_var, font=("Calibri", 9.5))
        entry_proj.pack(side="left", fill="x", expand=True)

        # Row 3: Checkbox sources
        row3 = tk.Frame(card_config, bg=self.c_card)
        row3.pack(fill="x", pady=(6, 2))
        ttk.Label(row3, text="Định dạng quét:", style="CardBody.TLabel").pack(side="left", padx=(0, 12))
        ttk.Checkbutton(row3, text="PDF Markup (Bluebeam)", variable=self.chk_pdf_var).pack(side="left", padx=8)
        ttk.Checkbutton(row3, text="Email Outlook (.msg)", variable=self.chk_msg_var).pack(side="left", padx=8)
        ttk.Checkbutton(row3, text="Email (.eml)", variable=self.chk_eml_var).pack(side="left", padx=8)
        ttk.Checkbutton(row3, text="Text Notes (.txt/.md)", variable=self.chk_txt_var).pack(side="left", padx=8)

        # 4. CARD 3: LOG & TIẾN TRÌNH
        card_log = tk.LabelFrame(main_container, text=" 📊 Nhật Ký Xử Lý & Tiến Trình ", font=("Calibri", 10.5, "bold"),
                                 bg=self.c_card, fg=self.c_navy, padx=12, pady=8)
        card_log.pack(fill="both", expand=True, pady=(0, 10))

        self.progress_bar = ttk.Progressbar(card_log, mode="determinate")
        self.progress_bar.pack(fill="x", pady=(2, 6))

        self.txt_log = tk.Text(card_log, bg="#0F172A", fg="#E2E8F0", insertbackground="#FFFFFF",
                               font=("Consolas", 9), height=10, relief="flat", padx=8, pady=8)
        self.txt_log.pack(fill="both", expand=True)

        # 5. BUTTON ACTION BAR
        action_bar = tk.Frame(main_container, bg=self.c_bg)
        action_bar.pack(fill="x", pady=(0, 5))

        self.btn_run = ttk.Button(action_bar, text="🚀 BẮT ĐẦU TỔNG HỢP EXCEL", style="Primary.TButton", command=self.on_start_processing)
        self.btn_run.pack(side="left", ipady=6, ipadx=15)

        self.btn_open_file = ttk.Button(action_bar, text="📂 Mở File Excel", style="Action.TButton", state="disabled", command=self.on_open_excel)
        self.btn_open_file.pack(side="right", padx=(8, 0), ipady=6, ipadx=10)

        self.btn_open_folder = ttk.Button(action_bar, text="📁 Mở Thư Mục", style="Secondary.TButton", state="disabled", command=self.on_open_folder)
        self.btn_open_folder.pack(side="right", ipady=6, ipadx=10)

        self.log("Sẵn sàng! Vui lòng chọn thư mục chứa hồ sơ review và bấm 'BẮT ĐẦU TỔNG HỢP EXCEL'.")

    def log(self, text):
        """In log ra màn hình console giao diện."""
        self.txt_log.insert(tk.END, text + "\n")
        self.txt_log.see(tk.END)

    def on_browse_folder(self):
        curr = self.folder_path_var.get()
        init_dir = curr if os.path.isdir(curr) else os.getcwd()
        selected = filedialog.askdirectory(initialdir=init_dir, title="Chọn thư mục chứa hồ sơ review")
        if selected:
            self.folder_path_var.set(selected)
            self.log(f"Đã chọn thư mục: {selected}")

    def on_start_processing(self):
        folder = self.folder_path_var.get().strip()
        if not folder or not os.path.isdir(folder):
            messagebox.showerror("Lỗi", "Vui lòng chọn thư mục review hợp lệ!")
            return

        self.btn_run.config(state="disabled")
        self.btn_open_file.config(state="disabled")
        self.btn_open_folder.config(state="disabled")
        self.progress_bar["value"] = 5

        # Chạy trong luồng riêng để UI luôn mượt mà
        threading.Thread(target=self.run_background_task, daemon=True).start()

    def run_background_task(self):
        folder = self.folder_path_var.get().strip()
        exclude_str = self.exclude_authors_var.get().strip()
        exclude_list = [a.strip() for a in exclude_str.split(",") if a.strip()]
        proj_name = self.project_name_var.get().strip()
        out_name = self.output_filename_var.get().strip()
        if not out_name.endswith(".xlsx"):
            out_name += ".xlsx"
        out_path = os.path.join(folder, out_name)

        enabled_types = {
            "pdf": self.chk_pdf_var.get(),
            "msg": self.chk_msg_var.get(),
            "eml": self.chk_eml_var.get(),
            "txt": self.chk_txt_var.get()
        }

        try:
            self.log("\n" + "=" * 60)
            self.log(f"Bắt đầu quét thư mục: {folder}")
            self.log(f"Danh sách tác giả loại trừ: {exclude_list}")
            self.progress_bar["value"] = 20

            # 1. Quét và trích xuất
            raw_records = scan_review_folder(folder, exclude_authors=exclude_list, enabled_types=enabled_types)
            self.log(f"➔ Đã tìm thấy: {len(raw_records)} markup hợp lệ (sau khi lọc tác giả).")
            self.progress_bar["value"] = 50

            if not raw_records:
                self.log("⚠️ Không tìm thấy markup nào phù hợp trong thư mục!")
                messagebox.showwarning("Thông báo", "Không tìm thấy annotation hoặc comment nào hợp lệ trong thư mục!")
                self.btn_run.config(state="normal")
                return

            # 2. Gom nhóm & đối chiếu trùng lặp
            self.log("Đang phân loại, gom nhóm cấu kiện và đối chiếu trùng lặp chéo giữa các bên...")
            consolidated = consolidate_markups(raw_records)
            self.progress_bar["value"] = 75

            # 3. Xuất file Excel
            self.log(f"Đang tạo bảng điều hành Excel 5 Sheet tại: {out_name}...")
            export_consolidation_to_excel(consolidated, out_path, project_name=proj_name)
            self.progress_bar["value"] = 100

            self.last_output_path = out_path
            self.log("✅ HOÀN TẤT THÀNH CÔNG!")
            self.log(f"File lưu tại: {out_path}")
            self.log("=" * 60)

            # Bật nút mở file
            self.root.after(0, self.on_task_finished_success, out_path)

        except Exception as e:
            self.log(f"❌ XẢY RA LỖI: {e}")
            messagebox.showerror("Lỗi thực thi", f"Quá trình xử lý gặp lỗi:\n{e}")
        finally:
            self.btn_run.config(state="normal")

    def on_task_finished_success(self, out_path):
        self.btn_open_file.config(state="normal")
        self.btn_open_folder.config(state="normal")
        if messagebox.askyesno("Thành công", f"Đã xuất thành công file Excel tổng hợp:\n{os.path.basename(out_path)}\n\nBạn có muốn mở file Excel ngay bây giờ không?"):
            self.on_open_excel()

    def on_open_excel(self):
        if self.last_output_path and os.path.isfile(self.last_output_path):
            try:
                os.startfile(self.last_output_path)
            except Exception as e:
                messagebox.showerror("Lỗi", f"Không thể mở file: {e}")

    def on_open_folder(self):
        folder = self.folder_path_var.get().strip()
        if folder and os.path.isdir(folder):
            try:
                subprocess.Popen(f'explorer "{folder}"')
            except Exception as e:
                messagebox.showerror("Lỗi", f"Không thể mở thư mục: {e}")


def main():
    root = tk.Tk()
    app = MarkupConsolidatorApp(root)
    root.mainloop()


if __name__ == "__main__":
    main()
