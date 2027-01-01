using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;
using HT.PrecastModel.Revit;
using Color = System.Windows.Media.Color;

namespace HT.PrecastModel.UI
{
    public sealed class Scene3DBuildResult
    {
        public List<SolidColorBrush> WallConcreteBrushes { get; } = new List<SolidColorBrush>();
        public Dictionary<GeometryModel3D, SelectableWallFace> WallFaceHitMap { get; } = new Dictionary<GeometryModel3D, SelectableWallFace>();
        public int TotalComponents { get; set; }
        public int RealMeshGroups { get; set; }
        public int FallbackMeshGroups { get; set; }

        public string BuildTelemetryText()
        {
            return FallbackMeshGroups == 0
                ? $"Real Revit Meshes  •  {TotalComponents} components"
                : $"Real: {RealMeshGroups} / Fallback: {FallbackMeshGroups}  •  {TotalComponents} components";
        }
    }

    /// <summary>
    /// Shared WPF 3D scene builder supporting BOTH straight PlanarFace and curved CylindricalFace walls,
    /// consumed by Real3DPreviewControl (Perspective 3D) and Real2DPreviewControl (Orthographic 2D).
    /// </summary>
    public static class Scene3DBuilder
    {
        public static Scene3DBuildResult PopulateScene(
            Model3DGroup targetGroup,
            RevitMeshExtractor meshExtractor,
            Preview3DState state,
            double concreteOpacity,
            bool useColorCoded,
            bool includeFloorPlane,
            bool includeCgMarker3D,
            bool enableFacePicking = false,
            SelectableWallFace hoveredFace = null,
            bool hoverForFerrule = false)
        {
            var stats = new Scene3DBuildResult();
            targetGroup.Children.Clear();

            if (state?.WallContext == null || state.Plan == null || state.Settings == null)
                return stats;

            WallPreviewContext ctx = state.WallContext;
            PlacementPlan plan = state.Plan;
            PrecastSettings cfg = state.Settings;
            double wallWidthM = ctx.Metrics.WidthMm / 1000.0;

            if (includeFloorPlane)
            {
                double wallHalfH = (ctx.Metrics.HeightMm / 1000.0) / 2.0;
                double wallHalfL = (ctx.Metrics.LengthMm / 1000.0) / 2.0;
                targetGroup.Children.Add(BuildFloorPlane(wallHalfL, -wallHalfH - 0.002));
            }

            if (includeCgMarker3D)
                targetGroup.Children.Add(BuildCgMarker3D(wallWidthM));

            SelectableWallFace activeFace = state.SelectedHostFace ?? ctx.FindDefaultFaceForMode(cfg.HostFace);
            if (activeFace == null)
                return stats;

            bool isSideFace = activeFace.IsSideFace;
            double hostLenMm = activeFace.HostLengthMm > 1.0 ? activeFace.HostLengthMm : plan.WallLengthMm;

            double offsetGroutFt = PrecastCalculator.MmToFt(PrecastSettings.ParseDoubleOrDefault(cfg.GroutOffset, 0));
            double offsetVoidFt = PrecastCalculator.MmToFt(PrecastSettings.ParseDoubleOrDefault(cfg.VoidOffset, 0));
            double offsetTopFt = PrecastCalculator.MmToFt(PrecastSettings.ParseDoubleOrDefault(cfg.TopLifterOffset, 0));
            double offsetEdgeMm = PrecastSettings.ParseDoubleOrDefault(cfg.EdgeLifterOffset, 0);
            double offsetFerruleFt = PrecastCalculator.MmToFt(PrecastSettings.ParseDoubleOrDefault(cfg.FerruleOffset, 0));

            void PlaceMeshInstances(
                FamilySymbol symbol,
                PrecastComponentKind kind,
                IEnumerable<(XYZ placePt, XYZ refDir, XYZ faceNormal)> placements)
            {
                MeshGroupData meshGroup = meshExtractor != null
                    ? meshExtractor.GetFamilySymbolMesh(symbol, kind, wallWidthM)
                    : null;
                if (meshGroup == null || meshGroup.TotalTriangles == 0)
                    return;

                if (meshGroup.IsRealRevitMesh) stats.RealMeshGroups++;
                else stats.FallbackMeshGroups++;

                RgbColor? overrideColor = useColorCoded ? RevitMeshExtractor.GetCategoryAccentColor(kind) : (RgbColor?)null;
                var builtParts = BuildWpfMeshParts(meshGroup, overrideColor, opacity: 1.0, concreteTracker: null);

                foreach (var (placePt, refDir, faceNormal) in placements)
                {
                    AffineMatrix3D m = PreviewTransformMath.BuildFaceHostedInstanceMatrix(
                        ctx.Frame,
                        new Vec3(placePt.X, placePt.Y, placePt.Z),
                        new Vec3(refDir.X, refDir.Y, refDir.Z),
                        new Vec3(faceNormal.X, faceNormal.Y, faceNormal.Z));

                    var xform = new MatrixTransform3D(new Matrix3D(
                        m.M11, m.M12, m.M13, 0,
                        m.M21, m.M22, m.M23, 0,
                        m.M31, m.M32, m.M33, 0,
                        m.OffsetX, m.OffsetY, m.OffsetZ, 1));
                    xform.Freeze();

                    var instGroup = new Model3DGroup { Transform = xform };
                    foreach (var (geom3d, mat) in builtParts)
                        instGroup.Children.Add(new GeometryModel3D(geom3d, mat) { BackMaterial = mat });

                    targetGroup.Children.Add(instGroup);
                    stats.TotalComponents++;
                }
            }

            // 1. Grout Tubes
            if (plan.PlaceGrout && plan.GroutXMm.Count > 0)
            {
                var list = new List<(XYZ, XYZ, XYZ)>();
                foreach (double xMm in plan.GroutXMm)
                {
                    var (pt, nm, tan) = activeFace.EvaluateAt(xMm, ctx.Metrics.BottomZFt + offsetGroutFt, ctx.P0, ctx.Dir);
                    list.Add((pt, isSideFace ? XYZ.BasisZ : tan, nm));
                }
                PlaceMeshInstances(state.GroutSymbol, PrecastComponentKind.Grout, list);
            }

            // 2. Void Tubes
            if (plan.PlaceVoid && plan.VoidXMm.Count > 0)
            {
                var list = new List<(XYZ, XYZ, XYZ)>();
                foreach (double xMm in plan.VoidXMm)
                {
                    var (pt, nm, tan) = activeFace.EvaluateAt(xMm, ctx.Metrics.TopZFt + offsetVoidFt, ctx.P0, ctx.Dir);
                    list.Add((pt, isSideFace ? -XYZ.BasisZ : tan, nm));
                }
                PlaceMeshInstances(state.VoidSymbol, PrecastComponentKind.Void, list);
            }

            // 3. Top Lifters
            if (plan.PlaceTopLifter && plan.TopLifterXMm.Count > 0)
            {
                var list = new List<(XYZ, XYZ, XYZ)>();
                foreach (double xMm in plan.TopLifterXMm)
                {
                    var (pt, nm, tan) = activeFace.EvaluateAt(xMm, ctx.Metrics.TopZFt + offsetTopFt, ctx.P0, ctx.Dir);
                    list.Add((pt, isSideFace ? -XYZ.BasisZ : tan, nm));
                }
                PlaceMeshInstances(state.TopLifterSymbol, PrecastComponentKind.TopLifter, list);
            }

            // 4. Edge Lifters (with local tangent at P0 & P1!)
            if (plan.PlaceEdgeLifter && plan.EdgeLifterZMm.Count > 0)
            {
                bool hasLeft = plan.EdgePosition == EdgeLifterPosition.Left || plan.EdgePosition == EdgeLifterPosition.Both;
                bool hasRight = plan.EdgePosition == EdgeLifterPosition.Right || plan.EdgePosition == EdgeLifterPosition.Both;
                var list = new List<(XYZ, XYZ, XYZ)>();

                foreach (double zMm in plan.EdgeLifterZMm)
                {
                    double targetZ = ctx.Metrics.BottomZFt + PrecastCalculator.MmToFt(zMm);
                    if (hasLeft)
                    {
                        var (pt, nm, tan) = activeFace.EvaluateAt(offsetEdgeMm, targetZ, ctx.P0, ctx.Dir);
                        list.Add((pt, tan, nm));
                    }
                    if (hasRight)
                    {
                        var (pt, nm, tan) = activeFace.EvaluateAt(hostLenMm - offsetEdgeMm, targetZ, ctx.P0, ctx.Dir);
                        list.Add((pt, isSideFace ? -tan : tan, nm));
                    }
                }
                PlaceMeshInstances(state.EdgeLifterSymbol, PrecastComponentKind.EdgeLifter, list);
            }

            // 5. Ferrules (placed directly from the chosen Ferrule Host Face's exact Length & Center Height!)
            SelectableWallFace resolvedFerruleFace = state.FerruleHostFace
                ?? (state.SnapFerruleToRebate ? state.RebateHostFace : null)
                ?? activeFace;

            if (plan.PlaceFerrule && resolvedFerruleFace != null)
            {
                double ferruleZFt = resolvedFerruleFace.CenterZFt;
                double ferruleSpanMm = resolvedFerruleFace.HostLengthMm > 1.0
                    ? resolvedFerruleFace.HostLengthMm
                    : hostLenMm;

                double fStart = PrecastSettings.ParseDoubleOrDefault(cfg.FerruleStart, 0);
                double fEnd = PrecastSettings.ParseDoubleOrDefault(cfg.FerruleEnd, 0);
                double fSpacing = PrecastSettings.ParseDoubleOrDefault(cfg.FerruleSpacing, 0);
                List<double> ferruleXs = PrecastCalculator.ComputeFerruleXPositions(ferruleSpanMm, fStart, fEnd, fSpacing);

                var list = new List<(XYZ, XYZ, XYZ)>();
                foreach (double xMm in ferruleXs)
                {
                    var (pt, nm, tan) = resolvedFerruleFace.EvaluateAt(xMm, ferruleZFt + offsetFerruleFt, ctx.P0, ctx.Dir);
                    list.Add((pt, resolvedFerruleFace.IsSideFace ? XYZ.BasisZ : tan, nm));
                }
                PlaceMeshInstances(state.FerruleSymbol, PrecastComponentKind.Ferrule, list);
            }

            // 6. Bracings (works on both flat and curved side faces!)
            if (plan.PlaceBracing && plan.BracingXMm.Count > 0)
            {
                SelectableWallFace braceFace = isSideFace
                    ? activeFace
                    : ctx.FindDefaultFaceForMode(HostFaceMode.FrontInteriorFace);

                if (braceFace != null)
                {
                    double bracingZFt = ctx.Metrics.BottomZFt + PrecastCalculator.MmToFt(plan.BracingZMm);
                    var list = new List<(XYZ, XYZ, XYZ)>();
                    foreach (double xMm in plan.BracingXMm)
                    {
                        var (pt, nm, _) = braceFace.EvaluateAt(xMm, bracingZFt, ctx.P0, ctx.Dir);
                        list.Add((pt, XYZ.BasisZ, nm));
                    }
                    PlaceMeshInstances(state.BracingSymbol, PrecastComponentKind.Bracing, list);
                }
            }

            // 7. Face Lifters (2D grid X x Z on active side face — upright on both flat & curved walls!)
            if (plan.PlaceFaceLifter && plan.FaceLifterXMm.Count > 0 && plan.FaceLifterZMm.Count > 0)
            {
                SelectableWallFace faceLifterFace = isSideFace
                    ? activeFace
                    : ctx.FindDefaultFaceForMode(HostFaceMode.FrontInteriorFace);

                if (faceLifterFace != null)
                {
                    var list = new List<(XYZ, XYZ, XYZ)>();
                    foreach (double zMm in plan.FaceLifterZMm)
                    {
                        double targetZ = ctx.Metrics.BottomZFt + PrecastCalculator.MmToFt(zMm);
                        foreach (double xMm in plan.FaceLifterXMm)
                        {
                            var (pt, nm, tan) = faceLifterFace.EvaluateAt(xMm, targetZ, ctx.P0, ctx.Dir);
                            XYZ uprightDir = XYZ.BasisZ.CrossProduct(nm);
                            XYZ rdir = uprightDir.GetLength() > 1e-6 ? uprightDir.Normalize() : tan;
                            list.Add((pt, rdir, nm));
                        }
                    }
                    PlaceMeshInstances(state.FaceLifterSymbol, PrecastComponentKind.FaceLifter, list);
                }
            }

            // Recess translucent mesh
            if (ctx.RecessMesh != null && ctx.RecessMesh.TotalTriangles > 0)
            {
                var recessParts = BuildWpfMeshParts(ctx.RecessMesh, new RgbColor(245, 158, 11), opacity: 0.30, concreteTracker: null);
                foreach (var (geom3d, mat) in recessParts)
                    targetGroup.Children.Add(new GeometryModel3D(geom3d, mat) { BackMaterial = mat });
            }

            // Concrete Wall LAST for crystal-clear X-Ray rendering of embedded components
            if (enableFacePicking && ctx.SelectableFaces.Count > 0)
            {
                byte alpha = (byte)Math.Max(15, Math.Min(255, (int)Math.Round(concreteOpacity * 255.0)));
                byte highlightAlpha = (byte)Math.Max((int)alpha, 125);

                foreach (SelectableWallFace sf in ctx.SelectableFaces)
                {
                    if (sf.LocalMesh == null || sf.LocalMesh.TriangleCount == 0)
                        continue;

                    bool isSelected = sf.FaceIndex == activeFace.FaceIndex;
                    bool isHovered = hoveredFace != null && sf.FaceIndex == hoveredFace.FaceIndex;
                    bool isActiveFerruleFace = plan.PlaceFerrule && resolvedFerruleFace != null &&
                                               sf.FaceIndex == resolvedFerruleFace.FaceIndex && !isSelected;

                    MeshGeometry3D mesh = BuildSingleWpfMesh(sf.LocalMesh);
                    RgbColor baseColor = useColorCoded ? new RgbColor(203, 213, 225) : sf.LocalMesh.Color;

                    SolidColorBrush brush;
                    if (isHovered)
                    {
                        brush = hoverForFerrule
                            ? new SolidColorBrush(Color.FromArgb((byte)Math.Max((int)highlightAlpha, 175), 20, 184, 166))
                            : new SolidColorBrush(Color.FromArgb((byte)Math.Max((int)highlightAlpha, 160), 56, 189, 248));
                    }
                    else if (isSelected)
                    {
                        brush = new SolidColorBrush(Color.FromArgb(highlightAlpha, 14, 165, 233));
                        stats.WallConcreteBrushes.Add(brush);
                    }
                    else if (isActiveFerruleFace)
                    {
                        // Crisp teal highlight on the chosen Ferrule Host Face!
                        brush = new SolidColorBrush(Color.FromArgb((byte)Math.Max((int)alpha, 155), 20, 184, 166));
                        stats.WallConcreteBrushes.Add(brush);
                    }
                    else
                    {
                        brush = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
                        stats.WallConcreteBrushes.Add(brush);
                    }

                    var matGroup = new MaterialGroup();
                    matGroup.Children.Add(new DiffuseMaterial(brush));
                    if (isSelected || isHovered || isActiveFerruleFace)
                    {
                        Color emColor = isHovered
                            ? (hoverForFerrule ? Color.FromArgb(105, 13, 148, 136) : Color.FromArgb(95, 56, 189, 248))
                            : (isSelected ? Color.FromArgb(55, 2, 132, 199) : Color.FromArgb(70, 13, 148, 136));
                        var emissive = new SolidColorBrush(emColor);
                        emissive.Freeze();
                        matGroup.Children.Add(new EmissiveMaterial(emissive));
                    }

                    var gm = new GeometryModel3D(mesh, matGroup) { BackMaterial = matGroup };
                    targetGroup.Children.Add(gm);
                    stats.WallFaceHitMap[gm] = sf;
                }

                // Draw crisp 3D Normal Arrow on active Host Face
                targetGroup.Children.Add(BuildNormalArrow3D(activeFace.LocalCenterMeters, activeFace.LocalNormal));
            }
            else if (ctx.WallMesh != null && ctx.WallMesh.TotalTriangles > 0)
            {
                RgbColor? wallOverride = useColorCoded ? new RgbColor(203, 213, 225) : (RgbColor?)null;
                var wallParts = BuildWpfMeshParts(ctx.WallMesh, wallOverride, concreteOpacity, concreteTracker: stats.WallConcreteBrushes);
                foreach (var (geom3d, mat) in wallParts)
                    targetGroup.Children.Add(new GeometryModel3D(geom3d, mat) { BackMaterial = mat });
            }

            return stats;
        }

