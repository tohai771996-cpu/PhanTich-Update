using System;
using System.Collections.Generic;
using System.Linq;

namespace HT.PrecastModel.Core.ShopDrawing
{
    public sealed class SkewedWingCluster
    {
        /// <summary>Canonical unit XY normal for this vertical planar wing/face direction.</summary>
        public Vec3D Normal { get; set; }

        /// <summary>Unit XY tangent perpendicular to Normal (in XY plane).</summary>
        public Vec3D Tangent { get; set; }

        /// <summary>Combined surface area (sq ft) of all vertical faces sharing this normal axis.</summary>
        public double TotalAreaSqFt { get; set; }
    }

    public sealed class SkewedWallProfile
    {
        /// <summary>
        /// True when the wall has at least two major non-parallel, non-orthogonal vertical planar wings
        /// (e.g. a 140-deg bent/corner precast panel like L2-WP8 or SL3-CP007).
        /// Always false for straight rectangular walls and walls with tiny end chamfers.
        /// </summary>
        public bool IsSkewedOrBentWall { get; set; }

        /// <summary>Primary wing (typically aligned with Wall.Orientation or largest wing).</summary>
        public SkewedWingCluster PrimaryWing { get; set; }

        /// <summary>Secondary angled wing (non-parallel and non-perpendicular to PrimaryWing).</summary>
        public SkewedWingCluster SecondaryWing { get; set; }

        /// <summary>Obtuse bend angle between the two wings in degrees (e.g. ~140.2 deg).</summary>
        public double BendAngleDeg { get; set; }

        /// <summary>All vertical face-axis clusters sorted descending by area (includes beveled ends).</summary>
        public List<SkewedWingCluster> AllWingAxes { get; } = new List<SkewedWingCluster>();
    }

    /// <summary>
    /// Pure C# geometric utilities for Bent / Skewed Precast Walls (zero RevitAPI/WPF dependencies).
    /// Completely isolated from straight-wall ShopDrawingMath and CurvedWallShopMath.
    /// </summary>
    public static class SkewedWallShopMath
    {
        /// <summary>
        /// Minimum ratio of SecondaryWing area to PrimaryWing area to classify as a dual-wing bent wall
        /// (filters out small beveled/chamfered ends on ordinary straight walls such as L2P024).
        /// </summary>
        public const double MinSecondaryWingAreaRatio = 0.25;

        /// <summary>
        /// Absolute dot product range (0.10..0.985) corresponding to ~10 deg .. 84 deg between wing axes,
        /// excluding parallel (~0 deg) and orthogonal (~90 deg rectangular ends).
        /// </summary>
        public const double MinObliqueAbsDot = 0.10;
        public const double MaxObliqueAbsDot = 0.985;

