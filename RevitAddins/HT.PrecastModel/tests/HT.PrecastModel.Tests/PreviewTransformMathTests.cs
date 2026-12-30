using System;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class PreviewTransformMathTests
    {
        [Fact]
        public void CreateWallFrame_IsRightHandedOrthonormal()
        {
            // Diagonal wall at 36.87 deg
            var p0 = new Vec3(10, 20, 0);
            var p1 = new Vec3(18, 26, 0); // length 10 ft
            var interiorNormal = new Vec3(-0.6, 0.8, 0);

            var frame = PreviewTransformMath.CreateWallFrame(p0, p1, 0, 10, interiorNormal);

            Assert.Equal(0.8, frame.AxisU.X, 6);
            Assert.Equal(0.6, frame.AxisU.Y, 6);
            Assert.Equal(0.0, frame.AxisU.Z, 6);

            // U x N must equal W = (0, 0, 1)
            var cross = PreviewTransformMath.Cross(frame.AxisU, frame.AxisN);
            Assert.Equal(0.0, cross.X, 6);
            Assert.Equal(0.0, cross.Y, 6);
            Assert.Equal(1.0, cross.Z, 6);
            Assert.Equal(1.0, frame.InteriorNormalSign);

            // Midpoint maps to (0, 0, 0)
            var midLocal = PreviewTransformMath.WorldFtToLocalMeters(frame, new Vec3(14, 23, 5));
            Assert.Equal(0.0, midLocal.X, 6);
            Assert.Equal(0.0, midLocal.Y, 6);
            Assert.Equal(0.0, midLocal.Z, 6);
        }

        [Fact]
        public void BuildFaceHostedInstanceMatrix_PreservesRightHandednessAndMapsAxes()
        {
            // Wall along +X from (0,0,0) to (10,0,0), height 10 ft, Interior face at Y = +0.5 with normal (0,1,0)
            var frame = PreviewTransformMath.CreateWallFrame(
                new Vec3(0, 0, 0), new Vec3(10, 0, 0), 0, 10, new Vec3(0, 1, 0));

            // Place Grout tube at bottom center (5, 0.5, 0) with refDir = +Z (up), faceNormal = +Y
            var matrix = PreviewTransformMath.BuildFaceHostedInstanceMatrix(
                frame,
                placePtWorldFt: new Vec3(5, 0.5, 0),
                refDirWorld: new Vec3(0, 0, 1),
                faceNormalWorld: new Vec3(0, 1, 0));

            // Determinant must be +1 (no mirror / no inside-out winding)
            Assert.Equal(1.0, matrix.Determinant3x3(), 6);

            // Origin maps to (0, +0.5*0.3048, -5*0.3048)
            var o = matrix.TransformPoint(new Vec3(0, 0, 0));
            Assert.Equal(0.0, o.X, 6);
            Assert.Equal(0.5 * PreviewTransformMath.FeetToMeters, o.Y, 6);
            Assert.Equal(-5.0 * PreviewTransformMath.FeetToMeters, o.Z, 6);

            // Family +X aligns with refDir (+Z)
            var px = matrix.TransformPoint(new Vec3(1, 0, 0)) - o;
            Assert.Equal(0.0, px.X, 6);
            Assert.Equal(0.0, px.Y, 6);
            Assert.Equal(1.0, px.Z, 6);

            // Family +Z aligns with faceNormal (+Y)
            var pz = matrix.TransformPoint(new Vec3(0, 0, 1)) - o;
            Assert.Equal(0.0, pz.X, 6);
            Assert.Equal(1.0, pz.Y, 6);
            Assert.Equal(0.0, pz.Z, 6);
        }

        [Fact]
        public void BuildFaceHostedInstanceMatrix_RotatedWall_AlignsEdgeLifterAlongWallDir()
        {
            // Wall rotated 90 deg: along +Y from (0,0,0) to (0,10,0)
            var frame = PreviewTransformMath.CreateWallFrame(
                new Vec3(0, 0, 0), new Vec3(0, 10, 0), 0, 10, new Vec3(-1, 0, 0));

            // Edge lifter on Left edge: refDir = wallDir = (0, 1, 0), faceNormal = (-1, 0, 0)
            var matrix = PreviewTransformMath.BuildFaceHostedInstanceMatrix(
                frame,
                placePtWorldFt: new Vec3(-0.3, 0, 5),
                refDirWorld: new Vec3(0, 1, 0),
                faceNormalWorld: new Vec3(-1, 0, 0));

            Assert.Equal(1.0, matrix.Determinant3x3(), 6);

            var o = matrix.TransformPoint(new Vec3(0, 0, 0));
            // Left edge is at local X = -5 ft = -1.524 m
            Assert.Equal(-5.0 * PreviewTransformMath.FeetToMeters, o.X, 6);
            Assert.Equal(0.0, o.Z, 6);

            // Family +X must align with local +X (along wall dir)
            var px = matrix.TransformPoint(new Vec3(1, 0, 0)) - o;
            Assert.Equal(1.0, px.X, 6);
            Assert.Equal(0.0, px.Y, 6);
            Assert.Equal(0.0, px.Z, 6);
        }

        [Fact]
        public void OrthoWallMmToScreenPx_MatchesWpfOrthographicCameraExactProjection()
        {
            // Wall 4000mm x 3000mm, Viewport 800x600, orthoWidth = 8.0 m => pxPerMeter = 100 px/m
            // viewDirYSign = +1 => +X goes right (+100 px/m), +Z goes up (-100 px/m)
            var center = PreviewTransformMath.OrthoWallMmToScreenPx(
                2000, 1500, 4000, 3000, 800, 600, 8.0, 0, 0, +1.0);
            Assert.Equal(400.0, center.px, 6);
            Assert.Equal(300.0, center.py, 6);

            // Top-right corner (4000, 3000) -> +2m X, +1.5m Z => (600, 150)
            var tr = PreviewTransformMath.OrthoWallMmToScreenPx(
                4000, 3000, 4000, 3000, 800, 600, 8.0, 0, 0, +1.0);
            Assert.Equal(600.0, tr.px, 6);
            Assert.Equal(150.0, tr.py, 6);

            // Flipped side (viewDirYSign = -1): x=4000 maps to LEFT (200, 150)
            var trFlipped = PreviewTransformMath.OrthoWallMmToScreenPx(
                4000, 3000, 4000, 3000, 800, 600, 8.0, 0, 0, -1.0);
            Assert.Equal(200.0, trFlipped.px, 6);
            Assert.Equal(150.0, trFlipped.py, 6);
        }

        [Fact]
        public void ComputeFitOrthoWidthMeters_FitsWithinPaddedViewport()
        {
            double orthoW = PreviewTransformMath.ComputeFitOrthoWidthMeters(
                wallLengthM: 4.0, wallHeightM: 3.0,
                viewportW: 800, viewportH: 600,
                padLeftPx: 100, padRightPx: 100, padTopPx: 100, padBottomPx: 100);

            // availW = 600 -> 150 px/m; availH = 400 -> 133.333 px/m => min = 133.333 px/m => orthoW = 800 / 133.333 = 6.0 m
            Assert.Equal(6.0, orthoW, 5);
        }

        [Fact]
        public void ComputeBasisXAlignmentAngleRad_Fixes90DegCylindricalFaceRotation()
        {
            // Real Revit CylindricalFace bug observed on wall 1977757:
            // actualBx = (0.7071, -0.7071, 0), actualBz = (0.7071, 0.7071, 0), desired = (0, 0, +1)
            double s = Math.Sqrt(0.5);
            double ang = PreviewTransformMath.ComputeBasisXAlignmentAngleRad(
                actualBasisX: new Vec3(s, -s, 0),
                actualBasisZ: new Vec3(s, s, 0),
                desiredRefDir: new Vec3(0, 0, 1));

            Assert.Equal(-Math.PI / 2.0, ang, 5);

            // Already aligned returns 0
            double angZero = PreviewTransformMath.ComputeBasisXAlignmentAngleRad(
                actualBasisX: new Vec3(0, 0, 1),
                actualBasisZ: new Vec3(s, s, 0),
                desiredRefDir: new Vec3(0, 0, 1));
            Assert.Equal(0.0, angZero, 6);
        }
    }
}
