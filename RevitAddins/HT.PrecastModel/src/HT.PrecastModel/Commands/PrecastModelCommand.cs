using System;
using System.IO;
using System.Reflection;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using HT.PrecastModel.Revit;
using HT.PrecastModel.UI;

namespace HT.PrecastModel.Commands
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public sealed class PrecastModelCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData?.Application?.ActiveUIDocument;
            IntPtr revitHandle = commandData?.Application?.MainWindowHandle ?? IntPtr.Zero;

            // Auto-delegate to newer Hot-Reload DLL if present (so standalone button also hot-reloads!)
            if (TryRunNewerHotReloadDll(uidoc, revitHandle, out Result hotResult))
                return hotResult;

            return RunInteractive(uidoc, revitHandle);
        }

        private static bool TryRunNewerHotReloadDll(UIDocument uidoc, IntPtr revitHandle, out Result result)
        {
            result = Result.Succeeded;
            try
            {
                string currentAsmName = Assembly.GetExecutingAssembly().GetName().Name ?? string.Empty;
                // Avoid recursion if we are already executing inside a Hot-Reload assembly
                if (currentAsmName.Contains(".Hot_"))
                    return false;

                string latestTxt = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "HPCE", "HotReload", "HT.PrecastModel", "latest.txt");
                if (!File.Exists(latestTxt))
                    return false;

                string hotDll = File.ReadAllText(latestTxt).Trim();
                if (string.IsNullOrWhiteSpace(hotDll) || !File.Exists(hotDll))
                    return false;

                string currentLoc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(currentLoc) && File.Exists(currentLoc) &&
                    File.GetLastWriteTimeUtc(hotDll) <= File.GetLastWriteTimeUtc(currentLoc))
                    return false;

                Assembly hotAsm = Assembly.LoadFrom(hotDll);
                Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.PrecastModelCommand");
                MethodInfo runMethod = cmdType?.GetMethod("RunInteractive", BindingFlags.Public | BindingFlags.Static);
                if (runMethod == null)
                    return false;

                object ret = runMethod.Invoke(null, new object[] { uidoc, revitHandle });
                result = ret is Result r ? r : Result.Succeeded;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Direct entry point usable by both IExternalCommand and Hot-Reload launchers.
        /// </summary>
        public static Result RunInteractive(UIDocument uidoc, IntPtr revitHandle)
        {
            if (uidoc?.Document == null)
            {
                TaskDialog.Show("Precast Model", "Vui lòng mở một model Revit trước khi chạy công cụ.");
                return Result.Cancelled;
            }

            Document doc = uidoc.Document;

            // GEMINI.md Lesson #3: while(true) loop around PickObject + ShowDialog for "Apply & Select Next"
            while (true)
            {
                Element targetWall;
                try
                {
                    Reference rWall = uidoc.Selection.PickObject(
                        ObjectType.Element,
                        new WallCurveSelectionFilter(),
                        "Select Wall for Precast Detailing (Press ESC to exit)");
                    targetWall = doc.GetElement(rWall.ElementId);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    TaskDialog.Show("Precast Model", "Không thể chọn tường:\n" + ex.Message);
                    break;
                }

                if (targetWall == null || !(targetWall.Location is LocationCurve))
                {
                    TaskDialog.Show(
                        "Precast Model",
                        "Đối tượng bạn chọn không có đường tim (LocationCurve) — ví dụ Cột hoặc Family dạng điểm.\nVui lòng chọn lại tấm Tường (Wall).");
                    continue;
                }

                Element targetRecess = null;
                try
                {
                    Reference rRecess = uidoc.Selection.PickObject(
                        ObjectType.Element,
                        new AnyElementSelectionFilter(),
                        "Select Recess (Press ESC to skip if no Ferrules)");
                    targetRecess = doc.GetElement(rRecess.ElementId);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    targetRecess = null;
                }
                catch
                {
                    targetRecess = null;
                }

                try
                {
                    var window = new PrecastModelWindow(uidoc, targetWall, targetRecess);
                    if (revitHandle != IntPtr.Zero)
                    {
                        new WindowInteropHelper(window).Owner = revitHandle;
                    }

                    window.ShowDialog();

                    if (!window.ContinueRunning)
                        break;
                }
                catch (Exception ex)
                {
                    TaskDialog.Show("Precast Model — Lỗi giao diện", ex.Message);
                    break;
                }
            }

            return Result.Succeeded;
        }
    }
}
