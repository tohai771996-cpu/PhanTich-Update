# -*- coding: utf-8 -*-
"""
test_gui_init.py - Kiểm thử khởi tạo toàn bộ GUI và chuyển đổi qua lại cả 4 tabs.
"""
import sys
import os

if sys.platform.startswith("win"):
    try:
        sys.stdout.reconfigure(encoding='utf-8', errors='replace')
        sys.stderr.reconfigure(encoding='utf-8', errors='replace')
    except Exception:
        pass

BASE_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPO_ROOT = os.path.dirname(BASE_DIR)
for _p in (BASE_DIR, REPO_ROOT):
    if _p not in sys.path:
        sys.path.insert(0, _p)

from core.config_store import ConfigStore
from core.module_manager import ModuleManager
from gui.main_window import MainWindow

def test_gui():
    print(">>> Đang kiểm thử khởi tạo toàn bộ GUI...")
    config = ConfigStore()
    app = MainWindow(config_store=config, module_manager=None)
    modules_dir = os.path.join(BASE_DIR, "modules")
    manager = ModuleManager(modules_dir, app.app_context)
    app.module_manager = manager
    app._load_modules()

    # Kiểm tra chuyển đổi qua lại tất cả các modules
    for mod in manager.get_all_modules():
        print(f"  -> Thử render view của module: {mod.title} ({mod.module_id})...")
        app.switch_to_module(mod.module_id)
        assert mod.module_id in app.module_views, f"View không được tạo cho {mod.module_id}"

    # Thử hiển thị toast InfoBar
    app.show_toast("Thành công", "Kiểm thử InfoBar WinUI 3 hoạt động tốt!", bar_type="success")

    print(">>> TẤT CẢ GIAO DIỆN VÀ TÍNH NĂNG ĐÃ RENDER THÀNH CÔNG RỰC RỠ!")
    app.destroy()

if __name__ == "__main__":
    test_gui()
