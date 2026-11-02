# -*- coding: utf-8 -*-
"""
HPCE - Review Markups Consolidator
Entry point: Hỗ trợ cả chế độ Giao diện đồ họa (GUI) và Dòng lệnh (CLI).
"""

import os
import sys
import argparse

# Đảm bảo in Unicode tiếng Việt mượt mà trên Windows Console
try:
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(encoding='utf-8')
    if hasattr(sys.stderr, 'reconfigure'):
        sys.stderr.reconfigure(encoding='utf-8')
except Exception:
    pass

# Thêm thư mục hiện tại và repo root (chứa hpce_core) vào sys.path
curr_dir = os.path.dirname(os.path.abspath(__file__))
repo_root = os.path.dirname(curr_dir)
for _p in (curr_dir, repo_root):
    if _p not in sys.path:
        sys.path.insert(0, _p)

from parsers import scan_review_folder
from consolidator import consolidate_markups
from excel_exporter import export_consolidation_to_excel


def run_cli(folder, exclude_authors=None, output_filename=None, project_name=None):
    """Chế độ dòng lệnh không cần giao diện (Headless CLI mode)."""
    if exclude_authors is None:
        exclude_authors = ["HAI"]
    if output_filename is None:
        output_filename = "Tong_Hop_Review_Markups.xlsx"
    if project_name is None:
        project_name = "Solace Apartment (Hunter Precast / GWH)"

    out_path = os.path.join(folder, output_filename)
    print("=" * 60)
    print(f"[HPCE CLI] Bắt đầu tổng hợp review markups tại: {folder}")
    print(f"[HPCE CLI] Tác giả loại trừ: {exclude_authors}")

    records = scan_review_folder(folder, exclude_authors=exclude_authors)
    print(f"[HPCE CLI] Tìm thấy: {len(records)} markup hợp lệ.")

    if not records:
        print("[HPCE CLI] ⚠️ Không tìm thấy markup nào phù hợp!")
        return None

    print("[HPCE CLI] Đang gom nhóm cấu kiện và đối chiếu trùng lặp...")
    consolidated = consolidate_markups(records)

    print(f"[HPCE CLI] Đang xuất file Excel: {out_path}...")
    export_consolidation_to_excel(consolidated, out_path, project_name=project_name)

    print(f"[HPCE CLI] ✅ HOÀN THÀNH XUẤT SẮC! File lưu tại:\n{out_path}")
    print("=" * 60)
    return out_path


def main():
    parser = argparse.ArgumentParser(description="HPCE Review Markups Consolidator")
    parser.add_argument("--folder", "-f", type=str, help="Đường dẫn thư mục review cần quét")
    parser.add_argument("--exclude", "-e", type=str, default="HAI", help="Danh sách tác giả loại trừ (phân tách bởi dấu phẩy)")
    parser.add_argument("--output", "-o", type=str, default="Tong_Hop_Review_Markups.xlsx", help="Tên file excel kết xuất")
    parser.add_argument("--project", "-p", type=str, default="Solace Apartment (Hunter Precast / GWH)", help="Tên dự án")
    parser.add_argument("--cli", action="store_true", help="Chạy chế độ CLI không mở giao diện đồ họa")

    args = parser.parse_args()

    # Nếu người dùng truyền --folder hoặc cờ --cli thì chạy chế độ CLI
    if args.cli or (args.folder and os.path.isdir(args.folder)):
        exclude_list = [a.strip() for a in args.exclude.split(",") if a.strip()]
        folder = args.folder if args.folder else os.getcwd()
        run_cli(folder, exclude_authors=exclude_list, output_filename=args.output, project_name=args.project)
    else:
        # Chạy chế độ GUI mặc định
        from app_gui import main as gui_main
        gui_main()


if __name__ == "__main__":
    main()
