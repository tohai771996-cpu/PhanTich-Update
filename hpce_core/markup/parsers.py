# -*- coding: utf-8 -*-
"""
Module: parsers.py
Mục đích: Trích xuất Annotation từ file PDF (Bluebeam/Acrobat), Email (.msg/.eml),
          Ghi chú (.txt/.md), và Bảng tính Excel (.xlsx/.csv).
"""

import os
import re
import sys
import email
from email import policy
from email.parser import BytesParser

import fitz  # PyMuPDF
import openpyxl

try:
    import extract_msg
except ImportError:
    extract_msg = None


def is_stamp_noise(content, author=""):
    """Lọc bỏ các text rác từ Review Stamp (ngày tháng, tên người review, checkbox x/ok)."""
    c = (content or "").strip()
    if not c or c.lower() in ["x", "v", "ok", "yes", "no"]:
        return True
    if re.match(r"^\d{2}/\d{2}/\d{4}$", c):  # e.g. 05/11/2026
        return True
    if author and c.lower() == author.replace(".", " ").lower():  # e.g. 'Lyndsey Terry' == 'Lyndsey.Terry'
        return True
    return False


def guess_consultant(file_name, author="", text_sample=""):
    """Dự đoán đơn vị tư vấn (Consultant) dựa trên tên file, tác giả và nội dung."""
    fn_upper = (file_name or "").upper()
    auth_upper = (author or "").upper()
    txt_upper = (text_sample or "").upper()
    combined = f"{fn_upper} {auth_upper} {txt_upper}"

    if any(k in combined for k in ["HUNTER PRECAST", "BEN HARRAGON", "HUNTERPRECAST", "@HUNTERPRECAST", "GLENN TOMAMAK", "TOMAMAK", "---GT", "-GT"]):
        return "Hunter Precast"
    if any(k in combined for k in ["BG&E", "BGE", "LYNDSEY", "CLIVE ALLEN"]):
        return "BG&E"
    if any(k in combined for k in ["GWH", "ARNEL", "DELACRUZ"]):
        return "GWH"
    if any(k in combined for k in ["CKDS", "ARCHITECTURAL", "ARCH"]):
        return "CKDS Architecture"

    # Fallback theo author nếu có
    if author and author.strip():
        return author.strip()
    return "Tư Vấn Khác"


def guess_element_from_page(doc, page_idx, file_name, annot_content=""):
    """Dự đoán mã cấu kiện (Element: GFCxxx, GFPxxx, Layout) từ trang PDF."""
    fn_upper = file_name.upper()

    # 1. Tìm trong nội dung annot
    if annot_content:
        m = re.search(r'\b(GFC\d{3}|GFP\d{3}|P\d{3}|C\d{3})\b', annot_content, re.IGNORECASE)
        if m:
            code = m.group(1).upper()
            if code.startswith("P") and not code.startswith("GFP"):
                return f"GFP{code[1:]}"
            if code.startswith("C") and not code.startswith("GFC"):
                return f"GFC{code[1:]}"
            return code

    # 2. Tìm trên text của trang PDF
    try:
        page = doc[page_idx]
        txt = page.get_text("text")
        m = re.search(r'\b(GFC\d{3}|GFP\d{3})\b', txt)
        if m:
            return m.group(1).upper()
    except Exception:
        pass

    # 3. Suy luận theo quy ước tên file và số trang
    # File Columns thường: Trang 1 -> GFC001, Trang 2 -> GFC002...
    if "COLUMN" in fn_upper or "GFC" in fn_upper:
        return f"GFC{page_idx + 1:03d}"
    if "PANEL" in fn_upper or "GFP" in fn_upper:
        return f"GFP{page_idx + 1:03d}"
    if "MARKING" in fn_upper or "LAYOUT" in fn_upper or "PLAN" in fn_upper:
        return "Layout - Mặt Bằng / Mặt Cắt"

    return f"Trang {page_idx + 1}"


