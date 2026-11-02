# -*- coding: utf-8 -*-
"""
High-Speed AutoCAD Batch Layout-to-PDF Engine.
Primary Engine: AutoCAD 2024 Core Console (accoreconsole.exe) with AutoLISP automation
(100% immune to COM '<unknown>.Count' & 'Call was rejected by callee' errors, supports multi-core parallel plotting).
Also includes safe COM helper for reading currently open drawings in AutoCAD if requested.
"""

import os
import sys
import time
import shutil
import fnmatch
import tempfile
import subprocess


ACCORECONSOLE_CANDIDATES = [
    r"C:\Program Files\Autodesk\AutoCAD 2024\accoreconsole.exe",
    r"C:\Program Files\Autodesk\AutoCAD 2025\accoreconsole.exe",
    r"C:\Program Files\Autodesk\AutoCAD 2023\accoreconsole.exe",
    r"C:\Program Files\Autodesk\AutoCAD 2022\accoreconsole.exe",
    r"C:\Program Files\Autodesk\AutoCAD 2021\accoreconsole.exe",
]


def find_accoreconsole_exe():
    """Finds the path to accoreconsole.exe on the machine."""
    for p in ACCORECONSOLE_CANDIDATES:
        if os.path.isfile(p):
            return p
    autodesk_root = r"C:\Program Files\Autodesk"
    if os.path.isdir(autodesk_root):
        for root, _, files in os.walk(autodesk_root):
            for f in files:
                if f.lower() == "accoreconsole.exe":
                    return os.path.join(root, f)
    return ""


def get_autocad_plot_styles_dir():
    """
    Finds the AutoCAD Plot Styles directory containing .ctb files.
    Prioritizes AutoCAD 2024 on user's machine, then searches all AutoCAD versions.
    """
    appdata = os.environ.get("APPDATA", "")
    autodesk_dir = os.path.join(appdata, "Autodesk")
    candidates = []

    if os.path.isdir(autodesk_dir):
        for root, dirs, files in os.walk(autodesk_dir):
            if os.path.basename(root).lower() == "plot styles":
                ctb_count = sum(1 for f in files if f.lower().endswith(".ctb"))
                candidates.append((ctb_count, "2024" in root, root))

    if candidates:
        candidates.sort(key=lambda x: (x[1], x[0]), reverse=True)
        return candidates[0][2]

    return ""


def get_autocad_plotters_dir():
    """Finds the AutoCAD Plotters directory containing .pc3 files."""
    styles_dir = get_autocad_plot_styles_dir()
    if styles_dir:
        parent = os.path.dirname(styles_dir)
        if os.path.isdir(parent):
            return parent
    return ""


def list_available_ctb_files():
    """
    Returns a sorted list of .ctb filenames available in AutoCAD's Plot Styles folder.
    Prioritizes company HPCE .ctb files and monochrome.ctb at the top.
    """
    styles_dir = get_autocad_plot_styles_dir()
    if not styles_dir or not os.path.isdir(styles_dir):
        return ["monochrome.ctb", "acad.ctb", "Grayscale.ctb"]

    ctb_files = [
        f for f in os.listdir(styles_dir)
        if f.lower().endswith(".ctb") and os.path.isfile(os.path.join(styles_dir, f))
    ]

    def sort_key(name):
        low = name.lower()
        if low.startswith("hpce"):
            return (0, low)
        if low == "monochrome.ctb":
            return (1, low)
        if low == "acad.ctb":
            return (2, low)
        return (3, low)

    ctb_files.sort(key=sort_key)
    return ctb_files


def list_available_pc3_files():
    """Returns available PDF .pc3 plotter configurations."""
    plotters_dir = get_autocad_plotters_dir()
    default_pc3 = [
        "DWG To PDF.pc3",
        "AutoCAD PDF (High Quality Print).pc3",
        "AutoCAD PDF (General Documentation).pc3",
        "AutoCAD PDF (Smallest File).pc3",
    ]
    if not plotters_dir or not os.path.isdir(plotters_dir):
        return default_pc3

    found = [
        f for f in os.listdir(plotters_dir)
        if f.lower().endswith(".pc3") and "pdf" in f.lower()
    ]
    ordered = [p for p in default_pc3 if p in found]
    for f in sorted(found):
        if f not in ordered:
            ordered.append(f)
    return ordered if ordered else default_pc3