        /// <summary>
        /// Analyzes all vertical planar faces of a wall solid to detect bent/skewed dual-wing panels
        /// and extract their canonical primary/secondary wing normals and bend angle.
        /// </summary>
        public static SkewedWallProfile AnalyzeVerticalFaces(
            IEnumerable<(Vec3D normal, double areaSqFt)> verticalFaces,
            Vec3D wallOrientation)
        {
            var profile = new SkewedWallProfile();
            if (verticalFaces == null) return profile;

            // Cluster vertical faces by undirected XY axis (n and -n belong to the same wing plane pair)
            var axisBuckets = new List<(Vec3D axis, double area)>();
            const double axisMergeCos = 0.996; // ~5 degrees

            foreach (var (rawN, area) in verticalFaces)
            {
                if (area <= 1e-4) continue;
                if (Math.Abs(rawN.Z) > 0.12) continue; // not vertical

                var n2d = new Vec3D(rawN.X, rawN.Y, 0.0).Normalize();
                if (n2d.Length < 0.5) continue;

                int matchIdx = -1;
                for (int i = 0; i < axisBuckets.Count; i++)
                {
                    if (Math.Abs(axisBuckets[i].axis.Dot(n2d)) >= axisMergeCos)
                    {
                        matchIdx = i;
                        break;
                    }
                }

                if (matchIdx >= 0)
                {
                    var cur = axisBuckets[matchIdx];
                    axisBuckets[matchIdx] = (cur.axis, cur.area + area);
                }
                else
                {
                    axisBuckets.Add((n2d, area));
                }
            }

            if (axisBuckets.Count < 2)
                return profile;

            var ordered = axisBuckets
                .OrderByDescending(b => b.area)
                .Select(b => new SkewedWingCluster
                {
                    Normal = b.axis,
                    Tangent = new Vec3D(-b.axis.Y, b.axis.X, 0.0).Normalize(),
                    TotalAreaSqFt = b.area
                })
                .ToList();

            profile.AllWingAxes.AddRange(ordered);

            var top = ordered[0];
            // Find the largest second axis that is oblique (neither parallel nor 90-deg perpendicular) to top
            SkewedWingCluster obliqueMate = null;
            foreach (var cand in ordered.Skip(1))
            {
                double absDot = Math.Abs(top.Normal.Dot(cand.Normal));
                if (absDot >= MinObliqueAbsDot && absDot <= MaxObliqueAbsDot)
                {
                    if (cand.TotalAreaSqFt >= top.TotalAreaSqFt * MinSecondaryWingAreaRatio)
                    {
                        obliqueMate = cand;
                        break;
                    }
                }
            }

            if (obliqueMate == null)
                return profile;

            // Choose PrimaryWing as the one closest to Wall.Orientation (keeps PLAN AS CAST 1 canonical)
            Vec3D orient2d = new Vec3D(wallOrientation.X, wallOrientation.Y, 0.0).Normalize();
            double dTop = orient2d.Length > 0.5 ? Math.Abs(top.Normal.Dot(orient2d)) : 1.0;
            double dMate = orient2d.Length > 0.5 ? Math.Abs(obliqueMate.Normal.Dot(orient2d)) : 0.0;

            if (dMate > dTop + 0.05)
            {
                profile.PrimaryWing = obliqueMate;
                profile.SecondaryWing = top;
            }
            else
            {
                profile.PrimaryWing = top;
                profile.SecondaryWing = obliqueMate;
            }

            double acuteRad = Math.Acos(Math.Max(-1.0, Math.Min(1.0, Math.Abs(profile.PrimaryWing.Normal.Dot(profile.SecondaryWing.Normal)))));
            profile.BendAngleDeg = 180.0 - (acuteRad * 180.0 / Math.PI);
            profile.IsSkewedOrBentWall = true;
            return profile;
        }

        /// <summary>
        /// Strict geometric parallel guard: a PlanarFace reference is valid for a linear Dimension
        /// along measureDir ONLY when its normal is parallel to measureDir (|n . measureDir| >= cosTol).
        /// Prevents Revit's "The References of the highlighted Dimension are no longer parallel" error.
        /// </summary>
        public static bool IsFaceParallelToMeasure(Vec3D faceNormal, Vec3D measureDir, double cosTol = 0.995)
        {
            double fnLen = faceNormal.Length;
            double mdLen = measureDir.Length;
            if (fnLen < 1e-9 || mdLen < 1e-9) return false;
            return Math.Abs(faceNormal.Dot(measureDir)) / (fnLen * mdLen) >= cosTol;
        }

        /// <summary>
        /// Strict geometric orthogonality guard: a linear Edge or DetailLine reference is valid for
        /// a linear Dimension along measureDir ONLY when its direction is perpendicular to measureDir.
        /// </summary>
        public static bool IsLineValidForMeasure(Vec3D lineDir, Vec3D measureDir, double orthoTol = 0.05)
        {
            double ldLen = lineDir.Length;
            double mdLen = measureDir.Length;
            if (ldLen < 1e-9 || mdLen < 1e-9) return false;
            return Math.Abs(lineDir.Dot(measureDir)) / (ldLen * mdLen) <= orthoTol;
        }

