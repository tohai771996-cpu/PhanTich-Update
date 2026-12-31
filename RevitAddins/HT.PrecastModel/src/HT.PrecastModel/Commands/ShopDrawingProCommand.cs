using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Revit.ShopDrawing;
using HT.PrecastModel.UI.ShopDrawing;

namespace HT.PrecastModel.Commands
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public sealed class ShopDrawingProCommand : IExternalCommand
    {
        private static ShopDrawingProWindow _activeWindow;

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
                Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.ShopDrawingProCommand");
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
        /// Launches ShopDrawingProWindow as a MODELESS floating window powered by ExternalEvent,
        /// so the user can freely pan, zoom, inspect sheets, and select elements in Revit while the tool stays open.
        /// </summary>
        public static Result RunInteractive(UIApplication uiApp, IntPtr hwnd)
        {
            UIDocument uidoc = uiApp?.ActiveUIDocument;
            if (uidoc?.Document == null)
            {
                TaskDialog.Show("Shop Drawing Pro", "Vui lòng mở một model Revit trước khi chạy công cụ.");
                return Result.Cancelled;
            }

            try
            {
                if (_activeWindow != null && _activeWindow.IsLoaded)
                {
                    if (_activeWindow.WindowState == WindowState.Minimized)
                        _activeWindow.WindowState = WindowState.Normal;
                    _activeWindow.Activate();
                    return Result.Succeeded;
                }
            }
            catch
            {
                _activeWindow = null;
            }

            try
            {
                var handler = new ShopDrawingExternalHandler();
                ExternalEvent extEvent = ExternalEvent.Create(handler);

                var win = new ShopDrawingProWindow(uidoc.Document, uidoc, handler, extEvent);
                if (hwnd != IntPtr.Zero)
                    new WindowInteropHelper(win).Owner = hwnd;

                win.Closed += (_, __) => { _activeWindow = null; };
                _activeWindow = win;
                win.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Shop Drawing Pro — Lỗi khởi chạy", ex.Message);
                return Result.Failed;
            }
        }
    }
}
