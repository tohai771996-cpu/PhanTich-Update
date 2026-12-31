using System;
using System.Collections.Generic;
using System.Linq;
using HT.PrecastModel.Core.AutoDim;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class AutoDimLayoutEngineTests
    {
        private static ScannedWallModel CreateSampleWall(double widthMm = 4000, double heightMm = 3000)
        {
            double wFt = widthMm * AutoDimLayoutEngine.MmToFeet;
            double hFt = heightMm * AutoDimLayoutEngine.MmToFeet;
            var m = new ScannedWallModel
            {
                ViewName = "PLAN - L2P001",
                AssemblyName = "L2P001",
                WallMinU = 0,
                WallMaxU = wFt,
                WallMinV = 0,
                WallMaxV = hFt
            };
            m.WallOuterLoop.AddRange(new[]
            {
                new Point2DFt(0, 0), new Point2DFt(wFt, 0),
                new Point2DFt(wFt, hFt), new Point2DFt(0, hFt)
            });
            return m;
        }

        [Fact]
        public void IsExcludedVoidFamily_ExcludesVoidRecess_KeepsVoidTube()
        {
            Assert.True(AutoDimLayoutEngine.IsExcludedVoidFamily("HPCE - VOID RECESS"));
            Assert.True(AutoDimLayoutEngine.IsExcludedVoidFamily("Opening Void"));
            Assert.False(AutoDimLayoutEngine.IsExcludedVoidFamily("HPCE - Void Tube"));
            Assert.False(AutoDimLayoutEngine.IsExcludedVoidFamily("HPCE - Grout Tube"));
        }

        [Fact]
        public void DeduplicateCoordinates_RemovesNearDuplicatesAndPreservesEndpoints()
        {
            var coords = AutoDimLayoutEngine.DeduplicateCoordinates(
                0.0,
                new[] { 0.002, 2.0, 2.004, 5.0, 9.995 },
                10.0,
                minGapFt: 0.01);

            Assert.Equal(new[] { 0.0, 2.0, 5.0, 10.0 }, coords);
        }

        [Fact]
        public void BuildLayout_GeneratesAllStandardChains_Overall_Diagonal_And_Spots()
        {
            var model = CreateSampleWall(4000, 3000);
            double mm = AutoDimLayoutEngine.MmToFeet;

            model.FamilyGroups.Add(new ScannedFamilyGroup { FamilyName = "HPCE - Void Tube", Category = AutoDimFamilyCategory.VoidTube, ColorHex = "#0284C7" });
            model.FamilyGroups.Add(new ScannedFamilyGroup { FamilyName = "HPCE - Grout Tube", Category = AutoDimFamilyCategory.GroutTube, ColorHex = "#10B981" });
            model.FamilyGroups.Add(new ScannedFamilyGroup { FamilyName = "HPCE - Lifter - 10T", Category = AutoDimFamilyCategory.Lifter, ColorHex = "#D97706" });
            model.FamilyGroups.Add(new ScannedFamilyGroup { FamilyName = "HPCE_FERRULE-PROP W BRACING_V3", Category = AutoDimFamilyCategory.BracingFerrule, ColorHex = "#7C3AED" });
            model.FamilyGroups.Add(new ScannedFamilyGroup { FamilyName = "HPCE - Cast In Plate", Category = AutoDimFamilyCategory.CastInPlate, ColorHex = "#DC2626" });

            // Void Tubes
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Void Tube", Category = AutoDimFamilyCategory.VoidTube, U = 1000 * mm, V = 2400 * mm, HeightFt = 1150 * mm });
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Void Tube", Category = AutoDimFamilyCategory.VoidTube, U = 3000 * mm, V = 2400 * mm, HeightFt = 1150 * mm });
            // Grout Tubes
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Grout Tube", Category = AutoDimFamilyCategory.GroutTube, U = 1000 * mm, V = 550 * mm, HeightFt = 1100 * mm });
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Grout Tube", Category = AutoDimFamilyCategory.GroutTube, U = 3000 * mm, V = 550 * mm, HeightFt = 1100 * mm });
            // Top & Side Lifters
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Lifter - 10T", Category = AutoDimFamilyCategory.Lifter, U = 1200 * mm, V = 2900 * mm });
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Lifter - 10T", Category = AutoDimFamilyCategory.Lifter, U = 2800 * mm, V = 2900 * mm });
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Lifter - 10T", Category = AutoDimFamilyCategory.Lifter, U = 200 * mm, V = 1500 * mm });
            // Bracing
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE_FERRULE-PROP W BRACING_V3", Category = AutoDimFamilyCategory.BracingFerrule, U = 1000 * mm, V = 1800 * mm });
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE_FERRULE-PROP W BRACING_V3", Category = AutoDimFamilyCategory.BracingFerrule, U = 3000 * mm, V = 1800 * mm });
            // Left & Right Cast-in Plates
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Cast In Plate", Category = AutoDimFamilyCategory.CastInPlate, U = 300 * mm, V = 2200 * mm, UMin = 200 * mm, UMax = 400 * mm, VMin = 2100 * mm, VMax = 2300 * mm, WidthFt = 200 * mm, HeightFt = 200 * mm });
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Cast In Plate", Category = AutoDimFamilyCategory.CastInPlate, U = 3700 * mm, V = 2200 * mm, UMin = 3600 * mm, UMax = 3800 * mm, VMin = 2100 * mm, VMax = 2300 * mm, WidthFt = 200 * mm, HeightFt = 200 * mm });

            var cfg = new AutoDimSettings();
            var checkedSet = new HashSet<string>(model.FamilyGroups.Select(g => g.FamilyName));
            AutoDimLayoutPlan plan = AutoDimLayoutEngine.BuildLayout(model, cfg, checkedSet);

            Assert.Contains(plan.Chains, c => c.Zone == DimChainZone.Overall && c.Orientation == DimChainOrientation.Horizontal);
            Assert.Contains(plan.Chains, c => c.Zone == DimChainZone.Overall && c.Orientation == DimChainOrientation.Vertical);
            Assert.Contains(plan.Chains, c => c.Zone == DimChainZone.Diagonal && Math.Abs(c.DiagLengthMm - 5000.0) < 0.5);
            Assert.Contains(plan.Chains, c => c.Name == "Void Tube Height");
            Assert.Contains(plan.Chains, c => c.Name == "Grout Tube Height");
            Assert.Contains(plan.Chains, c => c.Name == "Top Lifters");
            Assert.Contains(plan.Chains, c => c.Name == "Side Lifters Left");
            Assert.Contains(plan.Chains, c => c.Name == "Bracing Ferrule Height");
            Assert.Contains(plan.Chains, c => c.Name.Contains("Left Vertical"));
            Assert.Contains(plan.Chains, c => c.Name.Contains("Right Vertical"));
            Assert.Equal(2, plan.Spots.Count);
        }

        [Fact]
        public void ConfigStorage_RoundTripsSettingsCleanly()
        {
            var cfg = new AutoDimSettings
            {
                TopOffsetMm = 500,
                BottomOffsetMm = 400,
                LeftOffsetMm = 650,
                LayerSpacingMm = 300,
                DarkBlueprint = true,
                AutoScanOnViewSwitch = false,
                DimTypeName = "2.5 MS ARIAL NARROW",
                FamilyChecked = new Dictionary<string, bool> { ["HPCE - Void Tube"] = true, ["HPCE - Grout Tube"] = false }
            };

            string json = AutoDimConfigStorage.Serialize(cfg);
            AutoDimSettings back = AutoDimConfigStorage.Deserialize(json);

            Assert.Equal(500, back.TopOffsetMm);
            Assert.True(back.DarkBlueprint);
            Assert.False(back.AutoScanOnViewSwitch);
            Assert.Equal("2.5 MS ARIAL NARROW", back.DimTypeName);
            Assert.False(back.FamilyChecked["HPCE - Grout Tube"]);
        }

        [Fact]
        public void BuildLayout_StandardFerrule_SplitsMultiRowBandsWithoutTightGaps()
        {
            var model = CreateSampleWall(1800, 7540);
            double mm = AutoDimLayoutEngine.MmToFeet;
            const string fam = "HPCE_M20_Ferrule";
            model.FamilyGroups.Add(new ScannedFamilyGroup { FamilyName = fam, Category = AutoDimFamilyCategory.StandardFerrule, ColorHex = "#0891B2" });

            // Row 1 (v = 3115..3130): 8 ferrules at 200..1600
            for (int i = 0; i < 8; i++)
                model.Elements.Add(new ScannedElement2D { FamilyName = fam, Category = AutoDimFamilyCategory.StandardFerrule, U = (200 + i * 200) * mm, V = (i < 3 ? 3115 : 3130) * mm });
            // Row 2 (v = 4195): 2 ferrules at 150, 1650
            model.Elements.Add(new ScannedElement2D { FamilyName = fam, Category = AutoDimFamilyCategory.StandardFerrule, U = 150 * mm, V = 4195 * mm });
            model.Elements.Add(new ScannedElement2D { FamilyName = fam, Category = AutoDimFamilyCategory.StandardFerrule, U = 1650 * mm, V = 4195 * mm });
            // Row 3 (v = 6315..6330): 8 ferrules at 200..1600
            for (int i = 0; i < 8; i++)
                model.Elements.Add(new ScannedElement2D { FamilyName = fam, Category = AutoDimFamilyCategory.StandardFerrule, U = (200 + i * 200) * mm, V = (i < 3 ? 6315 : 6330) * mm });

            var cfg = new AutoDimSettings { IncludeRecesses = true };
            // Add 2 horizontal recesses matching TL5-CP010 (V=3050..3210 and V=6250..6410); Row 2 (V=4195) is outside!
            model.Recesses.Add(new ScannedWallRecess2D { MinU = 0, MaxU = 1800 * mm, MinV = 3050 * mm, MaxV = 3210 * mm, DepthMm = 75, FaceSide = "NF" });
            model.Recesses.Add(new ScannedWallRecess2D { MinU = 0, MaxU = 1800 * mm, MinV = 6250 * mm, MaxV = 6410 * mm, DepthMm = 75, FaceSide = "NF" });

            var checkedSet = new HashSet<string> { fam };
            AutoDimLayoutPlan plan = AutoDimLayoutEngine.BuildLayout(model, cfg, checkedSet);

            var horizFerruleChains = plan.Chains
                .Where(c => c.FamilyName == fam && c.Orientation == DimChainOrientation.Horizontal)
                .ToList();
            Assert.Equal(3, horizFerruleChains.Count);
            Assert.All(horizFerruleChains, ch => Assert.All(ch.Segments, s => Assert.False(s.IsTight)));

            // Wall Recess vertical chain: [3050, 160, 3040, 160, 1130]
            var recChain = plan.Chains.FirstOrDefault(c => c.Name == "Wall Recess (Vertical)");
            Assert.NotNull(recChain);
            Assert.Equal(5, recChain.Segments.Count);
            Assert.True(Math.Abs(recChain.Segments[1].LengthMm - 160.0) < 0.5);

            // Each of the 2 stepped recesses has 2 distinct ferrule elevations:
            // Left sub-group (v=3115/6315 -> [65, 95]) on Left side & Right sub-group (v=3130/6330 -> [80, 80]) on Right side!
            var inRecLeft = plan.Chains.Where(c => c.Name == $"{fam} in Recess (Left)").ToList();
            var inRecRight = plan.Chains.Where(c => c.Name == $"{fam} in Recess (Right)").ToList();
            Assert.Equal(2, inRecLeft.Count);
            Assert.Equal(2, inRecRight.Count);
            Assert.All(inRecLeft, ch =>
            {
                Assert.Equal(2, ch.Segments.Count);
                Assert.True(Math.Abs(ch.Segments[0].LengthMm - 65.0) < 0.5);
                Assert.True(Math.Abs(ch.Segments[1].LengthMm - 95.0) < 0.5);
            });
            Assert.All(inRecRight, ch =>
            {
                Assert.Equal(2, ch.Segments.Count);
                Assert.True(Math.Abs(ch.Segments[0].LengthMm - 80.0) < 0.5);
                Assert.True(Math.Abs(ch.Segments[1].LengthMm - 80.0) < 0.5);
            });

            // Row 2 (v=4195) is outside recess and closer to Top (7540-4195 = 3345 < 4195) -> dimmed to Top!
            var outChain = plan.Chains.FirstOrDefault(c => c.Name == $"{fam} to Top");
            Assert.NotNull(outChain);
            Assert.Single(outChain.Segments);
            Assert.True(Math.Abs(outChain.Segments[0].LengthMm - 3345.0) < 0.5);
        }

        [Fact]
        public void BuildLayout_DummyJoints_AddsRedTopChainSetbacksAndShiftsTopLayers()
        {
            var model = CreateSampleWall(7160, 3100);
            double mm = AutoDimLayoutEngine.MmToFeet;

            // Two 40 mm vertical Dummy Joints on FF with 100 mm top & bottom setbacks (exact L1P010 geometry)
            model.DummyJoints.Add(new ScannedDummyJoint2D { MinU = 2370 * mm, MaxU = 2410 * mm, MinV = 100 * mm, MaxV = 3000 * mm, IsVertical = true, FaceSide = "FF" });
            model.DummyJoints.Add(new ScannedDummyJoint2D { MinU = 3570 * mm, MaxU = 3610 * mm, MinV = 100 * mm, MaxV = 3000 * mm, IsVertical = true, FaceSide = "FF" });

            model.FamilyGroups.Add(new ScannedFamilyGroup { FamilyName = "HPCE - Void Tube", Category = AutoDimFamilyCategory.VoidTube, ColorHex = "#0284C7" });
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Void Tube", Category = AutoDimFamilyCategory.VoidTube, U = 1000 * mm, V = 2750 * mm, HeightFt = 700 * mm });
            model.Elements.Add(new ScannedElement2D { FamilyName = "HPCE - Void Tube", Category = AutoDimFamilyCategory.VoidTube, U = 6000 * mm, V = 2750 * mm, HeightFt = 700 * mm });

            var cfg = new AutoDimSettings { IncludeDummyJoints = true, IncludeOverall = true };
            var checkedSet = new HashSet<string> { "HPCE - Void Tube" };
            AutoDimLayoutPlan plan = AutoDimLayoutEngine.BuildLayout(model, cfg, checkedSet);

            var djHoriz = plan.Chains.FirstOrDefault(c => c.Zone == DimChainZone.DummyJoint && c.Orientation == DimChainOrientation.Horizontal);
            Assert.NotNull(djHoriz);
            Assert.Equal("#DC2626", djHoriz.ColorHex);
            Assert.Equal(5, djHoriz.Segments.Count); // [2370, 40, 1160, 40, 3550]
            Assert.True(Math.Abs(djHoriz.Segments[0].LengthMm - 2370.0) < 0.5);
            Assert.True(Math.Abs(djHoriz.Segments[1].LengthMm - 40.0) < 0.5);
            Assert.True(Math.Abs(djHoriz.Segments[2].LengthMm - 1160.0) < 0.5);
            Assert.True(Math.Abs(djHoriz.Segments[3].LengthMm - 40.0) < 0.5);
            Assert.True(Math.Abs(djHoriz.Segments[4].LengthMm - 3550.0) < 0.5);

            var djSetbacks = plan.Chains.Where(c => c.Zone == DimChainZone.DummyJoint && c.Orientation == DimChainOrientation.Vertical).ToList();
            Assert.Equal(2, djSetbacks.Count); // Top 100 mm & Bottom 100 mm
            Assert.All(djSetbacks, s => Assert.True(Math.Abs(s.Segments[0].LengthMm - 100.0) < 0.5));

            // Void Tube top chain must be shifted to Layer 1 above Dummy Joint Layer 0
            var voidTop = plan.Chains.First(c => c.FamilyName == "HPCE - Void Tube" && c.Orientation == DimChainOrientation.Horizontal);
            Assert.Equal(1, voidTop.LayerIndex);
            Assert.True(voidTop.LineCoordFt > djHoriz.LineCoordFt);
        }

        [Fact]
        public void BuildLayout_HorizontalDummyJoints_AddsRedVerticalChainOnRight()
        {
            var model = CreateSampleWall(1800, 7540);
            double mm = AutoDimLayoutEngine.MmToFeet;

            // Two 24 mm horizontal V-groove Dummy Joints on FF (exact TL5-CP010 geometry)
            model.DummyJoints.Add(new ScannedDummyJoint2D { MinU = 0, MaxU = 1800 * mm, MinV = 3018 * mm, MaxV = 3042 * mm, IsVertical = false, FaceSide = "FF" });
            model.DummyJoints.Add(new ScannedDummyJoint2D { MinU = 0, MaxU = 1800 * mm, MinV = 4333 * mm, MaxV = 4357 * mm, IsVertical = false, FaceSide = "FF" });

            var cfg = new AutoDimSettings { IncludeDummyJoints = true, IncludeOverall = true };
            AutoDimLayoutPlan plan = AutoDimLayoutEngine.BuildLayout(model, cfg, new HashSet<string>());

            var djVert = plan.Chains.FirstOrDefault(c => c.Zone == DimChainZone.DummyJoint && c.Orientation == DimChainOrientation.Vertical);
            Assert.NotNull(djVert);
            Assert.Equal("#DC2626", djVert.ColorHex);
            Assert.Equal(5, djVert.Segments.Count); // [3018, 24, 1291, 24, 3183]
            Assert.True(Math.Abs(djVert.Segments[0].LengthMm - 3018.0) < 0.5);
            Assert.True(Math.Abs(djVert.Segments[1].LengthMm - 24.0) < 0.5);
            Assert.True(Math.Abs(djVert.Segments[2].LengthMm - 1291.0) < 0.5);
            Assert.True(Math.Abs(djVert.Segments[3].LengthMm - 24.0) < 0.5);
            Assert.True(Math.Abs(djVert.Segments[4].LengthMm - 3183.0) < 0.5);
        }
    }
}
