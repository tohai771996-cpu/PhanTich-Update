using System;
using System.Collections.Generic;
using HT.PrecastModel.Core.ShopDrawing;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class CurvedWallShopMathTests
    {
        [Fact]
        public void ComputeArcMetrics_MatchesL2WP2AndSL3CP002ExactGeometry()
        {
            // L2-WP2 / SL3-CP002: R_mid = 1850mm, T = 150mm, Sweep = 90 deg, ArcL = 2906mm
            double rMid = 1850.0 / 304.8;
            double thick = 150.0 / 304.8;
            double arcLen = rMid * (Math.PI / 2.0);

            var center = new Vec3D(0, 0, 0);
            double s = Math.Sqrt(0.5);
            var midPt = new Vec3D(-rMid * s, -rMid * s, 0);
            var viewRight = new Vec3D(-s, s, 0);
            var viewUp = new Vec3D(s, s, 0); // points toward center (+V) -> wall curves downward (-V)

            CurvedWallArcMetrics m = CurvedWallShopMath.ComputeArcMetrics(
                center, midPt, rMid, thick, arcLen, viewRight, viewUp);

            Assert.Equal(-1.0, m.ConvexSignV, 6);
            Assert.Equal(1775.0, m.InnerRadiusFt * 304.8, 1);
            Assert.Equal(1925.0, m.OuterRadiusFt * 304.8, 1);
            Assert.Equal(2722.4, m.WidthFt * 304.8, 1);
            Assert.Equal(669.9, m.DepthFt * 304.8, 1);
            Assert.Equal(106.1, (m.InnerEndLeftU - m.OuterEndLeftU) * 304.8, 1);
            Assert.Equal(2510.2, (m.InnerEndRightU - m.InnerEndLeftU) * 304.8, 1);
            Assert.Equal(3023.8, m.OuterArcLengthFt * 304.8, 1);
        }

        [Fact]
        public void EvaluatePolarUV_AndComputeThetaFromMid_RoundTrips()
        {
            double rMid = 1855.0 / 304.8;
            double thick = 150.0 / 304.8;
            double arcLen = 1052.0 / 304.8; // SL3-CP006 (~32.5 deg)

            var center = new Vec3D(10, 20, 0);
            var rad = new Vec3D(-0.96, 0.28, 0).Normalize();
            var midPt = center + rad * rMid;
            var viewUp = rad * -1.0;
            var viewRight = new Vec3D(-viewUp.Y, viewUp.X, 0).Normalize();

            CurvedWallArcMetrics m = CurvedWallShopMath.ComputeArcMetrics(
                center, midPt, rMid, thick, arcLen, viewRight, viewUp);

            double testTheta = 0.22; // radians
            var (u, v) = CurvedWallShopMath.EvaluatePolarUV(m, m.OuterRadiusFt, testTheta);
            double thetaBack = CurvedWallShopMath.ComputeThetaFromMid(m, u, v);
            Assert.Equal(testTheta, thetaBack, 6);
        }

        [Fact]
        public void FormatArcLengthOverrideMm_ComputesExactMmWithZeroWidthSuffix()
        {
            double rOut = 1925.0 / 304.8;
            string s = CurvedWallShopMath.FormatArcLengthOverrideMm(rOut, Math.PI / 2.0);
            Assert.Equal("3024\u200B", s);
        }

        [Fact]
        public void DeduplicateByCoord_EliminatesStackedZeroMmDuplicates()
        {
            // Simulate SL3-CP002 with 4 Bracing Props stacked at 2 U coords (27371.8mm and 28871.0mm)
            var items = new List<(int id, double u)>
            {
                (1, 27371.8 / 304.8),
                (2, 27371.8 / 304.8),
                (3, 28871.0 / 304.8),
                (4, 28871.0 / 304.8)
            };
            var dedup = CurvedWallShopMath.DeduplicateByCoord(items, x => x.u, 0.03);
            Assert.Equal(2, dedup.Count);
        }
    }
}
