using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.AutoDim;

namespace HT.PrecastModel.Revit.AutoDim
{
    public sealed class NamedTypeId
    {
        public string Name { get; set; } = string.Empty;
        public long ElementIdValue { get; set; }
        public override string ToString() => Name;
    }

    public sealed class AutoDimCatalogSnapshot
    {
        public List<NamedTypeId> LinearDimTypes { get; } = new List<NamedTypeId>();
        public long? OverallDimTypeId { get; set; }
        public long? RedDimTypeId { get; set; }
        public List<NamedTypeId> SpotElevTypes { get; } = new List<NamedTypeId>();
    }

    public sealed class AutoDimScanResult
    {
        public bool Success { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
        public ScannedWallModel Model { get; set; }
        public AutoDimCatalogSnapshot Catalog { get; set; }
    }

    public static class AutoDimScannerService
    {
        public static AutoDimCatalogSnapshot CollectCatalog(Document doc)
        {
            var snap = new AutoDimCatalogSnapshot();
            if (doc == null) return snap;

            var dimTypes = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().ToList();
            foreach (DimensionType dt in dimTypes)
            {
                if (dt.StyleType == DimensionStyleType.Linear)
                {
                    string name = AutoDimReferenceResolver.GetSymbolName(dt);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    snap.LinearDimTypes.Add(new NamedTypeId { Name = name, ElementIdValue = dt.Id.Value });
                    if (name.IndexOf("4.0 ARIAL NARROW", StringComparison.OrdinalIgnoreCase) >= 0)
                        snap.OverallDimTypeId = dt.Id.Value;
                    if (string.Equals(name, "2.5 MS ARIAL NARROW RED", StringComparison.OrdinalIgnoreCase))
                        snap.RedDimTypeId = dt.Id.Value;
                    else if (!snap.RedDimTypeId.HasValue &&
                             name.IndexOf("ARIAL NARROW", StringComparison.OrdinalIgnoreCase) >= 0 &&
                             name.IndexOf("RED", StringComparison.OrdinalIgnoreCase) >= 0)
                        snap.RedDimTypeId = dt.Id.Value;
                    else if (!snap.RedDimTypeId.HasValue &&
                             name.IndexOf("2.5", StringComparison.OrdinalIgnoreCase) >= 0 &&
                             name.IndexOf("RED", StringComparison.OrdinalIgnoreCase) >= 0)
                        snap.RedDimTypeId = dt.Id.Value;
                }
            }
            snap.LinearDimTypes.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

            var seenSpots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SpotDimensionType st in new FilteredElementCollector(doc).OfClass(typeof(SpotDimensionType)).Cast<SpotDimensionType>())
            {
                string name = AutoDimReferenceResolver.GetSymbolName(st);
                if (!string.IsNullOrWhiteSpace(name) && seenSpots.Add(name))
                    snap.SpotElevTypes.Add(new NamedTypeId { Name = name, ElementIdValue = st.Id.Value });
            }
            foreach (DimensionType dt in dimTypes)
            {
                if (dt.StyleType == DimensionStyleType.SpotElevation)
                {
                    string name = AutoDimReferenceResolver.GetSymbolName(dt);
                    if (!string.IsNullOrWhiteSpace(name) && seenSpots.Add(name))
                        snap.SpotElevTypes.Add(new NamedTypeId { Name = name, ElementIdValue = dt.Id.Value });
                }
            }
            snap.SpotElevTypes.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return snap;
        }

        public static AutoDimScanResult ScanActiveView(Document doc, Dictionary<string, bool> savedChecked = null)
        {
            if (doc == null)
                return new AutoDimScanResult { StatusMessage = "No active Revit document." };
            View targetView = AutoDimReferenceResolver.ResolveTargetModelView(doc, doc.ActiveView);
            return ScanView(doc, targetView, savedChecked);
        }

