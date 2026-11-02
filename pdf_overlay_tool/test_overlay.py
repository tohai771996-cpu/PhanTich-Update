# -*- coding: utf-8 -*-
"""
test_overlay.py - Kịch bản kiểm thử tự động toàn diện cho PDF Overlay Tool
"""
import sys
import os
import shutil

# Đảm bảo in tiếng Việt trên console Windows không bị UnicodeEncodeError
if sys.platform.startswith("win"):
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
        sys.stderr.reconfigure(encoding='utf-8', errors='replace')
    except Exception:
        pass

import fitz  # PyMuPDF

# Thêm repo root (chứa hpce_core) vào sys.path
BASE_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(BASE_DIR)
if REPO_ROOT not in sys.path:
    sys.path.insert(0, REPO_ROOT)

from hpce_core.overlay import (
    find_drawing_pairs,
    clean_drawing_name,
    process_single_pair,
    combine_pdf_files,
)

def create_sample_pdf(filepath, is_new=False, shift_x=0, shift_y=0):
    """Tạo file PDF mẫu kỹ thuật giả lập để test"""
    doc = fitz.open()
    # Kích thước trang chuẩn A3 (842 x 595 pt)
    page = doc.new_page(width=842, height=595)
    
    # 1. Vẽ khung bản vẽ & Title Block
    rect_border = fitz.Rect(20 + shift_x, 20 + shift_y, 822 + shift_x, 575 + shift_y)
    page.draw_rect(rect_border, color=(0, 0, 0), width=1.5)
    
    # Title block
    rect_tb = fitz.Rect(550 + shift_x, 480 + shift_y, 820 + shift_x, 573 + shift_y)
    page.draw_rect(rect_tb, color=(0, 0, 0), width=1.0)
    page.insert_text(fitz.Point(570 + shift_x, 520 + shift_y), "HPCE CONSULTING ENGINEERS", fontsize=12, color=(0, 0, 0))
    page.insert_text(fitz.Point(570 + shift_x, 550 + shift_y), "DRAWING: ARCH-101 (FLOOR PLAN)", fontsize=10, color=(0, 0, 0))

    # 2. Vẽ lưới trục kết cấu (Structural Grid)
    for i, x in enumerate([100, 250, 400, 550]):
        x_pt = x + shift_x
        page.draw_line(fitz.Point(x_pt, 50 + shift_y), fitz.Point(x_pt, 450 + shift_y), color=(0, 0, 0), width=0.75)
        page.draw_circle(fitz.Point(x_pt, 40 + shift_y), 10, color=(0, 0, 0), width=0.75)
        page.insert_text(fitz.Point(x_pt - 4, 44 + shift_y), str(i + 1), fontsize=9)

    # 3. Vẽ đối tượng kiến trúc chung (Tường ngoài)
    wall_rect = fitz.Rect(120 + shift_x, 80 + shift_y, 520 + shift_x, 420 + shift_y)
    page.draw_rect(wall_rect, color=(0, 0, 0), width=2.0)

    # 4. Đối tượng thay đổi giữa 2 phiên bản
    if not is_new:
        # BẢN CŨ: Có 1 vách ngăn và cửa ở giữa (sẽ bị dỡ bỏ ở bản mới)
        page.draw_line(fitz.Point(300 + shift_x, 80 + shift_y), fitz.Point(300 + shift_x, 420 + shift_y), color=(0, 0, 0), width=1.5)
        page.insert_text(fitz.Point(310 + shift_x, 250 + shift_y), "[OLD WALL TO BE REMOVED]", fontsize=9, color=(0, 0, 0))
    else:
        # BẢN MỚI: Vách ngăn đã bỏ, thay vào đó có 1 phòng họp tròn ở góc
        page.draw_circle(fitz.Point(220 + shift_x, 200 + shift_y), 50, color=(0, 0, 0), width=1.5)
        page.insert_text(fitz.Point(180 + shift_x, 200 + shift_y), "[NEW MEETING ROOM]", fontsize=9, color=(0, 0, 0))

    os.makedirs(os.path.dirname(filepath), exist_ok=True)
    doc.save(filepath)
    doc.close()


