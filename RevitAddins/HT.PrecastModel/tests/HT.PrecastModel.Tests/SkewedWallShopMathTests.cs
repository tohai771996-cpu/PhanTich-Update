using System;
using System.Collections.Generic;
using HT.PrecastModel.Core.ShopDrawing;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class SkewedWallShopMathTests
    {
        [Fact]
        public void AnalyzeVerticalFaces_DetectsL2WP8AndSL3CP007BentCornerWall()
        {
            // Real L2-WP8 face normals and areas from Revit
            var faces = new List<(Vec3D, double)>
            {
                (new Vec3D(-0.769, -0.640, 0), 30.40),
                (new Vec3D(-1.000,  0.000, 0), 26.24),
                (new Vec3D( 0.769,  0.640, 0), 24.24),
                (new Vec3D( 1.000,  0.000, 0), 22.67),
                (new Vec3D( 0.862, -0.507, 0),  7.39),
                (new Vec3D( 0.000,  1.000, 0),  6.95)
            };

            SkewedWallProfile prof = SkewedWallShopMath.AnalyzeVerticalFaces(faces, new Vec3D(1, 0, 0));

            Assert.True(prof.IsSkewedOrBentWall);
            Assert.NotNull(prof.PrimaryWing);
            Assert.NotNull(prof.SecondaryWing);
            Assert.InRange(prof.BendAngleDeg, 139.5, 141.0);
            Assert.True(Math.Abs(prof.PrimaryWing.Normal.X) > 0.99);
            Assert.True(Math.Abs(prof.SecondaryWing.Normal.X) > 0.75 && Math.Abs(prof.SecondaryWing.Normal.Y) > 0.60);
        }

        [Fact]
        public void AnalyzeVerticalFaces_RejectsStraightRectangularWallAndSmallChamferWall()
        {
            // Standard rectangular wall with a small beveled end (10% of side face area)
            var faces = new List<(Vec3D, double)>
            {
                (new Vec3D( 0,  1, 0), 120.0),
                (new Vec3D( 0, -1, 0), 120.0),
                (new Vec3D( 1,  0, 0),   8.5),
                (new Vec3D(-0.866, 0.5, 0), 9.0)
            };

            SkewedWallProfile prof = SkewedWallShopMath.AnalyzeVerticalFaces(faces, new Vec3D(0, 1, 0));
            Assert.False(prof.IsSkewedOrBentWall);
        }

        [Fact]
        public void ParallelAndOrthogonalGuards_PreventNonParallelDimensionErrors()
        {
            var wing1Normal = new Vec3D(1.0, 0.0, 0.0);
            var wing2Normal = new Vec3D(0.769, 0.640, 0.0).Normalize();
            var verticalEdge = new Vec3D(0.0, 0.0, 1.0);

            Assert.True(SkewedWallShopMath.IsFaceParallelToMeasure(wing1Normal, wing1Normal));
            Assert.False(SkewedWallShopMath.IsFaceParallelToMeasure(wing2Normal, wing1Normal));
            Assert.True(SkewedWallShopMath.IsFaceParallelToMeasure(wing2Normal, wing2Normal));

            // Vertical edges are perpendicular to ANY horizontal measure direction (both Wing 1 & Wing 2!)
            Assert.True(SkewedWallShopMath.IsLineValidForMeasure(verticalEdge, wing1Normal));
            Assert.True(SkewedWallShopMath.IsLineValidForMeasure(verticalEdge, wing2Normal));
            Assert.False(SkewedWallShopMath.IsLineValidForMeasure(wing1Normal, wing1Normal));
        }

        [Fact]
        public void FindBestMatchingNormalIndex_MatchesFaceAcrossDifferentRecessCounts()
        {
            var dstNormals = new List<Vec3D>
            {
                new Vec3D(-1.0, 0.0, 0.0),
                new Vec3D( 0.769, 0.640, 0.0),
                new Vec3D( 0.862, -0.507, 0.0),
                new Vec3D( 1.0, 0.0, 0.0)
            };
            var dstAreas = new List<double> { 36.8, 30.6, 10.2, 28.6 };

            int idx140A = SkewedWallShopMath.FindBestMatchingNormalIndex(new Vec3D(1.0, 0.0, 0.0), dstNormals, dstAreas);
            int idx140B = SkewedWallShopMath.FindBestMatchingNormalIndex(new Vec3D(0.769, 0.640, 0.0), dstNormals, dstAreas);
            int idxBevel = SkewedWallShopMath.FindBestMatchingNormalIndex(new Vec3D(0.862, -0.507, 0.0), dstNormals, dstAreas);

            Assert.Equal(3, idx140A);
            Assert.Equal(1, idx140B);
            Assert.Equal(2, idxBevel);
        }

        [Fact]
        public void ComputeHorizontalSectionCutD_PreservesExactTopClearanceForElevationTopSectionB()
        {
            // B- L2-WP8 real values: srcDMin=42.881, srcDMax=57.087, origD=57.738 (0.651 ft above top)
            double srcSpan = 57.087 - 42.881;
            double cutNorm = (57.738 - 42.881) / srcSpan;
            double cutOff = 57.738 - 0.5 * (42.881 + 57.087);

            // SL3-CP007: dstDMin=57.152, dstDMax=77.100
            double desiredD = SkewedWallShopMath.ComputeHorizontalSectionCutD(57.152, 77.100, cutNorm, cutOff);
            Assert.InRange(desiredD, 77.74, 77.76); // 77.100 + 0.651 = 77.751!

            // Interior cut (Section A): 0.887 stays proportional inside wall
            double secAD = SkewedWallShopMath.ComputeHorizontalSectionCutD(57.152, 77.100, 0.887, 5.5);
            Assert.InRange(secAD, 57.152 + 0.88 * (77.100 - 57.152), 57.152 + 0.89 * (77.100 - 57.152));
        }

        [Fact]
        public void TryIntersectLines2D_ComputesExactVertexOf140DegCorner()
        {
            // Line 1: U = 0 (normal (1,0)), Line 2: passes through (0, 2) with normal (0,1)
            bool ok = SkewedWallShopMath.TryIntersectLines2D(0, 5, 1, 0, 3, 2, 0, 1, out double u, out double v);
            Assert.True(ok);
            Assert.Equal(0.0, u, 6);
            Assert.Equal(2.0, v, 6);
        }

        [Fact]
        public void MergeRecessElevations_MergesAllDualRecessBandsOnSL3CP007()
        {
            // SL3-CP007: 0..6080mm with recesses 1850..2040 and 5080..5740 (converted to ft)
            var merged = SkewedWallShopMath.MergeRecessElevations(
                0.0, 6080.0 / 304.8,
                new[] { 1850.0 / 304.8, 2040.0 / 304.8, 2040.5 / 304.8, 5080.0 / 304.8, 5740.0 / 304.8 });

            Assert.Equal(6, merged.Count); // 0, 1850, 2040, 5080, 5740, 6080 -> 5 segments!
        }

        [Fact]
        public void ComputeSectionGeometry_ExtractsExact6CornersForSectionAAndSectionB()
        {
            const double mm = 1.0 / 304.8;
            // Real Section A vertices from L2-WP8 / SL3-CP007 (bevel on LEFT)
            var ptsA = new (double, double)[]
            {
                (0.0 * mm, 417.1 * mm), (137.4 * mm, 497.9 * mm),
                (501.3 * mm, 0.0 * mm), (555.6 * mm, 130.0 * mm), (555.6 * mm, 150.0 * mm),
                (1064.2 * mm, 0.0 * mm), (1064.2 * mm, 130.0 * mm), (1064.2 * mm, 150.0 * mm)
            };
            SkewedSectionGeometry gA = SkewedWallShopMath.ComputeSectionGeometry(ptsA);
            Assert.NotNull(gA);
            Assert.True(gA.BevelOnLeft);
            Assert.InRange(gA.WallThicknessFt * 304.8, 149.5, 150.5);
            Assert.InRange(gA.BevelTopU * 304.8, 137.0, 138.0);
            Assert.InRange(gA.InnerFoldU * 304.8, 555.0, 556.0);
            Assert.InRange(gA.OuterFoldU * 304.8, 501.0, 502.0);
            Assert.InRange(gA.BevelOuterV * 304.8, 416.5, 417.5);
            // Wing 2 tangent along Section A: (-0.769, +0.640)
            Assert.InRange(gA.Wing2TanU, -0.78, -0.75);
            Assert.InRange(gA.Wing2TanV, 0.62, 0.66);

            // Real Section B vertices from L2-WP8 / SL3-CP007 (bevel on RIGHT)
            var ptsB = new (double, double)[]
            {
                (0.0 * mm, 0.0 * mm), (0.0 * mm, 130.0 * mm), (0.0 * mm, 150.0 * mm),
                (508.6 * mm, 130.0 * mm), (508.6 * mm, 150.0 * mm), (562.9 * mm, 0.0 * mm),
                (926.8 * mm, 497.9 * mm), (1064.2 * mm, 417.1 * mm)
            };
            SkewedSectionGeometry gB = SkewedWallShopMath.ComputeSectionGeometry(ptsB);
            Assert.NotNull(gB);
            Assert.False(gB.BevelOnLeft);
            Assert.InRange(gB.InnerFoldU * 304.8, 508.0, 509.0);
            Assert.InRange(gB.OuterFoldU * 304.8, 562.5, 563.5);
            Assert.InRange(gB.BevelTopU * 304.8, 926.0, 927.5);
            Assert.InRange(gB.Wing2TanU, 0.75, 0.78);
            Assert.InRange(gB.Wing2TanV, 0.62, 0.66);
        }

        [Fact]
        public void ComputeAdaptiveElevationScale_Steps1To40UpTo1To50For6080mmWall()
        {
            // Similar height (straight/curved normal case): keeps 1:40 untouched!
            Assert.Equal(40, SkewedWallShopMath.ComputeAdaptiveElevationScale(40, 4330.0 / 304.8, 4600.0 / 304.8));
            // Much taller wall (4330mm -> 6080mm): steps 1:40 -> 1:50 cleanly!
            Assert.Equal(50, SkewedWallShopMath.ComputeAdaptiveElevationScale(40, 4330.0 / 304.8, 6080.0 / 304.8));
        }

        [Fact]
        public void AssemblyElevationPreviewData_FormatsWallKindBadgeCleanly()
        {
            var straight = new AssemblyElevationPreviewData { WallKind = WallGeometryKind.Straight };
            Assert.Equal(string.Empty, straight.WallKindBadge);

            var curved = new AssemblyElevationPreviewData
            {
                WallKind = WallGeometryKind.Curved,
                CurvedRadiusMm = 1850,
                CurvedSweepDeg = 90
            };
            Assert.Contains("CURVED", curved.WallKindBadge);
            Assert.Contains("1850", curved.WallKindBadge);

            var bent = new AssemblyElevationPreviewData
            {
                WallKind = WallGeometryKind.SkewedBent,
                BendAngleDeg = 140.2
            };
            Assert.Contains("BENT", bent.WallKindBadge);
            Assert.Contains("140.2", bent.WallKindBadge);
        }
    }
}
