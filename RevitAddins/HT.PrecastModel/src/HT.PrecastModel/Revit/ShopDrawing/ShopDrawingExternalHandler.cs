using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using HT.PrecastModel.Core.ShopDrawing;
using HT.PrecastModel.Revit.AutoDim;

namespace HT.PrecastModel.Revit.ShopDrawing
{
    public enum ShopDrawingActionKind
    {
        None,
        ExecuteRun,
        PickAssemblies,
        OpenSheet,
        RefreshData,
        AnalyzeTemplate,
        UseActiveSheet,
        PreviewAssembly
    }

    public sealed class ShopDrawingRefreshPayload
    {
        public List<SheetPickItem> TemplateSheets { get; set; }
        public List<AssemblyTargetItem> Assemblies { get; set; }
        public AutoDimCatalogSnapshot DimCatalog { get; set; }
        public long ActiveSheetId { get; set; } = -1;
        public HashSet<long> CurrentlySelectedAssemblyIds { get; } = new HashSet<long>();
    }

    /// <summary>
    /// Thread-safe Revit IExternalEventHandler allowing ShopDrawingProWindow to run 100% MODELESS
    /// so the user can freely orbit, pan, inspect sheets, and select elements in Revit while the tool stays open.
    /// </summary>
    public sealed class ShopDrawingExternalHandler : IExternalEventHandler
    {
        public ShopDrawingActionKind PendingAction { get; set; } = ShopDrawingActionKind.None;
        public ShopDrawingRunOptions PendingRunOptions { get; set; }
        public long PendingSheetId { get; set; } = -1;
        public long PendingPreviewAssemblyId { get; set; } = -1;

        public event Action<ShopDrawingRunReport> RunCompleted;
        public event Action<List<long>> AssembliesPicked;
        public event Action<ShopDrawingRefreshPayload> DataRefreshed;
        public event Action<SheetTemplateSnapshot> TemplateAnalyzed;
        public event Action<long, string> ActiveSheetResolved;
        public event Action<AssemblyElevationPreviewData> AssemblyPreviewLoaded;
        public event Action<string, bool> StatusReported;

        public void Execute(UIApplication app)
        {
            ShopDrawingActionKind action = PendingAction;
            PendingAction = ShopDrawingActionKind.None;

            UIDocument uidoc = app?.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null)
            {
                StatusReported?.Invoke("Vui lòng mở một file Revit trước.", true);
                return;
            }

            try
            {
                switch (action)
                {
                    case ShopDrawingActionKind.ExecuteRun:
                    {
                        if (PendingRunOptions == null) return;
                        ShopDrawingRunReport rep = ShopDrawingExecutionOrchestrator.Execute(uidoc, PendingRunOptions);
                        RunCompleted?.Invoke(rep);
                        break;
                    }

                    case ShopDrawingActionKind.PickAssemblies:
                    {
                        var pickedIds = new List<long>();
                        try
                        {
                            IList<Reference> picked = uidoc.Selection.PickObjects(
                                ObjectType.Element,
                                "Chọn 1 hoặc nhiều Assembly / Tấm tường Precast (bấm Finish khi xong, ESC để hủy)");
                            foreach (Reference r in picked)
                            {
                                Element el = doc.GetElement(r.ElementId);
                                if (el is AssemblyInstance a) pickedIds.Add(a.Id.Value);
                                else if (el != null && el.AssemblyInstanceId != ElementId.InvalidElementId)
                                    pickedIds.Add(el.AssemblyInstanceId.Value);
                            }
                        }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                        {
                            StatusReported?.Invoke("Đã hủy chọn trên Model.", false);
                        }
                        AssembliesPicked?.Invoke(pickedIds);
                        break;
                    }

                    case ShopDrawingActionKind.OpenSheet:
                    {
                        if (PendingSheetId > 0 && doc.GetElement(new ElementId(PendingSheetId)) is ViewSheet sh)
                        {
                            uidoc.ActiveView = sh;
                            StatusReported?.Invoke($"Đã mở Sheet {sh.SheetNumber} — {sh.Name}.", false);
                        }
                        break;
                    }

                    case ShopDrawingActionKind.RefreshData:
                    {
                        var payload = new ShopDrawingRefreshPayload
                        {
                            TemplateSheets = SheetTemplateAnalyzer.GetAvailableTemplateSheets(doc),
                            Assemblies = SheetTemplateAnalyzer.GetTargetAssemblies(doc),
                            DimCatalog = AutoDimScannerService.CollectCatalog(doc),
                            ActiveSheetId = (doc.ActiveView is ViewSheet actSh) ? actSh.Id.Value : -1
                        };
                        try
                        {
                            foreach (ElementId id in uidoc.Selection.GetElementIds())
                            {
                                Element el = doc.GetElement(id);
                                if (el is AssemblyInstance a) payload.CurrentlySelectedAssemblyIds.Add(a.Id.Value);
                                else if (el != null && el.AssemblyInstanceId != ElementId.InvalidElementId)
                                    payload.CurrentlySelectedAssemblyIds.Add(el.AssemblyInstanceId.Value);
                            }
                        }
                        catch { }
                        DataRefreshed?.Invoke(payload);
                        break;
                    }

                    case ShopDrawingActionKind.AnalyzeTemplate:
                    {
                        ViewSheet sh = PendingSheetId > 0 ? doc.GetElement(new ElementId(PendingSheetId)) as ViewSheet : null;
                        SheetTemplateSnapshot snap = sh != null ? SheetTemplateAnalyzer.AnalyzeTemplateSheet(doc, sh) : null;
                        TemplateAnalyzed?.Invoke(snap);
                        break;
                    }

                    case ShopDrawingActionKind.UseActiveSheet:
                    {
                        if (doc.ActiveView is ViewSheet activeSh && !activeSh.IsPlaceholder)
                        {
                            ActiveSheetResolved?.Invoke(activeSh.Id.Value, activeSh.SheetNumber ?? string.Empty);
                        }
                        else
                        {
                            StatusReported?.Invoke("View đang mở không phải là Sheet — hãy mở một Sheet mẫu trước.", true);
                        }
                        break;
                    }

                    case ShopDrawingActionKind.PreviewAssembly:
                    {
                        if (PendingPreviewAssemblyId > 0 &&
                            doc.GetElement(new ElementId(PendingPreviewAssemblyId)) is AssemblyInstance prevAsm)
                        {
                            AssemblyElevationPreviewData prevData = SheetTemplateAnalyzer.ExtractAssemblyPreviewData(doc, prevAsm);
                            AssemblyPreviewLoaded?.Invoke(prevData);
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                StatusReported?.Invoke("Lỗi Revit API: " + ex.Message, true);
            }
        }

        public string GetName() => "HT Shop Drawing Pro External Event";
    }
}
