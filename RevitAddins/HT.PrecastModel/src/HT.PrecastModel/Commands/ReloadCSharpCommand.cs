using System;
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

            string revitVer = commandData?.Application?.Application?.VersionNumber ?? "2024";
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
                    MainInstruction = $"Biên dịch thất bại (exit code {exitCode}) sau {sw.Elapsed.TotalSeconds:0.1}s.",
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

            var okDlg = new TaskDialog("Reload C# — Thành công")
            {
                MainInstruction = $"Đã nạp bản build C# mới trong {sw.Elapsed.TotalSeconds:0.1}s!",
                MainContent = $"Assembly: {dllName}\n\nBạn có muốn mở Precast Model ngay bây giờ không?",
                CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                DefaultButton = TaskDialogResult.Yes
            };

            if (okDlg.Show() == TaskDialogResult.Yes && !string.IsNullOrEmpty(latestDll) && File.Exists(latestDll))
            {
                try
                {
                    Assembly hotAsm = Assembly.LoadFrom(latestDll);
                    Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.PrecastModelCommand");
                    MethodInfo runMethod = cmdType?.GetMethod("RunInteractive", BindingFlags.Public | BindingFlags.Static);
                    if (runMethod != null)
                    {
                        UIDocument uidoc = commandData?.Application?.ActiveUIDocument;
                        IntPtr hwnd = commandData?.Application?.MainWindowHandle ?? IntPtr.Zero;
                        runMethod.Invoke(null, new object[] { uidoc, hwnd });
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