        public static AutoDimScanResult ScanView(Document doc, View targetView, Dictionary<string, bool> savedChecked = null)
        {
            var res = new AutoDimScanResult { Catalog = CollectCatalog(doc) };
            if (doc == null)
            {
                res.StatusMessage = "No active Revit document.";
                return res;
            }

            if (targetView == null || targetView.IsTemplate)
            {
                res.StatusMessage = "Please activate a valid Assembly/Elevation View or Sheet.";
                return res;
            }

            string assemblyName = "None";
            AssemblyInstance assemblyInst = null;
            Parameter pAsm = targetView.get_Parameter(BuiltInParameter.VIEW_ASSOCIATED_ASSEMBLY_INSTANCE_ID);
            if (pAsm != null && pAsm.AsElementId() != ElementId.InvalidElementId)
            {
                assemblyInst = doc.GetElement(pAsm.AsElementId()) as AssemblyInstance;
                if (assemblyInst != null)
                    assemblyName = assemblyInst.AssemblyTypeName ?? "Assembly";
            }

            var allElements = new List<Element>();
            if (assemblyInst != null)
            {
                foreach (ElementId mid in assemblyInst.GetMemberIds())
                {
                    Element el = doc.GetElement(mid);
                    if (el != null && el.IsValidObject) allElements.Add(el);
                }
            }
            else
            {
                var wallsCol = new FilteredElementCollector(doc, targetView.Id)
                    .OfCategory(BuiltInCategory.OST_Walls)
                    .WhereElementIsNotElementType()
                    .ToElements();
                var famsCol = new FilteredElementCollector(doc, targetView.Id)
                    .OfClass(typeof(FamilyInstance))
                    .ToElements();
                foreach (Element el in wallsCol.Concat(famsCol))
                    if (el != null && el.IsValidObject) allElements.Add(el);
            }

            Wall wall = allElements.OfType<Wall>().FirstOrDefault();
            if (wall == null)
            {
                res.StatusMessage = $"No Wall found in '{targetView.Name}'.";
                return res;
            }

            var model = new ScannedWallModel
            {
                ViewIdValue = targetView.Id.Value,
                ViewName = targetView.Name ?? string.Empty,
                AssemblyName = assemblyName,
                WallIdValue = wall.Id.Value,
                ViewScale = Math.Max(1, targetView.Scale)
            };
            foreach (Element el in allElements)
                model.AllScannedElementIds.Add(el.Id.Value);

            var (outer, openings) = AutoDimReferenceResolver.ExtractWall2DLoops(wall, targetView);
            if (outer.Count < 3)
            {
                BoundingBoxXYZ bb = wall.get_BoundingBox(targetView);
                if (bb != null)
                {
                    double minU = bb.Min.DotProduct(targetView.RightDirection);
                    double maxU = bb.Max.DotProduct(targetView.RightDirection);
                    double minV = bb.Min.DotProduct(targetView.UpDirection);
                    double maxV = bb.Max.DotProduct(targetView.UpDirection);
                    outer = new List<Point2DFt>
                    {
                        new Point2DFt(minU, minV), new Point2DFt(maxU, minV),
                        new Point2DFt(maxU, maxV), new Point2DFt(minU, maxV)
                    };
                }
            }

            model.WallOuterLoop.AddRange(outer);
            model.Openings.AddRange(openings);
            foreach (WallDummyJointRefs dj in AutoDimReferenceResolver.GetWallDummyJoints(wall, targetView))
            {
                model.DummyJoints.Add(new ScannedDummyJoint2D
                {
                    MinU = dj.MinU,
                    MaxU = dj.MaxU,
                    MinV = dj.MinV,
                    MaxV = dj.MaxV,
                    IsVertical = dj.IsVertical,
                    FaceSide = dj.FaceSide
                });
            }
            foreach (WallRecessRefs rec in AutoDimReferenceResolver.GetWallHorizontalRecesses(wall, targetView))
            {
                model.Recesses.Add(new ScannedWallRecess2D
                {
                    MinU = rec.MinU,
                    MaxU = rec.MaxU,
                    MinV = rec.MinV,
                    MaxV = rec.MaxV,
                    DepthMm = rec.DepthMm,
                    FaceSide = rec.FaceSide
                });
            }
            if (model.WallOuterLoop.Count > 0)
            {
                model.WallMinU = model.WallOuterLoop.Min(p => p.U);
                model.WallMaxU = model.WallOuterLoop.Max(p => p.U);
                model.WallMinV = model.WallOuterLoop.Min(p => p.V);
                model.WallMaxV = model.WallOuterLoop.Max(p => p.V);
            }

            XYZ viewRight = targetView.RightDirection;
            XYZ viewUp = targetView.UpDirection;
            var famMap = new SortedDictionary<string, List<FamilyInstance>>(StringComparer.OrdinalIgnoreCase);

            foreach (FamilyInstance fi in allElements.OfType<FamilyInstance>())
            {
                string fname = fi.Symbol?.FamilyName ?? "Unknown";
                if (AutoDimLayoutEngine.IsExcludedVoidFamily(fname))
                    continue;

                if (!famMap.TryGetValue(fname, out List<FamilyInstance> list))
                {
                    list = new List<FamilyInstance>();
                    famMap[fname] = list;
                }
                list.Add(fi);
            }

            int colorIdx = 0;
            foreach (var kv in famMap)
            {
                string fname = kv.Key;
                AutoDimFamilyCategory cat = AutoDimLayoutEngine.ClassifyFamily(fname);
                string hex = AutoDimLayoutEngine.PaletteHex[colorIdx++ % AutoDimLayoutEngine.PaletteHex.Length];
                bool isChecked = savedChecked != null && savedChecked.TryGetValue(fname, out bool saved) ? saved : true;

                var grp = new ScannedFamilyGroup
                {
                    FamilyName = fname,
                    Category = cat,
                    ColorHex = hex,
                    IsChecked = isChecked
                };
                foreach (FamilyInstance fi in kv.Value)
                {
                    grp.ElementIds.Add(fi.Id.Value);
                    ScannedElement2D scanned = ExtractElement2D(fi, fname, cat, targetView, viewRight, viewUp, model.WallMinV, model.WallMaxV);
                    if (scanned != null)
                        model.Elements.Add(scanned);
                }
                model.FamilyGroups.Add(grp);
            }

            res.Success = true;
            res.Model = model;
            res.StatusMessage = $"Scanned {model.FamilyGroups.Count} families ({model.Elements.Count} items) in '{model.ViewName}'.";
            return res;
        }

