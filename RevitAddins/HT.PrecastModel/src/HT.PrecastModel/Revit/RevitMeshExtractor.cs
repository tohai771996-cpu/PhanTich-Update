using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;

namespace HT.PrecastModel.Revit
{
    public enum PrecastComponentKind
    {
        Grout,
        Void,
        TopLifter,
        EdgeLifter,
        FaceLifter,
        Ferrule,
        Bracing
    }

    public sealed class SelectableWallFace
    {
        public int FaceIndex { get; set; }
        public WallFaceKind Kind { get; set; }
        public string Label { get; set; }
        public bool IsSideFace { get; set; }
        public bool IsCurved { get; set; }
        public bool IsRebateFace { get; set; }
        public double AreaSqFt { get; set; }
        public double FaceStartSMm { get; set; }
        public double HostLengthMm { get; set; }
        public double MinZFt { get; set; }
        public double MaxZFt { get; set; }
        public double FaceHeightMm => Math.Max(0.0, (MaxZFt - MinZFt) * PrecastCalculator.MmPerFoot);
        public double CenterZFt => 0.5 * (MinZFt + MaxZFt);
        public string DisplayLabel => $"{Label}  [L={HostLengthMm:0} × H={FaceHeightMm:0} mm]";
        public CurvedArcSpec? CurvedArc { get; set; }

        public Reference FaceRef { get; set; }
        public Face RevitFace { get; set; }
        public XYZ FaceNormal { get; set; }
        public XYZ FaceOrigin { get; set; }
        public Vec3 LocalCenterMeters { get; set; }
        public Vec3 LocalNormal { get; set; }
        public MeshPartData LocalMesh { get; set; }

        /// <summary>
        /// Evaluates an exact 3D placement point, local face normal, and horizontal tangent along P0->P1
        /// at surface distance sMm in [0..HostLengthMm] and elevation zWorldFt.
        /// Works uniformly for BOTH flat PlanarFace and curved CylindricalFace!
        /// </summary>
        public (XYZ placePt, XYZ localNormal, XYZ localTangent) EvaluateAt(
            double sMm,
            double zWorldFt,
            XYZ wallP0,
            XYZ wallStraightDir)
        {
            if (IsCurved && CurvedArc.HasValue)
            {
                SurfaceEvalPoint ev = CurvedWallMath.EvaluateOnCylinder(CurvedArc.Value, sMm, zWorldFt);
                var pt = new XYZ(ev.PointWorldFt.X, ev.PointWorldFt.Y, ev.PointWorldFt.Z);
                var n = new XYZ(ev.NormalWorld.X, ev.NormalWorld.Y, ev.NormalWorld.Z).Normalize();
                var tan = new XYZ(ev.TangentAlongWallWorld.X, ev.TangentAlongWallWorld.Y, ev.TangentAlongWallWorld.Z).Normalize();

                // Verify/snap onto actual Revit CylindricalFace if within small tolerance
                if (RevitFace != null)
                {
                    try
                    {
                        IntersectionResult proj = RevitFace.Project(pt);
                        if (proj?.XYZPoint != null && proj.Distance < 0.05)
                        {
                            pt = proj.XYZPoint;
                            XYZ fn = RevitFace.ComputeNormal(proj.UVPoint);
                            if (fn != null && fn.GetLength() > 1e-6)
                                n = fn.Normalize();
                        }
                    }
                    catch
                    {
                        // Analytical cylinder point is already exact to 0.0mm
                    }
                }

                return (pt, n, tan);
            }

            // Straight PlanarFace evaluation (sMm is local to this face [0..HostLengthMm])
            double globalSMm = FaceStartSMm + sMm;
            XYZ raw = wallP0 + wallStraightDir.Multiply(PrecastCalculator.MmToFt(globalSMm));
            XYZ ptZ = new XYZ(raw.X, raw.Y, zWorldFt);
            XYZ placePt = GeometryHelper.ProjectPointOnFace(ptZ, FaceNormal, FaceOrigin);
            return (placePt, FaceNormal, wallStraightDir);
        }
    }

    public sealed class WallPreviewContext
    {
        public WallLocalFrame Frame { get; set; }
        public WallMetrics Metrics { get; set; }
        public bool IsCurvedWall { get; set; }
        public double WallArcRadiusMm { get; set; }
        public double WallArcSweepDeg { get; set; }

        public XYZ P0 { get; set; }
        public XYZ P1 { get; set; }
        public XYZ Dir { get; set; }

        public Reference InteriorFaceRef { get; set; }
        public XYZ InteriorFaceNormal { get; set; }
        public XYZ InteriorFaceOrigin { get; set; }
        public Reference ExteriorFaceRef { get; set; }
        public XYZ ExteriorFaceNormal { get; set; }
        public XYZ ExteriorFaceOrigin { get; set; }
        public Reference EdgeFaceRef { get; set; }
        public XYZ EdgeFaceNormal { get; set; }
        public XYZ EdgeFaceOrigin { get; set; }

        public double? RecessCenterZFt { get; set; }
        public MeshGroupData WallMesh { get; set; }
        public MeshGroupData RecessMesh { get; set; }
        public List<SelectableWallFace> SelectableFaces { get; } = new List<SelectableWallFace>();
        public SelectableWallFace DetectedRebateFace { get; set; }

