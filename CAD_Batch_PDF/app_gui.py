# -*- coding: utf-8 -*-
"""
Desktop GUI Application for Batch Exporting AutoCAD Layouts to a Single Multi-page PDF.
Uses AutoCAD 2024 Core Console (accoreconsole.exe) with Multi-Core Parallel Execution + PyMuPDF.
"""

import os
import sys
import json
import time
import shutil
import tempfile
import threading
import datetime
import ctypes
from concurrent.futures import ThreadPoolExecutor, as_completed
import tkinter as tk
from tkinter import ttk, filedialog, messagebox

# Thêm repo root (chứa hpce_core) vào sys.path
BASE_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(BASE_DIR)
if REPO_ROOT not in sys.path:
    sys.path.insert(0, REPO_ROOT)

from cad_com_engine import (
    AutoCADBatchPlotter,
    list_available_ctb_files,
    list_available_pc3_files,
    list_paper_size_modes,
    ensure_custom_ctb_installed,
    get_autocad_plot_styles_dir,
)
from pdf_merger import merge_pdfs_with_bookmarks


CONFIG_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "config.json")


def enable_high_dpi():
    """Enables crisp High-DPI rendering on Windows."""
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(1)
    except Exception:
        try:
            ctypes.windll.user32.SetProcessDPIAware()
        except Exception:
            pass


