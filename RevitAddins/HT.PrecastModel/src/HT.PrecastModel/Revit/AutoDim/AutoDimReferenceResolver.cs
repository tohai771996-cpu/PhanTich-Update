using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.AutoDim;

namespace HT.PrecastModel.Revit.AutoDim
{
    public sealed class WallBoundaryEdges
    {
        public Reference LeftRef { get; set; }
        public Reference RightRef { get; set; }
        public Reference BottomRef { get; set; }
        public Reference TopRef { get; set; }
        public double MinH { get; set; }
        public double MaxH { get; set; }
        public double MinV { get; set; }
        public double MaxV { get; set; }
        public XYZ FrontPt { get; set; }
    }

    public sealed class PlateBoundaryInfo
    {
        public Reference TopRef { get; set; }
        public Reference BotRef { get; set; }
        public Reference LeftRef { get; set; }
        public Reference RightRef { get; set; }
        public double UMin { get; set; }
        public double UMax { get; set; }
        public double VMin { get; set; }
        public double VMax { get; set; }
        public double UMid => 0.5 * (UMin + UMax);
        public double VMid => 0.5 * (VMin + VMax);
        public double WidthFt => Math.Abs(UMax - UMin);
        public double HeightFt => Math.Abs(VMax - VMin);
    }

    public sealed class WallOpeningRefs
    {
        public Reference LeftRef { get; set; }
        public Reference RightRef { get; set; }
        public Reference BottomRef { get; set; }
        public Reference TopRef { get; set; }
        public double CenterH { get; set; }
        public double CenterV { get; set; }
    }

    public sealed class WallDummyJointRefs
    {
        public Reference LeftRef { get; set; }
        public Reference RightRef { get; set; }
        public Reference BottomRef { get; set; }
        public Reference TopRef { get; set; }
        public double MinU { get; set; }
        public double MaxU { get; set; }
        public double MinV { get; set; }
        public double MaxV { get; set; }
        public bool IsVertical { get; set; } = true;
        public string FaceSide { get; set; } = "FF";
    }

    public sealed class WallRecessRefs
    {
        public Reference BottomRef { get; set; }
        public Reference TopRef { get; set; }
        public double MinU { get; set; }
        public double MaxU { get; set; }
        public double MinV { get; set; }
        public double MaxV { get; set; }
        public double DepthMm { get; set; }
        public string FaceSide { get; set; } = "NF";
    }

    public sealed class TubeGeomInfo
    {
        public double ElevFt { get; set; }
        public double HeightFt { get; set; }
        public Reference EdgeRef { get; set; }
    }

    public static class AutoDimReferenceResolver
    {
        private static readonly Regex TubeNominalRegex = new Regex(
            @"(?<!\d)(?:Ø70\s*-\s*)?([4-9]\d{2}|1[0-4]\d{2})(?!\d)",
            RegexOptions.Compiled);

        public static View ResolveTargetModelView(Document doc, View activeView)
        {
            if (doc == null || activeView == null || activeView.IsTemplate)
                return null;
            if (!(activeView is ViewSheet sheet))
                return activeView;

            ICollection<ElementId> placedIds;
            try { placedIds = sheet.GetAllPlacedViews(); }
            catch { return null; }

            var candidates = new List<(int score, View view)>();
            foreach (ElementId vid in placedIds)
            {
                if (!(doc.GetElement(vid) is View v) || v.IsTemplate || v is ViewSheet)
                    continue;
                XYZ upDir;
                try { upDir = v.UpDirection; }
                catch { continue; }
                if (upDir == null) continue;

                string vnameU = (v.Name ?? string.Empty).ToUpperInvariant();
                int score = 0;
                if (Math.Abs(upDir.Z) > 0.9) score += 50;
                if (vnameU.Contains("PLAN") && !vnameU.Contains("REO") && !vnameU.Contains("REINFORCEMENT"))
                    score += 100;
                else if (vnameU.Contains("ELEV") || vnameU.Contains("FRONT"))
                    score += 60;
                else if (vnameU.Contains("REO") || vnameU.Contains("REINFORCEMENT"))
                    score += 10;

                candidates.Add((score, v));
            }

            if (candidates.Count == 0)
                return null;
            return candidates.OrderByDescending(c => c.score).First().view;
        }

        public static (List<Point2DFt> outer, List<ScannedOpening2D> openings) ExtractWall2DLoops(Wall wall, View view)
        {
            var outerPts = new List<Point2DFt>();
            var openings = new List<ScannedOpening2D>();
            if (wall == null || view == null)
                return (outerPts, openings);

            XYZ viewDir = view.ViewDirection;
            XYZ viewRight = view.RightDirection;
            XYZ viewUp = view.UpDirection;

            GeometryElement geom = wall.get_Geometry(new Options
            {
                View = view,
                ComputeReferences = false,
                IncludeNonVisibleObjects = false
            });
            if (geom == null) return (outerPts, openings);

            PlanarFace frontFace = null;
            double maxArea = 0.0;
            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid solid && solid.Faces.Size > 0)
                {
                    foreach (Face f in solid.Faces)
                    {
                        if (f is PlanarFace pf && Math.Abs(pf.FaceNormal.DotProduct(viewDir)) > 0.8 && pf.Area > maxArea)
                        {
                            maxArea = pf.Area;
                            frontFace = pf;
                        }
                    }
                }
            }

            if (frontFace == null || frontFace.EdgeLoops.Size == 0)
                return (outerPts, openings);

            // Classify each EdgeLoop as OUTER ISLAND vs INNER HOLE (true Opening).
            // Multi-rebate precast walls (e.g. full-width horizontal recesses) split the front PlanarFace
            // into multiple disjoint outer loops; only loops strictly inside another loop are real openings.
            var loopInfos = new List<(List<Point2DFt> poly, double minU, double maxU, double minV, double maxV)>();
            for (int i = 0; i < frontFace.EdgeLoops.Size; i++)
            {
                EdgeArray loop = frontFace.EdgeLoops.get_Item(i);
                var poly = new List<Point2DFt>();
                double minU = double.MaxValue, maxU = double.MinValue;
                double minV = double.MaxValue, maxV = double.MinValue;
                foreach (Edge e in loop)
                {
                    Curve c = e.AsCurve();
                    if (c == null) continue;
                    foreach (XYZ pt in c.Tessellate())
                    {
                        double u = pt.DotProduct(viewRight);
                        double v = pt.DotProduct(viewUp);
                        poly.Add(new Point2DFt(u, v));
                        if (u < minU) minU = u;
                        if (u > maxU) maxU = u;
                        if (v < minV) minV = v;
                        if (v > maxV) maxV = v;
                    }
                }
                if (poly.Count >= 3 && maxU > minU && maxV > minV)
                    loopInfos.Add((poly, minU, maxU, minV, maxV));
            }

            const double containTol = 0.01; // ~3 mm
            var outerIndices = new List<int>();
            for (int i = 0; i < loopInfos.Count; i++)
            {
                var li = loopInfos[i];
                bool isInnerHole = false;
                for (int j = 0; j < loopInfos.Count; j++)
                {
                    if (i == j) continue;
                    var lj = loopInfos[j];
                    if (li.minU > lj.minU + containTol && li.maxU < lj.maxU - containTol &&
                        li.minV > lj.minV + containTol && li.maxV < lj.maxV - containTol)
                    {
                        isInnerHole = true;
                        break;
                    }
                }

                if (isInnerHole)
                {
                    // Skip narrow groove loops (e.g. 40 mm Dummy Joint reveals on BackFace/FrontFace)
                    // so they are never misclassified as structural door/window openings.
                    double wMm = (li.maxU - li.minU) * 304.8;
                    double hMm = (li.maxV - li.minV) * 304.8;
                    if (Math.Min(wMm, hMm) <= 120.0)
                        continue;

                    var op = new ScannedOpening2D
                    {
                        MinU = li.minU,
                        MaxU = li.maxU,
                        MinV = li.minV,
                        MaxV = li.maxV
                    };
                    op.Polygon.AddRange(li.poly);
                    openings.Add(op);
                }
                else
                {
                    outerIndices.Add(i);
                }
            }