        public SelectableWallFace FindDefaultFaceForMode(HostFaceMode mode)
        {
            if (SelectableFaces.Count == 0)
                return null;

            switch (mode)
            {
                case HostFaceMode.FrontInteriorFace:
                    return SelectableFaces
                        .Where(f => f.Kind == WallFaceKind.FrontInterior && !f.IsRebateFace)
                        .OrderByDescending(f => f.AreaSqFt)
                        .FirstOrDefault()
                        ?? SelectableFaces.Where(f => f.Kind == WallFaceKind.FrontInterior).OrderByDescending(f => f.AreaSqFt).FirstOrDefault()
                        ?? SelectableFaces[0];

                case HostFaceMode.BackExteriorFace:
                    return SelectableFaces
                        .Where(f => f.Kind == WallFaceKind.BackExterior && !f.IsRebateFace)
                        .OrderByDescending(f => f.AreaSqFt)
                        .FirstOrDefault()
                        ?? SelectableFaces.Where(f => f.Kind == WallFaceKind.BackExterior).OrderByDescending(f => f.AreaSqFt).FirstOrDefault()
                        ?? SelectableFaces[0];

                case HostFaceMode.EdgeTopBottomFace:
                    return SelectableFaces
                        .Where(f => !f.IsSideFace)
                        .OrderByDescending(f => f.AreaSqFt)
                        .FirstOrDefault() ?? SelectableFaces[0];

                default:
                    return SelectableFaces[0];
            }
        }

        public SelectableWallFace FindBestRebateFaceForSide(SelectableWallFace activeSideFace)
        {
            var candidates = SelectableFaces
                .Where(f => f.IsSideFace && f.IsRebateFace)
                .ToList();

            if (RecessCenterZFt.HasValue)
            {
                double rz = RecessCenterZFt.Value;
                var zMatched = candidates
                    .Where(f => rz >= f.MinZFt - 0.05 && rz <= f.MaxZFt + 0.05)
                    .ToList();
                if (zMatched.Count > 0)
                    candidates = zMatched;
            }

            if (candidates.Count == 0)
                return null;

            if (activeSideFace != null && activeSideFace.IsSideFace)
            {
                var sameSide = candidates
                    .Where(f => f.Kind == activeSideFace.Kind)
                    .OrderByDescending(f => f.AreaSqFt)
                    .FirstOrDefault();
                if (sameSide != null)
                    return sameSide;
            }

            return candidates.OrderByDescending(f => f.AreaSqFt).FirstOrDefault();
        }

        /// <summary>
        /// Resolves the default host face for Ferrules: prefers a detected Rebate face on the wall
        /// (even without picking a Recess element), otherwise falls back to the active main Host face.
        /// </summary>
        public SelectableWallFace FindDefaultFerruleFace(SelectableWallFace activeHostFace)
        {
            return FindBestRebateFaceForSide(activeHostFace)
                ?? DetectedRebateFace
                ?? activeHostFace
                ?? FindDefaultFaceForMode(HostFaceMode.FrontInteriorFace);
        }
    }

    /// <summary>
    /// Extracts real triangulated 3D meshes and selectable PlanarFace + CylindricalFace hosts
    /// from Revit Walls, Recesses, and FamilySymbols, caching per symbol for 60fps preview.
    /// </summary>
    public sealed class RevitMeshExtractor
    {
        private const double TriangulationLod = 0.45;
        private readonly Document _doc;
        private readonly Dictionary<long, MeshGroupData> _symbolCache = new Dictionary<long, MeshGroupData>();
        private Dictionary<long, FamilyInstance> _sampleInstancesByTypeId;

        public RevitMeshExtractor(Document doc)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        }

