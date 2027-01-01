using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class PrecastCalculatorTests
    {
        [Theory]
        [InlineData(750, 100, 800)]
        [InlineData(800, 100, 800)]
        [InlineData(801, 100, 900)]
        [InlineData(1800, 100, 1800)]
        public void RoundUpToMultiple_MatchesPython(double val, int multiple, int expected)
        {
            Assert.Equal(expected, PrecastCalculator.RoundUpToMultiple(val, multiple));
        }

        [Theory]
        [InlineData(750, 100, 700)]
        [InlineData(800, 100, 800)]
        [InlineData(799, 100, 700)]
        public void RoundDownToMultiple_MatchesPython(double val, int multiple, int expected)
        {
            Assert.Equal(expected, PrecastCalculator.RoundDownToMultiple(val, multiple));
        }

        [Fact]
        public void ProjectPointOnPlane_EliminatesOffsetFromFace()
        {
            var faceNormal = new Vec3(0, 1, 0);
            var faceOrigin = new Vec3(10, 5, 0);
            // Point offset -0.41 ft (~125mm) behind the face
            var rawPt = new Vec3(12, 4.59, 3.2);

            var projected = PrecastCalculator.ProjectPointOnPlane(rawPt, faceNormal, faceOrigin);

            Assert.Equal(12.0, projected.X, 6);
            Assert.Equal(5.0, projected.Y, 6);
            Assert.Equal(3.2, projected.Z, 6);
        }

        [Fact]
        public void SymmetricOffsetsFromCenter_EvenQty_PreservesOriginalConvention()
        {
            // Qty = 2, Space = 900 -> +900, -900
            var offs2 = PrecastCalculator.ComputeSymmetricOffsetsFromCenter(2, 900);
            Assert.Equal(new[] { 900.0, -900.0 }, offs2);

            // Qty = 4, Space = 600 -> +600, -600, +1200, -1200
            var offs4 = PrecastCalculator.ComputeSymmetricOffsetsFromCenter(4, 600);
            Assert.Equal(new[] { 600.0, -600.0, 1200.0, -1200.0 }, offs4);
        }

        [Fact]
        public void SymmetricOffsetsFromCenter_OddQty_IncludesCenter()
        {
            var offs3 = PrecastCalculator.ComputeSymmetricOffsetsFromCenter(3, 800);
            Assert.Equal(new[] { 800.0, -800.0, 0.0 }, offs3);

            var offs1 = PrecastCalculator.ComputeSymmetricOffsetsFromCenter(1, 800);
            Assert.Equal(new[] { 0.0 }, offs1);
        }

        [Fact]
        public void ComputeTubeXPositions_EqualEdgeMode_DistributesBetweenEdges()
        {
            // Wall 3000mm, qty 6, edgeL=200, edgeR=200 -> span 2600 / 5 = 520mm
            var pts = PrecastCalculator.ComputeTubeXPositions(3000, 6, 600, true, 200, 200);

            Assert.Equal(6, pts.Count);
            Assert.Equal(200.0, pts[0], 4);
            Assert.Equal(720.0, pts[1], 4);
            Assert.Equal(2800.0, pts[5], 4);
        }

        [Fact]
        public void ComputeTubeXPositions_EqualEdgeMode_SingleTubeCenteredBetweenEdges()
        {
            var pts = PrecastCalculator.ComputeTubeXPositions(3000, 1, 600, true, 200, 400);
            Assert.Single(pts);
            Assert.Equal(1400.0, pts[0], 4);
        }

        [Fact]
        public void ComputeTubeXPositions_SymmetricSpacingMode()
        {
            // Wall 3000mm, qty 5, spacing 600 -> total span 2400 -> start at 300
            var pts = PrecastCalculator.ComputeTubeXPositions(3000, 5, 600, false, 150, 150);
            Assert.Equal(new[] { 300.0, 900.0, 1500.0, 2100.0, 2700.0 }, pts);
        }

        [Fact]
        public void ComputeFerruleXPositions_AppendsFinalEndPointWhenRemainderExists()
        {
            // Wall 2000mm, start=125, end=125, spacing=400
            // Expected: 125, 525, 925, 1325, 1725, 1875 (since 1725 + 400 + 125 = 2250 > 2000, appends L - 125 = 1875)
            var pts = PrecastCalculator.ComputeFerruleXPositions(2000, 125, 125, 400);
            Assert.Equal(new[] { 125.0, 525.0, 925.0, 1325.0, 1725.0, 1875.0 }, pts);
        }

        [Fact]
        public void ComputeFerruleXPositions_ExactDivision_DoesNotDuplicateEndPoint()
        {
            // Wall 1900mm, start=150, end=150, spacing=400 -> span 1600 = 4 * 400
            var pts = PrecastCalculator.ComputeFerruleXPositions(1900, 150, 150, 400);
            Assert.Equal(new[] { 150.0, 550.0, 950.0, 1350.0, 1750.0 }, pts);
        }

        [Fact]
        public void ComputePlan_DefaultsMatchPythonFormulas()
        {
            var wall = new WallMetrics { LengthMm = 3400, HeightMm = 3100, WidthMm = 200, RecessZMm = 250 };
            var cfg = new PrecastSettings
            {
                TopLifterCustom = false,
                EdgeLifterCustom = false,
                BracingCustom = false,
                BracingHeightCustom = false
            };

            var plan = PrecastCalculator.ComputePlan(wall, cfg);

            // Top default: ceil(3400 / 4, 100) = ceil(850, 100) = 900 -> 1700 ± 900 = 2600, 800
            Assert.Equal(new[] { 2600.0, 800.0 }, plan.TopLifterXMm);

            // Edge default: floor(3100 / 4, 100) = floor(775, 100) = 700 -> 1550 ± 700 = 2250, 850
            Assert.Equal(new[] { 2250.0, 850.0 }, plan.EdgeLifterZMm);

            // Bracing height default: ceil(3100 * 3 / 5, 100) = ceil(1860, 100) = 1900
            Assert.Equal(1900.0, plan.BracingZMm);
            // Bracing X default: ceil(3400 / 4, 100) = 900 -> 1700 ± 900 = 2600, 800
            Assert.Equal(new[] { 2600.0, 800.0 }, plan.BracingXMm);

            // Face Lifter defaults: unchecked, 2x2 grid symmetric around CG
            Assert.False(plan.PlaceFaceLifter);
            Assert.Equal(new[] { 2600.0, 800.0 }, plan.FaceLifterXMm);
            Assert.Equal(new[] { 2250.0, 850.0 }, plan.FaceLifterZMm);
        }

        [Fact]
        public void ComputePlan_FaceLifter_AutoAndCustom2DGrid()
        {
            // Real L2-WP2 dimensions: L = 2906 mm, H = 3180 mm
            var wall = new WallMetrics { LengthMm = 2906, HeightMm = 3180, WidthMm = 150 };
            var cfgAuto = new PrecastSettings { PlaceFaceLifter = true };
            var planAuto = PrecastCalculator.ComputePlan(wall, cfgAuto);

            Assert.True(planAuto.PlaceFaceLifter);
            // Auto X: ceil(2906/4, 100) = 800 -> 1453 ± 800 = [2253, 653]
            Assert.Equal(new[] { 2253.0, 653.0 }, planAuto.FaceLifterXMm);
            // Auto Z: floor(3180/4, 100) = 700 -> 1590 ± 700 = [2290, 890]
            Assert.Equal(new[] { 2290.0, 890.0 }, planAuto.FaceLifterZMm);

            // Custom: 3 columns (odd) x 1 row with +150mm vertical offset
            var cfgCustom = new PrecastSettings
            {
                PlaceFaceLifter = true,
                FaceLifterCustomX = true,
                FaceLifterCustomQtyX = "3",
                FaceLifterCustomDistX = "600",
                FaceLifterCustomZ = true,
                FaceLifterCustomQtyZ = "1",
                FaceLifterCustomDistZ = "500",
                FaceLifterOffsetZ = "150"
            };
            var planCustom = PrecastCalculator.ComputePlan(wall, cfgCustom);
            Assert.Equal(new[] { 2053.0, 853.0, 1453.0 }, planCustom.FaceLifterXMm);
            Assert.Equal(new[] { 1740.0 }, planCustom.FaceLifterZMm);
        }

        [Fact]
        public void ConfigStorage_LegacyJsonWithoutFaceLifter_UsesSafeDefaults()
        {
            string legacyJson = @"{ ""chk_grout"": true, ""grout_qty"": ""4"" }";
            var parsed = ConfigStorage.DeserializeFromJson(legacyJson);

            Assert.False(parsed.PlaceFaceLifter);
            Assert.False(parsed.FaceLifterCustomX);
            Assert.Equal("2", parsed.FaceLifterCustomQtyX);
            Assert.Equal("900", parsed.FaceLifterCustomDistX);
            Assert.False(parsed.FaceLifterCustomZ);
            Assert.Equal("2", parsed.FaceLifterCustomQtyZ);
            Assert.Equal("700", parsed.FaceLifterCustomDistZ);
            Assert.Equal("0", parsed.FaceLifterOffsetZ);
        }

        [Fact]
        public void ConfigStorage_RoundTripsPythonConfigSchema()
        {
            string pythonJson = @"{
                ""edge_pos"": 1,
                ""void_fs"": ""HPCE_Void Tube - HPCE - 200D - Ø70 - 1100L"",
                ""ferrule_spacing"": ""400"",
                ""chk_edge_lifter"": true,
                ""chk_grout"": false,
                ""prop_param"": ""Prop Height"",
                ""brace_custom_height"": ""3200""
            }";

            var parsed = ConfigStorage.DeserializeFromJson(pythonJson);
            Assert.Equal(1, parsed.EdgePositionIndex);
            Assert.Equal(EdgeLifterPosition.Right, parsed.EdgePosition);
            Assert.Equal("HPCE_Void Tube - HPCE - 200D - Ø70 - 1100L", parsed.VoidFamilyName);
            Assert.Equal("400", parsed.FerruleSpacing);
            Assert.True(parsed.PlaceEdgeLifter);
            Assert.False(parsed.PlaceGrout);
            Assert.Equal("Prop Height", parsed.PropParamName);
            Assert.Equal("3200", parsed.BracingCustomHeight);

            string tmpFile = Path.Combine(Path.GetTempPath(), "ht_precast_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                ConfigStorage.Save(parsed, tmpFile);
                var reloaded = ConfigStorage.Load(overridePath: tmpFile);
                Assert.Equal(parsed.VoidFamilyName, reloaded.VoidFamilyName);
                Assert.Equal(parsed.EdgePosition, reloaded.EdgePosition);
                Assert.Equal(parsed.PlaceGrout, reloaded.PlaceGrout);
            }
            finally
            {
                if (File.Exists(tmpFile)) File.Delete(tmpFile);
            }
        }
    }
}
