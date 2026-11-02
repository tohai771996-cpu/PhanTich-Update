# -*- coding: utf-8 -*-
"""
PDF Merger and Bookmark (TOC) Generator using PyMuPDF (fitz).
Combines per-layout PDF files into a single lossless Multi-page PDF.
"""

import os
import shutil
import fitz  # PyMuPDF


def merge_pdfs_with_bookmarks(
    exported_items,
    output_pdf_path,
    add_bookmarks=True,
    keep_single_pdfs=False,
    single_pdfs_dir=None,
    log_callback=None,
):
    """
    Merges a list of exported layout PDF items into one combined PDF.

    Parameters:
    - exported_items: list of dicts with keys:
        'dwg_path', 'dwg_name', 'layout_name', 'pdf_path'
    - output_pdf_path: destination path for the merged PDF
    - add_bookmarks: whether to create a 2-level Bookmark tree (DWG -> Layout)
    - keep_single_pdfs: whether to copy individual PDFs into single_pdfs_dir
    - single_pdfs_dir: directory for individual PDFs if keep_single_pdfs is True
    - log_callback: optional logging function

    Returns:
    - (success: bool, total_pages: int, message: str)
    """
    log = log_callback or (lambda msg: None)

    valid_items = [
        item for item in exported_items
        if item.get("pdf_path") and os.path.isfile(item["pdf_path"])
    ]
    if not valid_items:
        return False, 0, "Không có trang PDF hợp lệ nào để gộp."

    out_dir = os.path.dirname(os.path.abspath(output_pdf_path))
    if out_dir and not os.path.isdir(out_dir):
        os.makedirs(out_dir, exist_ok=True)

    if keep_single_pdfs and single_pdfs_dir:
        os.makedirs(single_pdfs_dir, exist_ok=True)

    merged_doc = fitz.open()
    toc = []  # Format: [lvl, title, page_1_based]
    current_dwg = None
    total_pages = 0

    try:
        for item in valid_items:
            pdf_path = item["pdf_path"]
            dwg_name = item["dwg_name"]
            layout_name = item["layout_name"]

            try:
                src_doc = fitz.open(pdf_path)
            except Exception as e:
                log(f"⚠️ Không thể đọc file PDF tạm '{ os.path.basename(pdf_path) }': {e}")
                continue

            page_count = len(src_doc)
            if page_count == 0:
                src_doc.close()
                continue

            start_page_1based = total_pages + 1
            merged_doc.insert_pdf(src_doc)
            total_pages += page_count
            src_doc.close()

            if add_bookmarks:
                if dwg_name != current_dwg:
                    current_dwg = dwg_name
                    toc.append([1, dwg_name, start_page_1based])
                toc.append([2, f"{layout_name}", start_page_1based])

            if keep_single_pdfs and single_pdfs_dir:
                safe_layout = "".join(
                    c if c.isalnum() or c in (" ", "-", "_") else "_" for c in layout_name
                ).strip()
                single_name = f"{dwg_name} - {safe_layout}.pdf"
                dest_single = os.path.join(single_pdfs_dir, single_name)
                try:
                    shutil.copy2(pdf_path, dest_single)
                except Exception as copy_err:
                    log(f"⚠️ Không thể lưu bản lẻ '{single_name}': {copy_err}")

        if total_pages == 0:
            merged_doc.close()
            return False, 0, "Tổng số trang PDF sau khi gộp bằng 0."

        if add_bookmarks and toc:
            merged_doc.set_toc(toc)

        # Save with garbage collection & deflate compression (lossless vector preservation)
        merged_doc.save(output_pdf_path, garbage=4, deflate=True)
        merged_doc.close()

        return True, total_pages, f"Đã gộp thành công {total_pages} trang vào: {output_pdf_path}"

    except Exception as e:
        try:
            merged_doc.close()
        except Exception:
            pass
        return False, total_pages, f"Lỗi khi lưu file PDF tổng hợp: {e}"