        private static MeshGeometry3D BuildSingleWpfMesh(MeshPartData part)
        {
            var mesh = new MeshGeometry3D();
            var positions = new Point3DCollection(part.Positions.Count);
            foreach (Vec3 v in part.Positions)
                positions.Add(new Point3D(v.X, v.Y, v.Z));

            var indices = new Int32Collection(part.TriangleIndices.Count);
            foreach (int idx in part.TriangleIndices)
                indices.Add(idx);

            mesh.Positions = positions;
            mesh.TriangleIndices = indices;
            mesh.Freeze();
            return mesh;
        }

        private static List<(MeshGeometry3D geometry, System.Windows.Media.Media3D.Material material)> BuildWpfMeshParts(
            MeshGroupData group,
            RgbColor? overrideColor,
            double opacity,
            List<SolidColorBrush> concreteTracker)
        {
            var result = new List<(MeshGeometry3D, System.Windows.Media.Media3D.Material)>();
            byte alpha = (byte)Math.Max(10, Math.Min(255, (int)Math.Round(opacity * 255.0)));

            foreach (MeshPartData part in group.Parts)
            {
                if (part.TriangleCount == 0)
                    continue;

                MeshGeometry3D mesh = BuildSingleWpfMesh(part);
                RgbColor c = overrideColor ?? part.Color;
                var brush = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
                if (concreteTracker != null)
                    concreteTracker.Add(brush);
                else
                    brush.Freeze();

                var matGroup = new MaterialGroup();
                matGroup.Children.Add(new DiffuseMaterial(brush));
                if (concreteTracker == null)
                {
                    var specBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255));
                    specBrush.Freeze();
                    matGroup.Children.Add(new SpecularMaterial(specBrush, 36.0));
                }

