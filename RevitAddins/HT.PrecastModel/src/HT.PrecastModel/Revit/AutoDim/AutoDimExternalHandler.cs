using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace HT.PrecastModel.Revit.AutoDim
{
    public enum AutoDimActionKind
    {
        None,
        Scan,
        Run,
        UndoLastRun,
        SelectElements
    }

    /// <summary>
    /// Thread-safe Modeless ExternalEventHandler bridging WPF AutoDimProWindow and Revit API.
    /// </summary>
    public sealed class AutoDimExternalHandler : IExternalEventHandler
    {
        public AutoDimActionKind PendingAction { get; set; }
        public Dictionary<string, bool> SavedFamilyChecked { get; set; }
        public AutoDimRunRequest PendingRunRequest { get; set; }
        public List<long> PendingElementIds { get; set; }

        public event Action<AutoDimScanResult> ScanCompleted;
        public event Action<AutoDimRunResult> RunCompleted;
        public event Action<int> UndoCompleted;
        public event Action<string, bool> StatusReported;

        public void Execute(UIApplication app)
        {
            AutoDimActionKind act = PendingAction;
            PendingAction = AutoDimActionKind.None;

            UIDocument uidoc = app?.ActiveUIDocument;
            if (uidoc?.Document == null)
            {
                StatusReported?.Invoke("No active Revit document.", true);
                return;
            }

            try
            {
                switch (act)
                {
                    case AutoDimActionKind.Scan:
                    {
                        AutoDimScanResult scan = AutoDimScannerService.ScanActiveView(uidoc.Document, SavedFamilyChecked);
                        ScanCompleted?.Invoke(scan);
                        break;
                    }
                    case AutoDimActionKind.Run:
                    {
                        AutoDimRunResult run = AutoDimExecutionService.Execute(uidoc, PendingRunRequest);
                        RunCompleted?.Invoke(run);
                        break;
                    }
                    case AutoDimActionKind.UndoLastRun:
                    {
                        int deleted = AutoDimExecutionService.DeleteElements(uidoc, PendingElementIds);
                        UndoCompleted?.Invoke(deleted);
                        break;
                    }
                    case AutoDimActionKind.SelectElements:
                    {
                        if (PendingElementIds != null && PendingElementIds.Count > 0)
                        {
                            var valid = PendingElementIds
                                .Select(v => new ElementId(v))
                                .Where(id => uidoc.Document.GetElement(id) != null)
                                .ToList();
                            if (valid.Count > 0)
                                uidoc.Selection.SetElementIds(valid);
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                StatusReported?.Invoke("Revit API Error: " + ex.Message, true);
            }
        }

        public string GetName() => "HT.PrecastModel.AutoDimExternalHandler";
    }
}
