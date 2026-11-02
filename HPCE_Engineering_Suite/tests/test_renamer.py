# -*- coding: utf-8 -*-
"""
test_renamer.py - Kiểm thử chức năng Đổi tên bản vẽ (Batch Renamer)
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

from modules.mod_batch_renamer.module import BatchRenamerModule

class DummyContext:
    def show_status(self, t): pass
    def log(self, t): pass

def run_tests():
    mod = BatchRenamerModule(DummyContext())
    item = {
        "orig_name": "HP_CP101_RevA.pdf",
        "base_name": "HP_CP101_RevA",
        "ext": ".pdf",
        "tb_no": "",
        "tb_title": ""
    }

    # Test 1: Prefix & Suffix
    class MockEntry:
        def __init__(self, val): self.val = val
        def get(self): return self.val
    class MockSwitch:
        def __init__(self, val): self.val = val
        def get(self): return self.val

    mod.entry_prefix = MockEntry("PROJECT1_")
    mod.entry_suffix = MockEntry("_APPROVED")
    mod.entry_find = MockEntry("_RevA")
    mod.entry_replace = MockEntry("_RevB")
    mod.sw_tb = MockSwitch(0)
    mod.seg_case = MockEntry("Giữ nguyên")

    new_name = mod._compute_new_name(item)
    print(f"Original: {item['orig_name']} -> New: {new_name}")
    assert new_name == "PROJECT1_HP_CP101_RevB_APPROVED.pdf", f"Unexpected: {new_name}"

    # Test 2: Case uppercase
    mod.seg_case = MockEntry("IN HOA")
    new_name_upper = mod._compute_new_name(item)
    assert new_name_upper == "PROJECT1_HP_CP101_REVB_APPROVED.pdf"

    print("  -> Batch Renamer Logic Test PASSED 100%!")

if __name__ == "__main__":
    run_tests()
