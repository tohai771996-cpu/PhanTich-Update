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

# Thêm thư mục hiện tại và repo root (chứa hpce_core) vào sys.path
current_dir = os.path.dirname(os.path.abspath(__file__))
repo_root = os.path.dirname(current_dir)
for _p in (current_dir, repo_root):
    if _p not in sys.path:
        sys.path.insert(0, _p)

from gui.app import main

if __name__ == "__main__":
    main()