        /// <summary>
        /// Matches a source directed face normal (expressed in source WallFrame3D local coordinates)
        /// against candidate target face normals (in target WallFrame3D local coordinates).
        /// Immune to face-index changes caused by additional recesses or void cuts (e.g. 22 vs 16 faces).
        /// </summary>
        public static int FindBestMatchingNormalIndex(
            Vec3D srcLocalNormal,
            IReadOnlyList<Vec3D> dstLocalNormals,
            IReadOnlyList<double> dstAreas = null,
            double minCos = 0.85)
        {
            if (dstLocalNormals == null || dstLocalNormals.Count == 0) return -1;
            Vec3D s = srcLocalNormal.Normalize();
            if (s.Length < 0.5) return -1;

            int bestIdx = -1;
            double bestScore = double.NegativeInfinity;

            for (int i = 0; i < dstLocalNormals.Count; i++)
            {
                Vec3D d = dstLocalNormals[i].Normalize();
                double dot = s.Dot(d);
                if (dot < minCos) continue;

                double areaBonus = (dstAreas != null && i < dstAreas.Count)
                    ? Math.Min(dstAreas[i], 200.0) * 1e-4
                    : 0.0;
                double score = dot + areaBonus;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        /// <summary>
        /// Computes the 2D intersection of two infinite lines defined by (p1, n1) and (p2, n2)
        /// where line_k = { x : x . n_k = p_k . n_k }. Used to locate exact AngularDimension vertices.
        /// </summary>
        public static bool TryIntersectLines2D(
            double p1U, double p1V, double n1U, double n1V,
            double p2U, double p2V, double n2U, double n2V,
            out double intU, out double intV)
        {
            intU = 0.0;
            intV = 0.0;
            double det = n1U * n2V - n1V * n2U;
            if (Math.Abs(det) < 1e-6) return false;

            double c1 = p1U * n1U + p1V * n1V;
            double c2 = p2U * n2U + p2V * n2V;
            intU = (c1 * n2V - c2 * n1V) / det;
            intV = (n1U * c2 - n2U * c1) / det;
            return true;
        }

        /// <summary>
        /// Computes the target cut-plane position along ViewDirection for a horizontal section view,
        /// handling BOTH interior slices (0.05..0.95, e.g. Section A) AND exterior top-down views
        /// sitting above the wall top (CutPlaneNormAlongViewDir > 0.98, e.g. Section B with ElevationTop).
        /// </summary>
        public static double ComputeHorizontalSectionCutD(
            double dstDMin,
            double dstDMax,
            double cutPlaneNormAlongViewDir,
            double cutPlaneOffsetFt)
        {
            if (cutPlaneNormAlongViewDir > 0.98)
            {
                double denom = Math.Max(0.10, cutPlaneNormAlongViewDir - 0.5);
                double srcSpan = Math.Max(0.5, cutPlaneOffsetFt / denom);
                double aboveMax = Math.Max(0.20, (cutPlaneNormAlongViewDir - 1.0) * srcSpan);
                return dstDMax + Math.Min(aboveMax, 3.0);
            }

            if (cutPlaneNormAlongViewDir < 0.02)
            {
                double denom = Math.Max(0.10, 0.5 - cutPlaneNormAlongViewDir);
                double srcSpan = Math.Max(0.5, Math.Abs(cutPlaneOffsetFt) / denom);
                double belowMin = Math.Max(0.20, (-cutPlaneNormAlongViewDir) * srcSpan);
                return dstDMin - Math.Min(belowMin, 3.0);
            }

            double clamped = Math.Max(0.05, Math.Min(0.95, cutPlaneNormAlongViewDir));
            return dstDMin + clamped * (dstDMax - dstDMin);
        }

        /// <summary>
        /// Deduplicates sorted vertical coordinates (e.g. multi-recess horizontal VFace elevations)
        /// within tolFt so every recess band produces crisp non-zero segments.
        /// </summary>
        public static List<double> MergeRecessElevations(
            double wallMinV,
            double wallMaxV,
            IEnumerable<double> internalVCoords,
            double tolFt = 0.02)
        {
            var raw = new List<double> { wallMinV, wallMaxV };
            if (internalVCoords != null)
            {
                foreach (double v in internalVCoords)
                {
                    if (v > wallMinV + tolFt && v < wallMaxV - tolFt)
                        raw.Add(v);
                }
            }

            raw.Sort();
            var merged = new List<double>();
            foreach (double v in raw)
            {
                if (merged.Count == 0 || Math.Abs(v - merged[merged.Count - 1]) >= tolFt)
                    merged.Add(v);
            }
            return merged;
        }

        /// <summary>
        /// Computes canonical 6-corner bent-panel section geometry in 2D view coordinates (U, V)
        /// from the wall's vertical edge coordinates. Works symmetrically whether the beveled oblique wing
        /// is on the LEFT (Section A) or on the RIGHT (Section B).
        /// </summary>
        public static SkewedSectionGeometry ComputeSectionGeometry(
            IEnumerable<(double u, double v)> edgePtsUV,
            double nominalThicknessFt = 150.0 / 304.8)
        {
            var pts = edgePtsUV?.ToList();
            if (pts == null || pts.Count < 4) return null;

            double minU = pts.Min(p => p.u);
            double maxU = pts.Max(p => p.u);
            double minV = pts.Min(p => p.v);
            double maxV = pts.Max(p => p.v);
            double spanU = maxU - minU;
            double spanV = maxV - minV;
            if (spanU < 0.2 || spanV < 0.2) return null;

            // Identify which horizontal side (Left = minU, Right = maxU) holds the straight Wing 1 end (near minV)
            // vs the angled Wing 2 bevel end (near maxV)
            var leftPts = pts.Where(p => Math.Abs(p.u - minU) < 0.03).ToList();
            var rightPts = pts.Where(p => Math.Abs(p.u - maxU) < 0.03).ToList();
            double leftAvgV = leftPts.Count > 0 ? leftPts.Average(p => p.v) : minV;
            double rightAvgV = rightPts.Count > 0 ? rightPts.Average(p => p.v) : maxV;

            bool bevelOnLeft = leftAvgV > rightAvgV;

            // Straight Wing 1 sits along minV .. minV + T; detect exact thickness T from straight-end vertical edges
            var straightEndPts = bevelOnLeft ? rightPts : leftPts;
            double wallT = nominalThicknessFt;
            var straightTopCands = straightEndPts
                .Where(p => p.v > minV + 0.10 && p.v < maxV - 0.10)
                .OrderByDescending(p => p.v)
                .ToList();
            if (straightTopCands.Count > 0)
                wallT = straightTopCands[0].v - minV;
            double wing1InnerV = minV + wallT;

            // Outer fold corner: vertex on bottom face (v ≈ minV) opposite the straight end
            var bottomPts = pts.Where(p => Math.Abs(p.v - minV) < 0.03).ToList();
            double outerFoldU = bevelOnLeft
                ? bottomPts.Min(p => p.u)
                : bottomPts.Max(p => p.u);

            // Inner fold corner: vertex on Wing 1 inner face (v ≈ wing1InnerV) closest to mid-span (away from straight end)
            var innerWing1Pts = pts.Where(p => Math.Abs(p.v - wing1InnerV) < 0.04).ToList();
            double innerFoldU = innerWing1Pts.Count > 0
                ? (bevelOnLeft ? innerWing1Pts.Min(p => p.u) : innerWing1Pts.Max(p => p.u))
                : outerFoldU;

            // Bevel outer corner: extreme vertex on bevel side (u ≈ minU if bevelOnLeft else maxU)
            var bevelSidePts = bevelOnLeft ? leftPts : rightPts;
            double bevelOuterU = bevelOnLeft ? minU : maxU;
            double bevelOuterV = bevelSidePts.Count > 0 ? bevelSidePts.Max(p => p.v) : maxV;

            // Bevel top corner: vertex at top (v ≈ maxV)
            var topPts = pts.Where(p => Math.Abs(p.v - maxV) < 0.03).ToList();
            double bevelTopU = topPts.Count > 0
                ? (bevelOnLeft ? topPts.Min(p => p.u) : topPts.Max(p => p.u))
                : bevelOuterU;

            // Wing 2 tangent (from InnerFold -> BevelTop) and outward normal (pointing away from wall above Wing 2)
            double tu = bevelTopU - innerFoldU;
            double tv = maxV - wing1InnerV;
            double tLen = Math.Sqrt(tu * tu + tv * tv);
            if (tLen < 0.1) return null;
            tu /= tLen;
            tv /= tLen;

            // Outward normal on the upper/inner-fold side of Wing 2 has positive V component (pointing toward +V / away from bottom)
            double nu = -tv;
            double nv = tu;
            if (nv < 0.0) { nu = -nu; nv = -nv; }

            return new SkewedSectionGeometry
            {
                BevelOnLeft = bevelOnLeft,
                MinU = minU,
                MaxU = maxU,
                MinV = minV,
                MaxV = maxV,
                WallThicknessFt = wallT,
                Wing1InnerV = wing1InnerV,
                StraightEndU = bevelOnLeft ? maxU : minU,
                OuterFoldU = outerFoldU,
                InnerFoldU = innerFoldU,
                BevelOuterU = bevelOuterU,
                BevelOuterV = bevelOuterV,
                BevelTopU = bevelTopU,
                Wing2TanU = tu,
                Wing2TanV = tv,
                Wing2NormU = nu,
                Wing2NormV = nv
            };
        }

        /// <summary>
        /// Determines whether a target PlanAsCast elevation view should automatically step up to
        /// a coarser standard architectural scale (e.g. 1:40 -> 1:50) when the target panel is much
        /// taller than the template panel so it never collides with Section A / B on the sheet.
        /// </summary>
        public static int ComputeAdaptiveElevationScale(int templateScale, double srcWallHeightFt, double dstWallHeightFt)
        {
            if (templateScale <= 0 || srcWallHeightFt < 0.5 || dstWallHeightFt <= srcWallHeightFt * 1.18)
                return templateScale;

            double ratio = dstWallHeightFt / srcWallHeightFt;
            double idealScale = templateScale * ratio;
            int[] stdScales = { 20, 25, 40, 50, 75, 100 };
            foreach (int s in stdScales)
            {
                if (s > templateScale && s >= idealScale * 0.88)
                    return s;
            }
            return stdScales[stdScales.Length - 1];
        }
    }

    /// <summary>
    /// Canonical 6-corner geometry of a bent/skewed precast panel in a horizontal section view (U, V).
    /// </summary>
    public sealed class SkewedSectionGeometry
    {
        public bool BevelOnLeft { get; set; }
        public double MinU { get; set; }
        public double MaxU { get; set; }
        public double MinV { get; set; }
        public double MaxV { get; set; }
        public double WallThicknessFt { get; set; }
        public double Wing1InnerV { get; set; }
        public double StraightEndU { get; set; }
        public double OuterFoldU { get; set; }
        public double InnerFoldU { get; set; }
        public double BevelOuterU { get; set; }
        public double BevelOuterV { get; set; }
        public double BevelTopU { get; set; }
        public double Wing2TanU { get; set; }
        public double Wing2TanV { get; set; }
        public double Wing2NormU { get; set; }
        public double Wing2NormV { get; set; }
    }
}
