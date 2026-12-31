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

        [Fact]
        public void ChooseAlignedLocalAxis_Handles90DegRotatedFerrule()
        {
            // L2P018 ferrule rotated 90 deg: BasisX // V (0,1,0), BasisY // H (-1,0,0)
            // L2P003 ferrule at 0 deg: BasisX // H (1,0,0), BasisY // V (0,1,0)
            Assert.True(ShopDrawingMath.IsFamilyRotationMismatch(0.0, 1.0, 1.0, 0.0));
            Assert.False(ShopDrawingMath.IsFamilyRotationMismatch(1.0, 0.0, 0.99, 0.01));

            // Horizontal measure on L2P003 -> BasisX (0 = CenterLeftRight)
            Assert.Equal(0, ShopDrawingMath.ChooseAlignedLocalAxis(1.0, 0.0, 0.0));
            // Vertical measure on L2P003 -> BasisY (1 = CenterFrontBack)
            Assert.Equal(1, ShopDrawingMath.ChooseAlignedLocalAxis(0.0, 1.0, 0.0));
            // Elevation measure -> BasisZ (2 = CenterElevation)
            Assert.Equal(2, ShopDrawingMath.ChooseAlignedLocalAxis(0.0, 0.0, 1.0));
            // 45-degree unaligned -> -1
            Assert.Equal(-1, ShopDrawingMath.ChooseAlignedLocalAxis(0.707, 0.707, 0.0));
        }

        [Fact]
        public void PassesEdgeSideGuard_BlocksLeftCP1JumpingToRightEdgeOnL2P024()
        {
            // Left CP1 on L2P018 (uN = 0.033) must reject Right CP1 on L2P024 (uN = 0.961)
            Assert.False(ShopDrawingMath.PassesEdgeSideGuard(0.033, 0.961));
            // Left CP1 on L2P018 matches Left CP1 on L2P003 (uN = 0.034)
            Assert.True(ShopDrawingMath.PassesEdgeSideGuard(0.033, 0.034));
            // Right CP1 on L2P018 (uN = 0.967) matches Right CP1 on L2P024 (uN = 0.961)
            Assert.True(ShopDrawingMath.PassesEdgeSideGuard(0.967, 0.961));
            // Interior element (uN = 0.50) is not edge-restricted
            Assert.True(ShopDrawingMath.PassesEdgeSideGuard(0.50, 0.85));
        }

        [Fact]
        public void IsWithinWallInternalTolerance_RejectsOppositeBevelEdge()
        {
            // L2P024 span = 16.82 ft, target recess step at 13.52 ft, bevel edge at 0.40 ft
            Assert.False(ShopDrawingMath.IsWithinWallInternalTolerance(0.40, 13.52, 16.82));
            // L2P010 span = 23.49 ft, target 18.89 ft, unrelated edge at 11.84 ft
            Assert.False(ShopDrawingMath.IsWithinWallInternalTolerance(11.84, 18.89, 23.49));
            // Genuine nearby step within 1.0 ft
            Assert.True(ShopDrawingMath.IsWithinWallInternalTolerance(13.0, 13.52, 16.82));
        }

        [Fact]
        public void TryUpdateQuantityCalloutText_UpdatesHPCECalloutsAndDeletesZeroCP1()
        {
            // Void Tube: 11 -> 13 on L2P010
            Assert.True(ShopDrawingMath.TryUpdateQuantityCalloutText(
                "11/V70 - CENTRAL", 11, 13, out string u1, out bool del1));
            Assert.False(del1);
            Assert.Equal("13/V70 - CENTRAL", u1);

            // Grout Tube multiline with vertical tab: 11 -> 9 on L2P024
            Assert.True(ShopDrawingMath.TryUpdateQuantityCalloutText(
                "11/T70 NF\x0bCENTRAL", 11, 9, out string u2, out bool del2));
            Assert.False(del2);
            Assert.Equal("9/T70 NF\x0bCENTRAL", u2);

            // Ferrule: 16 -> 18 on L2P010
            Assert.True(ShopDrawingMath.TryUpdateQuantityCalloutText(
                "16/F20G NF", 16, 18, out string u3, out bool del3));
            Assert.False(del3);
            Assert.Equal("18/F20G NF", u3);

            // Lifter: 4 -> 2 on L2P024
            Assert.True(ShopDrawingMath.TryUpdateQuantityCalloutText(
                "4/EL2", 4, 2, out string u4, out bool del4));
            Assert.False(del4);
            Assert.Equal("2/EL2", u4);

            // Left CP1 on L2P024: 4 -> 0 => delete!
            Assert.True(ShopDrawingMath.TryUpdateQuantityCalloutText(
                "4/CP1-NF\rNO RECESS", 4, 0, out _, out bool del5));
            Assert.True(del5);

            // Non-quantity notes must never be modified
            Assert.False(ShopDrawingMath.TryUpdateQuantityCalloutText(
                "20mm RECESS NF", 11, 9, out _, out bool del6));
            Assert.False(del6);

            // Mismatched source count guard prevents false edits
            Assert.False(ShopDrawingMath.TryUpdateQuantityCalloutText(
                "11/V70 - CENTRAL", 9, 13, out _, out bool del7));
            Assert.False(del7);
        }

        [Fact]
        public void ComputeRebarDotRowPositions_TrimsShorterWallAndExpandsLongerWall()
        {
            // 30 dots along 20.4 ft wall (6220 mm) with ~0.2 ft covers
            var srcUs = new System.Collections.Generic.List<double>();
            for (int i = 0; i < 30; i++)
                srcUs.Add(0.2 + i * (20.0 / 29.0));

            // Shorter wall L2P024 (~16.82 ft = 5126 mm)
            var shortUs = ShopDrawingMath.ComputeRebarDotRowPositions(srcUs, 0.0, 20.4, 10.0, 26.82);
            Assert.InRange(shortUs.Count, 22, 26);
            Assert.Equal(10.2, shortUs[0], 3);
            Assert.Equal(26.62, shortUs[shortUs.Count - 1], 3);

            // Longer wall L2P010 (~23.49 ft = 7160 mm)
            var longUs = ShopDrawingMath.ComputeRebarDotRowPositions(srcUs, 0.0, 20.4, 0.0, 23.49);
            Assert.InRange(longUs.Count, 33, 37);
            Assert.Equal(0.2, longUs[0], 3);
            Assert.Equal(23.29, longUs[longUs.Count - 1], 3);
        }

        [Fact]
        public void ComputeAdjustedSectionCropMarginFt_AppliesCappedExtraCalloutMargin()
        {
            // L2P018 Section A: base 1.076 ft, extra 4.6 ft -> 5.676 ft (capped at +5.0)
            Assert.Equal(5.676, ShopDrawingMath.ComputeAdjustedSectionCropMarginFt(1.076, 4.6), 3);
            Assert.Equal(6.076, ShopDrawingMath.ComputeAdjustedSectionCropMarginFt(1.076, 9.0), 3);
            // Tiny extra (<0.35 ft) ignored
            Assert.Equal(1.076, ShopDrawingMath.ComputeAdjustedSectionCropMarginFt(1.076, 0.2), 3);
        }

        [Fact]
        public void CutNormAndBottomHeightRatio_RoundTripTopDownOrientation()
        {
            // Section A at 491mm / 2880mm = 0.1705 from bottom -> top-down cutNorm = 0.8295
            double zRatioA = 491.0 / 2880.0;
            double cutNormA = ShopDrawingMath.CutNormFromBottomHeightRatio(zRatioA);
            Assert.Equal(1.0 - zRatioA, cutNormA, 6);
            Assert.Equal(zRatioA, ShopDrawingMath.BottomHeightRatioFromCutNorm(cutNormA), 6);

            // Clamped safely inside [0.05 .. 0.95]
            Assert.Equal(0.95, ShopDrawingMath.CutNormFromBottomHeightRatio(-0.5), 6);
            Assert.Equal(0.05, ShopDrawingMath.CutNormFromBottomHeightRatio(1.5), 6);
        }

        [Fact]
        public void ApplyViewportAndScheduleOverrides_DoesNotMutateTemplateSnapshot()
        {
            var srcVp = new TemplateViewportInfo
            {
                ViewId = 101,
                ViewName = "B - L2P018",
                BoxCenterX = 5.442,
                BoxCenterY = 0.001,
                OutlineMinX = 5.269,
                OutlineMaxX = 5.615,
                OutlineMinY = -0.113,
                OutlineMaxY = 0.115,
                LabelSheetX = 5.496,
                LabelSheetY = -0.047,
                CutPlaneNormAlongViewDir = 0.24,
                DetailAnchorNormU = 0.04,
                CropWidthFt = 2.5,
                IsLocalDetailCrop = true
            };
            var secOv = new SectionPlacementOverride
            {
                TemplateViewId = 101,
                CutPlaneNormAlongViewDir = 0.55,
                DetailAnchorNormU = 0.96,
                DetailCropWidthFt = 3.2
            };
            var vpOv = new ViewportSheetOverride { TemplateViewId = 101, DeltaSheetXFt = 0.10, DeltaSheetYFt = -0.05 };

            TemplateViewportInfo eff = ShopDrawingMath.ApplyViewportOverrides(srcVp, secOv, vpOv);
            Assert.Equal(5.542, eff.BoxCenterX, 6);
            Assert.Equal(-0.049, eff.BoxCenterY, 6);
            Assert.Equal(5.596, eff.LabelSheetX, 6);
            Assert.Equal(-0.097, eff.LabelSheetY, 6);
            Assert.Equal(0.55, eff.CutPlaneNormAlongViewDir, 6);
            Assert.Equal(0.96, eff.DetailAnchorNormU, 6);
            Assert.Equal(3.2, eff.CropWidthFt, 6);

            // Original template snapshot untouched
            Assert.Equal(5.442, srcVp.BoxCenterX, 6);
            Assert.Equal(0.04, srcVp.DetailAnchorNormU, 6);

            var srcSc = new TemplateScheduleInfo { ScheduleViewId = 202, PointX = 5.95, PointY = 0.07 };
            srcSc.ColumnWidthsFt.Add(0.12);
            TemplateScheduleInfo effSc = ShopDrawingMath.ApplyScheduleOverride(
                srcSc, new ScheduleSheetOverride { TemplateScheduleViewId = 202, DeltaSheetXFt = -0.08, DeltaSheetYFt = 0.04 });
            Assert.Equal(5.87, effSc.PointX, 6);
            Assert.Equal(0.11, effSc.PointY, 6);
            Assert.Single(effSc.ColumnWidthsFt);
            Assert.Equal(5.95, srcSc.PointX, 6);
        }

        [Fact]
        public void ShopDrawingConfigStorage_RemembersTemplatePerProjectAndFallback()
        {
            var prefs = new ShopDrawingUserPrefs();
            prefs.SetPreferredTemplateSheetNumber("Project_A", "L2P018");
            prefs.SetPreferredTemplateSheetNumber("Project_B", "L1P010");

            string json = ShopDrawingConfigStorage.Serialize(prefs);
            ShopDrawingUserPrefs loaded = ShopDrawingConfigStorage.Deserialize(json);

            Assert.Equal("L2P018", loaded.GetPreferredTemplateSheetNumber("project_a"));
            Assert.Equal("L1P010", loaded.GetPreferredTemplateSheetNumber("PROJECT_B"));
            Assert.Equal("L1P010", loaded.GetPreferredTemplateSheetNumber("Unknown_Project"));
        }
    }
}