def run_tests():
    test_dir = os.path.join(os.path.dirname(__file__), "_test_env")
    old_dir = os.path.join(test_dir, "Old_Revisions")
    new_dir = os.path.join(test_dir, "New_Revisions")
    out_dir = os.path.join(test_dir, "Overlay_Output")

    if os.path.exists(test_dir):
        shutil.rmtree(test_dir)

    print(">>> [TEST 1]: Kiểm thử bóc tách tên Revision (clean_drawing_name)...")
    cases = [
        ("A-101_RevA.pdf", "A-101"),
        ("STR-200-Rev02.pdf", "STR-200"),
        ("MEP_P01_R1.pdf", "MEP_P01"),
        ("HVAC-01 [Rev B].pdf", "HVAC-01"),
        ("DRAWING_V3.pdf", "DRAWING"),
        ("NORMAL_SHEET.pdf", "NORMAL_SHEET")
    ]
    for filename, expected in cases:
        result = clean_drawing_name(filename)
        assert result == expected, f"Failed: {filename} -> {result} != {expected}"
    print("  -> Passed all revision cleaning tests!")

    print("\n>>> [TEST 2]: Tạo dữ liệu bản vẽ giả lập và kiểm thử ghép cặp (Matcher)...")
    # Cặp 1: ARCH-101_RevA vs ARCH-101_RevB (Bản cũ bị lệch 15pt sang phải và 10pt xuống dưới do in lệch lề)
    create_sample_pdf(os.path.join(old_dir, "ARCH-101_RevA.pdf"), is_new=False, shift_x=15, shift_y=10)
    create_sample_pdf(os.path.join(new_dir, "ARCH-101_RevB.pdf"), is_new=True, shift_x=0, shift_y=0)

    # Cặp 2: STR-200_R1 vs STR-200_R2
    create_sample_pdf(os.path.join(old_dir, "STR-200_R1.pdf"), is_new=False, shift_x=0, shift_y=0)
    create_sample_pdf(os.path.join(new_dir, "STR-200_R2.pdf"), is_new=True, shift_x=0, shift_y=0)

    # File mồ côi
    create_sample_pdf(os.path.join(old_dir, "OLD_ORPHAN.pdf"), is_new=False)

    pairs, un_old, un_new = find_drawing_pairs(old_dir, new_dir)
    print(f"  -> Tìm thấy {len(pairs)} cặp:")
    for p in pairs:
        print(f"     * {p['base_name']}: {p['old_file']} <-> {p['new_file']} [{p['match_type']}]")
    print(f"  -> File cũ mồ côi: {un_old}")
    assert len(pairs) == 2, f"Expected 2 pairs, got {len(pairs)}"
    assert "OLD_ORPHAN.pdf" in un_old, "Expected OLD_ORPHAN in un_old"
    print("  -> Passed Matcher tests!")

    print("\n>>> [TEST 3]: Kiểm thử Căn chỉnh Hình học SIFT & Hòa trộn Red Halftone (Engine)...")
    for p in pairs:
        out_pdf = os.path.join(out_dir, f"{p['base_name']}_OVERLAY.pdf")
        print(f"  -> Đang xử lý: {p['base_name']}...")
        process_single_pair(
            old_pdf_path=p["old_path"],
            new_pdf_path=p["new_path"],
            output_pdf_path=out_pdf,
            dpi=150,
            auto_align=True,
            old_opacity=0.5,
            new_mode="original",
            log_callback=lambda m: print(f"     {m}")
        )
        assert os.path.exists(out_pdf), f"File {out_pdf} không tồn tại sau khi chạy!"
        # Kiểm tra file PDF hợp lệ
        res_doc = fitz.open(out_pdf)
        assert len(res_doc) > 0, "File PDF rỗng!"
        res_doc.close()
        print(f"     [OK] Đã xuất thành công: {os.path.getsize(out_pdf)} bytes")

    print("\n>>> [TEST 4]: Kiểm thử chức năng Gộp PDF (Combine with Bookmarks)...")
    generated_for_comb = [
        (os.path.join(out_dir, f"{p['base_name']}_OVERLAY.pdf"), p['base_name'])
        for p in pairs
    ]
    comb_pdf_path = os.path.join(out_dir, "_ALL_OVERLAY_COMBINED.pdf")
    combine_pdf_files(generated_for_comb, comb_pdf_path, log_callback=lambda m: print(f"     {m}"))
    assert os.path.exists(comb_pdf_path), "File PDF gộp không tồn tại!"
    doc_comb = fitz.open(comb_pdf_path)
    assert len(doc_comb) == len(pairs), f"Số trang gộp không đúng: {len(doc_comb)} != {len(pairs)}"
    toc = doc_comb.get_toc()
    print(f"     -> Mục lục Bookmarks đã tạo: {toc}")
    assert len(toc) == len(pairs), "Mục lục Bookmarks chưa được gán chính xác!"
    doc_comb.close()
    print(f"     [OK] Gộp thành công {len(pairs)} trang vào {comb_pdf_path} ({os.path.getsize(comb_pdf_path)} bytes)")

    print("\n==========================================")
    print("TẤT CẢ KIỂM THỬ ĐÃ THÀNH CÔNG RỰC RỠ 100%!")
    print("==========================================")


if __name__ == "__main__":
    run_tests()
