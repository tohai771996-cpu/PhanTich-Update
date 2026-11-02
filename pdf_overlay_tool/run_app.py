# -*- coding: utf-8 -*-
"""
run_app.py - File chạy chính của ứng dụng PDF Overlay Tool
"""
import sys
import os

if sys.platform.startswith("win"):
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
        sys.stderr.reconfigure(encoding='utf-8', errors='replace')
    except Exception:
        pass

# Thêm thư mục hiện tại vào sys.path để import tương đối chuẩn xác
current_dir = os.path.dirname(os.path.abspath(__file__))
if current_dir not in sys.path:
    sys.path.insert(0, current_dir)

from gui.app import main

if __name__ == "__main__":
    main()
