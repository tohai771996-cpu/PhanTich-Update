# -*- coding: utf-8 -*-
"""
test_suite.py - Kiểm thử tự động nạp toàn bộ các Modules của HPCE Engineering Suite.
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

class DummyAppContext:
    def __init__(self):
        self.config = ConfigStore()
    def show_status(self, text):
        print(f"[STATUS]: {text}")
    def log(self, text):
        print(f"[LOG]: {text}")

def run_tests():
    print(">>> [TEST 1]: Khởi tạo ConfigStore...")
    config = ConfigStore()
    config.set("test_key", "test_val")
    assert config.get("test_key") == "test_val"
    print("  -> ConfigStore OK!")

    print("\n>>> [TEST 2]: Khám phá và Nạp tự động các Modules (Dynamic Module Discovery)...")
    modules_dir = os.path.join(BASE_DIR, "modules")
    ctx = DummyAppContext()
    manager = ModuleManager(modules_dir, ctx)
    modules = manager.discover_and_load()

    print(f"  -> Tổng số module nạp được: {len(modules)}")
    for m in modules:
        print(f"     * [{m.order}] {m.icon} {m.title} (ID: {m.module_id}) - {m.description}")

    expected_ids = {"pdf_overlay", "cad_batch_plot", "markup_consolidator", "batch_renamer"}
    loaded_ids = {m.module_id for m in modules}

    assert expected_ids.issubset(loaded_ids), f"Thiếu module! Expected: {expected_ids}, Loaded: {loaded_ids}"
    print("  -> Tất cả 4 Module đã được nạp thành công 100%!")

    print("\n>>> [TEST 3]: Kiểm tra hợp đồng API CAD Batch Plot...")
    import inspect
    from hpce_core.cad import AutoCADBatchPlotter

    # module.py gọi đúng các keyword này; nếu engine đổi chữ ký, test sẽ gãy ngay.
    inspect.signature(AutoCADBatchPlotter.__init__).bind(None, log_callback=print)
    inspect.signature(AutoCADBatchPlotter.process_dwg_file).bind(
        None,
        dwg_path="x",
        temp_dir="y",
        file_index=1,
        pc3_name="p",
        ctb_name="c",
        exclude_keywords=[],
        paper_mode="Auto",
    )
    print("  -> API CAD Batch Plot khớp với module.py!")

    print("\n==========================================")
    print("SUITE ARCHITECTURE VERIFICATION PASSED!")
    print("==========================================")

if __name__ == "__main__":
    run_tests()
