# -*- coding: utf-8 -*-
"""
Module: excel_exporter.py
Mục đích: Xuất báo cáo Excel 5 Sheet chuyên nghiệp chuẩn điều hành (Executive Dashboard).
          Tích hợp tính năng Smart Merge tự động kế thừa ghi chú từ file Excel cũ.
"""

import os
import re
import shutil
import openpyxl
from openpyxl.styles import Font, Alignment, PatternFill, Border, Side
from openpyxl.utils import get_column_letter


def normalize_topic_for_lookup(text):
    """Chuẩn hóa chuỗi văn bản để tra cứu mapping ghi chú cũ."""
    if not text:
        return ""
    s = re.sub(r'[\r\n\t]+', ' ', str(text)).strip().lower()
    s = re.sub(r'\s+', ' ', s)
    return s


def match_existing_note(row_data, old_records):
    """
    Thuật toán Smart Match 3 lớp để kế thừa chính xác ghi chú của anh Hải:
    Lớp 1: Khớp chuỗi chính xác (Exact match trên summary_topic).
    Lớp 2: Khớp từ khóa kỹ thuật cốt lõi (Technical Keywords Overlap).
    Lớp 3: Khớp Hạng mục & Cấu kiện (Category & Target Elements).
    """
    new_topic_norm = normalize_topic_for_lookup(row_data.get("summary_topic", ""))
    new_elem_norm = normalize_topic_for_lookup(row_data.get("target_elements", ""))
    new_cat_norm = normalize_topic_for_lookup(row_data.get("category", ""))

    # Lớp 1: Khớp chính xác topic
    for old_r in old_records:
        if old_r["topic_norm"] == new_topic_norm and old_r["note"]:
            return old_r["note"]

    # Lớp 2: Khớp từ khóa kỹ thuật cốt lõi
    core_keyword_sets = [
        {"grout tube", "100mm"},
        {"temporary", "bracket"},
        {"fish plate"},
        {"double row", "ferrule"},
        {"dowel", "transition"},
        {"dowel schedule"},
        {"peno", "ferrule"},
        {"peno", "opening"},
        {"slab fall"},
        {"ramp rl"},
        {"propping"},
        {"numbering", "wp1"},
        {"lifter"},
        {"exposed edge"},
        {"t70"},
        {"200gpb"},
        {"4m20", "bracket"},
        {"not consistent", "model"},
        {"marking plan for comment"},
        {"void setback", "25mm"},
        {"is this opening required"},
        {"lig on the page"}
    ]

    for kw_set in core_keyword_sets:
        # Nếu dòng mới chứa toàn bộ từ khóa trong bộ
        if all(kw in new_topic_norm for kw in kw_set):
            for old_r in old_records:
                if all(kw in old_r["topic_norm"] for kw in kw_set) and old_r["note"]:
                    return old_r["note"]

    # Lớp 3: Khớp Cấu kiện & Hạng mục
    for old_r in old_records:
        if old_r["note"] and old_r["elem_norm"] and (old_r["elem_norm"] == new_elem_norm or (len(new_elem_norm) > 5 and new_elem_norm in old_r["elem_norm"])):
            if old_r["cat_norm"] == new_cat_norm:
                return old_r["note"]

    return ""


def load_existing_notes(excel_path):
    """
    Đọc và trích xuất lại các ghi chú cũ từ cột HAI COMMENTS / GHI CHÚ
    nếu file Excel đích đã tồn tại từ trước đó.
    """
    old_records = []
    
    if not os.path.isfile(excel_path):
        return old_records

    try:
        wb_old = openpyxl.load_workbook(excel_path, data_only=True)
        if "Tổng Hợp Toàn Bộ" not in wb_old.sheetnames:
            wb_old.close()
            return old_records

        ws_old = wb_old["Tổng Hợp Toàn Bộ"]
        
        # Tìm cột ghi chú (mặc định là cột 10 hoặc có header 'COMMENTS')
        note_col_idx = 10
        for c in range(1, ws_old.max_column + 1):
            val = str(ws_old.cell(5, c).value or "").upper()
            if "HAI" in val or "COMMENT" in val or "CHỈ ĐẠO" in val:
                note_col_idx = c
                break

        for r in range(6, ws_old.max_row + 1):
            category = str(ws_old.cell(r, 2).value or "").strip()
            elements = str(ws_old.cell(r, 3).value or "").strip()
            topic = str(ws_old.cell(r, 6).value or "").strip()
            note_val = ws_old.cell(r, note_col_idx).value

            if note_val and str(note_val).strip():
                clean_note = str(note_val).strip()
                old_records.append({
                    "category": category,
                    "cat_norm": normalize_topic_for_lookup(category),
                    "elements": elements,
                    "elem_norm": normalize_topic_for_lookup(elements),
                    "topic": topic,
                    "topic_norm": normalize_topic_for_lookup(topic),
                    "note": clean_note
                })

        wb_old.close()
    except Exception as e:
        print(f"[Cảnh báo Smart Merge] Không thể đọc ghi chú cũ từ file: {e}")

    return old_records


