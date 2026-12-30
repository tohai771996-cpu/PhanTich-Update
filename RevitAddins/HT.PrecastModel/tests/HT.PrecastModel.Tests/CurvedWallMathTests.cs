using System;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class CurvedWallMathTests
    {
        // Exact measurements from real Revit curved wall ID 1977757 (Hunter Precast Solace)
        // Center = (-32069.7, 7700.0) mm, R_center = 1850 mm, Sweep = +90 deg (CCW from pi to 3pi/2)
        private static readonly Vec3 CenterFt = new Vec3(-32069.7 / 304.8, 7700.0 / 304.8, 13100.0 / 304.8);
        private static readonly Vec3 P0Ft = new Vec3(-33919.7 / 304.8, 7700.0 / 304.8, 13100.0 / 304.8);
        private static readonly Vec3 P1Ft = new Vec3(-32069.7 / 304.8, 5850.0 / 304.8, 13100.0 / 304.8);
        private static readonly Vec3 MidFt = new Vec3(
            (-32069.7 - 1850.0 * Math.Sqrt(0.5)) / 304.8,
            (7700.0 - 1850.0 * Math.Sqrt(0.5)) / 304.8,
            13100.0 / 304.8);

        [Fact]
        public void ComputeStartAndSignedSweep_MatchesWall1977757_90DegCCW()
        {
            var (startRad, sweepRad) = CurvedWallMath.ComputeStartAndSignedSweep(CenterFt, P0Ft, MidFt, P1Ft);

            Assert.Equal(Math.PI, Math.Abs(startRad), 5);
            Assert.Equal(Math.PI / 2.0, sweepRad, 5);
        }

        [Fact]
        public void HostFaceArcLengths_MatchExactRevitMeasurementsForConvexConcaveAndRebate()
        {
            var (startRad, sweepRad) = CurvedWallMath.ComputeStartAndSignedSweep(CenterFt, P0Ft, MidFt, P1Ft);

            var convexInterior = new CurvedArcSpec(CenterFt, 1925.0 / 304.8, startRad, sweepRad, +1.0);
            var concaveExterior = new CurvedArcSpec(CenterFt, 1775.0 / 304.8, startRad, sweepRad, -1.0);
            var rebateF08 = new CurvedArcSpec(CenterFt, 1795.0 / 304.8, startRad, sweepRad, -1.0);

            Assert.Equal(3023.78, convexInterior.ArcLengthMm, 1);
            Assert.Equal(2788.16, concaveExterior.ArcLengthMm, 1);
            Assert.Equal(2819.58, rebateF08.ArcLengthMm, 1);
        }

        [Fact]
        public void EvaluateOnCylinder_ComputesExactNormalsAndPerpendicularTangents()
        {
            var (startRad, sweepRad) = CurvedWallMath.ComputeStartAndSignedSweep(CenterFt, P0Ft, MidFt, P1Ft);
            var convex = new CurvedArcSpec(CenterFt, 1925.0 / 304.8, startRad, sweepRad, +1.0);
            double zFt = 15810.0 / 304.8;

            // Midpoint: normal = (-0.7071, -0.7071, 0), tangent perpendicular to normal
            var mid = CurvedWallMath.EvaluateOnCylinder(convex, convex.ArcLengthMm / 2.0, zFt);
            Assert.Equal(-Math.Sqrt(0.5), mid.NormalWorld.X, 4);
            Assert.Equal(-Math.Sqrt(0.5), mid.NormalWorld.Y, 4);
            Assert.Equal(0.0, mid.NormalWorld.Z, 6);
            Assert.Equal(0.0, mid.NormalWorld.Dot(mid.TangentAlongWallWorld), 6);

            // Endpoints P0 and P1 tangents are 90 degrees apart
            var atP0 = CurvedWallMath.EvaluateOnCylinder(convex, 0.0, zFt);
            var atP1 = CurvedWallMath.EvaluateOnCylinder(convex, convex.ArcLengthMm, zFt);
            Assert.Equal(0.0, atP0.TangentAlongWallWorld.Dot(atP1.TangentAlongWallWorld), 6);
            // At P0 (theta = pi), CCW tangent is (0, -1, 0)
            Assert.Equal(0.0, atP0.TangentAlongWallWorld.X, 5);
            Assert.Equal(-1.0, atP0.TangentAlongWallWorld.Y, 5);
            // At P1 (theta = 3pi/2), CCW tangent is (+1, 0, 0)
            Assert.Equal(1.0, atP1.TangentAlongWallWorld.X, 5);
            Assert.Equal(0.0, atP1.TangentAlongWallWorld.Y, 5);
        }

        [Fact]
        public void ComputeStartAndSignedSweep_ClockwiseArc_ReturnsNegativeSweep()
        {
            // Reverse P0 and P1 -> CW arc of -90 deg
            var (_, sweepRad) = CurvedWallMath.ComputeStartAndSignedSweep(CenterFt, P1Ft, MidFt, P0Ft);
            Assert.Equal(-Math.PI / 2.0, sweepRad, 5);
        }
    }
}
