using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;
using HT.PrecastModel.Core.CopyComponents;
using HT.PrecastModel.Revit.AssemblyManager;

namespace HT.PrecastModel.Revit.CopyComponents
{
    public sealed class RevitHostFrame
    {
        public CurvilinearFrameMetrics Metrics { get; set; }
        public AssemblyInstance Assembly { get; set; }
        public Element Host { get; set; }
        public List<FamilyInstance> Components { get; set; } = new List<FamilyInstance>();
        public List<PlanarFace> PlanarFaces { get; set; } = new List<PlanarFace>();
        public List<CylindricalFace> CylindricalFaces { get; set; } = new List<CylindricalFace>();

        public RevitHostFrame CloneWithMetrics(CurvilinearFrameMetrics newMetrics)
        {
            return new RevitHostFrame
            {
                Metrics = newMetrics,
                Assembly = Assembly,
                Host = Host,
                Components = Components,
                PlanarFaces = PlanarFaces,
                CylindricalFaces = CylindricalFaces
            };
        }
    }

    public sealed class AssemblyOrHostSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem)
        {
            if (elem == null) return false;
            if (elem is AssemblyInstance || elem is Wall) return true;
            if (elem is FamilyInstance fi)
            {
                if (fi.AssemblyInstanceId != null && fi.AssemblyInstanceId != ElementId.InvalidElementId)
                    return true;
                if (fi.Host != null)
                    return true;
                if (fi.Category != null && fi.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns)
                    return true;
            }
            return false;
        }

        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    /// <summary>
    /// Extracts 3D solid geometry, Planar/Cylindrical faces, fast candidate metadata, and pure-C# preview snapshots
    /// for Precast Assemblies and Standalone Walls/Columns.
    /// </summary>
    public static class CopyComponentsFrameService
    {
        private static readonly HashSet<long> IgnoredCategories = new HashSet<long>
        {
            (long)BuiltInCategory.OST_Walls,
            (long)BuiltInCategory.OST_StructuralColumns,
            (long)BuiltInCategory.OST_Rebar,
            (long)BuiltInCategory.OST_AreaRein,
            (long)BuiltInCategory.OST_PathRein
        };

        private static readonly string[] FaceAccessoryKeywords =
        {
            "cp", "plate", "ferrule", "recess", "rebate", "cast", "weld", "embed", "socket"
        };

        public static Vec3 ToVec3(XYZ p) => new Vec3(p.X, p.Y, p.Z);
        public static XYZ ToXyz(Vec3 v) => new XYZ(v.X, v.Y, v.Z);

        public static (string FamilyName, string TypeName) GetFamilyAndTypeNames(FamilyInstance fi)
        {
            if (fi == null) return (string.Empty, string.Empty);
            FamilySymbol sym = fi.Symbol;
            if (sym == null) return (string.Empty, string.Empty);

            string famName = string.Empty;
            try { famName = sym.FamilyName ?? string.Empty; }
            catch
            {
                try { famName = AssemblyDataCollector.GetTypeName(sym.Family); }
                catch { famName = string.Empty; }
            }
            string typeName = AssemblyDataCollector.GetTypeName(sym);
            return (famName, typeName);
        }

        public static bool IsVoidOrIgnoredComponent(Element el)
        {
            if (!(el is FamilyInstance fi)) return true;
            try
            {
                if (fi.Symbol?.Family != null && fi.Symbol.Family.IsInPlace)
                    return true;
            }
            catch { }

            Category cat = fi.Category;
            if (cat == null || IgnoredCategories.Contains(cat.Id.Value))
                return true;

            var (famName, typeName) = GetFamilyAndTypeNames(fi);
            string elName = AssemblyDataCollector.GetTypeName(fi);
            return CopyCoordinateMath.IsVoidNameIgnored(famName, typeName, elName);
        }

        public static string GetAssemblyMarkOrName(Document doc, AssemblyInstance asm)
        {
            if (asm == null) return string.Empty;
            string tName = string.Empty;
            try
            {
                ElementId tid = asm.GetTypeId();
                if (tid != null && tid != ElementId.InvalidElementId)
                    tName = AssemblyDataCollector.GetTypeName(doc.GetElement(tid));
            }
            catch { }

            if (string.IsNullOrEmpty(tName))
                tName = AssemblyDataCollector.GetTypeName(asm);

            string markVal = string.Empty;
            try
            {
                Parameter pMark = asm.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                if (pMark != null && pMark.HasValue)
                    markVal = pMark.AsString() ?? string.Empty;
            }
            catch { }

            if (!string.IsNullOrEmpty(markVal) && !string.Equals(markVal, tName, StringComparison.Ordinal))
                return $"{tName} [Mark: {markVal}]";

            return !string.IsNullOrEmpty(tName) ? tName : $"Assembly_{asm.Id.Value}";
        }

        public static long? ResolvePickedToItemId(Document doc, Element elem)
        {
            if (elem == null) return null;
            if (elem is AssemblyInstance)
                return elem.Id.Value;

            if (elem.AssemblyInstanceId != null && elem.AssemblyInstanceId != ElementId.InvalidElementId)
                return elem.AssemblyInstanceId.Value;

            if (elem is Wall)
                return elem.Id.Value;

            if (elem is FamilyInstance fi)
            {
                if (fi.Category != null && fi.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns)
                    return fi.Id.Value;
                if (fi.Host != null)
                {
                    if (fi.Host.AssemblyInstanceId != null && fi.Host.AssemblyInstanceId != ElementId.InvalidElementId)
                        return fi.Host.AssemblyInstanceId.Value;
                    return fi.Host.Id.Value;
                }
            }

            return null;
        }

        public static Dictionary<long, List<FamilyInstance>> BuildHostToComponentsMap(Document doc)
        {
            var hostMap = new Dictionary<long, List<FamilyInstance>>();
            foreach (FamilyInstance fi in new FilteredElementCollector(doc)
                .OfClass(typeof(FamilyInstance))
                .WhereElementIsNotElementType()
                .Cast<FamilyInstance>())
            {
                try
                {
                    if (IsVoidOrIgnoredComponent(fi)) continue;
                    Element h = fi.Host;
                    if (h != null)
                    {
                        long hid = h.Id.Value;
                        if (!hostMap.TryGetValue(hid, out List<FamilyInstance> list))
                        {
                            list = new List<FamilyInstance>();
                            hostMap[hid] = list;
                        }
                        list.Add(fi);
                    }
                }
                catch { }
            }
            return hostMap;
        }

        public static (List<XYZ> Points, List<PlanarFace> PlanarFaces, List<CylindricalFace> CylindricalFaces)
            ExtractSolidPointsAndFaces(Element hostElem)
        {
            var pts = new List<XYZ>();
            var planarFaces = new List<PlanarFace>();
            var cylFaces = new List<CylindricalFace>();
            if (hostElem == null) return (pts, planarFaces, cylFaces);

            var opt = new Options { ComputeReferences = true };
            GeometryElement geom = hostElem.get_Geometry(opt);
            if (geom == null) return (pts, planarFaces, cylFaces);

            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid solid && solid.Edges.Size > 0)
                {
                    foreach (Edge edge in solid.Edges)
                        pts.AddRange(edge.Tessellate());
                    foreach (Face f in solid.Faces)
                    {
                        if (f.Reference == null) continue;
                        if (f is PlanarFace pf) planarFaces.Add(pf);
                        else if (f is CylindricalFace cf) cylFaces.Add(cf);
                    }
                }
                else if (obj is GeometryInstance gi)
                {
                    GeometryElement instGeom = gi.GetInstanceGeometry();
                    if (instGeom != null)
                    {
                        foreach (GeometryObject sobj in instGeom)
                        {
                            if (sobj is Solid s2 && s2.Edges.Size > 0)
                            {
                                foreach (Edge edge in s2.Edges)
                                    pts.AddRange(edge.Tessellate());
                            }
                        }
                    }

                    GeometryElement symGeom = gi.GetSymbolGeometry();
                    if (symGeom != null)
                    {
                        foreach (GeometryObject sobj in symGeom)
                        {
                            if (sobj is Solid s3 && s3.Edges.Size > 0)
                            {
                                foreach (Face f in s3.Faces)
                                {
                                    if (f.Reference == null) continue;
                                    if (f is PlanarFace pf) planarFaces.Add(pf);
                                    else if (f is CylindricalFace cf) cylFaces.Add(cf);
                                }
                            }
                        }
                    }
                }
            }

            return (pts, planarFaces, cylFaces);
        }

        public static RevitHostFrame GetHostAndFrame(
            Document doc,
            Element asmOrHost,
            Dictionary<long, List<FamilyInstance>> hostCompsMap = null)
        {
            if (doc == null || asmOrHost == null) return null;

            Element host = null;
            var components = new List<FamilyInstance>();
            AssemblyInstance asm = null;

            if (asmOrHost is AssemblyInstance asmInst)
            {
                asm = asmInst;
                var walls = new List<Wall>();
                var cols = new List<Element>();
                foreach (ElementId mid in asm.GetMemberIds())
                {
                    Element el = doc.GetElement(mid);
                    if (el == null) continue;
                    if (el is Wall w)
                        walls.Add(w);
                    else if (el.Category != null && el.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns)
                        cols.Add(el);
                    else if (el is FamilyInstance fi && !IsVoidOrIgnoredComponent(fi))
                        components.Add(fi);
                }

                host = walls.Count > 0 ? (Element)walls[0] : (cols.Count > 0 ? cols[0] : null);
            }
            else if (asmOrHost is Wall || asmOrHost is FamilyInstance)
            {
                host = asmOrHost;
                if (host.AssemblyInstanceId != null && host.AssemblyInstanceId != ElementId.InvalidElementId)
                {
                    if (doc.GetElement(host.AssemblyInstanceId) is AssemblyInstance parentAsm)
                    {
                        asm = parentAsm;
                        foreach (ElementId mid in parentAsm.GetMemberIds())
                        {
                            if (doc.GetElement(mid) is FamilyInstance fi && !IsVoidOrIgnoredComponent(fi))
                                components.Add(fi);
                        }
                    }
                }

                if (components.Count == 0)
                {
                    if (hostCompsMap != null)
                    {
                        if (hostCompsMap.TryGetValue(host.Id.Value, out List<FamilyInstance> list))
                            components.AddRange(list);
                    }
                    else
                    {
                        long hid = host.Id.Value;
                        foreach (FamilyInstance fi in new FilteredElementCollector(doc)
                            .OfClass(typeof(FamilyInstance))
                            .WhereElementIsNotElementType()
                            .Cast<FamilyInstance>())
                        {
                            try
                            {
                                if (fi.Host != null && fi.Host.Id.Value == hid && !IsVoidOrIgnoredComponent(fi))
                                    components.Add(fi);
                            }
                            catch { }
                        }
                    }
                }
            }

            if (host == null) return null;

            var (pts, planarFaces, cylFaces) = ExtractSolidPointsAndFaces(host);
            if (pts.Count == 0)
            {
                BoundingBoxXYZ bb = host.get_BoundingBox(null);
                if (bb != null)
                {
                    pts.Add(bb.Min);
                    pts.Add(bb.Max);
                }
            }

            if (pts.Count == 0) return null;

            Vec3 wz = Vec3.BasisZ;
            Location loc = host.Location;

            // CASE A: CURVED WALL (DB.Arc)
            if (loc is LocationCurve locCurve && locCurve.Curve is Arc arc)
            {
                var c = new Vec3(arc.Center.X, arc.Center.Y, 0.0);
                double r0 = arc.Radius;
                XYZ p0 = arc.GetEndPoint(0);
                Vec3 v0 = new Vec3(p0.X - c.X, p0.Y - c.Y, 0.0).Normalize();
                double nz = arc.Normal.Z >= 0 ? 1.0 : -1.0;
                Vec3 t0 = new Vec3(0.0, 0.0, nz).Cross(v0).Normalize();

                double radialSign = nz > 0 ? -1.0 : 1.0;
                if (components.Count > 0)
                {
                    double vote = 0.0;
                    foreach (FamilyInstance m in components)
                    {
                        if (m.Location is LocationPoint lp)
                        {
                            XYZ mp = lp.Point;
                            Vec3 er = new Vec3(mp.X - c.X, mp.Y - c.Y, 0.0).Normalize();
                            Vec3 trz = ToVec3(m.GetTransform().BasisZ);
                            double dRad = trz.Dot(er);
                            if (Math.Abs(dRad) > 0.5)
                                vote += dRad > 0 ? 1.0 : -1.0;
                        }
                    }
                    if (Math.Abs(vote) > 0.5)
                        radialSign = vote > 0 ? 1.0 : -1.0;
                }

                double minU = double.MaxValue, maxU = double.MinValue;
                double minV = double.MaxValue, maxV = double.MinValue;
                double minW = double.MaxValue, maxW = double.MinValue;

                foreach (XYZ p in pts)
                {
                    var vec = new Vec3(p.X - c.X, p.Y - c.Y, 0.0);
                    double r = vec.Length;
                    Vec3 er = r > 1e-6 ? vec.Normalize() : v0;
                    double ang = Math.Atan2(er.Dot(t0), er.Dot(v0));
                    if (ang < -0.5) ang += 2.0 * Math.PI;
                    double uVal = (radialSign * nz < 0) ? (r0 * ang) : (-r0 * ang);
                    double vVal = radialSign * (r - r0);
                    double wVal = p.Z;

                    if (uVal < minU) minU = uVal;
                    if (uVal > maxU) maxU = uVal;
                    if (vVal < minV) minV = vVal;
                    if (vVal > maxV) maxV = vVal;
                    if (wVal < minW) minW = wVal;
                    if (wVal > maxW) maxW = wVal;
                }

                double midAng = 0.5 * (arc.Length / r0);
                Vec3 erMid = (v0 * Math.Cos(midAng) + t0 * Math.Sin(midAng)).Normalize();
                Vec3 wyMid = erMid * radialSign;
                Vec3 wxMid = wyMid.Cross(wz).Normalize();

                return new RevitHostFrame
                {
                    Metrics = new CurvilinearFrameMetrics
                    {
                        IsCurved = true,
                        ArcRadius = r0,
                        ArcCenter = c,
                        ArcV0 = v0,
                        ArcT0 = t0,
                        ArcNz = nz,
                        RadialSign = radialSign,
                        Wx = wxMid,
                        Wy = wyMid,
                        Wz = wz,
                        MinU = minU,
                        MaxU = maxU,
                        MinV = minV,
                        MaxV = maxV,
                        MinW = minW,
                        MaxW = maxW
                    },
                    Assembly = asm,
                    Host = host,
                    Components = components,
                    PlanarFaces = planarFaces,
                    CylindricalFaces = cylFaces
                };
            }

            // CASE B: STRAIGHT WALL / COLUMN
            Vec3 n0;
            if (host is Wall wall)
                n0 = ToVec3(wall.Orientation).Normalize();
            else if (host is FamilyInstance hostFi && hostFi.FacingOrientation != null)
                n0 = ToVec3(hostFi.FacingOrientation).Normalize();
            else
                n0 = Vec3.BasisY;

            var n0Xy = new Vec3(n0.X, n0.Y, 0.0);
            n0 = n0Xy.Length > 1e-6 ? n0Xy.Normalize() : Vec3.BasisY;

            Vec3 wy = n0;
            if (pts.Count > 0 && components.Count > 0)
            {
                double minY = double.MaxValue, maxY = double.MinValue;
                foreach (XYZ p in pts)
                {
                    double yProj = ToVec3(p).Dot(n0);
                    if (yProj < minY) minY = yProj;
                    if (yProj > maxY) maxY = yProj;
                }
                double midY = 0.5 * (minY + maxY);
                double vote = 0.0;

                foreach (FamilyInstance m in components)
                {
                    var (fn, tn) = GetFamilyAndTypeNames(m);
                    string fnLow = $"{fn} {tn}".ToLowerInvariant();
                    bool isFaceAcc = FaceAccessoryKeywords.Any(kw => fnLow.Contains(kw));
                    if (!isFaceAcc) continue;

                    if (m.Location is LocationPoint lp)
                    {
                        double dy = ToVec3(lp.Point).Dot(n0) - midY;
                        if (Math.Abs(dy) > 0.02)
                            vote += dy > 0 ? 1.0 : -1.0;
                    }

                    try
                    {
                        Vec3 trz = ToVec3(m.GetTransform().BasisZ);
                        double dNorm = trz.Dot(n0);
                        if (Math.Abs(dNorm) > 0.85)
                            vote += dNorm > 0 ? 2.0 : -2.0;
                    }
                    catch { }
                }

                if (vote < -0.5)
                    wy = -n0;
            }

            Vec3 wx = wy.Cross(wz).Normalize();
            double sMinU = double.MaxValue, sMaxU = double.MinValue;
            double sMinV = double.MaxValue, sMaxV = double.MinValue;
            double sMinW = double.MaxValue, sMaxW = double.MinValue;

            foreach (XYZ p in pts)
            {
                Vec3 vp = ToVec3(p);
                double u = vp.Dot(wx);
                double v = vp.Dot(wy);
                double w = vp.Dot(wz);
                if (u < sMinU) sMinU = u;
                if (u > sMaxU) sMaxU = u;
                if (v < sMinV) sMinV = v;
                if (v > sMaxV) sMaxV = v;
                if (w < sMinW) sMinW = w;
                if (w > sMaxW) sMaxW = w;
            }

            return new RevitHostFrame
            {
                Metrics = new CurvilinearFrameMetrics
                {
                    IsCurved = false,
                    ArcRadius = 0.0,
                    Wx = wx,
                    Wy = wy,
                    Wz = wz,
                    MinU = sMinU,
                    MaxU = sMaxU,
                    MinV = sMinV,
                    MaxV = sMaxV,
                    MinW = sMinW,
                    MaxW = sMaxW
                },
                Assembly = asm,
                Host = host,
                Components = components,
                PlanarFaces = planarFaces,
                CylindricalFaces = cylFaces
            };
        }

        /// <summary>
        /// Convert all Revit FamilyInstances in a RevitHostFrame into pure-C# CopyPreviewComponent snapshots.
        /// Safe to pass to Modeless WPF and shared directly with CopyCoordinateMath.BuildPlannedPlacements.
        /// </summary>
        public static List<CopyPreviewComponent> BuildPreviewComponents(RevitHostFrame fr)
        {
            var list = new List<CopyPreviewComponent>();
            if (fr?.Metrics == null || fr.Components == null) return list;

            double midV = 0.5 * (fr.Metrics.MinV + fr.Metrics.MaxV);

            foreach (FamilyInstance fi in fr.Components)
            {
                if (fi == null || !fi.IsValidObject || fi.Symbol == null) continue;
                try
                {
                    var (famName, typeName) = GetFamilyAndTypeNames(fi);
                    CopyComponentKind kind = CopyCoordinateMath.ClassifyComponentKind(famName, typeName);
                    Transform tr = fi.GetTransform();
                    Vec3 norm = ToVec3(tr.BasisZ).Normalize();
                    if (norm.Length < 1e-6) norm = fr.Metrics.Wy;

                    double widthFt = 140.0 / CopyCoordinateMath.FeetToMm;
                    double heightFt = 140.0 / CopyCoordinateMath.FeetToMm;
                    try
                    {
                        BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                        if (bb != null)
                        {
                            Vec3 diag = ToVec3(bb.Max - bb.Min);
                            double approxW = Math.Abs(diag.Dot(fr.Metrics.Wx));
                            double approxH = Math.Abs(diag.Z);
                            if (approxW < 40.0 / CopyCoordinateMath.FeetToMm)
                                approxW = Math.Sqrt(diag.X * diag.X + diag.Y * diag.Y) * 0.5;
                            widthFt = Math.Max(40.0 / CopyCoordinateMath.FeetToMm, Math.Min(900.0 / CopyCoordinateMath.FeetToMm, approxW));
                            heightFt = Math.Max(40.0 / CopyCoordinateMath.FeetToMm, Math.Min(900.0 / CopyCoordinateMath.FeetToMm, approxH));
                        }
                    }
                    catch { }

                    if (fi.Location is LocationPoint lp)
                    {
                        Vec3 pt = ToVec3(lp.Point);
                        Vec3 hand = ToVec3(fi.HandOrientation).Normalize();
                        if (hand.Length < 1e-6) hand = ToVec3(tr.BasisX).Normalize();
                        var (u, v, w, _, _, _) = CopyCoordinateMath.ProjectToFrame(fr.Metrics, pt);

                        list.Add(new CopyPreviewComponent
                        {
                            ElementId = fi.Id.Value,
                            SymbolId = fi.Symbol.Id.Value,
                            FamilyName = famName,
                            TypeName = typeName,
                            Kind = kind,
                            IsCurveBased = false,
                            Point = pt,
                            Hand = hand,
                            Normal = norm,
                            U = u,
                            V = v,
                            W = w,
                            WidthFt = widthFt,
                            HeightFt = heightFt,
                            IsNearFace = v >= midV - CopyCoordinateMath.FaceFilterTolFt
                        });
                    }
                    else if (fi.Location is LocationCurve lc && lc.Curve != null)
                    {
                        Vec3 p0 = ToVec3(lc.Curve.GetEndPoint(0));
                        Vec3 p1 = ToVec3(lc.Curve.GetEndPoint(1));
                        Vec3 mid = (p0 + p1) * 0.5;
                        Vec3 dir = (p1 - p0).Length > 1e-6 ? (p1 - p0).Normalize() : ToVec3(fi.HandOrientation).Normalize();
                        var (u0, v0, w0, _, _, _) = CopyCoordinateMath.ProjectToFrame(fr.Metrics, p0);
                        var (u1, _, w1, _, _, _) = CopyCoordinateMath.ProjectToFrame(fr.Metrics, p1);

                        list.Add(new CopyPreviewComponent
                        {
                            ElementId = fi.Id.Value,
                            SymbolId = fi.Symbol.Id.Value,
                            FamilyName = famName,
                            TypeName = typeName,
                            Kind = kind,
                            IsCurveBased = true,
                            Point = mid,
                            StartPoint = p0,
                            EndPoint = p1,
                            Hand = dir,
                            Normal = norm,
                            U = u0,
                            V = v0,
                            W = w0,
                            U2 = u1,
                            W2 = w1,
                            WidthFt = widthFt,
                            HeightFt = heightFt,
                            IsNearFace = v0 >= midV - CopyCoordinateMath.FaceFilterTolFt
                        });
                    }
                }
                catch { }
            }

            return list;
        }

        public static CopyPreviewPanelData BuildPreviewPanelData(Document doc, RevitHostFrame fr, long itemId)
        {
            if (doc == null || fr?.Host == null || fr.Metrics == null) return null;

            string name = fr.Assembly != null
                ? GetAssemblyMarkOrName(doc, fr.Assembly)
                : $"Wall_{fr.Host.Id.Value}";

            return new CopyPreviewPanelData
            {
                ItemId = itemId,
                HostElementId = fr.Host.Id.Value,
                IsAssembly = fr.Assembly != null,
                Name = name,
                IsCurved = fr.Metrics.IsCurved,
                ArcRadiusMm = (int)Math.Round(fr.Metrics.ArcRadius * CopyCoordinateMath.FeetToMm),
                LengthMm = (int)Math.Round(fr.Metrics.SpanU * CopyCoordinateMath.FeetToMm),
                HeightMm = (int)Math.Round(fr.Metrics.SpanW * CopyCoordinateMath.FeetToMm),
                ThicknessMm = (int)Math.Round(fr.Metrics.SpanV * CopyCoordinateMath.FeetToMm),
                Frame = fr.Metrics.Clone(),
                Components = BuildPreviewComponents(fr)
            };
        }

        public static CopyPreviewPanelData ExtractPreviewPanelData(
            Document doc,
            long itemId,
            Dictionary<long, List<FamilyInstance>> hostCompsMap = null)
        {
            if (doc == null || itemId <= 0) return null;
            Element el = doc.GetElement(new ElementId(itemId));
            RevitHostFrame fr = GetHostAndFrame(doc, el, hostCompsMap);
            return BuildPreviewPanelData(doc, fr, itemId);
        }

        /// <summary>
        /// Fast candidate creation using Wall.Location + BoundingBox (skips heavy ExtractSolidPointsAndFaces tessellation).
        /// Opens 250+ Assembly models in &lt; 0.2s.
        /// </summary>
        public static HostCandidateItem CreateCandidateFromElement(
            Document doc,
            Element elem,
            Dictionary<long, List<FamilyInstance>> hostCompsMap = null)
        {
            if (doc == null || elem == null) return null;

            if (elem is AssemblyInstance asm)
            {
                Element host = null;
                int compCnt = 0;

                foreach (ElementId mid in asm.GetMemberIds())
                {
                    Element m = doc.GetElement(mid);
                    if (m == null) continue;
                    if (m is Wall w)
                    {
                        if (host == null) host = w;
                    }
                    else if (m.Category != null && m.Category.Id.Value == (long)BuiltInCategory.OST_StructuralColumns)
                    {
                        if (host == null) host = m;
                    }
                    else if (m is FamilyInstance fi && !IsVoidOrIgnoredComponent(fi))
                    {
                        compCnt++;
                    }
                }

                if (host == null) return null;

                string name = GetAssemblyMarkOrName(doc, asm);
                GetFastHostMetrics(host, out int lMm, out int hMm, out int tMm, out bool isCurved, out int rMm);
                string arcTag = isCurved ? $" | CONG R={rMm}mm" : string.Empty;

                return new HostCandidateItem
                {
                    ItemId = asm.Id.Value,
                    HostElementId = host.Id.Value,
                    IsAssembly = true,
                    Name = name,
                    IsCurved = isCurved,
                    ArcRadiusMm = rMm,
                    LengthMm = lMm,
                    HeightMm = hMm,
                    ThicknessMm = tMm,
                    ComponentCount = compCnt,
                    DisplayName = $"[Assembly] {name}  [{lMm}x{hMm}x{tMm} mm{arcTag} | {compCnt} comps]"
                };
            }
            else
            {
                string lvlName = "NoLevel";
                try
                {
                    if (elem.LevelId != null && elem.LevelId != ElementId.InvalidElementId)
                        lvlName = AssemblyDataCollector.GetTypeName(doc.GetElement(elem.LevelId));
                }
                catch { }
                if (string.IsNullOrEmpty(lvlName)) lvlName = "NoLevel";

                string wtName = string.Empty;
                try { wtName = AssemblyDataCollector.GetTypeName(doc.GetElement(elem.GetTypeId())); }
                catch { }

                string markS = string.Empty;
                try
                {
                    Parameter pMark = elem.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                    if (pMark != null && pMark.HasValue) markS = pMark.AsString() ?? string.Empty;
                }
                catch { }
                string markTag = !string.IsNullOrEmpty(markS) ? $" ({markS})" : string.Empty;
                string name = $"Wall_{elem.Id.Value}{markTag}";

                GetFastHostMetrics(elem, out int lMm, out int hMm, out int tMm, out bool isCurved, out int rMm);
                string arcTag = isCurved ? $" | CONG R={rMm}mm" : string.Empty;

                int compCnt = 0;
                if (hostCompsMap != null && hostCompsMap.TryGetValue(elem.Id.Value, out List<FamilyInstance> list))
                    compCnt = list.Count;

                return new HostCandidateItem
                {
                    ItemId = elem.Id.Value,
                    HostElementId = elem.Id.Value,
                    IsAssembly = false,
                    Name = name,
                    IsCurved = isCurved,
                    ArcRadiusMm = rMm,
                    LengthMm = lMm,
                    HeightMm = hMm,
                    ThicknessMm = tMm,
                    ComponentCount = compCnt,
                    DisplayName = $"[Tường lẻ] Wall {elem.Id.Value}{markTag}  [{lvlName} | {wtName} | {lMm}x{hMm}x{tMm} mm{arcTag} | {compCnt} comps]"
                };
            }
        }

        private static void GetFastHostMetrics(
            Element host,
            out int lMm,
            out int hMm,
            out int tMm,
            out bool isCurved,
            out int rMm)
        {
            Curve crv = (host.Location as LocationCurve)?.Curve;
            isCurved = crv is Arc;
            rMm = crv is Arc a ? (int)Math.Round(a.Radius * CopyCoordinateMath.FeetToMm) : 0;
            lMm = crv != null ? (int)Math.Round(crv.Length * CopyCoordinateMath.FeetToMm) : 0;
            tMm = host is Wall w ? (int)Math.Round(w.Width * CopyCoordinateMath.FeetToMm) : 0;

            BoundingBoxXYZ bb = host.get_BoundingBox(null);
            hMm = bb != null ? (int)Math.Round((bb.Max.Z - bb.Min.Z) * CopyCoordinateMath.FeetToMm) : 0;

            if (lMm <= 0 && bb != null)
            {
                double dx = bb.Max.X - bb.Min.X;
                double dy = bb.Max.Y - bb.Min.Y;
                lMm = (int)Math.Round(Math.Max(dx, dy) * CopyCoordinateMath.FeetToMm);
                if (tMm <= 0)
                    tMm = (int)Math.Round(Math.Min(dx, dy) * CopyCoordinateMath.FeetToMm);
            }
        }

        public static List<HostCandidateItem> CollectAllHostCandidates(Document doc, bool includeStandaloneWalls = true)
        {
            var hostCompsMap = includeStandaloneWalls ? BuildHostToComponentsMap(doc) : null;
            var asmItems = new List<HostCandidateItem>();
            var wallItems = new List<HostCandidateItem>();

            foreach (AssemblyInstance asm in new FilteredElementCollector(doc)
                .OfClass(typeof(AssemblyInstance))
                .WhereElementIsNotElementType()
                .Cast<AssemblyInstance>())
            {
                try
                {
                    HostCandidateItem item = CreateCandidateFromElement(doc, asm, hostCompsMap);
                    if (item != null) asmItems.Add(item);
                }
                catch { }
            }
            asmItems.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));

            if (includeStandaloneWalls)
            {
                foreach (Wall w in new FilteredElementCollector(doc)
                    .OfClass(typeof(Wall))
                    .WhereElementIsNotElementType()
                    .Cast<Wall>())
                {
                    try
                    {
                        if (w.AssemblyInstanceId != null && w.AssemblyInstanceId != ElementId.InvalidElementId)
                            continue;
                        string wtName = AssemblyDataCollector.GetTypeName(doc.GetElement(w.GetTypeId())).ToLowerInvariant();
                        if (wtName.Contains("precast") || wtName.Contains("hpce") || wtName.Contains("wall") || wtName.Contains("panel"))
                        {
                            HostCandidateItem item = CreateCandidateFromElement(doc, w, hostCompsMap);
                            if (item != null) wallItems.Add(item);
                        }
                    }
                    catch { }
                }
                wallItems.Sort((a, b) => a.ItemId.CompareTo(b.ItemId));
            }

            var combined = new List<HostCandidateItem>(asmItems.Count + wallItems.Count);
            combined.AddRange(asmItems);
            combined.AddRange(wallItems);
            return combined;
        }

        public static SourceInspectionPayload InspectSourceElement(Document doc, long itemId)
        {
            if (doc == null || itemId <= 0)
                return new SourceInspectionPayload { InfoBanner = "Chưa chọn Assembly/Tường nguồn." };

            Element el = doc.GetElement(new ElementId(itemId));
            RevitHostFrame fr = GetHostAndFrame(doc, el);
            if (fr?.Host == null)
                return new SourceInspectionPayload { SourceItemId = itemId, InfoBanner = "Không đọc được hình học của nguồn." };

            string srcName = fr.Assembly != null
                ? GetAssemblyMarkOrName(doc, fr.Assembly)
                : $"Wall_{fr.Host.Id.Value}";

            int lMm = (int)Math.Round(fr.Metrics.SpanU * CopyCoordinateMath.FeetToMm);
            int hMm = (int)Math.Round(fr.Metrics.SpanW * CopyCoordinateMath.FeetToMm);
            int tMm = (int)Math.Round(fr.Metrics.SpanV * CopyCoordinateMath.FeetToMm);
            int rMm = (int)Math.Round(fr.Metrics.ArcRadius * CopyCoordinateMath.FeetToMm);
            string geomType = fr.Metrics.IsCurved ? $"Tường CONG (Arc R={rMm}mm)" : "Tường THẲNG";

            string banner = $"Nguồn: {srcName} ({geomType}) | Host ID: {fr.Host.Id.Value} | {lMm} × {hMm} × {tMm} mm | {fr.Components.Count} phụ kiện";

            var groups = new Dictionary<(string Fam, string Type), List<long>>();
            foreach (FamilyInstance comp in fr.Components)
            {
                var key = GetFamilyAndTypeNames(comp);
                if (!groups.TryGetValue(key, out List<long> ids))
                {
                    ids = new List<long>();
                    groups[key] = ids;
                }
                ids.Add(comp.Id.Value);
            }

            List<ComponentGroupItem> groupItems = groups
                .OrderBy(kv => kv.Key.Fam, StringComparer.Ordinal)
                .ThenBy(kv => kv.Key.Type, StringComparer.Ordinal)
                .Select(kv => new ComponentGroupItem
                {
                    FamilyName = kv.Key.Fam,
                    TypeName = kv.Key.Type,
                    Kind = CopyCoordinateMath.ClassifyComponentKind(kv.Key.Fam, kv.Key.Type),
                    ComponentIds = kv.Value,
                    IsSelected = true
                })
                .ToList();

            CopyPreviewPanelData previewData = BuildPreviewPanelData(doc, fr, itemId);

            return new SourceInspectionPayload
            {
                SourceItemId = itemId,
                InfoBanner = banner,
                ComponentGroups = groupItems,
                PreviewData = previewData
            };
        }
    }
}