def list_paper_size_modes():
    """Returns user-selectable paper size modes."""
    return [
        "Auto (Tự nhận diện khổ A1 / A3 theo khung bản vẽ)",
        "ISO full bleed A1 (841.00 x 594.00 MM)",
        "ISO full bleed A3 (420.00 x 297.00 MM)",
        "ISO full bleed A2 (594.00 x 420.00 MM)",
        "ISO full bleed A4 (297.00 x 210.00 MM)",
    ]


def ensure_custom_ctb_installed(ctb_path_or_name):
    """
    If the user picked an external .ctb file path outside AutoCAD's Plot Styles folder,
    copies it into AutoCAD's Plot Styles folder so AutoCAD can apply it by filename.
    Returns the basename of the .ctb file.
    """
    if not ctb_path_or_name:
        return "monochrome.ctb"

    if os.path.isabs(ctb_path_or_name) and os.path.isfile(ctb_path_or_name):
        styles_dir = get_autocad_plot_styles_dir()
        basename = os.path.basename(ctb_path_or_name)
        if styles_dir and os.path.isdir(styles_dir):
            dest = os.path.join(styles_dir, basename)
            if os.path.abspath(ctb_path_or_name).lower() != os.path.abspath(dest).lower():
                try:
                    shutil.copy2(ctb_path_or_name, dest)
                except Exception:
                    pass
        return basename

    return os.path.basename(ctb_path_or_name)


def should_skip_layout(layout_name, exclude_keywords):
    """
    Determines if a layout should be skipped based on its name and user exclude patterns.
    Always skips 'Model'.
    """
    if not layout_name:
        return True
    clean_name = layout_name.strip()
    low_name = clean_name.lower()

    if low_name == "model":
        return True

    for kw in exclude_keywords:
        pattern = kw.strip().lower()
        if not pattern:
            continue
        if "*" in pattern or "?" in pattern:
            if fnmatch.fnmatch(low_name, pattern):
                return True
        else:
            if pattern.startswith("layout") and pattern[6:].isdigit():
                if low_name == pattern:
                    return True
            else:
                if pattern == low_name or pattern in low_name:
                    return True

    return False


def _escape_lisp_str(s):
    """Escapes backslashes and double quotes for AutoLISP string literals."""
    return s.replace("\\", "/").replace('"', '\\"')


