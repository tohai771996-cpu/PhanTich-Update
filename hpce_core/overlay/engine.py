# -*- coding: utf-8 -*-
"""
engine.py - Bộ xử lý kết xuất PDF, nhuộm màu Red Halftone 50%, 
hòa trộn Multiply và xuất bản vẽ PDF kết quả.
"""
import io
import os
import cv2
import fitz  # PyMuPDF
import numpy as np
from PIL import Image

from .aligner import align_drawings


def render_pdf_page_to_cv2(page, dpi=200):
    """
    Kết xuất một trang PDF thành ảnh OpenCV (numpy array BGR).
    DPI mặc định 200 cho độ nét cao của nét vẽ kỹ thuật và tốc độ tối ưu.
    """
    zoom = dpi / 72.0
    mat = fitz.Matrix(zoom, zoom)
    pix = page.get_pixmap(matrix=mat, alpha=False)
    
    # Chuyển đổi pixmap sang numpy array BGR
    img = np.frombuffer(pix.samples, dtype=np.uint8).reshape((pix.height, pix.width, 3))
    # PyMuPDF trả về RGB, OpenCV cần BGR
    img_bgr = cv2.cvtColor(img, cv2.COLOR_RGB2BGR)
    return img_bgr


def apply_red_halftone(img_bgr, opacity=0.5):
    """
    Nhuộm màu Đỏ (#FF0000) và áp dụng Halftone 50% cho bản vẽ cũ.
    
    Quy tắc:
    - Nền trắng (255, 255, 255) giữ nguyên trắng.
    - Nét vẽ đen/màu được chuyển thành Đỏ với độ mờ opacity (mặc định 0.5).
    - Nét đậm nhất sẽ có màu RGB(255, 128, 128) - Đỏ halftone dịu mắt, dễ quan sát.
    """
    # Chuyển sang thang xám để đo độ đậm của mực
    gray = cv2.cvtColor(img_bgr, cv2.COLOR_BGR2GRAY).astype(np.float32)
    
    # Độ đậm của mực d in [0.0, 1.0]: 0.0 là nền trắng, 1.0 là nét đen đặc
    darkness = (255.0 - gray) / 255.0
    
    # Hệ số hòa trộn thực tế
    alpha = darkness * float(opacity)
    
    # Nền trắng: (255, 255, 255)
    # Nét vẽ đỏ: R = 255, G = 0, B = 0
    # Công thức nội suy: C_out = 255 * (1 - alpha) + C_target * alpha
    # Với R: 255 * (1 - alpha) + 255 * alpha = 255 (luôn là 255)
    # Với G và B: 255 * (1 - alpha) + 0 = 255 * (1 - alpha)
    r_channel = np.full_like(gray, 255.0)
    g_channel = 255.0 * (1.0 - alpha)
    b_channel = 255.0 * (1.0 - alpha)
    
    # OpenCV sử dụng thứ tự BGR
    red_halftone = np.stack([b_channel, g_channel, r_channel], axis=-1)
    return np.clip(red_halftone, 0, 255).astype(np.uint8)


def apply_cyan_halftone(img_bgr, opacity=0.8):
    """
    (Tùy chọn phong cách Bluebeam Classic)
    Nhuộm màu Xanh Lục/Cyan cho bản vẽ Mới để tạo độ tương phản cực đại.
    """
    gray = cv2.cvtColor(img_bgr, cv2.COLOR_BGR2GRAY).astype(np.float32)
    darkness = (255.0 - gray) / 255.0
    alpha = darkness * float(opacity)
    
    # Target Cyan/Green: B = 220, G = 180, R = 0
    r_channel = 255.0 * (1.0 - alpha)
    g_channel = 255.0 * (1.0 - alpha) + 140.0 * alpha
    b_channel = 255.0 * (1.0 - alpha) + 220.0 * alpha
    
    cyan_halftone = np.stack([b_channel, g_channel, r_channel], axis=-1)
    return np.clip(cyan_halftone, 0, 255).astype(np.uint8)


def blend_multiply(img_a, img_b):
    """
    Hòa trộn theo chế độ Multiply chuẩn công nghiệp:
    Out = (A * B) / 255
    """
    a = img_a.astype(np.float32)
    b = img_b.astype(np.float32)
    out = (a * b) / 255.0
    return np.clip(out, 0, 255).astype(np.uint8)


