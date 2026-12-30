# -*- coding: utf-8 -*-
"""Hot-Reload launcher for HT.PrecastModel C# Add-in (no Revit restart needed)."""

import os
import clr
import System
from pyrevit import revit, forms

HOT_DIR = os.path.join(os.environ.get("LOCALAPPDATA", ""), "HPCE", "HotReload", "HT.PrecastModel")
LATEST_FILE = os.path.join(HOT_DIR, "latest.txt")


def main():
    if not os.path.isfile(LATEST_FILE):
        forms.alert(
            u"Chưa có bản build C# Hot-Reload tại:\n{}\n\nHãy chạy scripts\\hot_build.ps1 trước.".format(LATEST_FILE),
            title="Precast Model C# (Hot Reload)"
        )
        return

    with open(LATEST_FILE, "r") as f:
        dll_path = f.read().strip()

    if not dll_path or not os.path.isfile(dll_path):
        forms.alert(u"Không tìm thấy file DLL:\n{}".format(dll_path), title="Precast Model C# (Hot Reload)")
        return

    asm = System.Reflection.Assembly.LoadFrom(dll_path)
    cmd_type = asm.GetType("HT.PrecastModel.Commands.PrecastModelCommand")
    if cmd_type is None:
        forms.alert(u"Không tìm thấy PrecastModelCommand trong:\n{}".format(dll_path), title="Precast Model C# (Hot Reload)")
        return

    run_method = cmd_type.GetMethod("RunInteractive")
    hwnd = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle
    run_method.Invoke(None, System.Array[object]([revit.uidoc, hwnd]))


if __name__ == "__main__":
    main()