                result.Add((mesh, matGroup));
            }
            return result;
        }

        private static Model3D BuildNormalArrow3D(Vec3 basePt, Vec3 normalDir)
        {
            Vec3 n = PreviewTransformMath.Normalize(normalDir);
            Vec3 helper = Math.Abs(n.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
            Vec3 u = PreviewTransformMath.Normalize(PreviewTransformMath.Cross(helper, n));
            Vec3 v = PreviewTransformMath.Normalize(PreviewTransformMath.Cross(n, u));

            const double shaftLen = 0.28;
            const double shaftR = 0.014;
            const double headLen = 0.11;
            const double headR = 0.042;
            const int segs = 12;

            var mesh = new MeshGeometry3D();
            Vec3 p0 = basePt + n * 0.005;
            Vec3 p1 = p0 + n * shaftLen;
            Vec3 tip = p1 + n * headLen;

            int bShaft = mesh.Positions.Count;
            for (int i = 0; i < segs; i++)
            {
                double ang = 2.0 * Math.PI * i / segs;
                Vec3 offset = u * (Math.Cos(ang) * shaftR) + v * (Math.Sin(ang) * shaftR);
                Vec3 a = p0 + offset;
                Vec3 b = p1 + offset;
                mesh.Positions.Add(new Point3D(a.X, a.Y, a.Z));
                mesh.Positions.Add(new Point3D(b.X, b.Y, b.Z));
            }
            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int a0 = bShaft + i * 2, a1 = a0 + 1;
                int b0 = bShaft + next * 2, b1 = b0 + 1;
                mesh.TriangleIndices.Add(a0); mesh.TriangleIndices.Add(b0); mesh.TriangleIndices.Add(b1);
                mesh.TriangleIndices.Add(a0); mesh.TriangleIndices.Add(b1); mesh.TriangleIndices.Add(a1);
            }

            int bCone = mesh.Positions.Count;
            mesh.Positions.Add(new Point3D(tip.X, tip.Y, tip.Z));
            for (int i = 0; i < segs; i++)
            {
                double ang = 2.0 * Math.PI * i / segs;
                Vec3 offset = u * (Math.Cos(ang) * headR) + v * (Math.Sin(ang) * headR);
                Vec3 rim = p1 + offset;
                mesh.Positions.Add(new Point3D(rim.X, rim.Y, rim.Z));
            }
            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                mesh.TriangleIndices.Add(bCone);
                mesh.TriangleIndices.Add(bCone + 1 + i);
                mesh.TriangleIndices.Add(bCone + 1 + next);
            }

            mesh.Freeze();

            var brush = new SolidColorBrush(Color.FromRgb(2, 132, 199));
            brush.Freeze();
            var matGroup = new MaterialGroup();
            matGroup.Children.Add(new DiffuseMaterial(brush));
            var emissive = new SolidColorBrush(Color.FromArgb(110, 56, 189, 248));
            emissive.Freeze();
            matGroup.Children.Add(new EmissiveMaterial(emissive));
            matGroup.Freeze();

            return new GeometryModel3D(mesh, matGroup) { BackMaterial = matGroup };
        }

        private static Model3D BuildFloorPlane(double wallHalfL, double floorZ)
        {
            double extent = Math.Max(2.2, wallHalfL * 1.55);
            var mesh = new MeshGeometry3D
            {
                Positions = new Point3DCollection
                {
                    new Point3D(-extent, -extent * 0.75, floorZ),
                    new Point3D(extent, -extent * 0.75, floorZ),
                    new Point3D(extent, extent * 0.75, floorZ),
                    new Point3D(-extent, extent * 0.75, floorZ)
                },
                TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 }
            };
            mesh.Freeze();

            var brush = new SolidColorBrush(Color.FromArgb(70, 148, 163, 184));
            brush.Freeze();
            var mat = new DiffuseMaterial(brush);
            mat.Freeze();
            return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
        }

        private static Model3D BuildCgMarker3D(double wallWidthM)
        {
            double r = 0.04;
            double bar = 0.16;
            double yOff = wallWidthM / 2.0 + 0.03;

            var mesh = new MeshGeometry3D();
            void AddBar(double x0, double x1, double y0, double y1, double z0, double z1)
            {
                int b = mesh.Positions.Count;
                mesh.Positions.Add(new Point3D(x0, y0, z0));
                mesh.Positions.Add(new Point3D(x1, y0, z0));
                mesh.Positions.Add(new Point3D(x1, y1, z0));
                mesh.Positions.Add(new Point3D(x0, y1, z0));
                mesh.Positions.Add(new Point3D(x0, y0, z1));
                mesh.Positions.Add(new Point3D(x1, y0, z1));
                mesh.Positions.Add(new Point3D(x1, y1, z1));
                mesh.Positions.Add(new Point3D(x0, y1, z1));

                int[] tris = { 0,2,1, 0,3,2, 4,5,6, 4,6,7, 0,1,5, 0,5,4, 2,3,7, 2,7,6, 0,4,7, 0,7,3, 1,2,6, 1,6,5 };
                foreach (int i in tris) mesh.TriangleIndices.Add(b + i);
            }

            AddBar(-bar, bar, -yOff, yOff, -0.008, 0.008);
            AddBar(-0.008, 0.008, -yOff, yOff, -bar, bar);
            AddBar(-r, r, -r, r, -r, r);
            mesh.Freeze();

            var brush = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            brush.Freeze();
            var mat = new DiffuseMaterial(brush);
            mat.Freeze();
            return new GeometryModel3D(mesh, mat);
        }
    }
}
