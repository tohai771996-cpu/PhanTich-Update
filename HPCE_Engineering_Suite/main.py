# -*- coding: utf-8 -*-
"""
main.py - Điểm khởi chạy chính của HPCE Engineering Suite.
"""
import sys
import os
import ctypes

# 1. UTF-8 Output an toàn trên Windows
if sys.platform.startswith("win"):
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
        sys.stderr.reconfigure(encoding='utf-8', errors='replace')
    except Exception:
        pass

# 2. Bật High-DPI Awareness cho Windows để chữ và nét vẽ sắc nét
if sys.platform.startswith("win"):
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(1)
    except Exception:
        try:
            ctypes.windll.user32.SetProcessDPIAware()
        except Exception:
            pass

# 3. Thêm thư mục gốc của Suite và repo root (chứa hpce_core) vào sys.path
BASE_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(BASE_DIR)
for _p in (BASE_DIR, REPO_ROOT):
    if _p not in sys.path:
        sys.path.insert(0, _p)

from core.config_store import ConfigStore
from core.module_manager import ModuleManager
from gui.main_window import MainWindow


def main():
    config_store = ConfigStore()
    modules_dir = os.path.join(BASE_DIR, "modules")

    # Tạo trước app window giả lập hoặc context để nạp modules
    app = MainWindow(config_store=config_store, module_manager=None)

    # Khởi tạo Module Manager với context của app
    manager = ModuleManager(modules_dir, app.app_context)
    app.module_manager = manager

    # Nạp danh sách modules động
    app._load_modules()

    # Gán icon nếu có
    icon_path = os.path.join(BASE_DIR, "app_icon.ico")
    if os.path.isfile(icon_path):
        try:
            app.iconbitmap(icon_path)
        except Exception:
            pass

    app.mainloop()


if __name__ == "__main__":
    main()