def extract_pdf_annotations(pdf_path, exclude_authors=None):
    """
    Trích xuất toàn bộ annotations từ file PDF.
    exclude_authors: danh sách tác giả cần loại trừ (vd: ['HAI']).
    """
    if exclude_authors is None:
        exclude_authors = ["HAI"]
    exclude_set = {a.strip().upper() for a in exclude_authors if a.strip()}

    records = []
    file_name = os.path.basename(pdf_path)

    try:
        doc = fitz.open(pdf_path)
    except Exception as e:
        print(f"[Lỗi mở PDF] {file_name}: {e}")
        return records

    for page_idx in range(len(doc)):
        page = doc[page_idx]
        annots = page.annots()
        if not annots:
            continue

        for annot in annots:
            info = annot.info or {}
            author = (info.get("title") or "").strip()
            content = (info.get("content") or "").strip()
            annot_type = annot.type[1] if annot.type else "Annotation"

            # Bỏ qua tác giả trong danh sách loại trừ
            if author.upper() in exclude_set:
                continue

            # Bỏ qua annotation rỗng không có text nội dung hoặc là stamp noise
            if not content or is_stamp_noise(content, author):
                continue

            consultant = guess_consultant(file_name, author, content)
            element = guess_element_from_page(doc, page_idx, file_name, content)

            records.append({
                "source_type": "PDF",
                "file_name": file_name,
                "file_path": pdf_path,
                "page": f"Trang {page_idx + 1}",
                "page_num": page_idx + 1,
                "element": element,
                "consultant": consultant,
                "author": author if author else consultant,
                "annot_type": annot_type,
                "content": content
            })

    doc.close()
    return records


def parse_email_body_into_comments(body):
    """
    Tách nội dung email review thành danh sách các ghi chú / bullet points kỹ thuật độc lập.
    Hỗ trợ cả email định dạng bảng tab/khoảng trắng (như Hunter Precast), bullet list, hoặc số thứ tự.
    """
    if not body:
        return []

    lines = body.splitlines()
    clean_lines = []
    
    # 1. Lọc bỏ các dòng chào hỏi và chữ ký footer
    is_signature = False
    for line in lines:
        stripped = line.strip()
        if not stripped:
            continue
        lower_l = stripped.lower()
        if any(sig_start in lower_l for sig_start in ["benjamin harragon", "project manager", "as always, i'm available", "thanks all"]):
            is_signature = True
            break
        if not is_signature:
            # Bỏ qua disclaimer và phần mở đầu chung chung
            if any(dis in lower_l for dis in ["morning ", "hi ", "hello ", "great work with this ifa", "offers a buildability review", "modifications or recasting"]):
                continue
            # Bỏ qua bảng viết tắt định nghĩa (Dim: Dimension, CIP: Cast in plate...)
            if re.match(r'^(DIM|CIP|TOP|BOP|RHS|LHS|FS|NS|FJ|GT|COG)\s*:', stripped, re.IGNORECASE):
                continue
            clean_lines.append(stripped)

    # 2. Nhận diện các block theo tiêu đề phân cách bằng khoảng trắng hoặc tab
    # Ví dụ: 'Propping            Missing a propping plan.'
    #        'P005                    Please remove section...'
    #        'C001                   Would it be possible...'
    items = []
    current_key = None
    current_content = []

    header_pattern = re.compile(r'^([A-Za-z0-9\.\s]{1,16})\s{2,}(.+)$')

    for line in clean_lines:
        m = header_pattern.match(line)
        if m and not line.lower().startswith("please ") and not line.lower().startswith("measurements "):
            prefix = m.group(1).strip()
            rest = m.group(2).strip()
            if current_key and current_content:
                items.append((current_key, " ".join(current_content)))
                current_content = []
            current_key = prefix
            current_content.append(rest)
        else:
            if current_key:
                current_content.append(line)
            else:
                current_key = "General"
                current_content.append(line)

    if current_key and current_content:
        items.append((current_key, " ".join(current_content)))

    # 3. Phân rã tiếp các block có nhiều ý kỹ thuật (đặc biệt là 'Typ. All')
    final_comments = []
    for key, text in items:
        k_upper = key.upper()
        if "TYP" in k_upper or "ALL" in k_upper:
            # Tách các câu hoặc ý con trong Typ. All
            sentences = re.split(r'(?<=\.)\s+(?=[A-Z“])', text)
            for s in sentences:
                s_str = s.strip()
                if len(s_str) > 10:
                    final_comments.append(f"{key}: {s_str}")
        else:
            if key != "General":
                final_comments.append(f"{key}: {text}")
            else:
                final_comments.append(text)

    # Nếu không tách được theo block, lấy từng dòng dài
    if not final_comments:
        final_comments = [l for l in clean_lines if len(l) > 15]

    return final_comments