        public WallPreviewContext ExtractWallContext(Element targetWall, Element targetRecess)
        {
            WallMetrics metrics = GeometryHelper.ExtractWallMetrics(targetWall, targetRecess);
            var locCurve = (LocationCurve)targetWall.Location;
            Curve wallCurve = locCurve.Curve;
            XYZ p0 = wallCurve.GetEndPoint(0);
            XYZ p1 = wallCurve.GetEndPoint(1);
            XYZ dir = (p1 - p0).Normalize();

            bool isCurved = wallCurve is Arc;
            Arc wallArc = wallCurve as Arc;
            double wallArcRadiusMm = 0;
            double wallArcSweepDeg = 0;
            double wallArcStartRad = 0;
            double wallArcSweepRad = 0;
            Vec3 wallArcCenterFt = default;

            if (wallArc != null)
            {
                XYZ mid = wallArc.Evaluate(0.5, true);
                wallArcCenterFt = new Vec3(wallArc.Center.X, wallArc.Center.Y, wallArc.Center.Z);
                var (startRad, sweepRad) = CurvedWallMath.ComputeStartAndSignedSweep(
                    wallArcCenterFt,
                    new Vec3(p0.X, p0.Y, p0.Z),
                    new Vec3(mid.X, mid.Y, mid.Z),
                    new Vec3(p1.X, p1.Y, p1.Z));
                wallArcStartRad = startRad;
                wallArcSweepRad = sweepRad;
                wallArcRadiusMm = wallArc.Radius * PrecastCalculator.MmPerFoot;
                wallArcSweepDeg = Math.Abs(sweepRad) * 180.0 / Math.PI;
            }

            Reference intRef = null;
            XYZ intNormal = new XYZ(-dir.Y, dir.X, 0).Normalize();
            XYZ intOrigin = p0;
            Reference extRef = null;
            XYZ extNormal = -intNormal;
            XYZ extOrigin = p0;
            Reference edgeRef = null;
            XYZ edgeNormal = dir;
            XYZ edgeOrigin = p0;

            if (targetWall is HostObject hostObj)
            {
                IList<Reference> intRefs = HostObjectUtils.GetSideFaces(hostObj, ShellLayerType.Interior);
                if (intRefs != null && intRefs.Count > 0)
                {
                    intRef = intRefs[0];
                    if (TryGetFaceCenterAndNormal(targetWall.GetGeometryObjectFromReference(intRef) as Face, out XYZ pt, out XYZ nm))
                    {
                        intOrigin = pt;
                        intNormal = nm;
                        extNormal = -nm;
                    }
                }

                IList<Reference> extRefs = HostObjectUtils.GetSideFaces(hostObj, ShellLayerType.Exterior);
                if (extRefs != null && extRefs.Count > 0)
                {
                    extRef = extRefs[0];
                    if (TryGetFaceCenterAndNormal(targetWall.GetGeometryObjectFromReference(extRef) as Face, out XYZ pt, out XYZ nm))
                    {
                        extOrigin = pt;
                        extNormal = nm;
                    }
                }

                GeometryElement geomElem = targetWall.get_Geometry(new Options { ComputeReferences = true });
                if (geomElem != null)
                {
                    foreach (GeometryObject g in geomElem)
                    {
                        if (g is Solid s && s.Volume > 0)
                        {
                            XYZ edgeDir = intNormal.CrossProduct(XYZ.BasisZ);
                            PlanarFace edgePf = GeometryHelper.GetLargestPlanarFace(s, edgeDir);
                            if (edgePf != null)
                            {
                                edgeRef = edgePf.Reference;
                                edgeNormal = edgePf.FaceNormal;
                                edgeOrigin = edgePf.Origin;
                            }
                            break;
                        }
                    }
                }
            }

            WallLocalFrame frame = PreviewTransformMath.CreateWallFrame(
                new Vec3(p0.X, p0.Y, p0.Z),
                new Vec3(p1.X, p1.Y, p1.Z),
                metrics.BottomZFt,
                metrics.TopZFt,
                new Vec3(intNormal.X, intNormal.Y, intNormal.Z));

            MeshGroupData wallMesh = ExtractElementMeshInWallFrame(
                targetWall, frame, new RgbColor(195, 202, 210));
            if (wallMesh.TotalTriangles == 0)
                wallMesh = BuildFallbackWallBox(metrics);

            MeshGroupData recessMesh = null;
            if (targetRecess != null)
            {
                recessMesh = ExtractElementMeshInWallFrame(
                    targetRecess, frame, new RgbColor(245, 158, 11));
            }

            var ctx = new WallPreviewContext
            {
                Frame = frame,
                Metrics = metrics,
                IsCurvedWall = isCurved,
                WallArcRadiusMm = wallArcRadiusMm,
                WallArcSweepDeg = wallArcSweepDeg,
                P0 = p0,
                P1 = p1,
                Dir = dir,
                InteriorFaceRef = intRef,
                InteriorFaceNormal = intNormal,
                InteriorFaceOrigin = intOrigin,
                ExteriorFaceRef = extRef,
                ExteriorFaceNormal = extNormal,
                ExteriorFaceOrigin = extOrigin,
                EdgeFaceRef = edgeRef,
                EdgeFaceNormal = edgeNormal,
                EdgeFaceOrigin = edgeOrigin,
                RecessCenterZFt = GeometryHelper.GetRecessCenterZ(targetRecess),
                WallMesh = wallMesh,
                RecessMesh = recessMesh
            };

            ExtractSelectableWallFaces(
                targetWall, frame, metrics, p0, intNormal, dir,
                isCurved, wallArcCenterFt, wallArcStartRad, wallArcSweepRad,
                ctx.SelectableFaces);

            ctx.DetectedRebateFace = ctx.FindBestRebateFaceForSide(null);
            return ctx;
        }

