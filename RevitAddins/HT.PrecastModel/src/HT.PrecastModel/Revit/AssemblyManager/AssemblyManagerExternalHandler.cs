using System;
using Autodesk.Revit.UI;

namespace HT.PrecastModel.Revit.AssemblyManager
{
    /// <summary>
    /// Thread-safe IExternalEventHandler bridge allowing AssemblyManagerWindow to run 100% Modeless
    /// while dispatching Revit API read/write actions cleanly onto Revit's main API thread.
    /// </summary>
    public sealed class AssemblyManagerExternalHandler : IExternalEventHandler
    {
        private readonly object _sync = new object();
        private Action<UIApplication> _pendingAction;
        private string _actionName = "AssemblyManagerAction";

        public void SetAction(Action<UIApplication> action, string name = "AssemblyManagerAction")
        {
            lock (_sync)
            {
                _pendingAction = action;
                _actionName = string.IsNullOrWhiteSpace(name) ? "AssemblyManagerAction" : name;
            }
        }

        public void Execute(UIApplication app)
        {
            Action<UIApplication> actionToRun;
            lock (_sync)
            {
                actionToRun = _pendingAction;
                _pendingAction = null;
            }

            if (actionToRun == null)
                return;

            try
            {
                actionToRun(app);
            }
            catch (Exception ex)
            {
                try
                {
                    TaskDialog.Show("Assembly Manager — Lỗi Revit API", ex.Message);
                }
                catch { }
            }
        }

        public string GetName()
        {
            lock (_sync)
            {
                return _actionName;
            }
        }
    }
}
