# -*- coding: utf-8 -*-
"""
module_manager.py - Bộ nạp Module tự động (Dynamic Plugin / Module Auto-Discovery).
Tự động quét thư mục modules/ và nạp toàn bộ các tính năng con kế thừa BaseModule.
"""
import os
import sys
import importlib
import inspect
from .base_module import BaseModule

class ModuleManager:
    def __init__(self, modules_dir, app_context):
        self.modules_dir = modules_dir
        self.app_context = app_context
        self.modules = []  # List of instantiated BaseModule objects
        self.modules_by_id = {}

    def discover_and_load(self):
        """
        Quét thư mục modules/, tìm các thư mục con có chứa module.py
        và khởi tạo instance của các lớp kế thừa BaseModule.
        """
        self.modules = []
        self.modules_by_id = {}

        if not os.path.exists(self.modules_dir):
            os.makedirs(self.modules_dir, exist_ok=True)
            return self.modules

        # Đảm bảo thư mục cha chứa modules/ nằm trong sys.path
        suite_root = os.path.dirname(self.modules_dir)
        if suite_root not in sys.path:
            sys.path.insert(0, suite_root)

        # Duyệt qua các thư mục con trong modules/
        for item in sorted(os.listdir(self.modules_dir)):
            item_path = os.path.join(self.modules_dir, item)
            if not os.path.isdir(item_path) or item.startswith((".", "_")):
                continue

            # Kiểm tra xem có module.py không
            module_file = os.path.join(item_path, "module.py")
            if not os.path.isfile(module_file):
                continue

            # Nạp package chuẩn modules.<folder>.module
            try:
                mod_pkg_name = f"modules.{item}.module"
                if mod_pkg_name in sys.modules:
                    loaded_mod = importlib.reload(sys.modules[mod_pkg_name])
                else:
                    loaded_mod = importlib.import_module(mod_pkg_name)

                # Tìm các class kế thừa BaseModule
                for attr_name in dir(loaded_mod):
                    cls = getattr(loaded_mod, attr_name)
                    if (inspect.isclass(cls) and 
                        issubclass(cls, BaseModule) and 
                        cls is not BaseModule):
                        
                        # Khởi tạo instance
                        instance = cls(self.app_context)
                        self.modules.append(instance)
                        self.modules_by_id[instance.module_id] = instance
                        print(f"[ModuleManager] Đã nạp thành công module: {instance.title} ({instance.module_id})")

            except Exception as e:
                print(f"[ModuleManager] LỖI khi nạp module từ {item}: {e}")

        # Sắp xếp các module theo thứ tự 'order'
        self.modules.sort(key=lambda m: getattr(m, "order", 100))
        return self.modules

    def get_module(self, module_id):
        return self.modules_by_id.get(module_id)

    def get_all_modules(self):
        return self.modules