        private static bool TryGetFaceCenterAndNormal(Face face, out XYZ centerPt, out XYZ normal)
        {
            centerPt = null;
            normal = null;
            if (face == null)
                return false;

            if (face is PlanarFace pf)
            {
                centerPt = pf.Origin;
                normal = pf.FaceNormal;
                return true;
            }

            try
            {
                BoundingBoxUV bb = face.GetBoundingBox();
                var midUv = new UV((bb.Min.U + bb.Max.U) / 2.0, (bb.Min.V + bb.Max.V) / 2.0);
                centerPt = face.Evaluate(midUv);
                normal = face.ComputeNormal(midUv).Normalize();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void ExtractSelectableWallFaces(
            Element targetWall,
            WallLocalFrame frame,
            WallMetrics metrics,
            XYZ wallP0,
            XYZ intNormal,
            XYZ wallDir,
            bool isCurvedWall,
            Vec3 wallArcCenterFt,
            double wallArcStartRad,
            double wallArcSweepRad,
            List<SelectableWallFace> output)
        {
            try
            {
                var opts = new Options
                {
                    DetailLevel = ViewDetailLevel.Fine,
                    ComputeReferences = true,
                    IncludeNonVisibleObjects = false
                };
                GeometryElement geom = targetWall.get_Geometry(opts);
                if (geom == null)
                    return;

                var wallP0V = new Vec3(wallP0.X, wallP0.Y, wallP0.Z);
                var intNormalV = new Vec3(intNormal.X, intNormal.Y, intNormal.Z);
                var wallDirV = new Vec3(wallDir.X, wallDir.Y, wallDir.Z);
                int idx = 1;

                void Walk(GeometryElement gElem)
                {
                    foreach (GeometryObject obj in gElem)
                    {
                        if (obj is Solid solid && solid.Faces.Size > 0 && solid.Volume > 1e-9)
                        {
                            foreach (Face face in solid.Faces)
                            {
                                if (face.Reference == null || face.Area < 1e-4)
                                    continue;

                                if (face is PlanarFace pf)
                                {
                                    AddPlanarSelectableFace(pf, frame, metrics, wallP0V, intNormalV, wallDirV, ref idx, output);
                                }
                                else if (face is CylindricalFace cf)
                                {
                                    AddCylindricalSelectableFace(
                                        cf, frame, metrics, intNormalV,
                                        isCurvedWall, wallArcCenterFt, wallArcStartRad, wallArcSweepRad,
                                        ref idx, output);
                                }
                            }
                        }
                        else if (obj is GeometryInstance gi)
                        {
                            GeometryElement instGeom = gi.GetInstanceGeometry();
                            if (instGeom != null) Walk(instGeom);
                        }
                    }
                }

                Walk(geom);
            }
            catch
            {
                // Keep whatever selectable faces were extracted
            }
        }

        private void AddPlanarSelectableFace(
            PlanarFace pf,
            WallLocalFrame frame,
            WallMetrics metrics,
            Vec3 wallP0V,
            Vec3 intNormalV,
            Vec3 wallDirV,
            ref int idx,
            List<SelectableWallFace> output)
        {
            Mesh mesh = null;
            try { mesh = pf.Triangulate(TriangulationLod); }
            catch { return; }
            if (mesh == null || mesh.NumTriangles == 0)
                return;

            RgbColor color = ResolveFaceColor(pf, new RgbColor(195, 202, 210));
            var part = new MeshPartData { Color = color };

            double sumX = 0, sumY = 0, sumZ = 0;
            double minZ = double.MaxValue, maxZ = double.MinValue;
            var worldVerts = new List<Vec3>(mesh.Vertices.Count);
            for (int v = 0; v < mesh.Vertices.Count; v++)
            {
                XYZ wpt = mesh.Vertices[v];
                if (wpt.Z < minZ) minZ = wpt.Z;
                if (wpt.Z > maxZ) maxZ = wpt.Z;
                var wv = new Vec3(wpt.X, wpt.Y, wpt.Z);
                worldVerts.Add(wv);
                Vec3 lpt = PreviewTransformMath.WorldFtToLocalMeters(frame, wv);
                part.Positions.Add(lpt);
                sumX += lpt.X; sumY += lpt.Y; sumZ += lpt.Z;
            }
            for (int t = 0; t < mesh.NumTriangles; t++)
            {
                MeshTriangle tri = mesh.get_Triangle(t);
                part.TriangleIndices.Add((int)tri.get_Index(0));
                part.TriangleIndices.Add((int)tri.get_Index(1));
                part.TriangleIndices.Add((int)tri.get_Index(2));
            }

            int nVerts = Math.Max(1, part.Positions.Count);
            Vec3 centerLocal = new Vec3(sumX / nVerts, sumY / nVerts, sumZ / nVerts);
            Vec3 fnWorld = new Vec3(pf.FaceNormal.X, pf.FaceNormal.Y, pf.FaceNormal.Z);
            WallFaceClassification cls = FaceClassificationHelper.Classify(fnWorld, intNormalV, wallDirV, idx);
            Vec3 fnLocal = PreviewTransformMath.Normalize(PreviewTransformMath.WorldDirToLocalDir(frame, fnWorld));

            var (startSMm, endSMm) = CurvedWallMath.ComputePlanarFaceSpanMm(wallP0V, wallDirV, worldVerts);
            double spanMm = endSMm - startSMm;
            double faceStartSMm = spanMm > 1.0 ? startSMm : 0.0;
            double hostLenMm = spanMm > 1.0 ? spanMm : metrics.LengthMm;

            double faceHeightFt = Math.Max(0, maxZ - minZ);
            bool isRebate = cls.IsSideFace && faceHeightFt < 0.85 * metrics.HeightFt && faceHeightFt > 0.05;
            string label = isRebate ? $"Rebate {cls.Label} (H={faceHeightFt * 304.8:0}mm)" : cls.Label;

            output.Add(new SelectableWallFace
            {
                FaceIndex = idx++,
                Kind = cls.Kind,
                Label = label,
                IsSideFace = cls.IsSideFace,
                IsCurved = false,
                IsRebateFace = isRebate,
                AreaSqFt = pf.Area,
                FaceStartSMm = faceStartSMm,
                HostLengthMm = hostLenMm,
                MinZFt = minZ,
                MaxZFt = maxZ,
                FaceRef = pf.Reference,
                RevitFace = pf,
                FaceNormal = pf.FaceNormal,
                FaceOrigin = pf.Origin,
                LocalCenterMeters = centerLocal,
                LocalNormal = fnLocal,
                LocalMesh = part
            });
        }

        private void AddCylindricalSelectableFace(
            CylindricalFace cf,
            WallLocalFrame frame,
            WallMetrics metrics,
            Vec3 intNormalV,
            bool isCurvedWall,
            Vec3 wallArcCenterFt,
            double wallArcStartRad,
            double wallArcSweepRad,
            ref int idx,
            List<SelectableWallFace> output)
        {
            Mesh mesh = null;
            try { mesh = cf.Triangulate(TriangulationLod); }
            catch { return; }
            if (mesh == null || mesh.NumTriangles == 0)
                return;

            RgbColor color = ResolveFaceColor(cf, new RgbColor(195, 202, 210));
            var part = new MeshPartData { Color = color };

            double sumX = 0, sumY = 0, sumZ = 0;
            double minZ = double.MaxValue, maxZ = double.MinValue;
            var worldVerts = new List<Vec3>(mesh.Vertices.Count);
            for (int v = 0; v < mesh.Vertices.Count; v++)
            {
                XYZ wpt = mesh.Vertices[v];
                if (wpt.Z < minZ) minZ = wpt.Z;
                if (wpt.Z > maxZ) maxZ = wpt.Z;
                var wv = new Vec3(wpt.X, wpt.Y, wpt.Z);
                worldVerts.Add(wv);
                Vec3 lpt = PreviewTransformMath.WorldFtToLocalMeters(frame, wv);
                part.Positions.Add(lpt);
                sumX += lpt.X; sumY += lpt.Y; sumZ += lpt.Z;
            }
            for (int t = 0; t < mesh.NumTriangles; t++)
            {
                MeshTriangle tri = mesh.get_Triangle(t);
                part.TriangleIndices.Add((int)tri.get_Index(0));
                part.TriangleIndices.Add((int)tri.get_Index(1));
                part.TriangleIndices.Add((int)tri.get_Index(2));
            }

            BoundingBoxUV bb = cf.GetBoundingBox();
            var midUv = new UV((bb.Min.U + bb.Max.U) / 2.0, (bb.Min.V + bb.Max.V) / 2.0);
            XYZ midPtWorld = cf.Evaluate(midUv);
            XYZ midNormalWorld = cf.ComputeNormal(midUv).Normalize();

            double radiusFt = cf.get_Radius(0).GetLength();
            Vec3 centerFt = isCurvedWall
                ? wallArcCenterFt
                : new Vec3(cf.Origin.X, cf.Origin.Y, cf.Origin.Z);

            // Determine radial normal sign (+1 convex outward, -1 concave inward)
            var radialAtMid = new Vec3(midPtWorld.X - centerFt.X, midPtWorld.Y - centerFt.Y, 0.0);
            var midNVec = new Vec3(midNormalWorld.X, midNormalWorld.Y, midNormalWorld.Z);
            double radialSign = midNVec.Dot(radialAtMid) >= 0.0 ? 1.0 : -1.0;

            double startRad;
            double sweepRad;
            double faceStartSMm = 0.0;
            if (isCurvedWall)
            {
                var (subStart, subSweep, startRatio, _) = CurvedWallMath.ComputeSubArcSpan(
                    centerFt, wallArcStartRad, wallArcSweepRad, worldVerts);
                startRad = subStart;
                sweepRad = subSweep;
                faceStartSMm = startRatio * (radiusFt * Math.Abs(wallArcSweepRad) * PrecastCalculator.MmPerFoot);
            }
            else
            {
                startRad = bb.Min.U;
                sweepRad = Math.Abs(bb.Max.U - bb.Min.U);
            }

            var arcSpec = new CurvedArcSpec(centerFt, radiusFt, startRad, sweepRad, radialSign);
            double hostLenMm = arcSpec.ArcLengthMm;

            bool isInterior = midNVec.Dot(intNormalV) >= 0.0;
            WallFaceKind kind = isInterior ? WallFaceKind.FrontInterior : WallFaceKind.BackExterior;
            double faceHeightFt = Math.Max(0, maxZ - minZ);
            bool isRebate = faceHeightFt < 0.85 * metrics.HeightFt && faceHeightFt > 0.05;

            string sideDesc = isRebate
                ? "Curved Rebate"
                : (isInterior ? "Curved Interior" : "Curved Exterior");
            string label = $"{sideDesc} (R={arcSpec.RadiusMm:0}, L={hostLenMm:0}mm)";

            Vec3 centerLocal = PreviewTransformMath.WorldFtToLocalMeters(frame, new Vec3(midPtWorld.X, midPtWorld.Y, midPtWorld.Z));
            Vec3 fnLocal = PreviewTransformMath.Normalize(PreviewTransformMath.WorldDirToLocalDir(frame, midNVec));

            output.Add(new SelectableWallFace
            {
                FaceIndex = idx++,
                Kind = kind,
                Label = label,
                IsSideFace = true,
                IsCurved = true,
                IsRebateFace = isRebate,
                AreaSqFt = cf.Area,
                FaceStartSMm = faceStartSMm,
                HostLengthMm = hostLenMm,
                MinZFt = minZ,
                MaxZFt = maxZ,
                CurvedArc = arcSpec,
                FaceRef = cf.Reference,
                RevitFace = cf,
                FaceNormal = midNormalWorld,
                FaceOrigin = midPtWorld,
                LocalCenterMeters = centerLocal,
                LocalNormal = fnLocal,
                LocalMesh = part
            });
        }

        public MeshGroupData GetFamilySymbolMesh(FamilySymbol symbol, PrecastComponentKind kind, double wallWidthMeters)
        {
            if (symbol == null)
                return BuildFallbackComponentMesh(kind, wallWidthMeters);

            long key = GetElementIdKey(symbol.Id);
            if (_symbolCache.TryGetValue(key, out MeshGroupData cached))
                return cached;

            MeshGroupData extracted = TryExtractFromSampleInstance(symbol, kind)
                ?? TryExtractFromSymbolGeometry(symbol, kind)
                ?? BuildFallbackComponentMesh(kind, wallWidthMeters);

            _symbolCache[key] = extracted;
            return extracted;
        }

        private void EnsureSampleInstanceIndex()
        {
            if (_sampleInstancesByTypeId != null)
                return;

            _sampleInstancesByTypeId = new Dictionary<long, FamilyInstance>();
            var collector = new FilteredElementCollector(_doc)
                .OfClass(typeof(FamilyInstance))
                .WhereElementIsNotElementType();

            foreach (Element el in collector)
            {
                if (!(el is FamilyInstance fi))
                    continue;
                long typeKey = GetElementIdKey(fi.GetTypeId());
                if (typeKey <= 0)
                    continue;

                if (!_sampleInstancesByTypeId.TryGetValue(typeKey, out FamilyInstance existing))
                    _sampleInstancesByTypeId[typeKey] = fi;
                else if (existing.Mirrored && !fi.Mirrored)
                    _sampleInstancesByTypeId[typeKey] = fi;
            }
        }

        private MeshGroupData TryExtractFromSampleInstance(FamilySymbol symbol, PrecastComponentKind kind)
        {
            try
            {
                EnsureSampleInstanceIndex();
                long typeKey = GetElementIdKey(symbol.Id);
                if (!_sampleInstancesByTypeId.TryGetValue(typeKey, out FamilyInstance sample) || sample == null)
                    return null;

                Transform total = sample.GetTotalTransform();
                if (total == null)
                    return null;

                Transform inv = total.Inverse;
                bool flipWinding = inv.Determinant < 0;
                RgbColor defaultColor = GetCategoryAccentColor(kind);
                var buckets = new Dictionary<int, MeshPartData>();

                var opts = new Options
                {
                    DetailLevel = ViewDetailLevel.Fine,
                    IncludeNonVisibleObjects = false
                };

                GeometryElement geom = sample.get_Geometry(opts);
                if (geom != null)
                    CollectGeometryToLocalMeters(geom, inv, flipWinding, defaultColor, buckets);

                ICollection<ElementId> subIds = sample.GetSubComponentIds();
                if (subIds != null)
                {
                    foreach (ElementId subId in subIds)
                    {
                        Element subEl = _doc.GetElement(subId);
                        GeometryElement subGeom = subEl?.get_Geometry(opts);
                        if (subGeom != null)
                            CollectGeometryToLocalMeters(subGeom, inv, flipWinding, defaultColor, buckets);
                    }
                }

                return FinalizeGroup(buckets, isReal: true, label: "Real Revit Mesh (Instance)");
            }
            catch
            {
                return null;
            }
        }

        private MeshGroupData TryExtractFromSymbolGeometry(FamilySymbol symbol, PrecastComponentKind kind)
        {
            try
            {
                var opts = new Options
                {
                    DetailLevel = ViewDetailLevel.Fine,
                    IncludeNonVisibleObjects = false
                };
                GeometryElement geom = symbol.get_Geometry(opts);
                if (geom == null)
                    return null;

                RgbColor defaultColor = GetCategoryAccentColor(kind);
                var buckets = new Dictionary<int, MeshPartData>();
                CollectGeometryToLocalMeters(geom, Transform.Identity, flipWinding: false, defaultColor, buckets);

                return FinalizeGroup(buckets, isReal: true, label: "Real Revit Mesh (Symbol)");
            }
            catch
            {
                return null;
            }
        }

        private MeshGroupData ExtractElementMeshInWallFrame(Element elem, WallLocalFrame frame, RgbColor defaultColor)
        {
            var buckets = new Dictionary<int, MeshPartData>();
            try
            {
                var opts = new Options
                {
                    DetailLevel = ViewDetailLevel.Fine,
                    IncludeNonVisibleObjects = false
                };
                GeometryElement geom = elem.get_Geometry(opts);
                if (geom != null)
                    CollectGeometryInWallFrame(geom, Transform.Identity, frame, defaultColor, buckets);
            }
            catch
            {
                // Return whatever triangles were collected
            }

            return FinalizeGroup(buckets, isReal: buckets.Count > 0, label: "Real Revit Wall")
                ?? new MeshGroupData { IsRealRevitMesh = false, SourceLabel = "Wall Fallback" };
        }

        private void CollectGeometryInWallFrame(
            GeometryElement geom,
            Transform parentTransform,
            WallLocalFrame frame,
            RgbColor defaultColor,
            Dictionary<int, MeshPartData> buckets)
        {
            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid solid && solid.Faces.Size > 0 && solid.Volume > 1e-9)
                {
                    AppendSolidToWallFrame(solid, parentTransform, frame, defaultColor, buckets);
                }
                else if (obj is GeometryInstance gi)
                {
                    GeometryElement instGeom = gi.GetInstanceGeometry();
                    if (instGeom != null)
                        CollectGeometryInWallFrame(instGeom, parentTransform, frame, defaultColor, buckets);
                }
            }
        }

