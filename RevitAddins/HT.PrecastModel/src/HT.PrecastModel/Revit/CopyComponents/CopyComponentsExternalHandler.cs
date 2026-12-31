using System;
using Autodesk.Revit.UI;

namespace HT.PrecastModel.Revit.CopyComponents
{
    /// <summary>
    /// Thread-safe IExternalEventHandler allowing CopyAssemblyComponentsWindow to run 100% Modeless
    /// so the user can freely orbit/zoom 3D Revit before picking or executing component copying.
    /// </summary>
    public sealed class CopyComponentsExternalHandler : IExternalEventHandler
    {
        private readonly object _sync = new object();
        private Action<UIApplication> _pendingAction;
        private string _actionName = "CopyAssemblyComponentsAction";

        public void SetAction(Action<UIApplication> action, string name = "CopyAssemblyComponentsAction")
        {
            lock (_sync)
            {
                _pendingAction = action;
                _actionName = string.IsNullOrWhiteSpace(name) ? "CopyAssemblyComponentsAction" : name;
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

            if (actionToRun == null) return;

            try
            {
                actionToRun(app);
            }
            catch (Exception ex)
            {
                try
                {
                    TaskDialog.Show("Copy Assembly Components — Lỗi Revit API", ex.Message);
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