def extract_msg_file(msg_path, exclude_authors=None):
    """Trích xuất các ý kiến review từ file email Outlook .msg."""
    if exclude_authors is None:
        exclude_authors = ["HAI"]
    exclude_set = {a.strip().upper() for a in exclude_authors if a.strip()}

    records = []
    file_name = os.path.basename(msg_path)

    if not extract_msg:
        print(f"[Cảnh báo] Chưa cài đặt extract_msg, bỏ qua file: {file_name}")
        return records

    try:
        msg = extract_msg.openMsg(msg_path)
        sender = msg.sender or ""
        subject = msg.subject or ""
        body = msg.body or ""
        msg.close()
    except Exception as e:
        print(f"[Lỗi đọc MSG] {file_name}: {e}")
        return records

    # Bỏ qua nếu người gửi thuộc blacklist
    if any(ex in sender.upper() for ex in exclude_set):
        return records

    consultant = guess_consultant(file_name, sender, body)
    items = parse_email_body_into_comments(body)

    for idx, item_txt in enumerate(items, 1):
        # Dò cấu kiện liên quan
        element = "Dự Án Chung (General)"
        elem_match = re.search(r'\b([CP]\d{3}|GFP\d{3}|GFC\d{3})\b', item_txt, re.IGNORECASE)
        if elem_match:
            raw_c = elem_match.group(1).upper()
            if raw_c.startswith("P") and not raw_c.startswith("GFP"):
                element = f"GFP{raw_c[1:]}"
            elif raw_c.startswith("C") and not raw_c.startswith("GFC"):
                element = f"GFC{raw_c[1:]}"
            else:
                element = raw_c
        elif any(k in item_txt.lower() for k in ["dowel", "propping", "marking plan", "layout"]):
            element = "Layout - Mặt Bằng / Sơ Đồ Định Vị"
        elif any(k in item_txt.lower() for k in ["panel", "brackets", "section view", "numbering"]):
            element = "GFP001 ~ GFP029 (Tất cả tấm tường)"
        elif any(k in item_txt.lower() for k in ["column", "gt", "grout tube", "carpark", "lig"]):
            element = "GFC001 ~ GFC031 (Tất cả cột)"

        records.append({
            "source_type": "Email .MSG",
            "file_name": file_name,
            "file_path": msg_path,
            "page": "Email Review",
            "page_num": 9000 + idx,
            "element": element,
            "consultant": consultant,
            "author": sender.split("<")[0].strip() if sender else consultant,
            "annot_type": "Email Comment",
            "content": item_txt
        })

    return records