        private void AppendSolidToWallFrame(
            Solid solid,
            Transform transform,
            WallLocalFrame frame,
            RgbColor defaultColor,
            Dictionary<int, MeshPartData> buckets)
        {
            bool flip = transform != null && transform.Determinant < 0;
            foreach (Face face in solid.Faces)
            {
                Mesh mesh = null;
                try { mesh = face.Triangulate(TriangulationLod); }
                catch { continue; }
                if (mesh == null || mesh.NumTriangles == 0)
                    continue;

                RgbColor color = ResolveFaceColor(face, defaultColor);
                MeshPartData part = GetOrCreateBucket(buckets, color);

                int baseIndex = part.Positions.Count;
                for (int v = 0; v < mesh.Vertices.Count; v++)
                {
                    XYZ wpt = transform != null ? transform.OfPoint(mesh.Vertices[v]) : mesh.Vertices[v];
                    part.Positions.Add(PreviewTransformMath.WorldFtToLocalMeters(frame, new Vec3(wpt.X, wpt.Y, wpt.Z)));
                }

                for (int t = 0; t < mesh.NumTriangles; t++)
                {
                    MeshTriangle tri = mesh.get_Triangle(t);
                    int i0 = baseIndex + (int)tri.get_Index(0);
                    int i1 = baseIndex + (int)tri.get_Index(1);
                    int i2 = baseIndex + (int)tri.get_Index(2);
                    if (flip)
                    {
                        part.TriangleIndices.Add(i0);
                        part.TriangleIndices.Add(i2);
                        part.TriangleIndices.Add(i1);
                    }
                    else
                    {
                        part.TriangleIndices.Add(i0);
                        part.TriangleIndices.Add(i1);
                        part.TriangleIndices.Add(i2);
                    }
                }
            }
        }