def export_consolidation_to_excel(consolidated_data, output_path, project_name="Solace Apartment (Hunter Precast / GWH)"):
    """Tạo workbook Excel 5 sheet từ dữ liệu đã gom nhóm kèm cơ chế Smart Merge."""
    old_records = []
    inherited_count = 0

    if os.path.isfile(output_path):
        old_records = load_existing_notes(output_path)
        try:
            backup_file = output_path + ".backup.xlsx"
            shutil.copy2(output_path, backup_file)
        except Exception:
            pass

    wb = openpyxl.Workbook()
    # Xóa sheet mặc định
    wb.remove(wb.active)

    # Bảng màu chuẩn HPCE Design System
    header_navy = PatternFill(start_color="1E293B", end_color="1E293B", fill_type="solid")
    header_blue = PatternFill(start_color="0F766E", end_color="0F766E", fill_type="solid")
    header_amber = PatternFill(start_color="B45309", end_color="B45309", fill_type="solid")
    banner_bg = PatternFill(start_color="0F172A", end_color="0F172A", fill_type="solid")
    kpi_bg = PatternFill(start_color="F1F5F9", end_color="F1F5F9", fill_type="solid")

    fill_yellow = PatternFill(start_color="FFF2CC", end_color="FFF2CC", fill_type="solid")
    fill_white = PatternFill(start_color="FFFFFF", end_color="FFFFFF", fill_type="solid")
    fill_zebra = PatternFill(start_color="F8FAFC", end_color="F8FAFC", fill_type="solid")

    font_title = Font(name="Calibri", size=14, bold=True, color="FFFFFF")
    font_sub = Font(name="Calibri", size=10, italic=True, color="CBD5E1")
    font_header = Font(name="Calibri", size=10, bold=True, color="FFFFFF")
    font_body = Font(name="Calibri", size=9.5, color="1E293B")
    font_body_bold = Font(name="Calibri", size=9.5, bold=True, color="1E293B")
    font_yellow_bold = Font(name="Calibri", size=9.5, bold=True, color="92400E")
    font_kpi_val = Font(name="Calibri", size=11, bold=True, color="1E293B")

    thin_gray = Side(border_style="thin", color="D1D5DB")
    thin_amber = Side(border_style="thin", color="D97706")
    border_gray = Border(left=thin_gray, right=thin_gray, top=thin_gray, bottom=thin_gray)
    border_amber = Border(left=thin_amber, right=thin_amber, top=thin_amber, bottom=thin_amber)

    align_center = Alignment(horizontal="center", vertical="center", wrap_text=True)
    align_left = Alignment(horizontal="left", vertical="center", wrap_text=True)
    align_top_left = Alignment(horizontal="left", vertical="top", wrap_text=True)

    # =========================================================================
    # SHEET 1: TỔNG HỢP TOÀN BỘ (EXECUTIVE MASTER DASHBOARD)
    # =========================================================================
    ws1 = wb.create_sheet(title="Tổng Hợp Toàn Bộ")
    ws1.views.sheetView[0].showGridLines = True

    # 1. Banner Tiêu Đề
    ws1.merge_cells("A1:J1")
    ws1.cell(1, 1, f"HPCE PTY LTD - BẢNG ĐIỀU HÀNH TỔNG HỢP REVIEW MARKUPS CÁC BÊN TƯ VẤN")
    ws1.cell(1, 1).font = font_title
    ws1.cell(1, 1).fill = banner_bg
    ws1.cell(1, 1).alignment = align_center
    ws1.row_dimensions[1].height = 36

    ws1.merge_cells("A2:J2")
    ws1.cell(2, 1, f"Dự án: {project_name} | Đợt rà soát: Hoàn thiện hồ sơ Shop Drawing Precast")
    ws1.cell(2, 1).font = font_sub
    ws1.cell(2, 1).fill = banner_bg
    ws1.cell(2, 1).alignment = align_center
    ws1.row_dimensions[2].height = 20

    # 2. KPI Summary Bar (Row 4)
    ws1.row_dimensions[3].height = 10
    ws1.row_dimensions[4].height = 28
    c_counts = consolidated_data["consultant_counts"]
    c_summary_str = " | ".join([f"{k}: {v} comments" for k, v in c_counts.items()])
    
    ws1.merge_cells("A4:B4")
    ws1.cell(4, 1, f"TỔNG SỐ MARKUP: {consolidated_data['total_raw_count']}")
    ws1.cell(4, 1).font = font_kpi_val
    ws1.cell(4, 1).fill = kpi_bg
    ws1.cell(4, 1).alignment = align_center

    ws1.merge_cells("C4:G4")
    ws1.cell(4, 3, f"PHÂN BỔ TƯ VẤN: {c_summary_str}")
    ws1.cell(4, 3).font = font_kpi_val
    ws1.cell(4, 3).fill = kpi_bg
    ws1.cell(4, 3).alignment = align_left

    ws1.merge_cells("H4:J4")
    matched_count = sum(1 for r in consolidated_data["master_rows"] if r["is_matched"])
    ws1.cell(4, 8, f"CHỦ ĐỀ TRÙNG KHỚP CÁC BÊN: {matched_count} VẤN ĐỀ")
    ws1.cell(4, 8).font = Font(name="Calibri", size=10.5, bold=True, color="B45309")
    ws1.cell(4, 8).fill = PatternFill(start_color="FEF3C7", end_color="FEF3C7", fill_type="solid")
    ws1.cell(4, 8).alignment = align_center

    # 3. Headers (Row 5)
    headers_s1 = [
        "STT", "Hạng Mục", "Cấu Kiện / Bản Vẽ Áp Dụng", "SL Cấu Kiện",
        "Bên Góp Ý (Consultants)", "Nội Dung Góp Ý Tổng Hợp",
        "Chi Tiết Ý Kiến Từng Bên", "Trùng Khớp Giữa Các Bên?",
        "Ghi Chú Đề Xuất Xử Lý", "HAI COMMENTS"
    ]
    ws1.row_dimensions[5].height = 30
    for col_idx, h in enumerate(headers_s1, 1):
        cell = ws1.cell(5, col_idx, h)
        cell.font = font_header
        cell.fill = header_navy
        cell.alignment = align_center
        cell.border = border_gray

    # 4. Data Rows (Row 6+)
    for idx, r_data in enumerate(consolidated_data["master_rows"], 1):
        row_num = 5 + idx
        is_yellow = r_data["is_matched"]
        row_fill = fill_yellow if is_yellow else (fill_zebra if idx % 2 == 0 else fill_white)
        row_border = border_amber if is_yellow else border_gray
        f_body = font_yellow_bold if is_yellow else font_body

        # Tra cứu kế thừa ghi chú chỉ đạo cũ bằng Smart Match
        inherited_comment = match_existing_note(r_data, old_records)
        if inherited_comment:
            inherited_count += 1

        ws1.cell(row_num, 1, idx)
        ws1.cell(row_num, 2, r_data["category"])
        ws1.cell(row_num, 3, r_data["target_elements"])
        ws1.cell(row_num, 4, r_data["elem_count"])
        ws1.cell(row_num, 5, r_data["consultants"])
        ws1.cell(row_num, 6, r_data["summary_topic"])
        ws1.cell(row_num, 7, r_data["detail_consultants"])
        ws1.cell(row_num, 8, r_data["match_label"])
        ws1.cell(row_num, 9, r_data["action_note"])
        ws1.cell(row_num, 10, inherited_comment)

        for c in range(1, 11):
            cell = ws1.cell(row_num, c)
            cell.fill = row_fill
            cell.border = row_border
            cell.font = f_body

            if c in (1, 4, 8):
                cell.alignment = align_center
            elif c in (2, 3, 5):
                cell.alignment = align_left
            elif c in (6, 7, 9, 10):
                cell.alignment = align_top_left

        ws1.row_dimensions[row_num].height = 42

    # Auto-fit Column Widths cho Sheet 1
    col_widths_s1 = [6, 22, 28, 12, 22, 36, 42, 18, 32, 32]
    for c_idx, w in enumerate(col_widths_s1, 1):
        ws1.column_dimensions[get_column_letter(c_idx)].width = w

    # =========================================================================
    # HÀM TRỢ GIÚP CHO SHEET CHI TIẾT (SHEET 2, 3, 4)
    # =========================================================================
    def build_detail_sheet(sheet_title, title_text, headers, data_rows, header_fill):
        ws = wb.create_sheet(title=sheet_title)
        ws.views.sheetView[0].showGridLines = True

        ws.merge_cells("A1:G1")
        ws.cell(1, 1, title_text)
        ws.cell(1, 1).font = font_title
        ws.cell(1, 1).fill = banner_bg
        ws.cell(1, 1).alignment = align_center
        ws.row_dimensions[1].height = 32

        ws.row_dimensions[2].height = 10
        ws.row_dimensions[3].height = 26

        for c_idx, h in enumerate(headers, 1):
            cell = ws.cell(3, c_idx, h)
            cell.font = font_header
            cell.fill = header_fill
            cell.alignment = align_center
            cell.border = border_gray

        for idx, r in enumerate(data_rows, 1):
            row_num = 3 + idx
            is_yellow = r["is_matched"]
            r_fill = fill_yellow if is_yellow else (fill_zebra if idx % 2 == 0 else fill_white)
            r_border = border_amber if is_yellow else border_gray
            f_b = font_yellow_bold if is_yellow else font_body

            ws.cell(row_num, 1, idx)
            ws.cell(row_num, 2, r["elements"])
            ws.cell(row_num, 3, r["elem_count"])
            ws.cell(row_num, 4, r["consultant"])
            ws.cell(row_num, 5, r["author"])
            ws.cell(row_num, 6, r["content"])
            ws.cell(row_num, 7, r["match_label"])

            for c in range(1, 8):
                cell = ws.cell(row_num, c)
                cell.fill = r_fill
                cell.border = r_border
                cell.font = f_b
                if c in (1, 3, 7):
                    cell.alignment = align_center
                elif c in (2, 4, 5):
                    cell.alignment = align_left
                elif c == 6:
                    cell.alignment = align_top_left

            ws.row_dimensions[row_num].height = 36

        col_w = [6, 28, 12, 18, 18, 55, 18]
        for c_idx, w in enumerate(col_w, 1):
            ws.column_dimensions[get_column_letter(c_idx)].width = w

    # SHEET 2: TẤM TƯỜNG (GFP)
    build_detail_sheet(
        sheet_title="Tấm Tường (GFP)",
        title_text="TỔNG HỢP REVIEW MARKUP CÁC TẤM TƯỜNG PRECAST (PANELS)",
        headers=["STT", "Mã Tấm Tường", "Số Lượng Tấm", "Bên Góp Ý", "Tác Giả", "Nội Dung Markup Gộp", "Trùng Khớp?"],
        data_rows=consolidated_data["wall_rows"],
        header_fill=header_navy
    )

    # SHEET 3: CỘT PRECAST (GFC)
    build_detail_sheet(
        sheet_title="Cột Precast (GFC)",
        title_text="TỔNG HỢP REVIEW MARKUP CÁC CỘT PRECAST (COLUMNS)",
        headers=["STT", "Mã Cột Precast", "Số Lượng Cột", "Bên Góp Ý", "Tác Giả", "Nội Dung Markup Gộp", "Trùng Khớp?"],
        data_rows=consolidated_data["col_rows"],
        header_fill=header_blue
    )

    # SHEET 4: MẶT BẰNG & MẶT CẮT (LAYOUT)
    build_detail_sheet(
        sheet_title="Mặt Bằng & Mặt Cắt (Layout)",
        title_text="TỔNG HỢP REVIEW MARKUP MẶT BẰNG & MẶT CẮT CHI TIẾT (LAYOUT)",
        headers=["STT", "Bản Vẽ / Mặt Cắt", "Số Lượng Áp Dụng", "Bên Góp Ý", "Tác Giả", "Nội Dung Markup Gộp", "Trùng Khớp?"],
        data_rows=consolidated_data["layout_rows"],
        header_fill=header_amber
    )

    # =========================================================================
    # SHEET 5: DỮ LIỆU GỐC (RAW MARKUPS)
    # =========================================================================
    ws5 = wb.create_sheet(title="Dữ Liệu Gốc (Raw Markups)")
    ws5.views.sheetView[0].showGridLines = True

    ws5.merge_cells("A1:I1")
    ws5.cell(1, 1, "DỮ LIỆU GỐC REVIEW MARKUPS TẤM TƯỜNG, CỘT & LAYOUT (TRÍCH XUẤT NGUYÊN BẢN)")
    ws5.cell(1, 1).font = font_title
    ws5.cell(1, 1).fill = banner_bg
    ws5.cell(1, 1).alignment = align_center
    ws5.row_dimensions[1].height = 32

    ws5.merge_cells("A2:I2")
    ws5.cell(2, 1, "Thứ tự sắp xếp: 1. Theo Consultants | 2. Theo Số Trang PDF tăng dần (Đánh lại STT liên tục)")
    ws5.cell(2, 1).font = font_sub
    ws5.cell(2, 1).fill = banner_bg
    ws5.cell(2, 1).alignment = align_center
    ws5.row_dimensions[2].height = 20

    ws5.row_dimensions[3].height = 10
    ws5.row_dimensions[4].height = 26

    headers_s5 = [
        "STT", "Tên File PDF / Nguồn", "Trang PDF / Loại", "Cấu Kiện (Element)",
        "Bên (Consultant)", "Tác Giả (Author)", "Loại Annotation",
        "Nội Dung Markup Nguyên Bản (Content)", "Trùng Khớp?"
    ]
    for c_idx, h in enumerate(headers_s5, 1):
        cell = ws5.cell(4, c_idx, h)
        cell.font = font_header
        cell.fill = header_navy
        cell.alignment = align_center
        cell.border = border_gray

    for idx, r in enumerate(consolidated_data["sorted_raw_records"], 1):
        row_num = 4 + idx
        is_yellow = r["is_matched"]
        r_fill = fill_yellow if is_yellow else (fill_zebra if idx % 2 == 0 else fill_white)
        r_border = border_amber if is_yellow else border_gray
        f_b = font_yellow_bold if is_yellow else font_body

        ws5.cell(row_num, 1, idx)
        ws5.cell(row_num, 2, r["file_name"])
        ws5.cell(row_num, 3, r["page"])
        ws5.cell(row_num, 4, r["element"])
        ws5.cell(row_num, 5, r["consultant"])
        ws5.cell(row_num, 6, r["author"])
        ws5.cell(row_num, 7, r["annot_type"])
        ws5.cell(row_num, 8, r["content"])
        ws5.cell(row_num, 9, r["match_status"])

        for c in range(1, 10):
            cell = ws5.cell(row_num, c)
            cell.fill = r_fill
            cell.border = r_border
            cell.font = f_b
            if c in (1, 3, 4, 5, 6, 7, 9):
                cell.alignment = align_center
            elif c == 2:
                cell.alignment = align_left
            elif c == 8:
                cell.alignment = align_top_left

        ws5.row_dimensions[row_num].height = 28

    col_w_s5 = [6, 32, 14, 18, 16, 16, 15, 60, 18]
    for c_idx, w in enumerate(col_w_s5, 1):
        ws5.column_dimensions[get_column_letter(c_idx)].width = w

    # Lưu file
    wb.save(output_path)
    if inherited_count > 0:
        print(f"[Smart Merge] Đã tự động kế thừa thành công {inherited_count} ghi chú chỉ đạo từ file Excel trước đó!")
    return output_path