class BatchCadToPdfApp(tk.Tk):
    def __init__(self):
        super().__init__()
        self.title("HPCE - Xuất Bản Vẽ AutoCAD (Layout) Ra PDF Hàng Loạt (Siêu Tốc)")
        self.geometry("1000x780")
        self.minsize(900, 680)
        self.configure(bg="#F8FAFC")

        self.dwg_files = []  # List of normalized full paths
        self.is_running = False
        self.stop_event = threading.Event()
        self.config_data = self._load_config()

        self._setup_styles()
        self._build_ui()
        self._restore_saved_settings()
        self.protocol("WM_DELETE_WINDOW", self._on_close)

        # Bring window to front on launch
        self.lift()
        self.attributes("-topmost", True)
        self.after(500, lambda: self.attributes("-topmost", False))
        self.focus_force()

    def _load_config(self):
        default_cfg = {
            "last_folder": "",
            "recursive_scan": True,
            "selected_ctb": "HPCE - REO revit.ctb",
            "selected_pc3": "DWG To PDF.pc3",
            "paper_mode": "Auto (Tự nhận diện khổ A1 / A3 theo khung bản vẽ)",
            "parallel_workers": 3,
            "exclude_keywords": "Layout2, Nhap, Draft",
            "add_bookmarks": True,
            "keep_single_pdfs": False,
            "open_after_done": True,
            "last_output_pdf": "",
        }
        if os.path.isfile(CONFIG_FILE):
            try:
                with open(CONFIG_FILE, "r", encoding="utf-8") as f:
                    saved = json.load(f)
                default_cfg.update(saved)
            except Exception:
                pass
        return default_cfg

    def _save_config(self):
        self.config_data["recursive_scan"] = bool(self.var_recursive.get())
        self.config_data["selected_ctb"] = self.var_ctb.get().strip()
        self.config_data["selected_pc3"] = self.var_pc3.get().strip()
        self.config_data["paper_mode"] = self.var_paper.get().strip()
        try:
            self.config_data["parallel_workers"] = int(self.var_workers.get())
        except Exception:
            self.config_data["parallel_workers"] = 3
        self.config_data["exclude_keywords"] = self.var_exclude.get().strip()
        self.config_data["add_bookmarks"] = bool(self.var_bookmarks.get())
        self.config_data["keep_single_pdfs"] = bool(self.var_keep_single.get())
        self.config_data["open_after_done"] = bool(self.var_open_after.get())
        self.config_data["last_output_pdf"] = self.var_output_pdf.get().strip()
        try:
            with open(CONFIG_FILE, "w", encoding="utf-8") as f:
                json.dump(self.config_data, f, ensure_ascii=False, indent=2)
        except Exception:
            pass

    def _setup_styles(self):
        style = ttk.Style(self)
        if "vista" in style.theme_names():
            style.theme_use("vista")
        elif "clam" in style.theme_names():
            style.theme_use("clam")

        style.configure("TFrame", background="#F8FAFC")
        style.configure("TLabelframe", background="#F8FAFC", font=("Segoe UI", 10, "bold"))
        style.configure("TLabelframe.Label", background="#F8FAFC", foreground="#0F172A", font=("Segoe UI", 10, "bold"))
        style.configure("TLabel", background="#F8FAFC", foreground="#1E293B", font=("Segoe UI", 9))
        style.configure("TCheckbutton", background="#F8FAFC", foreground="#1E293B", font=("Segoe UI", 9))
        style.configure("TButton", font=("Segoe UI", 9))
        style.configure("Treeview", font=("Segoe UI", 9), rowheight=25)
        style.configure("Treeview.Heading", font=("Segoe UI", 9, "bold"))

    def _build_ui(self):
        # Header Banner
        header = tk.Frame(self, bg="#0F172A", height=54)
        header.pack(fill=tk.X, side=tk.TOP)
        lbl_title = tk.Label(
            header,
            text="🖨️ TOOL XUẤT BẢN VẼ AUTOCAD (LAYOUT) RA PDF GỘP TỰ ĐỘNG",
            bg="#0F172A",
            fg="#F8FAFC",
            font=("Segoe UI", 12, "bold"),
            padx=16,
            pady=10,
        )
        lbl_title.pack(side=tk.LEFT)
        lbl_sub = tk.Label(
            header,
            text="Engine: AutoCAD 2024 Core Console Đa Luồng (Không lỗi COM, Tự bỏ qua Layout trống)",
            bg="#0F172A",
            fg="#38BDF8",
            font=("Segoe UI", 9, "bold"),
            padx=16,
        )
        lbl_sub.pack(side=tk.RIGHT)

        main_container = ttk.Frame(self, padding=12)
        main_container.pack(fill=tk.BOTH, expand=True)

        # ================= SECTION 1: DWG SOURCE =================
        sec_files = ttk.LabelFrame(main_container, text=" 1. Danh sách Bản vẽ AutoCAD (.dwg) cần xuất ", padding=10)
        sec_files.pack(fill=tk.BOTH, expand=True, pady=(0, 8))

        toolbar = ttk.Frame(sec_files)
        toolbar.pack(fill=tk.X, pady=(0, 6))

        btn_add_dir = ttk.Button(toolbar, text="📂 Chọn Thư mục DWG...", command=self._on_add_folder)
        btn_add_dir.pack(side=tk.LEFT, padx=(0, 6))

        self.var_recursive = tk.BooleanVar(value=True)
        chk_rec = ttk.Checkbutton(toolbar, text="Quét cả thư mục con", variable=self.var_recursive)
        chk_rec.pack(side=tk.LEFT, padx=(0, 12))

        btn_add_files = ttk.Button(toolbar, text="📄 Thêm File DWG lẻ...", command=self._on_add_files)
        btn_add_files.pack(side=tk.LEFT, padx=(0, 6))

        btn_open_cad = ttk.Button(
            toolbar,
            text="🔄 Lấy các bản vẽ đang mở trong AutoCAD",
            command=self._on_fetch_open_cad_docs,
        )
        btn_open_cad.pack(side=tk.LEFT, padx=(0, 6))

        self.lbl_count = ttk.Label(toolbar, text="Tổng: 0 file", font=("Segoe UI", 9, "bold"))
        self.lbl_count.pack(side=tk.RIGHT, padx=4)

        # Treeview + Scrollbar + Order buttons
        list_frame = ttk.Frame(sec_files)
        list_frame.pack(fill=tk.BOTH, expand=True)

        columns = ("stt", "filename", "folder")
        self.tree = ttk.Treeview(list_frame, columns=columns, show="headings", selectmode="extended", height=7)
        self.tree.heading("stt", text="STT")
        self.tree.heading("filename", text="Tên File DWG")
        self.tree.heading("folder", text="Đường dẫn đầy đủ")

        self.tree.column("stt", width=50, anchor=tk.CENTER, stretch=False)
        self.tree.column("filename", width=260, anchor=tk.W, stretch=False)
        self.tree.column("folder", width=500, anchor=tk.W, stretch=True)

        vsb = ttk.Scrollbar(list_frame, orient="vertical", command=self.tree.yview)
        self.tree.configure(yscrollcommand=vsb.set)
        self.tree.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        vsb.pack(side=tk.LEFT, fill=tk.Y)

        order_frame = ttk.Frame(list_frame, padding=(8, 0, 0, 0))
        order_frame.pack(side=tk.RIGHT, fill=tk.Y)

        ttk.Button(order_frame, text="⬆ Lên", width=13, command=self._move_up).pack(pady=2)
        ttk.Button(order_frame, text="⬇ Xuống", width=13, command=self._move_down).pack(pady=2)
        ttk.Button(order_frame, text="🔃 Sắp xếp A→Z", width=13, command=self._sort_az).pack(pady=2)
        ttk.Button(order_frame, text="❌ Xóa dòng", width=13, command=self._remove_selected).pack(pady=2)
        ttk.Button(order_frame, text="🗑 Xóa tất cả", width=13, command=self._clear_all).pack(pady=2)

        # ================= SECTION 2: PLOT SETTINGS & LAYOUT FILTER =================
        sec_settings = ttk.LabelFrame(
            main_container,
            text=" 2. Thiết lập Nét in (.ctb), Khổ giấy & Bộ lọc Layout ",
            padding=10,
        )
        sec_settings.pack(fill=tk.X, pady=(0, 8))

        grid_f = ttk.Frame(sec_settings)
        grid_f.pack(fill=tk.X)
        grid_f.columnconfigure(1, weight=1)
        grid_f.columnconfigure(3, weight=1)

        # Row 0: Plot Style (.ctb) & Plotter (.pc3)
        ttk.Label(grid_f, text="Nét in (Plot Style .ctb):").grid(row=0, column=0, sticky=tk.W, padx=(0, 8), pady=4)

        ctb_box_frame = ttk.Frame(grid_f)
        ctb_box_frame.grid(row=0, column=1, sticky=tk.EW, padx=(0, 16), pady=4)

        self.ctb_list = list_available_ctb_files()
        self.var_ctb = tk.StringVar()
        self.cmb_ctb = ttk.Combobox(ctb_box_frame, textvariable=self.var_ctb, values=self.ctb_list, state="readonly")
        self.cmb_ctb.pack(side=tk.LEFT, fill=tk.X, expand=True)

        btn_browse_ctb = ttk.Button(ctb_box_frame, text="Chọn file .ctb...", width=14, command=self._on_browse_ctb)
        btn_browse_ctb.pack(side=tk.LEFT, padx=(6, 0))

        ttk.Label(grid_f, text="Máy in PDF (.pc3):").grid(row=0, column=2, sticky=tk.W, padx=(0, 8), pady=4)
        self.pc3_list = list_available_pc3_files()
        self.var_pc3 = tk.StringVar()
        self.cmb_pc3 = ttk.Combobox(grid_f, textvariable=self.var_pc3, values=self.pc3_list, state="readonly")
        self.cmb_pc3.grid(row=0, column=3, sticky=tk.EW, pady=4)

        # Row 1: Paper size & Parallel workers
        ttk.Label(grid_f, text="Khổ giấy PDF:").grid(row=1, column=0, sticky=tk.W, padx=(0, 8), pady=4)
        self.paper_list = list_paper_size_modes()
        self.var_paper = tk.StringVar()
        self.cmb_paper = ttk.Combobox(grid_f, textvariable=self.var_paper, values=self.paper_list, state="readonly")
        self.cmb_paper.grid(row=1, column=1, sticky=tk.EW, padx=(0, 16), pady=4)

        ttk.Label(grid_f, text="Số luồng chạy song song:").grid(row=1, column=2, sticky=tk.W, padx=(0, 8), pady=4)
        self.var_workers = tk.StringVar(value="3")
        cmb_workers = ttk.Combobox(
            grid_f,
            textvariable=self.var_workers,
            values=["1", "2", "3", "4", "6"],
            state="readonly",
            width=8,
        )
        cmb_workers.grid(row=1, column=3, sticky=tk.W, pady=4)

        # Row 2: Exclude Layouts keywords
        ttk.Label(grid_f, text="Bỏ qua Layout nháp:").grid(row=2, column=0, sticky=tk.W, padx=(0, 8), pady=4)
        self.var_exclude = tk.StringVar()
        ent_exclude = ttk.Entry(grid_f, textvariable=self.var_exclude)
        ent_exclude.grid(row=2, column=1, columnspan=3, sticky=tk.EW, pady=4)

        lbl_hint = ttk.Label(
            sec_settings,
            text="💡 Các tab Layout trống (0 đối tượng, như Layout2 mặc định) và tab 'Model' luôn tự động được bỏ qua.",
            foreground="#64748B",
        )
        lbl_hint.pack(anchor=tk.W, pady=(2, 6))

        # Checkboxes row
        opts_frame = ttk.Frame(sec_settings)
        opts_frame.pack(fill=tk.X)

        self.var_bookmarks = tk.BooleanVar(value=True)
        ttk.Checkbutton(
            opts_frame,
            text="Tạo mục lục Bookmark (Tên file DWG ➔ Tên Layout) trong file PDF tổng",
            variable=self.var_bookmarks,
        ).pack(side=tk.LEFT, padx=(0, 18))

        self.var_keep_single = tk.BooleanVar(value=False)
        ttk.Checkbutton(
            opts_frame,
            text="Giữ lại cả các file PDF lẻ từng bản vẽ (vào thư mục PDF_Le)",
            variable=self.var_keep_single,
        ).pack(side=tk.LEFT, padx=(0, 18))

        self.var_open_after = tk.BooleanVar(value=True)
        ttk.Checkbutton(
            opts_frame,
            text="Mở file PDF ngay khi xong",
            variable=self.var_open_after,
        ).pack(side=tk.LEFT)

        # ================= SECTION 3: OUTPUT PDF & ACTION =================
        sec_out = ttk.LabelFrame(main_container, text=" 3. Đường dẫn Lưu File PDF Tổng hợp & Thực thi ", padding=10)
        sec_out.pack(fill=tk.X, pady=(0, 8))

        out_row = ttk.Frame(sec_out)
        out_row.pack(fill=tk.X, pady=(0, 8))

        ttk.Label(out_row, text="File PDF đầu ra:").pack(side=tk.LEFT, padx=(0, 8))
        self.var_output_pdf = tk.StringVar()
        ent_out = ttk.Entry(out_row, textvariable=self.var_output_pdf)
        ent_out.pack(side=tk.LEFT, fill=tk.X, expand=True, padx=(0, 8))

        btn_save_as = ttk.Button(out_row, text="💾 Chọn nơi lưu...", command=self._on_browse_output_pdf)
        btn_save_as.pack(side=tk.LEFT)

        action_row = ttk.Frame(sec_out)
        action_row.pack(fill=tk.X)

        self.progress = ttk.Progressbar(action_row, orient="horizontal", mode="determinate")
        self.progress.pack(side=tk.LEFT, fill=tk.X, expand=True, padx=(0, 12))

        self.btn_run = tk.Button(
            action_row,
            text="🚀 BẮT ĐẦU XUẤT & GỘP PDF",
            bg="#0284C7",
            fg="#FFFFFF",
            activebackground="#0369A1",
            activeforeground="#FFFFFF",
            font=("Segoe UI", 10, "bold"),
            padx=18,
            pady=6,
            relief=tk.FLAT,
            cursor="hand2",
            command=self._on_start_export,
        )
        self.btn_run.pack(side=tk.LEFT, padx=(0, 8))

        self.btn_stop = tk.Button(
            action_row,
            text="⏹ DỪNG",
            bg="#DC2626",
            fg="#FFFFFF",
            activebackground="#B91C1C",
            activeforeground="#FFFFFF",
            font=("Segoe UI", 10, "bold"),
            padx=12,
            pady=6,
            relief=tk.FLAT,
            state=tk.DISABLED,
            command=self._on_stop_export,
        )
        self.btn_stop.pack(side=tk.LEFT)

        # ================= SECTION 4: REAL-TIME LOG =================
        sec_log = ttk.LabelFrame(main_container, text=" Nhật ký Xử lý Chi tiết (Log) ", padding=8)
        sec_log.pack(fill=tk.BOTH, expand=True)

        self.txt_log = tk.Text(
            sec_log,
            height=9,
            bg="#0F172A",
            fg="#E2E8F0",
            insertbackground="#FFFFFF",
            font=("Consolas", 9),
            relief=tk.FLAT,
            padx=8,
            pady=6,
        )
        log_scroll = ttk.Scrollbar(sec_log, orient="vertical", command=self.txt_log.yview)
        self.txt_log.configure(yscrollcommand=log_scroll.set)
        self.txt_log.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        log_scroll.pack(side=tk.RIGHT, fill=tk.Y)

    def _restore_saved_settings(self):
        self.var_recursive.set(bool(self.config_data.get("recursive_scan", True)))

        saved_ctb = self.config_data.get("selected_ctb", "HPCE - REO revit.ctb")
        if saved_ctb in self.ctb_list:
            self.var_ctb.set(saved_ctb)
        elif self.ctb_list:
            self.var_ctb.set(self.ctb_list[0])
        else:
            self.var_ctb.set("monochrome.ctb")

        saved_pc3 = self.config_data.get("selected_pc3", "DWG To PDF.pc3")
        if saved_pc3 in self.pc3_list:
            self.var_pc3.set(saved_pc3)
        elif self.pc3_list:
            self.var_pc3.set(self.pc3_list[0])
        else:
            self.var_pc3.set("DWG To PDF.pc3")

        saved_paper = self.config_data.get("paper_mode", self.paper_list[0])
        if saved_paper in self.paper_list:
            self.var_paper.set(saved_paper)
        else:
            self.var_paper.set(self.paper_list[0])

        self.var_workers.set(str(self.config_data.get("parallel_workers", 3)))
        self.var_exclude.set(self.config_data.get("exclude_keywords", "Layout2, Nhap, Draft"))
        self.var_bookmarks.set(bool(self.config_data.get("add_bookmarks", True)))
        self.var_keep_single.set(bool(self.config_data.get("keep_single_pdfs", False)))
        self.var_open_after.set(bool(self.config_data.get("open_after_done", True)))
        self.var_output_pdf.set(self.config_data.get("last_output_pdf", ""))

        styles_dir = get_autocad_plot_styles_dir()
        self.append_log(f"✔️ Đã nạp {len(self.ctb_list)} nét in (.ctb) từ AutoCAD: {styles_dir}")

        # Auto-populate files from last_folder if available
        last_folder = self.config_data.get("last_folder", "")
        if last_folder and os.path.isdir(last_folder):
            self._scan_folder_into_list(last_folder, update_output_path=False)
            self.append_log(f"📂 Đã tự động nạp lại {len(self.dwg_files)} file .dwg từ thư mục vừa chọn: {last_folder}")

    def append_log(self, msg):
        def _write():
            self.txt_log.insert(tk.END, msg + "\n")
            self.txt_log.see(tk.END)
        self.after(0, _write)

    def _refresh_tree(self):
        for item in self.tree.get_children():
            self.tree.delete(item)
        for idx, path in enumerate(self.dwg_files, start=1):
            self.tree.insert("", tk.END, iid=str(idx - 1), values=(idx, os.path.basename(path), path))
        self.lbl_count.config(text=f"Tổng: {len(self.dwg_files)} file")

        if self.dwg_files and not self.var_output_pdf.get().strip():
            first_dir = os.path.dirname(self.dwg_files[0])
            folder_name = os.path.basename(first_dir) or "BanVe"
            ts = datetime.datetime.now().strftime("%Y%m%d_%H%M")
            suggested = os.path.join(first_dir, f"{folder_name}_Merged_{ts}.pdf")
            self.var_output_pdf.set(suggested)

    def _add_dwg_paths(self, paths):
        existing_norm = {os.path.normcase(os.path.abspath(p)) for p in self.dwg_files}
        added = 0
        for p in paths:
            if not p or not p.lower().endswith(".dwg"):
                continue
            full_p = os.path.normpath(os.path.abspath(p))
            norm_p = os.path.normcase(full_p)
            if norm_p not in existing_norm and os.path.isfile(full_p):
                self.dwg_files.append(full_p)
                existing_norm.add(norm_p)
                added += 1
        self._refresh_tree()
        return added

    def _scan_folder_into_list(self, folder, update_output_path=True):
        found = []
        if self.var_recursive.get():
            for root, _, files in os.walk(folder):
                for f in sorted(files):
                    if f.lower().endswith(".dwg") and not f.startswith("~$"):
                        found.append(os.path.join(root, f))
        else:
            for f in sorted(os.listdir(folder)):
                full_p = os.path.join(folder, f)
                if os.path.isfile(full_p) and f.lower().endswith(".dwg") and not f.startswith("~$"):
                    found.append(full_p)

        added = self._add_dwg_paths(found)
        if update_output_path:
            ts = datetime.datetime.now().strftime("%Y%m%d_%H%M")
            folder_name = os.path.basename(os.path.normpath(folder)) or "BanVe"
            self.var_output_pdf.set(os.path.join(os.path.normpath(folder), f"{folder_name}_Merged_{ts}.pdf"))
        return added

    def _on_add_folder(self):
        init_dir = self.config_data.get("last_folder") or os.getcwd()
        folder = filedialog.askdirectory(title="Chọn thư mục chứa bản vẽ AutoCAD (.dwg)", initialdir=init_dir)
        if not folder:
            return
        self.config_data["last_folder"] = folder
        added = self._scan_folder_into_list(folder, update_output_path=True)
        self.append_log(f"📂 Đã thêm {added} file .dwg từ thư mục: {folder}")

    def _on_add_files(self):
        init_dir = self.config_data.get("last_folder") or os.getcwd()
        files = filedialog.askopenfilenames(
            title="Chọn các file AutoCAD (.dwg)",
            initialdir=init_dir,
            filetypes=[("AutoCAD Drawing", "*.dwg"), ("All Files", "*.*")],
        )
        if not files:
            return
        self.config_data["last_folder"] = os.path.dirname(files[0])
        added = self._add_dwg_paths(files)
        self.append_log(f"📄 Đã thêm {added} file .dwg vào danh sách.")

    def _on_fetch_open_cad_docs(self):
        self.append_log("🔄 Đang kiểm tra các bản vẽ đang mở trong AutoCAD...")
        try:
            plotter = AutoCADBatchPlotter(log_callback=self.append_log)
            open_paths = plotter.get_open_documents_info()
            if not open_paths:
                messagebox.showinfo(
                    "Thông báo",
                    "Hiện không có file .dwg nào (đã lưu trên ổ đĩa) đang mở trong AutoCAD.",
                )
                return
            added = self._add_dwg_paths(open_paths)
            self.append_log(f"✅ Đã lấy {len(open_paths)} bản vẽ đang mở từ AutoCAD (thêm mới {added} file).")
        except Exception as e:
            messagebox.showerror("Lỗi kết nối AutoCAD", f"Không thể lấy danh sách file từ AutoCAD:\n{e}")

    def _move_up(self):
        sel = [int(iid) for iid in self.tree.selection()]
        if not sel or min(sel) == 0:
            return
        for idx in sorted(sel):
            self.dwg_files[idx - 1], self.dwg_files[idx] = self.dwg_files[idx], self.dwg_files[idx - 1]
        self._refresh_tree()
        for idx in [i - 1 for i in sel]:
            self.tree.selection_add(str(idx))

    def _move_down(self):
        sel = [int(iid) for iid in self.tree.selection()]
        if not sel or max(sel) >= len(self.dwg_files) - 1:
            return
        for idx in sorted(sel, reverse=True):
            self.dwg_files[idx + 1], self.dwg_files[idx] = self.dwg_files[idx], self.dwg_files[idx + 1]
        self._refresh_tree()
        for idx in [i + 1 for i in sel]:
            self.tree.selection_add(str(idx))

    def _sort_az(self):
        self.dwg_files.sort(key=lambda p: os.path.basename(p).lower())
        self._refresh_tree()

    def _remove_selected(self):
        sel = sorted([int(iid) for iid in self.tree.selection()], reverse=True)
        for idx in sel:
            if 0 <= idx < len(self.dwg_files):
                self.dwg_files.pop(idx)
        self._refresh_tree()

    def _clear_all(self):
        self.dwg_files.clear()
        self._refresh_tree()

    def _on_browse_ctb(self):
        styles_dir = get_autocad_plot_styles_dir() or os.getcwd()
        path = filedialog.askopenfilename(
            title="Chọn file nét in (.ctb)",
            initialdir=styles_dir,
            filetypes=[("AutoCAD Plot Style", "*.ctb")],
        )
        if not path:
            return
        ctb_name = ensure_custom_ctb_installed(path)
        self.ctb_list = list_available_ctb_files()
        if ctb_name not in self.ctb_list:
            self.ctb_list.insert(0, ctb_name)
        self.cmb_ctb["values"] = self.ctb_list
        self.var_ctb.set(ctb_name)
        self.append_log(f"🎨 Đã chọn & nạp nét in: {ctb_name}")

    def _on_browse_output_pdf(self):
        curr = self.var_output_pdf.get().strip()
        init_dir = os.path.dirname(curr) if curr else (self.config_data.get("last_folder") or os.getcwd())
        init_file = os.path.basename(curr) if curr else "Tong_Hop_Ban_Ve.pdf"
        out_path = filedialog.asksaveasfilename(
            title="Chọn nơi lưu file PDF tổng hợp",
            initialdir=init_dir,
            initialfile=init_file,
            defaultextension=".pdf",
            filetypes=[("PDF Document", "*.pdf")],
        )
        if out_path:
            self.var_output_pdf.set(os.path.normpath(out_path))

    def _on_start_export(self):
        if self.is_running:
            return
        if not self.dwg_files:
            messagebox.showwarning("Thiếu bản vẽ", "Vui lòng chọn ít nhất 1 file .dwg trước khi xuất PDF!")
            return

        output_pdf = self.var_output_pdf.get().strip()
        if not output_pdf:
            messagebox.showwarning("Thiếu đường dẫn lưu", "Vui lòng chọn đường dẫn lưu file PDF tổng hợp!")
            return

        if not output_pdf.lower().endswith(".pdf"):
            output_pdf += ".pdf"
            self.var_output_pdf.set(output_pdf)

        self._save_config()

        self.is_running = True
        self.stop_event.clear()
        self.btn_run.config(state=tk.DISABLED)
        self.btn_stop.config(state=tk.NORMAL)
        self.progress["maximum"] = len(self.dwg_files)
        self.progress["value"] = 0

        ctb_name = ensure_custom_ctb_installed(self.var_ctb.get().strip())
        pc3_name = self.var_pc3.get().strip() or "DWG To PDF.pc3"
        paper_mode = self.var_paper.get().strip()
        try:
            max_workers = max(1, min(6, int(self.var_workers.get())))
        except Exception:
            max_workers = 3

        exclude_raw = self.var_exclude.get().strip()
        exclude_keywords = [k.strip() for k in exclude_raw.split(",") if k.strip()]
        add_bookmarks = bool(self.var_bookmarks.get())
        keep_single = bool(self.var_keep_single.get())
        open_after = bool(self.var_open_after.get())
        dwg_list_snapshot = list(self.dwg_files)

        worker = threading.Thread(
            target=self._worker_run_batch,
            args=(
                dwg_list_snapshot,
                output_pdf,
                pc3_name,
                ctb_name,
                paper_mode,
                max_workers,
                exclude_keywords,
                add_bookmarks,
                keep_single,
                open_after,
            ),
            daemon=True,
        )
        worker.start()

    def _on_stop_export(self):
        if self.is_running:
            self.stop_event.set()
            self.append_log("\n⏹ Đang gửi tín hiệu dừng sau khi hoàn tất bản vẽ hiện tại...")

    def _worker_run_batch(
        self,
        dwg_list,
        output_pdf,
        pc3_name,
        ctb_name,
        paper_mode,
        max_workers,
        exclude_keywords,
        add_bookmarks,
        keep_single,
        open_after,
    ):
        start_time = time.time()
        temp_dir = tempfile.mkdtemp(prefix="hpce_cad2pdf_")
        results_by_index = {}

        try:
            self.append_log("=" * 74)
            self.append_log(f"🚀 BẮT ĐẦU XUẤT HÀNG LOẠT ({len(dwg_list)} file DWG - Chạy {max_workers} luồng song song)")
            self.append_log(f"   • Máy in PDF : {pc3_name}")
            self.append_log(f"   • Nét in CTB : {ctb_name}")
            self.append_log(f"   • Khổ giấy   : {paper_mode}")
            self.append_log(f"   • Lọc Layout : {', '.join(exclude_keywords) if exclude_keywords else '(Không lọc)'}")
            self.append_log("=" * 74)

            plotter = AutoCADBatchPlotter(log_callback=self.append_log)
            plotter.connect()

            completed_count = 0
            lock = threading.Lock()

            def _task(idx_and_path):
                idx, path = idx_and_path
                if self.stop_event.is_set():
                    return idx, []
                items = plotter.process_dwg_file(
                    dwg_path=path,
                    temp_dir=temp_dir,
                    file_index=idx,
                    pc3_name=pc3_name,
                    ctb_name=ctb_name,
                    exclude_keywords=exclude_keywords,
                    paper_mode=paper_mode,
                    stop_event=self.stop_event,
                )
                return idx, items

            with ThreadPoolExecutor(max_workers=max_workers) as executor:
                futures = [
                    executor.submit(_task, (i, p))
                    for i, p in enumerate(dwg_list, start=1)
                ]
                for fut in as_completed(futures):
                    idx, items = fut.result()
                    with lock:
                        results_by_index[idx] = items
                        completed_count += 1
                        curr_val = completed_count
                    self.after(0, lambda val=curr_val: self.progress.config(value=val))

            # Reconstruct ordered items strictly following the DWG list order (1..N)
            all_exported_items = []
            for idx in sorted(results_by_index.keys()):
                all_exported_items.extend(results_by_index[idx])

            if all_exported_items:
                self.append_log("\n🔗 Đang gộp các trang PDF theo đúng thứ tự và tạo mục lục Bookmark...")
                single_dir = None
                if keep_single:
                    single_dir = os.path.join(os.path.dirname(os.path.abspath(output_pdf)), "PDF_Le")

                ok, total_pages, msg = merge_pdfs_with_bookmarks(
                    exported_items=all_exported_items,
                    output_pdf_path=output_pdf,
                    add_bookmarks=add_bookmarks,
                    keep_single_pdfs=keep_single,
                    single_pdfs_dir=single_dir,
                    log_callback=self.append_log,
                )
                elapsed = time.time() - start_time
                if ok:
                    self.append_log(f"\n🎉 HOÀN TẤT ({elapsed:.1f}s)! {msg}")
                    if keep_single and single_dir:
                        self.append_log(f"📁 Đã lưu các file PDF lẻ tại: {single_dir}")
                    if open_after and os.path.isfile(output_pdf):
                        try:
                            os.startfile(output_pdf)
                        except Exception:
                            pass
                    self.after(
                        0,
                        lambda: messagebox.showinfo(
                            "Xuất PDF Thành Công",
                            f"Đã xuất và gộp thành công {total_pages} trang bản vẽ!\n\n"
                            f"File PDF tổng:\n{output_pdf}\n\n"
                            f"Thời gian thực hiện: {elapsed:.1f} giây.",
                        ),
                    )
                else:
                    self.append_log(f"\n❌ Lỗi khi gộp PDF: {msg}")
                    self.after(0, lambda: messagebox.showerror("Lỗi gộp PDF", msg))
            else:
                self.append_log("\n⚠️ Không có trang bản vẽ nào được xuất ra PDF.")
                self.after(
                    0,
                    lambda: messagebox.showwarning(
                        "Không có trang PDF",
                        "Không có Layout nào được xuất thành công.\n"
                        "Vui lòng kiểm tra lại bộ lọc từ khóa Layout hoặc bản vẽ DWG.",
                    ),
                )

        except Exception as e:
            self.append_log(f"\n❌ Lỗi hệ thống: {e}")
            self.after(0, lambda err=str(e): messagebox.showerror("Lỗi", f"Đã xảy ra lỗi:\n{err}"))
        finally:
            try:
                shutil.rmtree(temp_dir, ignore_errors=True)
            except Exception:
                pass
            self.is_running = False
            self.after(0, self._reset_buttons)

    def _reset_buttons(self):
        self.btn_run.config(state=tk.NORMAL)
        self.btn_stop.config(state=tk.DISABLED)

    def _on_close(self):
        self._save_config()
        self.destroy()


if __name__ == "__main__":
    enable_high_dpi()
    app = BatchCadToPdfApp()
    app.mainloop()
