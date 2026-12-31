using System;
using HT.PrecastModel.Core.CopyComponents;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class CopyCoordinateMathTests
    {
        [Theory]
        [InlineData("VOID RECESS", "200x50", "", true)]
        [InlineData("Opening Void", "Default", "", true)]
        [InlineData("Void Tube", "D50", "", false)]
        [InlineData("HPCE_VOID_TUBE", "50mm", "", false)]
        [InlineData("Cast-in Plate", "CP1", "", false)]
        public void IsVoidNameIgnored_FiltersVoidsButKeepsVoidTubes(string fam, string typ, string el, bool expectedIgnored)
        {
            Assert.Equal(expectedIgnored, CopyCoordinateMath.IsVoidNameIgnored(fam, typ, el));
        }

        [Fact]
        public void MapCoordinate1D_Smart9Zone_AnchorsEdgesAndCentersMiddle()
        {
            // Source span [0, 10], Target span [0, 20]
            // Left 25% edge (val=1.0 -> rel=0.10): keeps distance 1.0 from min_d -> 1.0
            Assert.Equal(1.0, CopyCoordinateMath.MapCoordinate1D(1.0, 0, 10, 0, 20, CoordinateMappingMode.NineZone), 6);
            // Right 25% edge (val=9.0 -> rel=0.90): keeps distance 1.0 from max_d -> 19.0
            Assert.Equal(19.0, CopyCoordinateMath.MapCoordinate1D(9.0, 0, 10, 0, 20, CoordinateMappingMode.NineZone), 6);
            // Middle (val=5.0 -> mid_s): maps to mid_d = 10.0
            Assert.Equal(10.0, CopyCoordinateMath.MapCoordinate1D(5.0, 0, 10, 0, 20, CoordinateMappingMode.NineZone), 6);
            // Middle offset (val=6.0 -> mid_s + 1): maps to mid_d + 1 = 11.0
            Assert.Equal(11.0, CopyCoordinateMath.MapCoordinate1D(6.0, 0, 10, 0, 20, CoordinateMappingMode.NineZone), 6);
        }

        [Fact]
        public void MapCoordinate1D_OriginAndCenterModes_WorkCorrectly()
        {
            Assert.Equal(2.0, CopyCoordinateMath.MapCoordinate1D(2.0, 0, 10, 0, 20, CoordinateMappingMode.Origin), 6);
            Assert.Equal(7.0, CopyCoordinateMath.MapCoordinate1D(2.0, 0, 10, 0, 20, CoordinateMappingMode.Center), 6);
        }

        [Fact]
        public void CurvedFrame_ProjectAndEvaluate_RoundTripsAccurately()
        {
            var fr = new CurvilinearFrameMetrics
            {
                IsCurved = true,
                ArcRadius = 10.0,
                ArcCenter = new Vec3(5.0, 5.0, 0.0),
                ArcV0 = Vec3.BasisX,
                ArcT0 = Vec3.BasisY,
                ArcNz = 1.0,
                RadialSign = -1.0,
                MinU = 0.0,
                MaxU = 10.0 * (Math.PI / 2.0),
                MinV = -0.3,
                MaxV = 0.3,
                MinW = 0.0,
                MaxW = 10.0
            };

            // Point at angle 30 deg, radius 10.2 (v = -0.2), z = 4.5
            double ang = Math.PI / 6.0;
            var pt = new Vec3(5.0 + 10.2 * Math.Cos(ang), 5.0 + 10.2 * Math.Sin(ang), 4.5);

            var (u, v, w, eu, ev, ew) = CopyCoordinateMath.ProjectToFrame(fr, pt);
            Assert.Equal(10.0 * ang, u, 6);
            Assert.Equal(-0.2, v, 6);
            Assert.Equal(4.5, w, 6);

            var (ptBack, euBack, evBack, ewBack) = CopyCoordinateMath.EvaluateAtUvw(fr, u, v, w);
            Assert.True(pt.DistanceTo(ptBack) < 1e-6);
            Assert.True(eu.DistanceTo(euBack) < 1e-6);
            Assert.True(ev.DistanceTo(evBack) < 1e-6);
            Assert.True(ew.DistanceTo(ewBack) < 1e-6);
        }

        [Fact]
        public void FlipFrame180_ReversesFrontBackAndLeftRight()
        {
            var src = new CurvilinearFrameMetrics
            {
                IsCurved = false,
                Wx = Vec3.BasisX,
                Wy = Vec3.BasisY,
                Wz = Vec3.BasisZ,
                MinU = 0, MaxU = 10,
                MinV = -0.5, MaxV = 0.5,
                MinW = 0, MaxW = 8
            };
            var dstFlipped = CopyCoordinateMath.FlipFrame180(src);

            // Component near left edge (u=1), on front face (v=0.5), normal=+Y
            var (ptD, handD, normD) = CopyCoordinateMath.ComputeTargetPointAndVectors(
                new Vec3(1.0, 0.5, 4.0),
                Vec3.BasisX,
                Vec3.BasisY,
                src,
                dstFlipped,
                CoordinateMappingMode.NineZone);

            // Flipped 180 deg around Z: left edge (u=1) becomes u=9 on world X, front face (+0.5) becomes back face (-0.5), normal becomes -Y
            Assert.Equal(9.0, ptD.X, 5);
            Assert.Equal(-0.5, ptD.Y, 5);
            Assert.Equal(4.0, ptD.Z, 5);
            Assert.Equal(-1.0, handD.X, 5);
            Assert.Equal(-1.0, normD.Y, 5);
        }
    }
}
