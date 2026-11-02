# -*- coding: utf-8 -*-
"""
config_store.py - Quản lý cấu hình bền vững (JSON) cho toàn bộ HPCE Engineering Suite.
"""
import os
import json

class ConfigStore:
    def __init__(self, config_path=None):
        if config_path is None:
            base_dir = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
            config_path = os.path.join(base_dir, "suite_config.json")
        self.config_path = config_path
        self.data = self._load()

    def _default_config(self):
        return {
            "appearance_mode": "System",  # Dark, Light, System
            "color_theme": "blue",
            "last_active_module": "pdf_overlay",
            "module_settings": {}
        }

    def _load(self):
        if os.path.exists(self.config_path):
            try:
                with open(self.config_path, "r", encoding="utf-8") as f:
                    data = json.load(f)
                    defaults = self._default_config()
                    defaults.update(data)
                    return defaults
            except Exception:
                pass
        return self._default_config()

    def save(self):
        try:
            with open(self.config_path, "w", encoding="utf-8") as f:
                json.dump(self.data, f, indent=4, ensure_ascii=False)
        except Exception as e:
            print(f"[ConfigStore] Lỗi lưu cấu hình: {e}")

    def get(self, key, default=None):
        return self.data.get(key, default)

    def set(self, key, value):
        self.data[key] = value
        self.save()

    def get_module_setting(self, module_id, key, default=None):
        mod_dict = self.data.get("module_settings", {}).get(module_id, {})
        return mod_dict.get(key, default)

    def set_module_setting(self, module_id, key, value):
        if "module_settings" not in self.data:
            self.data["module_settings"] = {}
        if module_id not in self.data["module_settings"]:
            self.data["module_settings"][module_id] = {}
        self.data["module_settings"][module_id][key] = value
        self.save()