class AutoCADBatchPlotter:
    """
    Plots DWG layouts to PDF using AutoCAD 2024's accoreconsole.exe.
    100% immune to COM '<unknown>.Count' errors and supports fast background execution.
    """

    def __init__(self, log_callback=None):
        self.log_callback = log_callback or (lambda msg: None)
        self.accore_path = find_accoreconsole_exe()

    def log(self, message):
        self.log_callback(message)

    def connect(self):
        """Verifies accoreconsole.exe availability."""
        if not self.accore_path or not os.path.isfile(self.accore_path):
            raise FileNotFoundError(
                "Không tìm thấy nhân AutoCAD Core Console (accoreconsole.exe) trong C:\\Program Files\\Autodesk."
            )
        return True

    def get_open_documents_info(self):
        """
        Safely reads currently open DWG files from a running AutoCAD window if available,
        without relying on `.Count` property on uninitialized COM objects.
        """
        import pythoncom
        import win32com.client

        pythoncom.CoInitialize()
        paths = []
        try:
            acad = win32com.client.GetActiveObject("AutoCAD.Application")
            acad = win32com.client.dynamic.Dispatch(acad)
            docs = acad.Documents
            try:
                for doc in docs:
                    full_name = getattr(doc, "FullName", "")
                    if full_name and os.path.isfile(full_name):
                        paths.append(os.path.normpath(full_name))
            except Exception:
                # Fallback index loop if iteration not supported
                try:
                    cnt = int(docs.Count)
                    for i in range(cnt):
                        full_name = docs.Item(i).FullName
                        if full_name and os.path.isfile(full_name):
                            paths.append(os.path.normpath(full_name))
                except Exception:
                    pass
        except Exception as e:
            self.log(f"ℹ️ Hiện không có cửa sổ AutoCAD nào đang mở sẵn bản vẽ ({e}).")
        return paths

    def _inspect_layouts_via_accore(self, dwg_path):
        """
        Runs a fast 1.5s inspection in accoreconsole.exe to retrieve all non-empty Paper Space layouts
        sorted by TabOrder, along with their extents width/height and saved plotter info.
        Returns a list of dicts:
        [{'name': str, 'tab_order': int, 'entity_count': int, 'width': float, 'height': float, 'saved_plotter': str, 'saved_media': str}]
        """
        scr_fd, scr_path = tempfile.mkstemp(prefix="hpce_insp_", suffix=".scr")
        os.close(scr_fd)

        lisp_code = r"""(setvar "CMDECHO" 0)
(setq d (dictsearch (namedobjdict) "ACAD_LAYOUT"))
(setq root_ename (cdr (assoc -1 d)))
(foreach item d
  (if (= (car item) 3)
    (progn
      (setq lay_name (cdr item))
      (if (/= (strcase lay_name) "MODEL")
        (progn
          (setq lay_ent (dictsearch root_ename lay_name))
          (setq tab_ord (cdr (assoc 71 lay_ent)))
          (if (not tab_ord) (setq tab_ord 999))
          (setq saved_plt (cdr (assoc 2 lay_ent)))
          (if (not saved_plt) (setq saved_plt "none_device"))
          (setq saved_med (cdr (assoc 4 lay_ent)))
          (if (not saved_med) (setq saved_med ""))
          (setq ss (ssget "_X" (list (cons 410 lay_name))))
          (setq ent_cnt (if ss (sslength ss) 0))
          (if (> ent_cnt 0)
            (progn
              (setvar "CTAB" lay_name)
              (setq pmin (getvar "EXTMIN"))
              (setq pmax (getvar "EXTMAX"))
              (setq w (- (car pmax) (car pmin)))
              (setq h (- (cadr pmax) (cadr pmin)))
            )
            (progn
              (setq w 0.0)
              (setq h 0.0)
            )
          )
          (princ (strcat "\nHPCE_LAY_" "INFO|" lay_name "|" (itoa tab_ord) "|" (itoa ent_cnt) "|" (rtos w 2 2) "|" (rtos h 2 2) "|" saved_plt "|" saved_med "\n"))
        )
      )
    )
  )
)
_.QUIT _Y
"""
        try:
            with open(scr_path, "w", encoding="utf-8") as f:
                f.write(lisp_code)

            startupinfo = subprocess.STARTUPINFO()
            startupinfo.dwFlags |= subprocess.STARTF_USESHOWWINDOW

            proc = subprocess.run(
                [self.accore_path, "/i", os.path.abspath(dwg_path), "/s", scr_path, "/l", "en-US"],
                capture_output=True,
                 startupinfo=startupinfo,
                timeout=60,
            )
            raw_bytes = (proc.stdout or b"") + b"\n" + (proc.stderr or b"")
            # accoreconsole outputs UTF-16LE on Windows
            try:
                text = raw_bytes.decode("utf-16le", errors="ignore")
            except Exception:
                text = raw_bytes.decode("utf-8", errors="ignore")
            if "HPCE_LAY_INFO|" not in text:
                text_utf8 = raw_bytes.decode("utf-8", errors="ignore").replace("\x00", "")
                text = text + "\n" + text_utf8

            layouts = []
            seen = set()
            for line in text.splitlines():
                line = line.strip()
                if "HPCE_LAY_INFO|" in line:
                    idx = line.find("HPCE_LAY_INFO|")
                    parts = line[idx:].split("|")
                    if len(parts) >= 8:
                        lname = parts[1].strip()
                        if lname in seen:
                            continue
                        seen.add(lname)
                        try:
                            t_ord = int(parts[2].strip())
                        except Exception:
                            t_ord = 999
                        try:
                            ecnt = int(parts[3].strip())
                        except Exception:
                            ecnt = 0
                        try:
                            w = float(parts[4].strip())
                            h = float(parts[5].strip())
                        except Exception:
                            w, h = 420.0, 297.0
                        s_plt = parts[6].strip()
                        s_med = parts[7].strip()
                        layouts.append({
                            "name": lname,
                            "tab_order": t_ord,
                            "entity_count": ecnt,
                            "width": w,
                            "height": h,
                            "saved_plotter": s_plt,
                            "saved_media": s_med,
                        })

            layouts.sort(key=lambda x: x["tab_order"])
            return layouts

        finally:
            try:
                os.remove(scr_path)
            except Exception:
                pass

    def _choose_paper_and_orientation(self, lay_info, paper_mode):
        """
        Determines the exact Canonical / Local Paper Size name and Orientation ('_L' or '_P')
        for the -PLOT command based on layout extents and user paper_mode.
        """
        w = abs(lay_info.get("width", 420.0))
        h = abs(lay_info.get("height", 297.0))
        orient = "_L" if w >= h else "_P"
        max_dim = max(w, h)

        if paper_mode and not paper_mode.startswith("Auto"):
            return paper_mode, orient

        # Auto-detect based on layout extents or saved media
        saved_med = lay_info.get("saved_media", "").upper()
        saved_plt = lay_info.get("saved_plotter", "none_device").lower()

        if saved_plt not in ("none_device", "none", "") and saved_med:
            if "A0" in saved_med:
                return "ISO full bleed A0 (841.00 x 1189.00 MM)", orient
            if "A1" in saved_med:
                return "ISO full bleed A1 (841.00 x 594.00 MM)", orient
            if "A2" in saved_med:
                return "ISO full bleed A2 (594.00 x 420.00 MM)", orient
            if "A3" in saved_med:
                return "ISO full bleed A3 (420.00 x 297.00 MM)", orient
            if "A4" in saved_med:
                return "ISO full bleed A4 (297.00 x 210.00 MM)", orient

        # Inspect actual geometry extents in millimeters
        if max_dim >= 700.0:
            return "ISO full bleed A1 (841.00 x 594.00 MM)", orient
        elif max_dim >= 500.0:
            return "ISO full bleed A2 (594.00 x 420.00 MM)", orient
        elif max_dim >= 340.0:
            return "ISO full bleed A3 (420.00 x 297.00 MM)", orient
        elif max_dim >= 200.0:
            return "ISO full bleed A4 (297.00 x 210.00 MM)", orient
        else:
            # E.g. drawings drawn in meters or inches in Paper Space -> default to A3
            return "ISO full bleed A3 (420.00 x 297.00 MM)", orient

    def process_dwg_file(
        self,
        dwg_path,
        temp_dir,
        file_index,
        pc3_name,
        ctb_name,
        exclude_keywords,
        paper_mode="Auto (Tự nhận diện khổ A1 / A3 theo khung bản vẽ)",
        stop_event=None,
    ):
        """
        Inspects and plots all valid non-empty layouts of a DWG file in a single accoreconsole.exe pass!
        Never modifies or saves the original DWG file.
        """
        self.connect()

        dwg_basename = os.path.basename(dwg_path)
        dwg_stem = os.path.splitext(dwg_basename)[0]
        self.log(f"\n📂 [{file_index}] Đang xử lý: {dwg_basename}")

        if stop_event and stop_event.is_set():
            return []

        all_layouts = self._inspect_layouts_via_accore(dwg_path)
        if not all_layouts:
            self.log(f"   ⚠️ Không đọc được Layout nào trong '{dwg_basename}'.")
            return []

        valid_layouts = []
        skipped_info = []

        for lay in all_layouts:
            lname = lay["name"]
            ecnt = lay["entity_count"]
            if should_skip_layout(lname, exclude_keywords):
                skipped_info.append(f"{lname} (lọc từ khóa)")
                continue
            if ecnt == 0:
                skipped_info.append(f"{lname} (trống)")
                continue
            valid_layouts.append(lay)

        if skipped_info:
            self.log(f"   ⏭️ Đã bỏ qua: {', '.join(skipped_info)}")

        if not valid_layouts:
            self.log(f"   ⚠️ Không có Layout hợp lệ nào có bản vẽ trong '{dwg_basename}'.")
            return []

        # Build a single script to plot all valid layouts in this DWG file at once
        scr_fd, scr_path = tempfile.mkstemp(prefix="hpce_plot_", suffix=".scr")
        os.close(scr_fd)

        scr_lines = [
            '(setvar "BACKGROUNDPLOT" 0)',
            '(setvar "FILEDIA" 0)',
            '(setvar "CMDDIA" 0)',
            '(setvar "PLOTTRANSPARENCYOVERRIDE" 1)',
        ]

        planned_outputs = []
        esc_pc3 = _escape_lisp_str(pc3_name)
        esc_ctb = _escape_lisp_str(ctb_name)

        for idx, lay in enumerate(valid_layouts, start=1):
            lname = lay["name"]
            safe_layout = "".join(c if c.isalnum() or c in (" ", "-", "_") else "_" for c in lname).strip()
            out_pdf_name = f"{file_index:04d}_{idx:03d}_{dwg_stem}__{safe_layout}.pdf"
            out_pdf_path = os.path.join(temp_dir, out_pdf_name)
            if os.path.exists(out_pdf_path):
                try:
                    os.remove(out_pdf_path)
                except Exception:
                    pass

            paper_size, orient = self._choose_paper_and_orientation(lay, paper_mode)
            esc_lay = _escape_lisp_str(lname)
            esc_paper = _escape_lisp_str(paper_size)
            esc_pdf = _escape_lisp_str(out_pdf_path)

            self.log(f"   🖨️ Đang in Layout [{lname}] -> {paper_size} ({'Ngang' if orient == '_L' else 'Dọc'}, Nét={ctb_name})...")

            scr_lines.append(f'(setvar "CTAB" "{esc_lay}")')
            scr_lines.append(
                f'(command "_.-PLOT" "_Y" "{esc_lay}" "{esc_pc3}" "{esc_paper}" "_M" "{orient}" "_N" "_E" "_F" "_C" "_Y" "{esc_ctb}" "_Y" "_N" "_N" "_N" "{esc_pdf}" "_N" "_Y")'
            )
            planned_outputs.append({
                "dwg_path": dwg_path,
                "dwg_name": dwg_stem,
                "layout_name": lname,
                "pdf_path": out_pdf_path,
            })

        scr_lines.append("_.QUIT _Y")
        scr_lines.append("")

        exported_items = []
        try:
            with open(scr_path, "w", encoding="utf-8") as f:
                f.write("\n".join(scr_lines))

            startupinfo = subprocess.STARTUPINFO()
            startupinfo.dwFlags |= subprocess.STARTF_USESHOWWINDOW

            subprocess.run(
                [self.accore_path, "/i", os.path.abspath(dwg_path), "/s", scr_path, "/l", "en-US"],
                capture_output=True,
                startupinfo=startupinfo,
                timeout=180,
            )

            for item in planned_outputs:
                p = item["pdf_path"]
                lname = item["layout_name"]
                if os.path.isfile(p) and os.path.getsize(p) > 100:
                    self.log(f"      ✅ Xuất thành công [{dwg_basename} -> {lname}]")
                    exported_items.append(item)
                else:
                    self.log(f"      ❌ Không tạo được PDF cho Layout [{lname}]")

        except Exception as e:
            self.log(f"   ❌ Lỗi khi chạy Core Console cho '{dwg_basename}': {e}")
        finally:
            try:
                os.remove(scr_path)
            except Exception:
                pass

        return exported_items
