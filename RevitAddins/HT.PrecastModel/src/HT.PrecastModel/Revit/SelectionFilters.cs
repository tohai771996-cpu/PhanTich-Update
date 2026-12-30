using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace HT.PrecastModel.Revit
{
    public sealed class WallCurveSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem)
        {
            if (elem == null)
                return false;
            try
            {
                return elem.Location is LocationCurve;
            }
            catch
            {
                return false;
            }
        }

        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    public sealed class AnyElementSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem != null;

        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