def extract_eml_file(eml_path, exclude_authors=None):
    """Trích xuất các ý kiến review từ file email chuẩn .eml."""
    if exclude_authors is None:
        exclude_authors = ["HAI"]
    exclude_set = {a.strip().upper() for a in exclude_authors if a.strip()}

    records = []
    file_name = os.path.basename(eml_path)

    try:
        with open(eml_path, "rb") as f:
            msg = BytesParser(policy=policy.default).parse(f)
    except Exception as e:
        print(f"[Lỗi đọc EML] {file_name}: {e}")
        return records

    sender = msg.get("From", "")
    if any(ex in sender.upper() for ex in exclude_set):
        return records

    body = ""
    if msg.is_multipart():
        for part in msg.walk():
            ctype = part.get_content_type()
            cdispo = str(part.get("Content-Disposition"))
            if ctype == "text/plain" and "attachment" not in cdispo:
                body = part.get_payload(decode=True).decode("utf-8", errors="ignore")
                break
    else:
        body = msg.get_payload(decode=True).decode("utf-8", errors="ignore")

    consultant = guess_consultant(file_name, sender, body)
    lines = [l.strip() for l in body.splitlines() if l.strip() and not l.strip().startswith(">")]

    for idx, line in enumerate(lines, 1):
        if len(line) < 10:
            continue
        records.append({
            "source_type": "Email .EML",
            "file_name": file_name,
            "file_path": eml_path,
            "page": "Email Review",
            "page_num": 9000 + idx,
            "element": "Dự Án Chung",
            "consultant": consultant,
            "author": sender.split("<")[0].strip() if sender else consultant,
            "annot_type": "Email Comment",
            "content": line
        })
    return records


def extract_text_file(txt_path, exclude_authors=None):
    """Trích xuất ghi chú từ file .txt hoặc .md."""
    records = []
    file_name = os.path.basename(txt_path)
    try:
        with open(txt_path, "r", encoding="utf-8", errors="ignore") as f:
            lines = [l.strip() for l in f.readlines() if l.strip()]
    except Exception as e:
        print(f"[Lỗi đọc TXT] {file_name}: {e}")
        return records

    consultant = guess_consultant(file_name, "", " ".join(lines[:10]))
    for idx, l in enumerate(lines, 1):
        if len(l) < 5 or l.startswith("#"):
            continue
        records.append({
            "source_type": "Text Note",
            "file_name": file_name,
            "file_path": txt_path,
            "page": f"Dòng {idx}",
            "page_num": 8000 + idx,
            "element": "Ghi chú văn bản",
            "consultant": consultant,
            "author": consultant,
            "annot_type": "Note",
            "content": l
        })
    return records


def scan_review_folder(folder_path, exclude_authors=None, enabled_types=None):
    """
    Quét toàn bộ thư mục và gọi các bộ parser tương ứng.
    enabled_types: dict quy định các loại file cần quét (pdf, msg, eml, txt).
    """
    if exclude_authors is None:
        exclude_authors = ["HAI"]
    if enabled_types is None:
        enabled_types = {"pdf": True, "msg": True, "eml": True, "txt": True, "xlsx": False}

    all_records = []
    if not os.path.isdir(folder_path):
        return all_records

    for root, _, files in os.walk(folder_path):
        for f in files:
            ext = os.path.splitext(f)[1].lower()
            full_path = os.path.join(root, f)

            if ext == ".pdf" and enabled_types.get("pdf", True):
                annots = extract_pdf_annotations(full_path, exclude_authors)
                all_records.extend(annots)

            elif ext == ".msg" and enabled_types.get("msg", True):
                msgs = extract_msg_file(full_path, exclude_authors)
                all_records.extend(msgs)

            elif ext == ".eml" and enabled_types.get("eml", True):
                emls = extract_eml_file(full_path, exclude_authors)
                all_records.extend(emls)

            elif ext in [".txt", ".md"] and enabled_types.get("txt", True):
                txts = extract_text_file(full_path, exclude_authors)
                all_records.extend(txts)

    # Khử trùng lặp chéo giữa các file phái sinh (cùng author, element, page_num, content)
    unique_records = []
    seen = set()
    for r in all_records:
        norm_c = re.sub(r"\s+", " ", r["content"].strip().lower())
        key = (r["author"], r["element"], r.get("page_num"), norm_c)
        if key not in seen:
            seen.add(key)
            unique_records.append(r)

    return unique_records
