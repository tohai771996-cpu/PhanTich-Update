using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HT.PrecastModel.Core.CopyComponents;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class CopyCoordinateMathTests
    {
        private static CurvilinearFrameMetrics MakeStraightFrame(double lengthFt, double thicknessFt = 0.656, double heightFt = 10.0)
        {
            return new CurvilinearFrameMetrics
            {
                IsCurved = false,
                Wx = Vec3.BasisX,
                Wy = Vec3.BasisY,
                Wz = Vec3.BasisZ,
                MinU = 0,
                MaxU = lengthFt,
                MinV = -thicknessFt * 0.5,
                MaxV = thicknessFt * 0.5,
                MinW = 0,
                MaxW = heightFt
            };
        }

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

        [Theory]
        [InlineData("HPCE - Lifter - 10T", "10T", CopyComponentKind.Lifter)]
        [InlineData("FERRULE-INSERT", "M20", CopyComponentKind.Ferrule)]
        [InlineData("HPCE_FERRULE-PROP W BRACING", "M20", CopyComponentKind.Bracing)]
        [InlineData("Void Tube", "D50", CopyComponentKind.GroutTube)]
        [InlineData("Cast-in Plate", "CP1", CopyComponentKind.CastInPlate)]
        [InlineData("Generic Fixture", "Std", CopyComponentKind.Other)]
        public void ClassifyComponentKind_MapsPrecastFamiliesAccurately(string fam, string typ, CopyComponentKind expected)
        {
            Assert.Equal(expected, CopyCoordinateMath.ClassifyComponentKind(fam, typ));
        }

        [Fact]
        public void MapCoordinate1D_Smart9Zone_AnchorsEdgesAndCentersMiddle()
        {
            Assert.Equal(1.0, CopyCoordinateMath.MapCoordinate1D(1.0, 0, 10, 0, 20, CoordinateMappingMode.NineZone), 6);
            Assert.Equal(19.0, CopyCoordinateMath.MapCoordinate1D(9.0, 0, 10, 0, 20, CoordinateMappingMode.NineZone), 6);
            Assert.Equal(10.0, CopyCoordinateMath.MapCoordinate1D(5.0, 0, 10, 0, 20, CoordinateMappingMode.NineZone), 6);
            Assert.Equal(11.0, CopyCoordinateMath.MapCoordinate1D(6.0, 0, 10, 0, 20, CoordinateMappingMode.NineZone), 6);
        }

        [Fact]
        public void MapCoordinate1D_OriginCenterAndProportionalModes_WorkCorrectly()
        {
            Assert.Equal(2.0, CopyCoordinateMath.MapCoordinate1D(2.0, 0, 10, 0, 20, CoordinateMappingMode.Origin), 6);
            Assert.Equal(7.0, CopyCoordinateMath.MapCoordinate1D(2.0, 0, 10, 0, 20, CoordinateMappingMode.Center), 6);
            // Proportional: 2.0 / 10.0 = 20% of 20.0 -> 4.0
            Assert.Equal(4.0, CopyCoordinateMath.MapCoordinate1D(2.0, 0, 10, 0, 20, CoordinateMappingMode.Proportional), 6);
            Assert.Equal(15.0, CopyCoordinateMath.MapCoordinate1D(7.5, 0, 10, 0, 20, CoordinateMappingMode.Proportional), 6);
        }

        [Fact]
        public void PassesFaceFilter_SeparatesNearFaceAndFarFaceAccurately()
        {
            double minV = -0.328; // -100mm
            double maxV = 0.328;  // +100mm

            Assert.True(CopyCoordinateMath.PassesFaceFilter(0.328, minV, maxV, TargetFaceFilter.All));
            Assert.True(CopyCoordinateMath.PassesFaceFilter(-0.328, minV, maxV, TargetFaceFilter.All));

            Assert.True(CopyCoordinateMath.PassesFaceFilter(0.328, minV, maxV, TargetFaceFilter.NearFaceOnly));
            Assert.False(CopyCoordinateMath.PassesFaceFilter(-0.328, minV, maxV, TargetFaceFilter.NearFaceOnly));

            Assert.True(CopyCoordinateMath.PassesFaceFilter(-0.328, minV, maxV, TargetFaceFilter.FarFaceOnly));
            Assert.False(CopyCoordinateMath.PassesFaceFilter(0.328, minV, maxV, TargetFaceFilter.FarFaceOnly));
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
            var src = MakeStraightFrame(10.0, 1.0, 8.0);
            var dstFlipped = CopyCoordinateMath.FlipFrame180(src);

            var (ptD, handD, normD) = CopyCoordinateMath.ComputeTargetPointAndVectors(
                new Vec3(1.0, 0.5, 4.0),
                Vec3.BasisX,
                Vec3.BasisY,
                src,
                dstFlipped,
                CoordinateMappingMode.NineZone);

            Assert.Equal(9.0, ptD.X, 5);
            Assert.Equal(-0.5, ptD.Y, 5);
            Assert.Equal(4.0, ptD.Z, 5);
            Assert.Equal(-1.0, handD.X, 5);
            Assert.Equal(-1.0, normD.Y, 5);
        }

        [Fact]
        public void MirrorLeftRight_MirrorsUAndHandButPreservesNearFaceNormal()
        {
            var src = MakeStraightFrame(10.0, 1.0, 8.0);
            var dst = MakeStraightFrame(10.0, 1.0, 8.0);

            var (ptD, handD, normD) = CopyCoordinateMath.ComputeTargetPointAndVectors(
                new Vec3(1.5, 0.5, 4.0),
                Vec3.BasisX,
                Vec3.BasisY,
                src,
                dst,
                CoordinateMappingMode.NineZone,
                mirrorLeftRight: true);

            // U mirrored from 1.5 -> 8.5, V stays +0.5 (NearFace), W stays 4.0
            Assert.Equal(8.5, ptD.X, 5);
            Assert.Equal(0.5, ptD.Y, 5);
            Assert.Equal(4.0, ptD.Z, 5);
            // Hand reverses along U (-X), Normal stays +Y (NearFace)
            Assert.Equal(-1.0, handD.X, 5);
            Assert.Equal(1.0, normD.Y, 5);
        }

        [Fact]
        public void Flip180PlusMirrorLeftRight_KeepsLeftSideButFlipsToFarFace()
        {
            var src = MakeStraightFrame(10.0, 1.0, 8.0);
            var dst = MakeStraightFrame(10.0, 1.0, 8.0);
            var srcComps = new List<CopyPreviewComponent>
            {
                new CopyPreviewComponent
                {
                    ElementId = 101,
                    SymbolId = 500,
                    FamilyName = "Cast-in Plate",
                    TypeName = "CP1",
                    Kind = CopyComponentKind.CastInPlate,
                    Point = new Vec3(1.5, 0.5, 4.0),
                    Hand = Vec3.BasisX,
                    Normal = Vec3.BasisY,
                    U = 1.5, V = 0.5, W = 4.0,
                    IsNearFace = true
                }
            };

            var plan = CopyCoordinateMath.BuildPlannedPlacements(
                src, dst, srcComps, null,
                CoordinateMappingMode.NineZone, TargetFaceFilter.All,
                enableAutoReArray: false, flip180: true, mirrorLeftRight: true);

            Assert.Single(plan.Items);
            Assert.Equal(1.5, plan.Items[0].TargetU, 5);
            Assert.Equal(-0.5, plan.Items[0].TargetV, 5);
            Assert.False(plan.Items[0].IsNearFace);
        }

        [Fact]
        public void AutoReArray_ExpandsUniformFerruleRow_OnLongerWallPreservingCovers()
        {
            // Source wall: 3000 mm, 6 ferrules from 500 mm to 2500 mm (@400 mm spacing, 500 mm end covers)
            double ft = 1.0 / CopyCoordinateMath.FeetToMm;
            var src = MakeStraightFrame(3000 * ft, 200 * ft, 3000 * ft);
            // Target wall: 4200 mm -> usable = 4200 - 1000 = 3200 mm -> @400 mm => 9 ferrules!
            var dst = MakeStraightFrame(4200 * ft, 200 * ft, 3000 * ft);

            var srcComps = new List<CopyPreviewComponent>();
            for (int i = 0; i < 6; i++)
            {
                double u = (500 + i * 400) * ft;
                double v = 100 * ft;
                double w = 2200 * ft;
                srcComps.Add(new CopyPreviewComponent
                {
                    ElementId = 1000 + i,
                    SymbolId = 777,
                    FamilyName = "FERRULE-INSERT",
                    TypeName = "M20",
                    Kind = CopyComponentKind.Ferrule,
                    Point = new Vec3(u, v, w),
                    Hand = Vec3.BasisX,
                    Normal = Vec3.BasisY,
                    U = u, V = v, W = w,
                    IsNearFace = true
                });
            }

            var plan = CopyCoordinateMath.BuildPlannedPlacements(
                src, dst, srcComps, null,
                CoordinateMappingMode.NineZone, TargetFaceFilter.All,
                enableAutoReArray: true, flip180: false, mirrorLeftRight: false);

            Assert.Equal(9, plan.Items.Count);
            Assert.All(plan.Items, p => Assert.True(p.IsReArrayGenerated));
            Assert.Single(plan.ReArrayDeltas);
            Assert.Equal(6, plan.ReArrayDeltas[0].SourceCount);
            Assert.Equal(9, plan.ReArrayDeltas[0].TargetCount);
            Assert.Equal(400, plan.ReArrayDeltas[0].SpacingMm);
            // Covers preserved at 500 mm and 3700 mm
            Assert.Equal(500.0, plan.Items.Min(p => p.TargetU) * CopyCoordinateMath.FeetToMm, 2);
            Assert.Equal(3700.0, plan.Items.Max(p => p.TargetU) * CopyCoordinateMath.FeetToMm, 2);
        }

        [Fact]
        public void AutoReArray_ShrinksUniformRow_OnShorterWallAndDetectsDuplicates()
        {
            double ft = 1.0 / CopyCoordinateMath.FeetToMm;
            // Source wall: 3400 mm, 7 tubes from 200 to 3200 (@500 mm)
            var src = MakeStraightFrame(3400 * ft, 200 * ft, 3000 * ft);
            // Target wall: 1900 mm -> usable = 1500 mm -> @500 mm => 4 tubes (200, 700, 1200, 1700)
            var dst = MakeStraightFrame(1900 * ft, 200 * ft, 3000 * ft);

            var srcComps = new List<CopyPreviewComponent>();
            for (int i = 0; i < 7; i++)
            {
                double u = (200 + i * 500) * ft;
                srcComps.Add(new CopyPreviewComponent
                {
                    ElementId = 2000 + i,
                    SymbolId = 888,
                    FamilyName = "Void Tube",
                    TypeName = "D50",
                    Kind = CopyComponentKind.GroutTube,
                    Point = new Vec3(u, 0, 150 * ft),
                    Hand = Vec3.BasisX,
                    Normal = Vec3.BasisZ,
                    U = u, V = 0, W = 150 * ft
                });
            }

            // Place 1 existing tube on target at u=705 mm (within 25 mm of planned 700 mm!)
            var existingTarget = new List<CopyPreviewComponent>
            {
                new CopyPreviewComponent
                {
                    ElementId = 9001,
                    SymbolId = 888,
                    FamilyName = "Void Tube",
                    TypeName = "D50",
                    Point = new Vec3(705 * ft, 0, 150 * ft),
                    U = 705 * ft, V = 0, W = 150 * ft
                }
            };

            var plan = CopyCoordinateMath.BuildPlannedPlacements(
                src, dst, srcComps, existingTarget,
                CoordinateMappingMode.NineZone, TargetFaceFilter.All,
                enableAutoReArray: true, flip180: false, mirrorLeftRight: false);

            Assert.Equal(4, plan.Items.Count);
            Assert.Equal(1, plan.DuplicateWarningCount);
            Assert.Equal(1, plan.Items.Count(p => p.IsDuplicateWarning));
        }

        [Fact]
        public void BuildPlannedPlacements_MapsCurveBasedComponentBothEndpoints()
        {
            var src = MakeStraightFrame(10.0, 1.0, 8.0);
            var dst = MakeStraightFrame(20.0, 1.0, 8.0);

            var srcComps = new List<CopyPreviewComponent>
            {
                new CopyPreviewComponent
                {
                    ElementId = 301,
                    SymbolId = 600,
                    FamilyName = "Edge Strip",
                    TypeName = "L-Bar",
                    IsCurveBased = true,
                    StartPoint = new Vec3(1.0, 0.5, 2.0),
                    EndPoint = new Vec3(9.0, 0.5, 2.0),
                    Point = new Vec3(5.0, 0.5, 2.0),
                    Hand = Vec3.BasisX,
                    Normal = Vec3.BasisY,
                    U = 1.0, U2 = 9.0, V = 0.5, W = 2.0, W2 = 2.0
                }
            };

            var plan = CopyCoordinateMath.BuildPlannedPlacements(
                src, dst, srcComps, null,
                CoordinateMappingMode.NineZone, TargetFaceFilter.All,
                enableAutoReArray: false, flip180: false, mirrorLeftRight: false);

            Assert.Single(plan.Items);
            Assert.True(plan.Items[0].IsCurveBased);
            Assert.Equal(1.0, plan.Items[0].TargetStartPoint.X, 5);
            Assert.Equal(19.0, plan.Items[0].TargetEndPoint.X, 5);
        }

        [Fact]
        public void CopyComponentsConfigStorage_RoundTripsPerProjectSourceAndOptions()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), $"ht_copy_test_{Guid.NewGuid():N}.json");
            try
            {
                var prefs = new CopyComponentsUserPrefs
                {
                    MappingMode = nameof(CoordinateMappingMode.Proportional),
                    FaceFilter = nameof(TargetFaceFilter.NearFaceOnly),
                    EnableAutoReArray = true,
                    DarkBlueprintTheme = true,
                    OverwriteDuplicates = true,
                    SkipDuplicates = false
                };
                prefs.SetPreferredSourceName("ProjectA.rvt", "L2P018");
                prefs.SetPreferredSourceName("ProjectB.rvt", "GFP001");

                CopyComponentsConfigStorage.Save(prefs, tempFile);
                CopyComponentsUserPrefs loaded = CopyComponentsConfigStorage.Load(tempFile);

                Assert.Equal(nameof(CoordinateMappingMode.Proportional), loaded.MappingMode);
                Assert.Equal(nameof(TargetFaceFilter.NearFaceOnly), loaded.FaceFilter);
                Assert.True(loaded.EnableAutoReArray);
                Assert.True(loaded.DarkBlueprintTheme);
                Assert.True(loaded.OverwriteDuplicates);
                Assert.Equal("L2P018", loaded.GetPreferredSourceName("projecta.rvt"));
                Assert.Equal("GFP001", loaded.GetPreferredSourceName("ProjectB.rvt"));
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }
    }
}
