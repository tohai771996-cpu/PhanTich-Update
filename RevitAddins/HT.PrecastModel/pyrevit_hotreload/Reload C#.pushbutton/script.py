# -*- coding: utf-8 -*-
"""Rebuild & Hot-Reload HT.PrecastModel C# without closing Revit."""

import os
import time
import System
from System.Diagnostics import Process, ProcessStartInfo
from pyrevit import revit, UI

HOT_DIR = os.path.join(os.environ.get("LOCALAPPDATA", ""), "HPCE", "HotReload", "HT.PrecastModel")
REPO_PATH_FILE = os.path.join(HOT_DIR, "repo_path.txt")
LATEST_FILE = os.path.join(HOT_DIR, "latest.txt")
FALLBACK_REPO = u"d:\\PhânTích& Update\\RevitAddins\\HT.PrecastModel"


def read_utf8(path):
    if not os.path.isfile(path):
        return ""
    return System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8).strip()


def main():
    repo_root = read_utf8(REPO_PATH_FILE) or FALLBACK_REPO
    script_path = os.path.join(repo_root, "scripts", "hot_build.ps1")
    if not os.path.isfile(script_path):
        UI.TaskDialog.Show("Reload C#", u"Không tìm thấy script:\n{}".format(script_path))
        return

    revit_ver = revit.doc.Application.VersionNumber if revit.doc else "2024"
    t0 = time.time()

    psi = ProcessStartInfo()
    psi.FileName = "powershell.exe"
    psi.Arguments = u'-NoProfile -ExecutionPolicy Bypass -File "{}" -Configuration Release -RevitVersion {}'.format(
        script_path, revit_ver
    )
    psi.UseShellExecute = False
    psi.RedirectStandardOutput = True
    psi.RedirectStandardError = True
    psi.CreateNoWindow = True
    psi.StandardOutputEncoding = System.Text.Encoding.UTF8
    psi.StandardErrorEncoding = System.Text.Encoding.UTF8

    proc = Process.Start(psi)
    stdout = proc.StandardOutput.ReadToEnd()
    stderr = proc.StandardError.ReadToEnd()
    proc.WaitForExit(90000)
    elapsed = time.time() - t0

    if proc.ExitCode != 0:
        dlg = UI.TaskDialog("Reload C# - Build Failed")
        dlg.MainInstruction = u"Biên dịch thất bại (exit code {}) sau {:.1f}s.".format(proc.ExitCode, elapsed)
        dlg.MainContent = u"Xem chi tiết lỗi biên dịch ở mục bên dưới."
        dlg.ExpandedContent = (stdout + "\n" + stderr).strip()
        dlg.MainIcon = UI.TaskDialogIcon.TaskDialogIconError
        dlg.Show()
        return

    latest_dll = read_utf8(LATEST_FILE)
    dll_name = os.path.basename(latest_dll) if latest_dll else "(unknown)"

    ok_dlg = UI.TaskDialog(u"Reload C# - Thành công")
    ok_dlg.MainInstruction = u"Đã rebuild & nạp bản C# mới trong {:.1f}s!".format(elapsed)
    ok_dlg.MainContent = u"Assembly: {}\n\nMở Precast Model ngay bây giờ không?".format(dll_name)
    ok_dlg.CommonButtons = UI.TaskDialogCommonButtons.Yes | UI.TaskDialogCommonButtons.No
    ok_dlg.DefaultButton = UI.TaskDialogResult.Yes

    if ok_dlg.Show() == UI.TaskDialogResult.Yes and latest_dll and os.path.isfile(latest_dll):
        asm = System.Reflection.Assembly.LoadFrom(latest_dll)
        cmd_type = asm.GetType("HT.PrecastModel.Commands.PrecastModelCommand")
        if cmd_type is not None:
            run_method = cmd_type.GetMethod("RunInteractive")
            hwnd = Process.GetCurrentProcess().MainWindowHandle
            run_method.Invoke(None, System.Array[object]([revit.uidoc, hwnd]))


if __name__ == "__main__":
    main()