        private static ScannedElement2D ExtractElement2D(
            FamilyInstance fi,
            string fname,
            AutoDimFamilyCategory cat,
            View view,
            XYZ viewRight,
            XYZ viewUp,
            double wallVMin,
            double wallVMax)
        {
            string typeName = AutoDimReferenceResolver.GetSymbolName(fi.Symbol);

            if (cat == AutoDimFamilyCategory.CastInPlate)
            {
                try
                {
                    PlateBoundaryInfo pi = AutoDimReferenceResolver.GetPlateBoundaryRefs(fi, view);
                    if (pi != null)
                    {
                        return new ScannedElement2D
                        {
                            ElementIdValue = fi.Id.Value,
                            FamilyName = fname,
                            TypeName = typeName,
                            Category = cat,
                            U = pi.UMid,
                            V = pi.VMid,
                            UMin = pi.UMin,
                            UMax = pi.UMax,
                            VMin = pi.VMin,
                            VMax = pi.VMax,
                            WidthFt = pi.WidthFt,
                            HeightFt = pi.HeightFt
                        };
                    }
                }
                catch { }
            }
            else if (cat == AutoDimFamilyCategory.VoidTube || cat == AutoDimFamilyCategory.GroutTube)
            {
                XYZ locPt = (fi.Location as LocationPoint)?.Point;
                if (locPt == null)
                {
                    BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                    if (bb != null) locPt = (bb.Min + bb.Max) * 0.5;
                }
                if (locPt == null) return null;

                double wFt = 65.0 * AutoDimLayoutEngine.MmToFeet;
                double hFt = 1100.0 * AutoDimLayoutEngine.MmToFeet;
                try
                {
                    TubeGeomInfo ti = cat == AutoDimFamilyCategory.VoidTube
                        ? AutoDimReferenceResolver.GetVoidTubeInfo(fi, view, wallVMin, wallVMax)
                        : AutoDimReferenceResolver.GetGroutTubeInfo(fi, view, wallVMin, wallVMax);
                    hFt = ti.HeightFt;
                }
                catch { }

                double vCenter = cat == AutoDimFamilyCategory.VoidTube
                    ? wallVMax - hFt * 0.5
                    : wallVMin + hFt * 0.5;

                return new ScannedElement2D
                {
                    ElementIdValue = fi.Id.Value,
                    FamilyName = fname,
                    TypeName = typeName,
                    Category = cat,
                    U = locPt.DotProduct(viewRight),
                    V = vCenter,
                    WidthFt = wFt,
                    HeightFt = hFt
                };
            }

            XYZ pt = null;
            if (fi.Location is LocationPoint lp) pt = lp.Point;
            else if (fi.Location is LocationCurve lc && lc.Curve != null) pt = (lc.Curve.GetEndPoint(0) + lc.Curve.GetEndPoint(1)) * 0.5;
            if (pt == null)
            {
                BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                if (bb != null) pt = (bb.Min + bb.Max) * 0.5;
            }
            if (pt == null) return null;

            return new ScannedElement2D
            {
                ElementIdValue = fi.Id.Value,
                FamilyName = fname,
                TypeName = typeName,
                Category = cat,
                U = pt.DotProduct(viewRight),
                V = pt.DotProduct(viewUp)
            };
        }
    }
}