def process_single_pair(old_pdf_path, new_pdf_path, output_pdf_path, 
                        dpi=200, auto_align=True, old_opacity=0.5, 
                        new_mode="original", log_callback=None):
    """
    Xử lý so sánh overlay cho 1 cặp bản vẽ (hỗ trợ cả file đơn trang và đa trang).
    
    Args:
        old_pdf_path (str): Đường dẫn file cũ
        new_pdf_path (str): Đường dẫn file mới
        output_pdf_path (str): Đường dẫn file PDF kết quả
        dpi (int): Độ phân giải render (200 - 300)
        auto_align (bool): Bật/tắt tự động tìm điểm khớp SIFT
        old_opacity (float): Độ mờ halftone của bản cũ (mặc định 0.5 = 50%)
        new_mode (str): 'original' (giữ nguyên màu bản mới) hoặc 'cyan' (nhuộm xanh Bluebeam)
        log_callback (func): Hàm nhận log chuỗi
    """
    def log(msg):
        if log_callback:
            log_callback(msg)

    doc_old = fitz.open(old_pdf_path)
    doc_new = fitz.open(new_pdf_path)
    
    num_pages_old = len(doc_old)
    num_pages_new = len(doc_new)
    total_pages = min(num_pages_old, num_pages_new)
    
    if total_pages == 0:
        raise ValueError("Một trong hai file PDF không có trang nào.")

    doc_out = fitz.open()

    for page_idx in range(total_pages):
        page_old = doc_old[page_idx]
        page_new = doc_new[page_idx]

        # Lấy kích thước trang gốc theo point của bản vẽ mới để đảm bảo tỷ lệ in chuẩn xác
        rect_new = page_new.rect
        w_pts = rect_new.width
        h_pts = rect_new.height

        log(f"  -> Đang render trang {page_idx + 1}/{total_pages} (DPI={dpi})...")
        img_old = render_pdf_page_to_cv2(page_old, dpi=dpi)
        img_new = render_pdf_page_to_cv2(page_new, dpi=dpi)

        # 1. Căn chỉnh hình học
        if auto_align:
            log(f"  -> Đang tự động dò tìm điểm khớp (SIFT Auto-Align)...")
            warped_old, align_info = align_drawings(img_old, img_new, auto_align=True)
            status = align_info.get("status", "")
            dx = align_info.get("dx", 0)
            dy = align_info.get("dy", 0)
            inliers = align_info.get("inliers", 0)
            log(f"  -> Căn chỉnh: {status} (ΔX: {dx}px, ΔY: {dy}px, Matches: {inliers})")
        else:
            warped_old, _ = align_drawings(img_old, img_new, auto_align=False)

        # 2. Áp dụng hiệu ứng màu Đỏ Halftone 50% cho bản vẽ cũ
        red_old = apply_red_halftone(warped_old, opacity=old_opacity)

        # 3. Chuẩn bị bản vẽ mới
        if new_mode == "cyan":
            ready_new = apply_cyan_halftone(img_new, opacity=0.8)
        else:
            ready_new = img_new

        # 4. Hòa trộn Multiply
        blended = blend_multiply(red_old, ready_new)

        # 5. Chuyển BGR sang RGB cho Pillow / PyMuPDF
        blended_rgb = cv2.cvtColor(blended, cv2.COLOR_BGR2RGB)
        pil_img = Image.fromarray(blended_rgb)

        img_byte_arr = io.BytesIO()
        pil_img.save(img_byte_arr, format='JPEG', quality=92)
        img_bytes = img_byte_arr.getvalue()

        # 6. Tạo trang mới trong tài liệu PDF đầu ra với đúng kích thước gốc
        new_page = doc_out.new_page(width=w_pts, height=h_pts)
        new_page.insert_image(new_page.rect, stream=img_bytes)

    # Lưu file PDF kết quả
    os.makedirs(os.path.dirname(output_pdf_path), exist_ok=True)
    doc_out.save(output_pdf_path, deflate=True, garbage=4)
    doc_out.close()
    doc_old.close()
    doc_new.close()
    log(f"  -> Đã xuất thành công: {os.path.basename(output_pdf_path)}")


def combine_pdf_files(pdf_items, output_combined_path, log_callback=None):
    """
    Gộp nhiều file PDF riêng lẻ thành 1 file duy nhất với Bookmarks (Mục lục PDF chuẩn Bluebeam).
    
    Args:
        pdf_items (list of tuple/str): Danh sách (pdf_path, bookmark_title) hoặc [pdf_path, ...]
        output_combined_path (str): Đường dẫn lưu file PDF tổng hợp
        log_callback (func): Hàm nhận log chuỗi
    """
    def log(msg):
        if log_callback:
            log_callback(msg)

    doc_combined = fitz.open()
    toc = []  # [[lvl, title, page_1_based]]
    current_page_idx = 1

    for item in pdf_items:
        if isinstance(item, (list, tuple)):
            pdf_path, title = item[0], item[1]
        else:
            pdf_path = item
            title = os.path.splitext(os.path.basename(pdf_path))[0]

        if not os.path.isfile(pdf_path):
            continue

        doc = fitz.open(pdf_path)
        page_count = len(doc)
        if page_count > 0:
            toc.append([1, str(title), current_page_idx])
            doc_combined.insert_pdf(doc)
            current_page_idx += page_count
        doc.close()

    if len(doc_combined) == 0:
        raise ValueError("Không có trang PDF nào để gộp.")

    # Đính kèm mục lục Bookmarks để kỹ sư tra cứu từng bản vẽ nhanh trong Bluebeam / Adobe Acrobat
    try:
        doc_combined.set_toc(toc)
    except Exception:
        pass

    os.makedirs(os.path.dirname(output_combined_path), exist_ok=True)
    doc_combined.save(output_combined_path, deflate=True, garbage=4)
    doc_combined.close()
    log(f"  -> Đã gộp thành công {len(toc)} bản vẽ vào: {os.path.basename(output_combined_path)}")

