using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.CopyComponents;
using HT.PrecastModel.Revit.CopyComponents;
using HT.PrecastModel.UI.CopyComponents;

namespace HT.PrecastModel.Commands
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public sealed class CopyAssemblyComponentsCommand : IExternalCommand
    {
        private static CopyAssemblyComponentsWindow _activeWindow;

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
                Type cmdType = hotAsm.GetType("HT.PrecastModel.Commands.CopyAssemblyComponentsCommand");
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
        /// Launches CopyAssemblyComponentsWindow as a Modeless floating dashboard powered by ExternalEvent.
        /// </summary>
        public static Result RunInteractive(UIApplication uiApp, IntPtr hwnd)
        {
            UIDocument uidoc = uiApp?.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null)
            {
                TaskDialog.Show("HPCE - Copy Assembly & Wall Components", "Vui lòng mở một file Revit trước khi chạy công cụ.");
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
                List<HostCandidateItem> allItems = CopyComponentsFrameService.CollectAllHostCandidates(doc, includeStandaloneWalls: true);

                long initialSrcId = -1;
                try
                {
                    ICollection<ElementId> selIds = uidoc.Selection?.GetElementIds();
                    if (selIds != null)
                    {
                        foreach (ElementId sid in selIds)
                        {
                            Element el = doc.GetElement(sid);
                            long? aid = CopyComponentsFrameService.ResolvePickedToItemId(doc, el);
                            if (aid.HasValue)
                            {
                                if (!allItems.Any(i => i.ItemId == aid.Value))
                                {
                                    HostCandidateItem extra = CopyComponentsFrameService.CreateCandidateFromElement(doc, doc.GetElement(new ElementId(aid.Value)));
                                    if (extra != null) allItems.Add(extra);
                                }
                                initialSrcId = aid.Value;
                                break;
                            }
                        }
                    }
                }
                catch { }

                if (allItems.Count == 0)
                {
                    TaskDialog.Show(
                        "HPCE - Copy Assembly & Wall Components",
                        "Không tìm thấy Precast Assembly hoặc Tường nào hợp lệ trong mô hình hiện tại.");
                    return Result.Cancelled;
                }

                if (initialSrcId <= 0)
                {
                    CopyComponentsUserPrefs prefs = CopyComponentsConfigStorage.Load();
                    string savedSrcName = prefs.GetPreferredSourceName(doc.Title);
                    HostCandidateItem savedMatch = !string.IsNullOrWhiteSpace(savedSrcName)
                        ? allItems.FirstOrDefault(i => string.Equals(i.Name, savedSrcName, StringComparison.OrdinalIgnoreCase))
                        : null;

                    HostCandidateItem firstWithComps = savedMatch
                        ?? allItems.FirstOrDefault(i => i.IsAssembly && i.HasComponents)
                        ?? allItems.FirstOrDefault(i => i.HasComponents)
                        ?? allItems.FirstOrDefault();
                    initialSrcId = firstWithComps?.ItemId ?? -1;
                }

                SourceInspectionPayload initialPayload = initialSrcId > 0
                    ? CopyComponentsFrameService.InspectSourceElement(doc, initialSrcId)
                    : null;

                var handler = new CopyComponentsExternalHandler();
                ExternalEvent extEvent = ExternalEvent.Create(handler);

                var win = new CopyAssemblyComponentsWindow(allItems, initialSrcId, initialPayload, handler, extEvent, doc.Title);
                if (hwnd != IntPtr.Zero)
                    new WindowInteropHelper(win).Owner = hwnd;

                win.Closed += (_, __) => { _activeWindow = null; };
                _activeWindow = win;
                win.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Copy Assembly Components — Lỗi khởi chạy", ex.Message);
                return Result.Failed;
            }
        }
    }
}