            if (outerIndices.Count == 1)
            {
                outerPts.AddRange(loopInfos[outerIndices[0]].poly);
            }
            else if (outerIndices.Count > 1)
            {
                // Multi-island face split by full-width rebates: build unified outer panel envelope
                double uMin = outerIndices.Min(idx => loopInfos[idx].minU);
                double uMax = outerIndices.Max(idx => loopInfos[idx].maxU);
                double vMin = outerIndices.Min(idx => loopInfos[idx].minV);
                double vMax = outerIndices.Max(idx => loopInfos[idx].maxV);
                outerPts.Add(new Point2DFt(uMin, vMin));
                outerPts.Add(new Point2DFt(uMax, vMin));
                outerPts.Add(new Point2DFt(uMax, vMax));
                outerPts.Add(new Point2DFt(uMin, vMax));
            }

            return (outerPts, openings);
        }

        public static WallBoundaryEdges GetWallBoundaryEdges(Wall wall, View view)
        {
            if (wall == null || view == null) return null;
            XYZ viewDir = view.ViewDirection;
            XYZ viewRight = view.RightDirection;
            XYZ viewUp = view.UpDirection;

            GeometryElement geom = wall.get_Geometry(new Options
            {
                View = view,
                ComputeReferences = true,
                IncludeNonVisibleObjects = false
            });
            if (geom == null) return null;

            BoundingBoxXYZ bb = wall.get_BoundingBox(view);
            XYZ wMid = bb != null ? (bb.Min + bb.Max) * 0.5 : XYZ.Zero;

            var vertEdges = new List<(Reference edgeRef, double hPos, double dotFront, XYZ midPt)>();
            var horizEdges = new List<(Reference edgeRef, double vPos, double dotFront, XYZ midPt)>();

            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid solid && solid.Faces.Size > 0)
                {
                    foreach (Edge e in solid.Edges)
                    {
                        if (e.Reference == null) continue;
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        XYZ p0 = c.GetEndPoint(0);
                        XYZ p1 = c.GetEndPoint(1);
                        XYZ diff = p1 - p0;
                        if (diff.GetLength() < 1e-6) continue;
                        XYZ vec = diff.Normalize();
                        XYZ midPt = (p0 + p1) * 0.5;
                        double dotFront = (midPt - wMid).DotProduct(viewDir);

                        if (Math.Abs(Math.Abs(vec.DotProduct(viewUp)) - 1.0) < 0.02)
                            vertEdges.Add((e.Reference, midPt.DotProduct(viewRight), dotFront, midPt));
                        else if (Math.Abs(Math.Abs(vec.DotProduct(viewRight)) - 1.0) < 0.02)
                            horizEdges.Add((e.Reference, midPt.DotProduct(viewUp), dotFront, midPt));
                    }
                }
            }

            if (vertEdges.Count == 0 || horizEdges.Count == 0)
                return null;

            // Sort by outer extreme coordinate first, using front-most face as tie-breaker (handles beveled walls like L2P024!)
            vertEdges.Sort((a, b) =>
            {
                int cmp = Math.Round(a.hPos, 3).CompareTo(Math.Round(b.hPos, 3));
                return cmp != 0 ? cmp : b.dotFront.CompareTo(a.dotFront);
            });
            horizEdges.Sort((a, b) =>
            {
                int cmp = Math.Round(a.vPos, 3).CompareTo(Math.Round(b.vPos, 3));
                return cmp != 0 ? cmp : b.dotFront.CompareTo(a.dotFront);
            });

            var frontMost = vertEdges.OrderByDescending(e => e.dotFront).First();

            return new WallBoundaryEdges
            {
                LeftRef = vertEdges[0].edgeRef,
                RightRef = vertEdges[vertEdges.Count - 1].edgeRef,
                MinH = vertEdges[0].hPos,
                MaxH = vertEdges[vertEdges.Count - 1].hPos,
                BottomRef = horizEdges[0].edgeRef,
                TopRef = horizEdges[horizEdges.Count - 1].edgeRef,
                MinV = horizEdges[0].vPos,
                MaxV = horizEdges[horizEdges.Count - 1].vPos,
                FrontPt = frontMost.midPt
            };
        }

        public static Reference ResolveWallCornerEndpointRef(Wall wall, View view, double targetU, double targetV)
        {
            if (wall == null || view == null) return null;
            XYZ vr = view.RightDirection;
            XYZ vu = view.UpDirection;
            XYZ vd = view.ViewDirection;

            GeometryElement geom = wall.get_Geometry(new Options
            {
                View = view,
                ComputeReferences = true,
                IncludeNonVisibleObjects = false
            });
            if (geom == null) return null;

            var cands = new List<(double dist2d, double negDepth, Reference epRef)>();
            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid solid && solid.Edges.Size > 0)
                {
                    foreach (Edge edge in solid.Edges)
                    {
                        try
                        {
                            Curve crv = edge.AsCurve();
                            if (crv == null) continue;
                            for (int epIdx = 0; epIdx <= 1; epIdx++)
                            {
                                Reference epRef = edge.GetEndPointReference(epIdx);
                                if (epRef == null) continue;
                                XYZ pt = crv.GetEndPoint(epIdx);
                                double u = pt.DotProduct(vr);
                                double v = pt.DotProduct(vu);
                                double depth = pt.DotProduct(vd);
                                double dist = Math.Sqrt((u - targetU) * (u - targetU) + (v - targetV) * (v - targetV));
                                cands.Add((dist, -depth, epRef));
                            }
                        }
                        catch { }
                    }
                }
            }

            if (cands.Count == 0) return null;
            var best = cands.OrderBy(c => Math.Round(c.dist2d, 3)).ThenBy(c => c.negDepth).First();
            return best.dist2d <= 1.5 ? best.epRef : null;
        }

        public static ReferenceArray BuildDedupedRefArray(
            Reference startRef,
            double startCoord,
            IEnumerable<(Reference r, double coord)> midPairs,
            Reference endRef,
            double? endCoord,
            double minGapFt = 0.01)
        {
            var refArr = new ReferenceArray();
            var used = new List<double>();

            if (startRef != null)
            {
                refArr.Append(startRef);
                used.Add(startCoord);
            }

            if (midPairs != null)
            {
                foreach (var (r, c) in midPairs.Where(p => p.r != null).OrderBy(p => p.coord))
                {
                    if (endCoord.HasValue && Math.Abs(c - endCoord.Value) < minGapFt)
                        continue;
                    if (used.Any(prev => Math.Abs(c - prev) < minGapFt))
                        continue;
                    refArr.Append(r);
                    used.Add(c);
                }
            }

            if (endRef != null)
            {
                if (used.Count == 0 || !endCoord.HasValue || Math.Abs(endCoord.Value - used[used.Count - 1]) >= minGapFt)
                    refArr.Append(endRef);
            }

            return refArr;
        }

        private static Reference EnsureInstanceReference(Document doc, FamilyInstance inst, Reference raw)
        {
            if (raw == null || doc == null || inst == null) return raw;
            try
            {
                string rep = raw.ConvertToStableRepresentation(doc);
                if (!string.IsNullOrEmpty(rep) && !rep.Contains(":INSTANCE:"))
                {
                    string instRep = $"{inst.UniqueId}:0:INSTANCE:{rep}";
                    return Reference.ParseFromStableRepresentation(doc, instRep);
                }
            }
            catch { }
            return raw;
        }

        public static Reference GetSideLifterReference(FamilyInstance inst, View view)
        {
            if (inst == null || view == null) return null;
            Document doc = inst.Document;
            XYZ viewUp = view.UpDirection;

            IList<Reference> ce = inst.GetReferences(FamilyInstanceReferenceType.CenterElevation);
            if (ce != null && ce.Count > 0) return ce[0];

            GeometryElement geom = inst.get_Geometry(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = true });
            if (geom != null)
            {
                XYZ locPt = (inst.Location as LocationPoint)?.Point ?? XYZ.Zero;
                double locV = locPt.DotProduct(viewUp);
                var cands = new List<(double dist, Reference r)>();

                foreach (GeometryObject g in geom)
                {
                    if (g is GeometryInstance gi)
                    {
                        foreach (GeometryObject obj in gi.GetInstanceGeometry())
                        {
                            if (obj is Line ln && ln.Reference != null && Math.Abs(ln.Direction.DotProduct(viewUp)) < 0.05)
                            {
                                double vPos = ln.GetEndPoint(0).DotProduct(viewUp);
                                cands.Add((Math.Abs(vPos - locV), ln.Reference));
                            }
                            else if (obj is Solid s && s.Faces.Size > 0)
                            {
                                foreach (Face f in s.Faces)
                                {
                                    if (f is PlanarFace pf && pf.Reference != null && Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(viewUp)) - 1.0) < 0.05)
                                    {
                                        double vPos = pf.Origin.DotProduct(viewUp);
                                        cands.Add((Math.Abs(vPos - locV), pf.Reference));
                                    }
                                }
                            }
                        }
                    }
                }

                if (cands.Count > 0)
                    return EnsureInstanceReference(doc, inst, cands.OrderBy(c => c.dist).First().r);
            }

            foreach (var rt in new[] { FamilyInstanceReferenceType.CenterFrontBack, FamilyInstanceReferenceType.CenterLeftRight })
            {
                IList<Reference> refs = inst.GetReferences(rt);
                if (refs != null && refs.Count > 0) return refs[0];
            }
            return null;
        }

        public static Reference GetHorizontalReference(FamilyInstance inst, View view, bool preferTop)
        {
            if (inst == null || view == null) return null;
            Document doc = inst.Document;
            XYZ viewUp = view.UpDirection;

            GeometryElement geom = inst.get_Geometry(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = true });
            if (geom == null) return null;

            var cands = new List<(double vPos, Reference r)>();
            foreach (GeometryObject g in geom)
            {
                if (g is GeometryInstance gi)
                {
                    foreach (GeometryObject obj in gi.GetInstanceGeometry())
                    {
                        if (obj is Line ln && ln.Reference != null && Math.Abs(ln.Direction.DotProduct(viewUp)) < 0.05)
                            cands.Add((ln.GetEndPoint(0).DotProduct(viewUp), ln.Reference));
                        else if (obj is Solid s && s.Faces.Size > 0)
                        {
                            foreach (Face f in s.Faces)
                            {
                                if (f is PlanarFace pf && pf.Reference != null && Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(viewUp)) - 1.0) < 0.05)
                                    cands.Add((pf.Origin.DotProduct(viewUp), pf.Reference));
                            }
                        }
                    }
                }
            }

            if (cands.Count == 0) return null;
            cands.Sort((a, b) => a.vPos.CompareTo(b.vPos));
            Reference chosen = preferTop ? cands[cands.Count - 1].r : cands[0].r;
            return EnsureInstanceReference(doc, inst, chosen);
        }

        public static Reference GetVerticalReference(FamilyInstance inst, View view)
        {
            if (inst == null || view == null) return null;
            Document doc = inst.Document;
            XYZ viewRight = view.RightDirection;

            GeometryElement geom = inst.get_Geometry(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = true });
            if (geom == null) return null;

            XYZ locPt = (inst.Location as LocationPoint)?.Point ?? XYZ.Zero;
            double locH = locPt.DotProduct(viewRight);
            var cands = new List<(double dist, Reference r)>();

            foreach (GeometryObject g in geom)
            {
                if (g is GeometryInstance gi)
                {
                    foreach (GeometryObject obj in gi.GetInstanceGeometry())
                    {
                        if (obj is Line ln && ln.Reference != null && Math.Abs(ln.Direction.DotProduct(viewRight)) < 0.05)
                            cands.Add((Math.Abs(ln.GetEndPoint(0).DotProduct(viewRight) - locH), ln.Reference));
                        else if (obj is Solid s && s.Faces.Size > 0)
                        {
                            foreach (Face f in s.Faces)
                            {
                                if (f is PlanarFace pf && pf.Reference != null && Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(viewRight)) - 1.0) < 0.05)
                                    cands.Add((Math.Abs(pf.Origin.DotProduct(viewRight) - locH), pf.Reference));
                            }
                        }
                    }
                }
            }

            if (cands.Count == 0) return null;
            return EnsureInstanceReference(doc, inst, cands.OrderBy(c => c.dist).First().r);
        }

        public static string GetSymbolName(Element sym)
        {
            if (sym == null) return string.Empty;
            try
            {
                Parameter p = sym.get_Parameter(BuiltInParameter.SYMBOL_NAME_PARAM);
                if (p != null && p.HasValue && !string.IsNullOrEmpty(p.AsString()))
                    return p.AsString();
            }
            catch { }
            try { return sym.Name ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static double? TryParseNominalTubeHeightFt(FamilyInstance inst, string[] paramNames)
        {
            FamilySymbol sym = inst.Symbol;
            string sname = GetSymbolName(sym);
            MatchCollection matches = TubeNominalRegex.Matches(sname);
            if (matches.Count > 0 && double.TryParse(matches[matches.Count - 1].Groups[1].Value, out double valMm))
            {
                if (valMm >= 350.0 && valMm <= 1400.0)
                    return valMm * AutoDimLayoutEngine.MmToFeet;
            }

            foreach (string pName in paramNames)
            {
                Parameter p = inst.LookupParameter(pName);
                if (p == null || !p.HasValue) p = sym?.LookupParameter(pName);
                if (p != null && p.HasValue && p.StorageType == StorageType.Double)
                {
                    double v = p.AsDouble();
                    double vMm = v * AutoDimLayoutEngine.FeetToMm;
                    if (vMm >= 350.0 && vMm <= 1400.0)
                        return v;
                }
            }
            return null;
        }

        public static TubeGeomInfo GetGroutTubeInfo(FamilyInstance inst, View view, double wallVMin, double wallVMax)
        {
            Document doc = inst.Document;
            XYZ viewUp = view.UpDirection;
            double? nominalHFt = TryParseNominalTubeHeightFt(inst, new[] { "Tube Length", "Grout Tube Length", "Tube Height", "Height", "Length", "L" });

            var upFaces = new List<(double vPos, Reference r, double area)>();
            GeometryElement geom = inst.get_Geometry(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = true });
            if (geom != null)
            {
                foreach (GeometryObject g in geom)
                {
                    if (g is GeometryInstance gi)
                    {
                        foreach (GeometryObject obj in gi.GetInstanceGeometry())
                        {
                            if (obj is Solid s && s.Faces.Size > 0)
                            {
                                foreach (Face f in s.Faces)
                                {
                                    if (f is PlanarFace pf && pf.Reference != null && pf.FaceNormal.DotProduct(viewUp) > 0.95)
                                        upFaces.Add((pf.Origin.DotProduct(viewUp), pf.Reference, pf.Area));
                                }
                            }
                        }
                    }
                }
            }

            upFaces.Sort((a, b) => a.vPos.CompareTo(b.vPos));
            Reference topRef = null;
            double? topV = null;

            if (upFaces.Count > 0)
            {
                if (upFaces.Count >= 2)
                {
                    var tubeCands = upFaces.Take(upFaces.Count - 1).Where(f => f.vPos > wallVMin + 0.3).ToList();
                    if (tubeCands.Count > 0)
                    {
                        var best = nominalHFt.HasValue
                            ? tubeCands.OrderBy(f => Math.Abs(f.vPos - (wallVMin + nominalHFt.Value))).First()
                            : tubeCands.OrderByDescending(f => f.area).First();
                        topV = best.vPos;
                        topRef = best.r;
                    }
                }

                if (topRef == null)
                {
                    topV = nominalHFt.HasValue ? wallVMin + nominalHFt.Value : upFaces[0].vPos;
                    topRef = upFaces[0].r;
                }
            }

            double finalTopV = topV ?? (wallVMin + (nominalHFt ?? 1100.0 * AutoDimLayoutEngine.MmToFeet));
            double hFt = finalTopV - wallVMin;
            if (hFt < 0.5)
            {
                hFt = 1100.0 * AutoDimLayoutEngine.MmToFeet;
                finalTopV = wallVMin + hFt;
            }

            return new TubeGeomInfo
            {
                ElevFt = finalTopV,
                HeightFt = hFt,
                EdgeRef = EnsureInstanceReference(doc, inst, topRef)
            };
        }

        public static TubeGeomInfo GetVoidTubeInfo(FamilyInstance inst, View view, double wallVMin, double wallVMax)
        {
            XYZ viewUp = view.UpDirection;
            double? nominalHFt = TryParseNominalTubeHeightFt(inst, new[] { "Tube Length", "Void Tube Length", "Tube Height", "Height", "Length", "L" });
            Reference botRef = GetHorizontalReference(inst, view, preferTop: false);

            double hFt = nominalHFt ?? 1150.0 * AutoDimLayoutEngine.MmToFeet;
            BoundingBoxXYZ bb = inst.get_BoundingBox(null);
            if (bb != null && !nominalHFt.HasValue)
            {
                double vMinBb = Math.Min(new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z).DotProduct(viewUp), new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z).DotProduct(viewUp));
                double vMaxBb = Math.Max(new XYZ(bb.Min.X, bb.Min.Y, bb.Max.Z).DotProduct(viewUp), new XYZ(bb.Max.X, bb.Max.Y, bb.Max.Z).DotProduct(viewUp));
                double calcH = Math.Min(vMaxBb, wallVMax) - vMinBb;
                if (calcH > 0.5 && calcH < (wallVMax - wallVMin))
                    hFt = calcH;
            }

            return new TubeGeomInfo
            {
                ElevFt = wallVMax - hFt,
                HeightFt = hFt,
                EdgeRef = botRef
            };
        }

        public static PlateBoundaryInfo GetPlateBoundaryRefs(FamilyInstance inst, View view)
        {
            if (inst == null || view == null) return null;
            Document doc = inst.Document;
            XYZ viewRight = view.RightDirection;
            XYZ viewUp = view.UpDirection;

            GeometryElement geom = inst.get_Geometry(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = true });
            if (geom == null) return null;

            var hCands = new List<(double vPos, Reference r)>();
            var vCands = new List<(double uPos, Reference r)>();

            foreach (GeometryObject g in geom)
            {
                if (g is GeometryInstance gi)
                {
                    foreach (GeometryObject obj in gi.GetInstanceGeometry())
                    {
                        if (obj is Line ln && ln.Reference != null)
                        {
                            XYZ p = ln.GetEndPoint(0);
                            if (Math.Abs(ln.Direction.DotProduct(viewUp)) < 0.05)
                                hCands.Add((p.DotProduct(viewUp), ln.Reference));
                            else if (Math.Abs(ln.Direction.DotProduct(viewRight)) < 0.05)
                                vCands.Add((p.DotProduct(viewRight), ln.Reference));
                        }
                        else if (obj is Solid s && s.Faces.Size > 0)
                        {
                            foreach (Face f in s.Faces)
                            {
                                if (f is PlanarFace pf && pf.Reference != null)
                                {
                                    if (Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(viewUp)) - 1.0) < 0.05)
                                        hCands.Add((pf.Origin.DotProduct(viewUp), pf.Reference));
                                    else if (Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(viewRight)) - 1.0) < 0.05)
                                        vCands.Add((pf.Origin.DotProduct(viewRight), pf.Reference));
                                }
                            }
                        }
                    }
                }
            }

            Reference topRef, botRef, leftRef, rightRef;
            double? vMinFace = null, vMaxFace = null, uMinFace = null, uMaxFace = null;

            if (hCands.Count == 0 || vCands.Count == 0)
            {
                topRef = inst.GetReferences(FamilyInstanceReferenceType.Top).FirstOrDefault();
                botRef = inst.GetReferences(FamilyInstanceReferenceType.Bottom).FirstOrDefault();
                leftRef = inst.GetReferences(FamilyInstanceReferenceType.Left).FirstOrDefault();
                rightRef = inst.GetReferences(FamilyInstanceReferenceType.Right).FirstOrDefault();
            }
            else
            {
                hCands.Sort((a, b) => a.vPos.CompareTo(b.vPos));
                vCands.Sort((a, b) => a.uPos.CompareTo(b.uPos));
                botRef = hCands[0].r;
                topRef = hCands[hCands.Count - 1].r;
                leftRef = vCands[0].r;
                rightRef = vCands[vCands.Count - 1].r;
                vMinFace = hCands[0].vPos;
                vMaxFace = hCands[hCands.Count - 1].vPos;
                uMinFace = vCands[0].uPos;
                uMaxFace = vCands[vCands.Count - 1].uPos;
            }

            double uMin, uMax, vMin, vMax;
            BoundingBoxXYZ bb = inst.get_BoundingBox(null);
            if (bb != null)
            {
                XYZ[] pts =
                {
                    new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z),
                    new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z),
                    new XYZ(bb.Min.X, bb.Min.Y, bb.Max.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z),
                    new XYZ(bb.Min.X, bb.Max.Y, bb.Max.Z), new XYZ(bb.Max.X, bb.Max.Y, bb.Max.Z)
                };
                uMin = pts.Min(p => p.DotProduct(viewRight));
                uMax = pts.Max(p => p.DotProduct(viewRight));
                vMin = pts.Min(p => p.DotProduct(viewUp));
                vMax = pts.Max(p => p.DotProduct(viewUp));
            }
            else
            {
                XYZ loc = (inst.Location as LocationPoint)?.Point ?? XYZ.Zero;
                uMin = loc.DotProduct(viewRight) - 0.33;
                uMax = loc.DotProduct(viewRight) + 0.33;
                vMin = loc.DotProduct(viewUp) - 0.33;
                vMax = loc.DotProduct(viewUp) + 0.33;
            }

            if (vMinFace.HasValue && vMaxFace.HasValue && (vMaxFace.Value - vMinFace.Value) > 0.05)
            {
                vMin = vMinFace.Value;
                vMax = vMaxFace.Value;
            }
            if (uMinFace.HasValue && uMaxFace.HasValue && (uMaxFace.Value - uMinFace.Value) > 0.05)
            {
                uMin = uMinFace.Value;
                uMax = uMaxFace.Value;
            }

            return new PlateBoundaryInfo
            {
                TopRef = EnsureInstanceReference(doc, inst, topRef),
                BotRef = EnsureInstanceReference(doc, inst, botRef),
                LeftRef = EnsureInstanceReference(doc, inst, leftRef),
                RightRef = EnsureInstanceReference(doc, inst, rightRef),
                UMin = uMin,
                UMax = uMax,
                VMin = vMin,
                VMax = vMax
            };
        }

        public static List<WallOpeningRefs> GetWallOpeningsFromGeometry(Wall wall, View view)
        {
            var openings = new List<WallOpeningRefs>();
            if (wall == null || view == null) return openings;

            XYZ viewDir = view.ViewDirection;
            XYZ viewRight = view.RightDirection;
            XYZ viewUp = view.UpDirection;

            GeometryElement geom = wall.get_Geometry(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = false });
            if (geom == null) return openings;

            PlanarFace frontFace = null;
            double maxArea = 0.0;
            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid s && s.Faces.Size > 0)
                {
                    foreach (Face f in s.Faces)
                    {
                        if (f is PlanarFace pf && pf.FaceNormal.IsAlmostEqualTo(viewDir) && pf.Area > maxArea)
                        {
                            maxArea = pf.Area;
                            frontFace = pf;
                        }
                    }
                }
            }
            if (frontFace == null || frontFace.EdgeLoops.Size <= 1) return openings;

            var loopData = new List<(double minH, double maxH, double minV, double maxV, Reference leftRef, Reference rightRef, Reference botRef, Reference topRef)>();
            for (int i = 0; i < frontFace.EdgeLoops.Size; i++)
            {
                EdgeArray loop = frontFace.EdgeLoops.get_Item(i);
                Reference leftRef = null, rightRef = null, botRef = null, topRef = null;
                double minH = double.MaxValue, maxH = double.MinValue;
                double minV = double.MaxValue, maxV = double.MinValue;

                foreach (Edge e in loop)
                {
                    Curve c = e.AsCurve();
                    if (c == null) continue;
                    XYZ p0 = c.GetEndPoint(0);
                    XYZ p1 = c.GetEndPoint(1);
                    XYZ diff = p1 - p0;
                    if (diff.GetLength() < 1e-6) continue;
                    XYZ vec = diff.Normalize();
                    XYZ mid = (p0 + p1) * 0.5;

                    double u0 = p0.DotProduct(viewRight), u1 = p1.DotProduct(viewRight);
                    double v0 = p0.DotProduct(viewUp), v1 = p1.DotProduct(viewUp);
                    if (Math.Min(u0, u1) < minH) minH = Math.Min(u0, u1);
                    if (Math.Max(u0, u1) > maxH) maxH = Math.Max(u0, u1);
                    if (Math.Min(v0, v1) < minV) minV = Math.Min(v0, v1);
                    if (Math.Max(v0, v1) > maxV) maxV = Math.Max(v0, v1);

                    if (e.Reference == null) continue;
                    if (Math.Abs(Math.Abs(vec.DotProduct(viewUp)) - 1.0) < 0.02)
                    {
                        double hPos = mid.DotProduct(viewRight);
                        if (Math.Abs(hPos - minH) < 0.02 || leftRef == null) leftRef = e.Reference;
                        if (Math.Abs(hPos - maxH) < 0.02 || rightRef == null) rightRef = e.Reference;
                    }
                    else if (Math.Abs(Math.Abs(vec.DotProduct(viewRight)) - 1.0) < 0.02)
                    {
                        double vPos = mid.DotProduct(viewUp);
                        if (Math.Abs(vPos - minV) < 0.02 || botRef == null) botRef = e.Reference;
                        if (Math.Abs(vPos - maxV) < 0.02 || topRef == null) topRef = e.Reference;
                    }
                }

                // Re-resolve exact outermost edge references using finalized minH/maxH/minV/maxV
                foreach (Edge e in loop)
                {
                    if (e.Reference == null) continue;
                    Curve c = e.AsCurve();
                    if (c == null) continue;
                    XYZ p0 = c.GetEndPoint(0), p1 = c.GetEndPoint(1);
                    XYZ diff = p1 - p0;
                    if (diff.GetLength() < 1e-6) continue;
                    XYZ vec = diff.Normalize();
                    XYZ mid = (p0 + p1) * 0.5;
                    if (Math.Abs(Math.Abs(vec.DotProduct(viewUp)) - 1.0) < 0.02)
                    {
                        double hPos = mid.DotProduct(viewRight);
                        if (Math.Abs(hPos - minH) < 0.01) leftRef = e.Reference;
                        if (Math.Abs(hPos - maxH) < 0.01) rightRef = e.Reference;
                    }
                    else if (Math.Abs(Math.Abs(vec.DotProduct(viewRight)) - 1.0) < 0.02)
                    {
                        double vPos = mid.DotProduct(viewUp);
                        if (Math.Abs(vPos - minV) < 0.01) botRef = e.Reference;
                        if (Math.Abs(vPos - maxV) < 0.01) topRef = e.Reference;
                    }
                }

                if (maxH > minH && maxV > minV)
                    loopData.Add((minH, maxH, minV, maxV, leftRef, rightRef, botRef, topRef));
            }

            const double containTol = 0.01; // ~3 mm
            for (int i = 0; i < loopData.Count; i++)
            {
                var li = loopData[i];
                bool isInnerHole = false;
                for (int j = 0; j < loopData.Count; j++)
                {
                    if (i == j) continue;
                    var lj = loopData[j];
                    if (li.minH > lj.minH + containTol && li.maxH < lj.maxH - containTol &&
                        li.minV > lj.minV + containTol && li.maxV < lj.maxV - containTol)
                    {
                        isInnerHole = true;
                        break;
                    }
                }

                if (isInnerHole && li.leftRef != null && li.rightRef != null && li.topRef != null && li.botRef != null)
                {
                    double wMm = (li.maxH - li.minH) * 304.8;
                    double hMm = (li.maxV - li.minV) * 304.8;
                    if (Math.Min(wMm, hMm) <= 120.0)
                        continue;

                    openings.Add(new WallOpeningRefs
                    {
                        LeftRef = li.leftRef,
                        RightRef = li.rightRef,
                        BottomRef = li.botRef,
                        TopRef = li.topRef,
                        CenterH = 0.5 * (li.minH + li.maxH),
                        CenterV = 0.5 * (li.minV + li.maxV)
                    });
                }
            }

            return openings;
        }

        /// <summary>
        /// Detects Dummy Joint reveal grooves on BOTH Front (NF) and Back (FF) main planar faces of a wall,
        /// returning their exact outer edge (:LINEAR) and end-cap (:SURFACE / :LINEAR) references.
        /// Works for both hosted WallSweep Reveals ("HPCE - Dummy Joint") and shallow narrow groove cuts.
        /// </summary>
        public static List<WallDummyJointRefs> GetWallDummyJoints(Wall wall, View view)
        {
            var results = new List<WallDummyJointRefs>();
            if (wall == null || view == null) return results;

            Document doc = wall.Document;
            XYZ viewDir = view.ViewDirection;
            XYZ viewRight = view.RightDirection;
            XYZ viewUp = view.UpDirection;

            GeometryElement geom = wall.get_Geometry(new Options
            {
                View = view,
                ComputeReferences = true,
                IncludeNonVisibleObjects = false
            });
            if (geom == null) return results;

            // Collect all PlanarFaces from wall solids
            var allFaces = new List<PlanarFace>();
            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid s && s.Faces.Size > 0)
                {
                    foreach (Face f in s.Faces)
                    {
                        if (f is PlanarFace pf) allFaces.Add(pf);
                    }
                }
            }
            if (allFaces.Count == 0) return results;

            // Find the largest Front (NF, normal ~ +viewDir) and Back (FF, normal ~ -viewDir) planar faces
            PlanarFace frontMain = allFaces
                .Where(pf => pf.FaceNormal.DotProduct(viewDir) > 0.9)
                .OrderByDescending(pf => pf.Area)
                .FirstOrDefault();
            PlanarFace backMain = allFaces
                .Where(pf => pf.FaceNormal.DotProduct(viewDir) < -0.9)
                .OrderByDescending(pf => pf.Area)
                .FirstOrDefault();

            // Pre-index end-cap faces perpendicular to viewUp / viewRight (for exact :SURFACE refs on setbacks)
            var capFaces = new List<(PlanarFace pf, double minU, double maxU, double minV, double maxV, double dotUp, double dotRight)>();
            foreach (PlanarFace pf in allFaces)
            {
                double dUp = pf.FaceNormal.DotProduct(viewUp);
                double dRight = pf.FaceNormal.DotProduct(viewRight);
                if (Math.Abs(dUp) < 0.9 && Math.Abs(dRight) < 0.9) continue;
                if (pf.Reference == null) continue;

                double fMinU = double.MaxValue, fMaxU = double.MinValue;
                double fMinV = double.MaxValue, fMaxV = double.MinValue;
                foreach (EdgeArray lp in pf.EdgeLoops)
                {
                    foreach (Edge e in lp)
                    {
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        for (int k = 0; k <= 1; k++)
                        {
                            XYZ pt = c.GetEndPoint(k);
                            double u = pt.DotProduct(viewRight);
                            double v = pt.DotProduct(viewUp);
                            if (u < fMinU) fMinU = u;
                            if (u > fMaxU) fMaxU = u;
                            if (v < fMinV) fMinV = v;
                            if (v > fMaxV) fMaxV = v;
                        }
                    }
                }
                if (fMaxU >= fMinU && fMaxV >= fMinV)
                    capFaces.Add((pf, fMinU, fMaxU, fMinV, fMaxV, dUp, dRight));
            }

            // Collect inner loops of both main faces
            List<(double minU, double maxU, double minV, double maxV, Reference leftRef, Reference rightRef, Reference botRef, Reference topRef)> ExtractInnerLoops(PlanarFace face)
            {
                var inner = new List<(double, double, double, double, Reference, Reference, Reference, Reference)>();
                if (face == null || face.EdgeLoops.Size <= 1) return inner;

                var loops = new List<(double minU, double maxU, double minV, double maxV, EdgeArray edges)>();
                for (int i = 0; i < face.EdgeLoops.Size; i++)
                {
                    EdgeArray ea = face.EdgeLoops.get_Item(i);
                    double minU = double.MaxValue, maxU = double.MinValue;
                    double minV = double.MaxValue, maxV = double.MinValue;
                    foreach (Edge e in ea)
                    {
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        for (int k = 0; k <= 1; k++)
                        {
                            XYZ pt = c.GetEndPoint(k);
                            double u = pt.DotProduct(viewRight);
                            double v = pt.DotProduct(viewUp);
                            if (u < minU) minU = u;
                            if (u > maxU) maxU = u;
                            if (v < minV) minV = v;
                            if (v > maxV) maxV = v;
                        }
                    }
                    if (maxU > minU && maxV > minV)
                        loops.Add((minU, maxU, minV, maxV, ea));
                }

                const double containTol = 0.005; // ~1.5 mm
                for (int i = 0; i < loops.Count; i++)
                {
                    var li = loops[i];
                    bool isInner = false;
                    for (int j = 0; j < loops.Count; j++)
                    {
                        if (i == j) continue;
                        var lj = loops[j];
                        if (li.minU > lj.minU + containTol && li.maxU < lj.maxU - containTol &&
                            li.minV > lj.minV + containTol && li.maxV < lj.maxV - containTol)
                        {
                            isInner = true;
                            break;
                        }
                    }
                    if (!isInner) continue;

                    Reference leftRef = null, rightRef = null, botRef = null, topRef = null;
                    foreach (Edge e in li.edges)
                    {
                        if (e.Reference == null) continue;
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        XYZ p0 = c.GetEndPoint(0), p1 = c.GetEndPoint(1);
                        XYZ diff = p1 - p0;
                        if (diff.GetLength() < 1e-6) continue;
                        XYZ vec = diff.Normalize();
                        XYZ mid = (p0 + p1) * 0.5;

                        if (Math.Abs(Math.Abs(vec.DotProduct(viewUp)) - 1.0) < 0.02)
                        {
                            double u = mid.DotProduct(viewRight);
                            if (Math.Abs(u - li.minU) < 0.01) leftRef = e.Reference;
                            if (Math.Abs(u - li.maxU) < 0.01) rightRef = e.Reference;
                        }
                        else if (Math.Abs(Math.Abs(vec.DotProduct(viewRight)) - 1.0) < 0.02)
                        {
                            double v = mid.DotProduct(viewUp);
                            if (Math.Abs(v - li.minV) < 0.01) botRef = e.Reference;
                            if (Math.Abs(v - li.maxV) < 0.01) topRef = e.Reference;
                        }
                    }

                    inner.Add((li.minU, li.maxU, li.minV, li.maxV, leftRef, rightRef, botRef, topRef));
                }

                return inner;
            }

            var frontInners = ExtractInnerLoops(frontMain);
            var backInners = ExtractInnerLoops(backMain);

            bool MatchesOppositeHole(double minU, double maxU, double minV, double maxV,
                List<(double minU, double maxU, double minV, double maxV, Reference, Reference, Reference, Reference)> oppList)
            {
                const double tol = 0.02; // ~6 mm
                return oppList.Any(o =>
                    Math.Abs(o.minU - minU) < tol && Math.Abs(o.maxU - maxU) < tol &&
                    Math.Abs(o.minV - minV) < tol && Math.Abs(o.maxV - maxV) < tol);
            }

            void CollectFromFace(
                List<(double minU, double maxU, double minV, double maxV, Reference leftRef, Reference rightRef, Reference botRef, Reference topRef)> inners,
                List<(double minU, double maxU, double minV, double maxV, Reference, Reference, Reference, Reference)> oppInners,
                string faceSide)
            {
                foreach (var lp in inners)
                {
                    // Skip true through-wall openings (identical hole on both front and back faces)
                    if (MatchesOppositeHole(lp.minU, lp.maxU, lp.minV, lp.maxV, oppInners))
                        continue;

                    double wMm = (lp.maxU - lp.minU) * 304.8;
                    double hMm = (lp.maxV - lp.minV) * 304.8;

                    bool isVerticalDj = wMm >= 8.0 && wMm <= 120.0 && hMm >= 200.0 && hMm > wMm * 2.5;
                    bool isHorizDj = hMm >= 8.0 && hMm <= 120.0 && wMm >= 200.0 && wMm > hMm * 2.5;
                    if (!isVerticalDj && !isHorizDj)
                        continue;

                    // Prefer exact end-cap PlanarFace (:SURFACE) references for Top/Bottom (vertical DJ) or Left/Right (horizontal DJ)
                    Reference botRef = lp.botRef;
                    Reference topRef = lp.topRef;
                    Reference leftRef = lp.leftRef;
                    Reference rightRef = lp.rightRef;

                    const double posTol = 0.015; // ~4.5 mm
                    if (isVerticalDj)
                    {
                        var botCap = capFaces.FirstOrDefault(cf =>
                            Math.Abs(cf.dotUp) > 0.9 &&
                            Math.Abs(cf.minV - lp.minV) < posTol && Math.Abs(cf.maxV - lp.minV) < posTol &&
                            cf.minU >= lp.minU - posTol && cf.maxU <= lp.maxU + posTol);
                        if (botCap.pf != null) botRef = botCap.pf.Reference;

                        var topCap = capFaces.FirstOrDefault(cf =>
                            Math.Abs(cf.dotUp) > 0.9 &&
                            Math.Abs(cf.minV - lp.maxV) < posTol && Math.Abs(cf.maxV - lp.maxV) < posTol &&
                            cf.minU >= lp.minU - posTol && cf.maxU <= lp.maxU + posTol);
                        if (topCap.pf != null) topRef = topCap.pf.Reference;
                    }
                    else
                    {
                        var leftCap = capFaces.FirstOrDefault(cf =>
                            Math.Abs(cf.dotRight) > 0.9 &&
                            Math.Abs(cf.minU - lp.minU) < posTol && Math.Abs(cf.maxU - lp.minU) < posTol &&
                            cf.minV >= lp.minV - posTol && cf.maxV <= lp.maxV + posTol);
                        if (leftCap.pf != null) leftRef = leftCap.pf.Reference;

                        var rightCap = capFaces.FirstOrDefault(cf =>
                            Math.Abs(cf.dotRight) > 0.9 &&
                            Math.Abs(cf.minU - lp.maxU) < posTol && Math.Abs(cf.maxU - lp.maxU) < posTol &&
                            cf.minV >= lp.minV - posTol && cf.maxV <= lp.maxV + posTol);
                        if (rightCap.pf != null) rightRef = rightCap.pf.Reference;
                    }

                    results.Add(new WallDummyJointRefs
                    {
                        LeftRef = leftRef,
                        RightRef = rightRef,
                        BottomRef = botRef,
                        TopRef = topRef,
                        MinU = lp.minU,
                        MaxU = lp.maxU,
                        MinV = lp.minV,
                        MaxV = lp.maxV,
                        IsVertical = isVerticalDj,
                        FaceSide = faceSide
                    });
                }
            }

            CollectFromFace(frontInners, backInners, "NF");
            CollectFromFace(backInners, frontInners, "FF");

            // ALSO detect full-span edge-to-edge Dummy Joints (e.g. horizontal 24 mm V-grooves on TL5-CP010 FF
            // or full-height vertical grooves) that split a main planar face into multiple disjoint OUTER loops!
            void CollectEdgeToEdgeGaps(PlanarFace face, string faceSide)
            {
                if (face == null || face.EdgeLoops.Size <= 1) return;

                var loops = new List<(double minU, double maxU, double minV, double maxV, EdgeArray edges)>();
                for (int i = 0; i < face.EdgeLoops.Size; i++)
                {
                    EdgeArray ea = face.EdgeLoops.get_Item(i);
                    double minU = double.MaxValue, maxU = double.MinValue;
                    double minV = double.MaxValue, maxV = double.MinValue;
                    foreach (Edge e in ea)
                    {
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        for (int k = 0; k <= 1; k++)
                        {
                            XYZ pt = c.GetEndPoint(k);
                            double u = pt.DotProduct(viewRight);
                            double v = pt.DotProduct(viewUp);
                            if (u < minU) minU = u;
                            if (u > maxU) maxU = u;
                            if (v < minV) minV = v;
                            if (v > maxV) maxV = v;
                        }
                    }
                    if (maxU > minU && maxV > minV)
                        loops.Add((minU, maxU, minV, maxV, ea));
                }

                // Keep only OUTER islands (not strictly contained inside another loop of the same face)
                const double cTol = 0.005;
                var outers = new List<(double minU, double maxU, double minV, double maxV, EdgeArray edges)>();
                for (int i = 0; i < loops.Count; i++)
                {
                    var li = loops[i];
                    bool isInner = false;
                    for (int j = 0; j < loops.Count; j++)
                    {
                        if (i == j) continue;
                        var lj = loops[j];
                        if (li.minU > lj.minU + cTol && li.maxU < lj.maxU - cTol &&
                            li.minV > lj.minV + cTol && li.maxV < lj.maxV - cTol)
                        {
                            isInner = true;
                            break;
                        }
                    }
                    if (!isInner) outers.Add(li);
                }
                if (outers.Count <= 1) return;

                Reference FindEdgeAtV(EdgeArray ea, double targetV)
                {
                    foreach (Edge e in ea)
                    {
                        if (e.Reference == null) continue;
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        XYZ diff = c.GetEndPoint(1) - c.GetEndPoint(0);
                        if (diff.GetLength() < 1e-4) continue;
                        if (Math.Abs(Math.Abs(diff.Normalize().DotProduct(viewRight)) - 1.0) < 0.02)
                        {
                            double mv = 0.5 * (c.GetEndPoint(0) + c.GetEndPoint(1)).DotProduct(viewUp);
                            if (Math.Abs(mv - targetV) < 0.01) return e.Reference;
                        }
                    }
                    return null;
                }

                Reference FindEdgeAtU(EdgeArray ea, double targetU)
                {
                    foreach (Edge e in ea)
                    {
                        if (e.Reference == null) continue;
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        XYZ diff = c.GetEndPoint(1) - c.GetEndPoint(0);
                        if (diff.GetLength() < 1e-4) continue;
                        if (Math.Abs(Math.Abs(diff.Normalize().DotProduct(viewUp)) - 1.0) < 0.02)
                        {
                            double mu = 0.5 * (c.GetEndPoint(0) + c.GetEndPoint(1)).DotProduct(viewRight);
                            if (Math.Abs(mu - targetU) < 0.01) return e.Reference;
                        }
                    }
                    return null;
                }

                // 1) Horizontal edge-to-edge gaps (8..80 mm vertical gap between vertically stacked outer islands)
                var byV = outers.OrderBy(o => o.minV).ToList();
                for (int i = 0; i < byV.Count - 1; i++)
                {
                    var lo = byV[i];
                    var hi = byV[i + 1];
                    double gapMm = (hi.minV - lo.maxV) * 304.8;
                    double overlapUMm = (Math.Min(lo.maxU, hi.maxU) - Math.Max(lo.minU, hi.minU)) * 304.8;
                    if (gapMm >= 8.0 && gapMm <= 80.0 && overlapUMm >= 200.0)
                    {
                        Reference botRef = FindEdgeAtV(lo.edges, lo.maxV);
                        Reference topRef = FindEdgeAtV(hi.edges, hi.minV);
                        if (botRef != null && topRef != null &&
                            !results.Any(r => !r.IsVertical && Math.Abs(r.MinV - lo.maxV) < 0.02))
                        {
                            results.Add(new WallDummyJointRefs
                            {
                                BottomRef = botRef,
                                TopRef = topRef,
                                MinU = Math.Max(lo.minU, hi.minU),
                                MaxU = Math.Min(lo.maxU, hi.maxU),
                                MinV = lo.maxV,
                                MaxV = hi.minV,
                                IsVertical = false,
                                FaceSide = faceSide
                            });
                        }
                    }
                }

                // 2) Vertical edge-to-edge gaps (8..80 mm horizontal gap between side-by-side outer islands)
                var byU = outers.OrderBy(o => o.minU).ToList();
                for (int i = 0; i < byU.Count - 1; i++)
                {
                    var lf = byU[i];
                    var rt = byU[i + 1];
                    double gapMm = (rt.minU - lf.maxU) * 304.8;
                    double overlapVMm = (Math.Min(lf.maxV, rt.maxV) - Math.Max(lf.minV, rt.minV)) * 304.8;
                    if (gapMm >= 8.0 && gapMm <= 80.0 && overlapVMm >= 200.0)
                    {
                        Reference leftRef = FindEdgeAtU(lf.edges, lf.maxU);
                        Reference rightRef = FindEdgeAtU(rt.edges, rt.minU);
                        if (leftRef != null && rightRef != null &&
                            !results.Any(r => r.IsVertical && Math.Abs(r.MinU - lf.maxU) < 0.02))
                        {
                            results.Add(new WallDummyJointRefs
                            {
                                LeftRef = leftRef,
                                RightRef = rightRef,
                                MinU = lf.maxU,
                                MaxU = rt.minU,
                                MinV = Math.Max(lf.minV, rt.minV),
                                MaxV = Math.Min(lf.maxV, rt.maxV),
                                IsVertical = true,
                                FaceSide = faceSide
                            });
                        }
                    }
                }
            }

            CollectEdgeToEdgeGaps(frontMain, "NF");
            CollectEdgeToEdgeGaps(backMain, "FF");

            return results.OrderBy(d => d.IsVertical ? d.MinU : d.MinV).ToList();
        }

        /// <summary>
        /// Detects horizontal precast wall recesses (rebates) cut into the Front (NF) or Back (FF) face,
        /// returning exact Top &amp; Bottom step PlanarFace (:SURFACE) references for vertical dimensioning.
        /// </summary>
        public static List<WallRecessRefs> GetWallHorizontalRecesses(Wall wall, View view)
        {
            var results = new List<WallRecessRefs>();
            if (wall == null || view == null) return results;

            XYZ viewDir = view.ViewDirection;
            XYZ viewRight = view.RightDirection;
            XYZ viewUp = view.UpDirection;

            GeometryElement geom = wall.get_Geometry(new Options
            {
                View = view,
                ComputeReferences = true,
                IncludeNonVisibleObjects = false
            });
            if (geom == null) return results;

            var allFaces = new List<PlanarFace>();
            double wallMinD = double.MaxValue, wallMaxD = double.MinValue;
            double wallMinU = double.MaxValue, wallMaxU = double.MinValue;
            double wallMinV = double.MaxValue, wallMaxV = double.MinValue;

            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid s && s.Faces.Size > 0)
                {
                    foreach (Face f in s.Faces)
                    {
                        if (!(f is PlanarFace pf)) continue;
                        allFaces.Add(pf);
                        foreach (EdgeArray lp in pf.EdgeLoops)
                        {
                            foreach (Edge e in lp)
                            {
                                Curve c = e.AsCurve();
                                if (c == null) continue;
                                for (int k = 0; k <= 1; k++)
                                {
                                    XYZ pt = c.GetEndPoint(k);
                                    double d = pt.DotProduct(viewDir);
                                    double u = pt.DotProduct(viewRight);
                                    double v = pt.DotProduct(viewUp);
                                    if (d < wallMinD) wallMinD = d;
                                    if (d > wallMaxD) wallMaxD = d;
                                    if (u < wallMinU) wallMinU = u;
                                    if (u > wallMaxU) wallMaxU = u;
                                    if (v < wallMinV) wallMinV = v;
                                    if (v > wallMaxV) wallMaxV = v;
                                }
                            }
                        }
                    }
                }
            }

            if (allFaces.Count == 0 || wallMaxD <= wallMinD || wallMaxU <= wallMinU)
                return results;

            double wallWidthMm = (wallMaxU - wallMinU) * 304.8;
            double depthTolFt = 5.0 / 304.8; // 5 mm

            // Index horizontal step faces (normal ~ +/- viewUp)
            var horizFaces = new List<(PlanarFace pf, double minU, double maxU, double vPos, double dotUp)>();
            foreach (PlanarFace pf in allFaces)
            {
                if (pf.Reference == null) continue;
                double dUp = pf.FaceNormal.DotProduct(viewUp);
                if (Math.Abs(dUp) < 0.9) continue;

                double fMinU = double.MaxValue, fMaxU = double.MinValue;
                foreach (EdgeArray lp in pf.EdgeLoops)
                {
                    foreach (Edge e in lp)
                    {
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        for (int k = 0; k <= 1; k++)
                        {
                            double u = c.GetEndPoint(k).DotProduct(viewRight);
                            if (u < fMinU) fMinU = u;
                            if (u > fMaxU) fMaxU = u;
                        }
                    }
                }
                if (fMaxU > fMinU)
                    horizFaces.Add((pf, fMinU, fMaxU, pf.Origin.DotProduct(viewUp), dUp));
            }

            // Find recessed faces parallel to viewDir strictly between wallMinD and wallMaxD
            foreach (PlanarFace pf in allFaces)
            {
                double dNorm = pf.FaceNormal.DotProduct(viewDir);
                if (Math.Abs(dNorm) < 0.9) continue;

                double faceD = pf.Origin.DotProduct(viewDir);
                if (faceD <= wallMinD + depthTolFt || faceD >= wallMaxD - depthTolFt)
                    continue;

                double fMinU = double.MaxValue, fMaxU = double.MinValue;
                double fMinV = double.MaxValue, fMaxV = double.MinValue;
                Reference fallbackBotEdge = null, fallbackTopEdge = null;

                foreach (EdgeArray lp in pf.EdgeLoops)
                {
                    foreach (Edge e in lp)
                    {
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        XYZ p0 = c.GetEndPoint(0), p1 = c.GetEndPoint(1);
                        double u0 = p0.DotProduct(viewRight), u1 = p1.DotProduct(viewRight);
                        double v0 = p0.DotProduct(viewUp), v1 = p1.DotProduct(viewUp);
                        if (Math.Min(u0, u1) < fMinU) fMinU = Math.Min(u0, u1);
                        if (Math.Max(u0, u1) > fMaxU) fMaxU = Math.Max(u0, u1);
                        if (Math.Min(v0, v1) < fMinV) fMinV = Math.Min(v0, v1);
                        if (Math.Max(v0, v1) > fMaxV) fMaxV = Math.Max(v0, v1);
                    }
                }

                double wMm = (fMaxU - fMinU) * 304.8;
                double hMm = (fMaxV - fMinV) * 304.8;

                // Horizontal slab recess filter: wide (>= max(300mm, 40% wallW)), height 60..800 mm
                if (wMm < Math.Max(300.0, 0.4 * wallWidthMm)) continue;
                if (hMm < 60.0 || hMm > 800.0) continue;

                // Deduplicate same V-band
                if (results.Any(r => Math.Abs(r.MinV - fMinV) < 0.03 && Math.Abs(r.MaxV - fMaxV) < 0.03))
                    continue;

                // Resolve horizontal step faces (:SURFACE) at fMinV (n = +viewUp) and fMaxV (n = -viewUp)
                const double vTol = 0.015; // ~4.5 mm
                var botStep = horizFaces
                    .Where(hf => hf.dotUp > 0.9 && Math.Abs(hf.vPos - fMinV) < vTol && hf.maxU > fMinU + 0.1 && hf.minU < fMaxU - 0.1)
                    .OrderByDescending(hf => hf.maxU - hf.minU)
                    .FirstOrDefault();
                var topStep = horizFaces
                    .Where(hf => hf.dotUp < -0.9 && Math.Abs(hf.vPos - fMaxV) < vTol && hf.maxU > fMinU + 0.1 && hf.minU < fMaxU - 0.1)
                    .OrderByDescending(hf => hf.maxU - hf.minU)
                    .FirstOrDefault();

                foreach (EdgeArray lp in pf.EdgeLoops)
                {
                    foreach (Edge e in lp)
                    {
                        if (e.Reference == null) continue;
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        XYZ diff = c.GetEndPoint(1) - c.GetEndPoint(0);
                        if (diff.GetLength() < 0.1) continue;
                        if (Math.Abs(Math.Abs(diff.Normalize().DotProduct(viewRight)) - 1.0) < 0.02)
                        {
                            double mv = 0.5 * (c.GetEndPoint(0) + c.GetEndPoint(1)).DotProduct(viewUp);
                            if (Math.Abs(mv - fMinV) < vTol) fallbackBotEdge = e.Reference;
                            if (Math.Abs(mv - fMaxV) < vTol) fallbackTopEdge = e.Reference;
                        }
                    }
                }

                Reference botRef = botStep.pf?.Reference ?? fallbackBotEdge;
                Reference topRef = topStep.pf?.Reference ?? fallbackTopEdge;
                if (botRef == null || topRef == null) continue;

                string faceSide = dNorm > 0 ? "NF" : "FF";
                double depthMm = dNorm > 0 ? (wallMaxD - faceD) * 304.8 : (faceD - wallMinD) * 304.8;

                results.Add(new WallRecessRefs
                {
                    BottomRef = botRef,
                    TopRef = topRef,
                    MinU = fMinU,
                    MaxU = fMaxU,
                    MinV = fMinV,
                    MaxV = fMaxV,
                    DepthMm = depthMm,
                    FaceSide = faceSide
                });
            }

            return results.OrderBy(r => r.MinV).ToList();
        }
    }
}
