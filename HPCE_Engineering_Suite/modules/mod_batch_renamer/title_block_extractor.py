# -*- coding: utf-8 -*-
"""
title_block_extractor.py - Trích xuất tự động Số hiệu bản vẽ và Tên bản vẽ từ Title Block PDF.
"""
import re
import fitz  # PyMuPDF

def extract_title_block_info(pdf_path):
    """
    Trích xuất số hiệu bản vẽ và tiêu đề từ vùng Title Block của trang 1 file PDF.
    
    Returns:
        sheet_no (str): Ví dụ 'A-101', 'STR-200'
        sheet_title (str): Ví dụ 'GROUND FLOOR PLAN', 'WALL ELEVATIONS'
    """
    try:
        doc = fitz.open(pdf_path)
        if len(doc) == 0:
            return "", ""
        
        page = doc[0]
        rect = page.rect
        w = rect.width
        h = rect.height

        # Title Block bản vẽ kỹ thuật thường nằm ở góc dưới bên phải
        # Khoảng x: [w * 0.6, w], y: [h * 0.7, h]
        tb_rect = fitz.Rect(w * 0.55, h * 0.65, w, h)
        
        # Trích xuất text trong vùng Title Block
        words = page.get_text("words", clip=tb_rect)
        lines = page.get_text("text", clip=tb_rect).splitlines()

        sheet_no = ""
        sheet_title = ""

        # Mẫu Regex nhận diện mã bản vẽ (vd: A-101, S-100, CP101, AR-01, HPCE-STR-01)
        drawing_no_pattern = re.compile(
            r'\b([A-Z]{1,4}[\s_\-]?[0-9]{2,4}[A-Z0-9\-_]*)\b', 
            re.IGNORECASE
        )

        # Lọc tìm số hiệu bản vẽ
        for line in lines:
            line_str = line.strip()
            # Bỏ qua các dòng nhãn chung
            if any(k in line_str.upper() for k in ["DRAWING NO", "DWG NO", "SHEET NO", "DRAWING NUMBER"]):
                # Lấy phần sau dấu : hoặc khoảng trắng
                parts = re.split(r'[:\-]\s*', line_str)
                if len(parts) > 1 and parts[1].strip():
                    sheet_no = parts[1].strip()
                    break

        if not sheet_no:
            for line in lines:
                m = drawing_no_pattern.search(line)
                if m:
                    cand = m.group(1).strip()
                    if len(cand) >= 3 and not cand.isdigit():
                        sheet_no = cand
                        break

        # Tìm sheet title từ các dòng chữ in hoa lớn
        for line in lines:
            line_str = line.strip()
            # Tiêu đề thường có chữ PLAN, ELEVATION, SECTION, DETAIL, LAYOUT, LEVEL,...
            if any(k in line_str.upper() for k in ["PLAN", "ELEVATION", "SECTION", "DETAIL", "LAYOUT", "LEVEL", "GROUND"]):
                sheet_title = line_str
                break

        doc.close()
        return sheet_no, sheet_title

    except Exception as e:
        return "", ""