        private void CollectGeometryToLocalMeters(
            GeometryElement geom,
            Transform toLocalFt,
            bool flipWinding,
            RgbColor defaultColor,
            Dictionary<int, MeshPartData> buckets)
        {
            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid solid && solid.Faces.Size > 0 && solid.Volume > 1e-9)
                {
                    AppendSolidToLocalMeters(solid, toLocalFt, flipWinding, defaultColor, buckets);
                }
                else if (obj is GeometryInstance gi)
                {
                    GeometryElement instGeom = gi.GetInstanceGeometry();
                    if (instGeom != null)
                        CollectGeometryToLocalMeters(instGeom, toLocalFt, flipWinding, defaultColor, buckets);
                }
            }
        }

        private void AppendSolidToLocalMeters(
            Solid solid,
            Transform toLocalFt,
            bool flipWinding,
            RgbColor defaultColor,
            Dictionary<int, MeshPartData> buckets)
        {
            foreach (Face face in solid.Faces)
            {
                Mesh mesh = null;
                try { mesh = face.Triangulate(TriangulationLod); }
                catch { continue; }
                if (mesh == null || mesh.NumTriangles == 0)
                    continue;

                RgbColor color = ResolveFaceColor(face, defaultColor);
                MeshPartData part = GetOrCreateBucket(buckets, color);

                int baseIndex = part.Positions.Count;
                for (int v = 0; v < mesh.Vertices.Count; v++)
                {
                    XYZ pt = toLocalFt.OfPoint(mesh.Vertices[v]);
                    part.Positions.Add(new Vec3(
                        pt.X * PreviewTransformMath.FeetToMeters,
                        pt.Y * PreviewTransformMath.FeetToMeters,
                        pt.Z * PreviewTransformMath.FeetToMeters));
                }

                for (int t = 0; t < mesh.NumTriangles; t++)
                {
                    MeshTriangle tri = mesh.get_Triangle(t);
                    int i0 = baseIndex + (int)tri.get_Index(0);
                    int i1 = baseIndex + (int)tri.get_Index(1);
                    int i2 = baseIndex + (int)tri.get_Index(2);
                    if (flipWinding)
                    {
                        part.TriangleIndices.Add(i0);
                        part.TriangleIndices.Add(i2);
                        part.TriangleIndices.Add(i1);
                    }
                    else
                    {
                        part.TriangleIndices.Add(i0);
                        part.TriangleIndices.Add(i1);
                        part.TriangleIndices.Add(i2);
                    }
                }
            }
        }

        private RgbColor ResolveFaceColor(Face face, RgbColor fallback)
        {
            try
            {
                ElementId matId = face.MaterialElementId;
                if (matId != null && matId != ElementId.InvalidElementId)
                {
                    if (_doc.GetElement(matId) is Material mat && mat.Color != null && mat.Color.IsValid)
                        return new RgbColor(mat.Color.Red, mat.Color.Green, mat.Color.Blue);
                }
            }
            catch { }
            return fallback;
        }

        private static MeshPartData GetOrCreateBucket(Dictionary<int, MeshPartData> buckets, RgbColor color)
        {
            int key = (color.R << 16) | (color.G << 8) | color.B;
            if (!buckets.TryGetValue(key, out MeshPartData part))
            {
                part = new MeshPartData { Color = color };
                buckets[key] = part;
            }
            return part;
        }

        private static MeshGroupData FinalizeGroup(Dictionary<int, MeshPartData> buckets, bool isReal, string label)
        {
            if (buckets.Count == 0)
                return null;

            var group = new MeshGroupData { IsRealRevitMesh = isReal, SourceLabel = label };
            foreach (MeshPartData part in buckets.Values)
            {
                if (part.TriangleCount > 0)
                    group.Parts.Add(part);
            }
            return group.TotalTriangles > 0 ? group : null;
        }

        private static long GetElementIdKey(ElementId id)
        {
            if (id == null || id == ElementId.InvalidElementId)
                return -1;
            return id.Value;
        }

        public static RgbColor GetCategoryAccentColor(PrecastComponentKind kind)
        {
            return kind switch
            {
                PrecastComponentKind.Grout => new RgbColor(220, 38, 38),
                PrecastComponentKind.Void => new RgbColor(37, 99, 235),
                PrecastComponentKind.TopLifter => new RgbColor(202, 138, 4),
                PrecastComponentKind.EdgeLifter => new RgbColor(22, 163, 74),
                PrecastComponentKind.FaceLifter => new RgbColor(234, 88, 12),
                PrecastComponentKind.Ferrule => new RgbColor(13, 148, 136),
                PrecastComponentKind.Bracing => new RgbColor(126, 34, 206),
                _ => new RgbColor(100, 116, 139)
            };
        }

        private static MeshGroupData BuildFallbackWallBox(WallMetrics m)
        {
            double l = m.LengthMm / 1000.0;
            double h = m.HeightMm / 1000.0;
            double t = Math.Max(0.15, m.WidthMm / 1000.0);
            var part = new MeshPartData { Color = new RgbColor(195, 202, 210) };
            AppendBox(part, -l / 2.0, l / 2.0, -t / 2.0, t / 2.0, -h / 2.0, h / 2.0);
            var grp = new MeshGroupData { IsRealRevitMesh = false, SourceLabel = "Wall Box Fallback" };
            grp.Parts.Add(part);
            return grp;
        }

        private static MeshGroupData BuildFallbackComponentMesh(PrecastComponentKind kind, double wallWidthMeters)
        {
            double halfT = Math.Max(0.08, wallWidthMeters / 2.0);
            var part = new MeshPartData { Color = GetCategoryAccentColor(kind) };

            switch (kind)
            {
                case PrecastComponentKind.Grout:
                case PrecastComponentKind.Void:
                    AppendCylinderAlongX(part, 0.0, 0.90, 0.0, -halfT, 0.035, 12);
                    AppendCylinderAlongZ(part, 0.12, 0.0, -halfT, 0.015, 0.018, 10);
                    break;
                case PrecastComponentKind.TopLifter:
                case PrecastComponentKind.EdgeLifter:
                    AppendBox(part, 0.0, 0.09, -0.055, 0.055, -halfT - 0.035, -halfT + 0.035);
                    AppendBox(part, 0.09, 0.34, -0.025, 0.025, -halfT - 0.012, -halfT + 0.012);
                    break;
                case PrecastComponentKind.FaceLifter:
                    AppendCylinderAlongZ(part, 0.0, 0.0, -0.07, 0.008, 0.055, 14);
                    AppendBox(part, -0.02, 0.02, -0.09, 0.09, -0.10, -0.02);
                    break;
                case PrecastComponentKind.Ferrule:
                    AppendCylinderAlongZ(part, 0.0, 0.0, -0.14, 0.005, 0.016, 10);
                    AppendBox(part, -0.015, 0.015, -0.015, 0.015, -0.18, -0.12);
                    break;
                case PrecastComponentKind.Bracing:
                    AppendBox(part, -0.075, 0.075, -0.075, 0.075, -0.02, 0.02);
                    AppendCylinderAlongZ(part, 0.0, 0.0, 0.0, 0.35, 0.028, 10);
                    break;
            }

            var group = new MeshGroupData { IsRealRevitMesh = false, SourceLabel = "3D Parametric Fallback" };
            group.Parts.Add(part);
            return group;
        }

        private static void AppendBox(MeshPartData part, double x0, double x1, double y0, double y1, double z0, double z1)
        {
            int b = part.Positions.Count;
            part.Positions.Add(new Vec3(x0, y0, z0));
            part.Positions.Add(new Vec3(x1, y0, z0));
            part.Positions.Add(new Vec3(x1, y1, z0));
            part.Positions.Add(new Vec3(x0, y1, z0));
            part.Positions.Add(new Vec3(x0, y0, z1));
            part.Positions.Add(new Vec3(x1, y0, z1));
            part.Positions.Add(new Vec3(x1, y1, z1));
            part.Positions.Add(new Vec3(x0, y1, z1));

            int[] tris = { 0,2,1, 0,3,2, 4,5,6, 4,6,7, 0,1,5, 0,5,4, 2,3,7, 2,7,6, 0,4,7, 0,7,3, 1,2,6, 1,6,5 };
            foreach (int i in tris) part.TriangleIndices.Add(b + i);
        }

        private static void AppendCylinderAlongX(MeshPartData part, double x0, double x1, double yCenter, double zCenter, double radius, int segments)
        {
            int b = part.Positions.Count;
            for (int i = 0; i < segments; i++)
            {
                double ang = 2.0 * Math.PI * i / segments;
                double dy = Math.Cos(ang) * radius, dz = Math.Sin(ang) * radius;
                part.Positions.Add(new Vec3(x0, yCenter + dy, zCenter + dz));
                part.Positions.Add(new Vec3(x1, yCenter + dy, zCenter + dz));
            }
            for (int i = 0; i < segments; i++)
            {
                int n = (i + 1) % segments;
                int a0 = b + i * 2, a1 = a0 + 1, b0 = b + n * 2, b1 = b0 + 1;
                part.TriangleIndices.Add(a0); part.TriangleIndices.Add(a1); part.TriangleIndices.Add(b1);
                part.TriangleIndices.Add(a0); part.TriangleIndices.Add(b1); part.TriangleIndices.Add(b0);
            }
        }

        private static void AppendCylinderAlongZ(MeshPartData part, double xCenter, double yCenter, double z0, double z1, double radius, int segments)
        {
            int b = part.Positions.Count;
            for (int i = 0; i < segments; i++)
            {
                double ang = 2.0 * Math.PI * i / segments;
                double dx = Math.Cos(ang) * radius, dy = Math.Sin(ang) * radius;
                part.Positions.Add(new Vec3(xCenter + dx, yCenter + dy, z0));
                part.Positions.Add(new Vec3(xCenter + dx, yCenter + dy, z1));
            }
            for (int i = 0; i < segments; i++)
            {
                int n = (i + 1) % segments;
                int a0 = b + i * 2, a1 = a0 + 1, b0 = b + n * 2, b1 = b0 + 1;
                part.TriangleIndices.Add(a0); part.TriangleIndices.Add(b0); part.TriangleIndices.Add(b1);
                part.TriangleIndices.Add(a0); part.TriangleIndices.Add(b1); part.TriangleIndices.Add(a1);
            }
        }
    }
}
