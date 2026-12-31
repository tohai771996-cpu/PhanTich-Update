using System;
using HT.PrecastModel.Core.ShopDrawing;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class ShopDrawingMathTests
    {
        [Fact]
        public void BuildWallFrame_AngledWall45Deg_IsOrthonormalRightHanded()
        {
            double invSqrt2 = 1.0 / Math.Sqrt(2.0);
            WallFrame3D frame = ShopDrawingMath.BuildWallFrame(
                new Vec3D(10, 20, 5),
                new Vec3D(invSqrt2, invSqrt2, 0),
                -5, 5, -0.33, 0.33, 0, 10);

            Assert.True(Math.Abs(frame.Wx.Length - 1.0) < 1e-9);
            Assert.True(Math.Abs(frame.Wy.Length - 1.0) < 1e-9);
            Assert.True(Math.Abs(frame.Wz.Length - 1.0) < 1e-9);
            Assert.True(Math.Abs(frame.Wx.Dot(frame.Wy)) < 1e-9);
            Assert.True(Math.Abs(frame.Wy.Dot(frame.Wz)) < 1e-9);
            // Right x Up == ViewDir (Wx x Wz == Wy)
            Vec3D cross = frame.Wx.Cross(frame.Wz);
            Assert.True(Math.Abs(cross.Dot(frame.Wy) - 1.0) < 1e-9);
        }

        [Fact]
        public void SynthesizeViewBasis_RotatesTopDownSectionToAngledTargetWall()
        {
            // Template wall facing -X (L1P010: Dir=(-1,0,0), Right=(0,-1,0), Up=(0,0,1))
            WallFrame3D srcFrame = ShopDrawingMath.BuildWallFrame(
                new Vec3D(0, 0, 0), new Vec3D(-1, 0, 0), -10, 10, -0.33, 0.33, 0, 10);

            // Template Section A: looking down Dir=(0,0,-1), Right=(0,-1,0), Up=(-1,0,0)
            Vec3D locR = ShopDrawingMath.WorldDirToWallLocal(new Vec3D(0, -1, 0), srcFrame);
            Vec3D locU = ShopDrawingMath.WorldDirToWallLocal(new Vec3D(-1, 0, 0), srcFrame);
            Vec3D locV = ShopDrawingMath.WorldDirToWallLocal(new Vec3D(0, 0, -1), srcFrame);

            // Target wall rotated 90 deg: facing +Y
            WallFrame3D dstFrame = ShopDrawingMath.BuildWallFrame(
                new Vec3D(50, 50, 0), new Vec3D(0, 1, 0), -5, 5, -0.33, 0.33, 0, 20);

            var (r, u, v) = ShopDrawingMath.SynthesizeViewBasis(locR, locU, locV, dstFrame);

            // Target Section A must still look straight down (0,0,-1) and have Right along dstFrame.Wx = (-1,0,0)
            Assert.True(Math.Abs(v.Z + 1.0) < 1e-9);
            Assert.True(Math.Abs(r.Dot(dstFrame.Wx) - 1.0) < 1e-9);
            Assert.True(Math.Abs(r.Dot(u)) < 1e-9);
            Assert.True(Math.Abs(r.Cross(u).Dot(v) - 1.0) < 1e-9);
        }

        [Fact]
        public void MapPoint9Zone_PreservesPerimeterMarginsAndScalesInterior()
        {
            var srcWall = new Box2DFt { MinU = 0, MaxU = 20, MinV = 0, MaxV = 10 };
            var dstWall = new Box2DFt { MinU = 100, MaxU = 110, MinV = 50, MaxV = 75 };

            // Left-outside annotation (-2 ft from left edge, +1 ft above top edge)
            var (u1, v1) = ShopDrawingMath.MapPoint9Zone(-2.0, 11.0, srcWall, dstWall);
            Assert.True(Math.Abs(u1 - 98.0) < 1e-9);
            Assert.True(Math.Abs(v1 - 76.0) < 1e-9);

            // Right-outside annotation (+1.5 ft right of right edge, -1 ft below bottom edge)
            var (u2, v2) = ShopDrawingMath.MapPoint9Zone(21.5, -1.0, srcWall, dstWall);
            Assert.True(Math.Abs(u2 - 111.5) < 1e-9);
            Assert.True(Math.Abs(v2 - 49.0) < 1e-9);

            // Interior center point (0.5, 0.5) maps to center of target wall (105, 62.5)
            var (u3, v3) = ShopDrawingMath.MapPoint9Zone(10.0, 5.0, srcWall, dstWall);
            Assert.True(Math.Abs(u3 - 105.0) < 1e-9);
            Assert.True(Math.Abs(v3 - 62.5) < 1e-9);
        }

        [Fact]
        public void ComputeTargetCropBox_PreservesMarginsForFullView_AndWindowSizeForDetailView()
        {
            var dstWall = new Box2DFt { MinU = 0, MaxU = 6, MinV = 0, MaxV = 25 };

            var fullTmpl = new TemplateViewportInfo
            {
                IsLocalDetailCrop = false,
                CropMarginLeftFt = 4.0,
                CropMarginRightFt = 3.0,
                CropMarginBottomFt = 2.0,
                CropMarginTopFt = 4.5
            };
            Box2DFt fullCrop = ShopDrawingMath.ComputeTargetCropBox(fullTmpl, dstWall);
            Assert.Equal(-4.0, fullCrop.MinU, 6);
            Assert.Equal(9.0, fullCrop.MaxU, 6);
            Assert.Equal(-2.0, fullCrop.MinV, 6);
            Assert.Equal(29.5, fullCrop.MaxV, 6);

            var detailTmpl = new TemplateViewportInfo
            {
                IsLocalDetailCrop = true,
                CropWidthFt = 3.0,
                CropHeightFt = 2.0,
                DetailAnchorNormU = 0.0, // anchored at left edge (Section B)
                DetailAnchorNormV = 0.5
            };
            Box2DFt detailCrop = ShopDrawingMath.ComputeTargetCropBox(detailTmpl, dstWall);
            Assert.Equal(3.0, detailCrop.Width, 6);
            Assert.Equal(2.0, detailCrop.Height, 6);
            Assert.Equal(0.0, detailCrop.CenterU, 6);
        }

        [Fact]
        public void BuildTargetViewName_ReplacesAssemblyTokenCleanly()
        {
            Assert.Equal("PLAN - TL5-CP010", ShopDrawingMath.BuildTargetViewName("PLAN - L1P010", "L1P010", "TL5-CP010"));
            Assert.Equal("A - TL5-CP010", ShopDrawingMath.BuildTargetViewName("A - L1P010", "L1P010", "TL5-CP010"));
            Assert.Equal("REO - TL5-CP010", ShopDrawingMath.BuildTargetViewName("REO - L1P010", "L1P010", "TL5-CP010"));
        }

        [Fact]
        public void TryParseRepeatSpacing_ParsesStandardHPCEFormat()
        {
            Assert.True(ShopDrawingMath.TryParseRepeatSpacing("17@400=6800", out int cnt, out int sp, out int tot));
            Assert.Equal(17, cnt);
            Assert.Equal(400, sp);
            Assert.Equal(6800, tot);
            Assert.Equal("9@200=1800", ShopDrawingMath.FormatRepeatSpacing(9, 200));
        }
    }
}
