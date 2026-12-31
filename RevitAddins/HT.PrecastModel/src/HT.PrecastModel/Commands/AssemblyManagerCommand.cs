using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.AssemblyManager;
using HT.PrecastModel.Revit.AssemblyManager;
using HT.PrecastModel.UI.AssemblyManager;

namespace HT.PrecastModel.Commands
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public sealed class AssemblyManagerCommand : IExternalCommand
    {
        private static AssemblyManagerWindow _activeWindow;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIApplication uiApp = commandData?.Application;
            IntPtr hwnd = uiApp?.MainWindowHandle ?? IntPtr.Zero;

            if (TryDispatchToHotReload(uiApp, hwnd, out Result hotResult))
                return hotResult;

            return RunInteractive(uiApp, hwnd);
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
                Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.AssemblyManagerCommand");
                MethodInfo runMethod = cmdType?.GetMethod("RunInteractive", BindingFlags.Public | BindingFlags.Static);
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

        /// <summary>
        /// Launches AssemblyManagerWindow as a 100% MODELESS floating dashboard powered by ExternalEvent.
        /// If already open, closes the previous instance so fresh data &amp; current Revit selection are loaded.
        /// </summary>
        public static Result RunInteractive(UIApplication uiApp, IntPtr hwnd)
        {
            UIDocument uidoc = uiApp?.ActiveUIDocument;
            if (uidoc?.Document == null)
            {
                TaskDialog.Show("Assembly Manager", "Không có tài liệu Revit nào đang mở.");
                return Result.Cancelled;
            }

            if (_activeWindow != null)
            {
                try { _activeWindow.Close(); }
                catch { }
                _activeWindow = null;
            }

            try
            {
                AssemblyManagerFullSnapshot snapshot = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortAssemblyByName: true);

                if (snapshot.AssemblyRows.Count == 0 &&
                    snapshot.CloudAuditData.SheetRows.Count == 0 &&
                    snapshot.CloudAuditData.CloudRows.Count == 0 &&
                    snapshot.RegisterData.Rows.Count == 0)
                {
                    TaskDialog.Show(
                        "Thông báo",
                        "Không tìm thấy Assembly hay Sheet/Revision Cloud nào trong dự án hiện tại.");
                    return Result.Cancelled;
                }

                var handler = new AssemblyManagerExternalHandler();
                ExternalEvent extEvent = ExternalEvent.Create(handler);

                var win = new AssemblyManagerWindow(snapshot, handler, extEvent);
                if (hwnd != IntPtr.Zero)
                    new WindowInteropHelper(win).Owner = hwnd;

                win.Closed += (_, __) => { _activeWindow = null; };
                _activeWindow = win;
                win.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Assembly Manager — Lỗi khởi chạy", ex.Message);
                return Result.Failed;
            }
        }
    }
}
