using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace HT.PrecastModel.Commands
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public sealed class ReloadCSharpCommand : IExternalCommand
    {
        private const string FallbackRepoPath = @"d:\PhânTích& Update\RevitAddins\HT.PrecastModel";

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIApplication uiApp = commandData?.Application;
            IntPtr hwnd = uiApp?.MainWindowHandle ?? IntPtr.Zero;

            if (TryDispatchToHotReload(uiApp, hwnd, out Result hotResult))
                return hotResult;

            return RunReload(uiApp, hwnd);
        }

        private static bool TryDispatchToHotReload(UIApplication uiApp, IntPtr hwnd, out Result result)
        {
            result = Result.Failed;
            try
            {
                string latestTxt = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "HPCE", "HotReload", "HT.PrecastModel", "latest.txt");

                if (!File.Exists(latestTxt))
                    return false;

                string dllPath = File.ReadAllText(latestTxt, Encoding.UTF8).Trim();
                if (string.IsNullOrEmpty(dllPath) || !File.Exists(dllPath))
                    return false;

                string curPath = Assembly.GetExecutingAssembly().Location ?? string.Empty;
                if (!string.IsNullOrEmpty(curPath))
                {
                    if (string.Equals(Path.GetFullPath(curPath), Path.GetFullPath(dllPath), StringComparison.OrdinalIgnoreCase))
                        return false;
                    if (File.Exists(curPath) && File.GetLastWriteTimeUtc(dllPath) <= File.GetLastWriteTimeUtc(curPath))
                        return false;
                }

                Assembly hotAsm = Assembly.LoadFrom(dllPath);
                Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.ReloadCSharpCommand");
                MethodInfo runMethod = cmdType?.GetMethod("RunReload", BindingFlags.Public | BindingFlags.Static);
                if (runMethod == null)
                    return false;

                object ret = runMethod.Invoke(null, new object[] { uiApp, hwnd });
                result = ret is Result r ? r : Result.Succeeded;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static Result RunReload(UIApplication uiApp, IntPtr hwnd)
        {
            string hotDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HPCE", "HotReload", "HT.PrecastModel");
            string repoPathFile = Path.Combine(hotDir, "repo_path.txt");
            string repoRoot = File.Exists(repoPathFile)
                ? File.ReadAllText(repoPathFile, Encoding.UTF8).Trim()
                : FallbackRepoPath;

            string scriptPath = Path.Combine(repoRoot, "scripts", "hot_build.ps1");
            if (!File.Exists(scriptPath))
            {
                TaskDialog.Show(
                    "Reload C# — Không tìm thấy script",
                    $"Không tìm thấy file:\n{scriptPath}\n\nHãy chạy hot_build.ps1 một lần để đăng ký đường dẫn repo.");
                return Result.Failed;
            }

            string revitVer = uiApp?.Application?.VersionNumber ?? "2024";
            var sw = Stopwatch.StartNew();

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -Configuration Release -RevitVersion {revitVer}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            string stdout;
            string stderr;
            int exitCode;
            try
            {
                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        TaskDialog.Show("Reload C#", "Không thể khởi chạy powershell.exe.");
                        return Result.Failed;
                    }

                    stdout = proc.StandardOutput.ReadToEnd();
                    stderr = proc.StandardError.ReadToEnd();
                    if (!proc.WaitForExit(90000))
                    {
                        try { proc.Kill(); } catch { }
                        TaskDialog.Show("Reload C#", "Quá thời gian biên dịch (90s).");
                        return Result.Failed;
                    }
                    exitCode = proc.ExitCode;
                }
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Reload C# — Lỗi thực thi", ex.Message);
                return Result.Failed;
            }

            sw.Stop();

            if (exitCode != 0)
            {
                var errDlg = new TaskDialog("Reload C# — Build Failed")
                {
                    MainInstruction = $"Biên dịch thất bại (exit code {exitCode}) sau {sw.Elapsed.TotalSeconds:0.0}s.",
                    MainContent = "Xem chi tiết lỗi biên dịch ở mục bên dưới.",
                    ExpandedContent = (stdout + "\n" + stderr).Trim(),
                    MainIcon = TaskDialogIcon.TaskDialogIconError
                };
                errDlg.Show();
                return Result.Failed;
            }

            string latestTxt = Path.Combine(hotDir, "latest.txt");
            string latestDll = File.Exists(latestTxt) ? File.ReadAllText(latestTxt, Encoding.UTF8).Trim() : string.Empty;
            string dllName = !string.IsNullOrEmpty(latestDll) ? Path.GetFileName(latestDll) : "(unknown)";

            // Load newly built assembly AND dynamically sync any new Ribbon panels/buttons LIVE!
            Assembly hotAsm = null;
            var addedButtons = new List<string>();
            if (!string.IsNullOrEmpty(latestDll) && File.Exists(latestDll))
            {
                try
                {
                    hotAsm = Assembly.LoadFrom(latestDll);
                    Type appType = hotAsm.GetType("HT.PrecastModel.App");
                    MethodInfo syncMethod = appType?.GetMethod(
                        "EnsureAllRibbonButtons",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(UIApplication), typeof(string) },
                        null);
                    if (syncMethod != null && uiApp != null)
                    {
                        if (syncMethod.Invoke(null, new object[] { uiApp, latestDll }) is List<string> newlyAdded)
                            addedButtons.AddRange(newlyAdded);
                    }
                }
                catch { }
            }

            string ribbonNote = addedButtons.Count > 0
                ? $"Đã thêm mới lên Ribbon HT Tool C#: {string.Join(", ", addedButtons)}!"
                : "Tất cả nút trên Ribbon HT Tool C# đã đồng bộ sang bản mới nhất.";

            var okDlg = new TaskDialog("Reload C# — Thành công")
            {
                MainInstruction = $"Đã nạp bản build C# mới trong {sw.Elapsed.TotalSeconds:0.0}s!",
                MainContent = $"Assembly: {dllName}\n{ribbonNote}\n\nChọn công cụ muốn mở ngay (hoặc đóng để bấm trên Ribbon):",
                CommonButtons = TaskDialogCommonButtons.Close
            };
            okDlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Mở Precast Model (C# mới nhất)");
            okDlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Mở Auto Dim Pro (Interactive 2D CAD Live View)");
            okDlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Mở Shop Drawing Pro (3-Tab: Sheet / Auto Dim / Clone 3.0)");
            okDlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "Mở Assembly Manager (3-Tab: Assemblies / Revision Clouds / Drawing Register)");

            TaskDialogResult dlgRes = okDlg.Show();
            if (hotAsm != null && uiApp != null)
            {
                try
                {
                    if (dlgRes == TaskDialogResult.CommandLink1)
                    {
                        Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.PrecastModelCommand");
                        MethodInfo runMethod = cmdType?.GetMethod("RunInteractive", BindingFlags.Public | BindingFlags.Static);
                        runMethod?.Invoke(null, new object[] { uiApp.ActiveUIDocument, hwnd });
                    }
                    else if (dlgRes == TaskDialogResult.CommandLink2)
                    {
                        Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.AutoDimProCommand");
                        MethodInfo runMethod = cmdType?.GetMethod("RunInteractive", BindingFlags.Public | BindingFlags.Static);
                        runMethod?.Invoke(null, new object[] { uiApp, hwnd });
                    }
                    else if (dlgRes == TaskDialogResult.CommandLink3)
                    {
                        Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.ShopDrawingProCommand");
                        MethodInfo runMethod = cmdType?.GetMethod("RunInteractive", BindingFlags.Public | BindingFlags.Static);
                        runMethod?.Invoke(null, new object[] { uiApp, hwnd });
                    }
                    else if (dlgRes == TaskDialogResult.CommandLink4)
                    {
                        Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.AssemblyManagerCommand");
                        MethodInfo runMethod = cmdType?.GetMethod("RunInteractive", BindingFlags.Public | BindingFlags.Static);
                        runMethod?.Invoke(null, new object[] { uiApp, hwnd });
                    }
                }
                catch (Exception ex)
                {
                    TaskDialog.Show("Reload C# — Lỗi chạy bản mới", ex.InnerException?.Message ?? ex.Message);
                }
            }

            return Result.Succeeded;
        }
    }
}
