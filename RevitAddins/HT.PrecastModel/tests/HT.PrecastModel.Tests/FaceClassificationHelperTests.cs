using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class FaceClassificationHelperTests
    {
        private static readonly Vec3 WallDir = new Vec3(1, 0, 0);
        private static readonly Vec3 InteriorNormal = new Vec3(0, 1, 0);

        [Fact]
        public void Classify_IdentifiesAllSixOrthogonalWallFaces()
        {
            var front = FaceClassificationHelper.Classify(new Vec3(0, 1, 0), InteriorNormal, WallDir);
            Assert.Equal(WallFaceKind.FrontInterior, front.Kind);
            Assert.True(front.IsSideFace);

            var back = FaceClassificationHelper.Classify(new Vec3(0, -1, 0), InteriorNormal, WallDir);
            Assert.Equal(WallFaceKind.BackExterior, back.Kind);
            Assert.True(back.IsSideFace);

            var top = FaceClassificationHelper.Classify(new Vec3(0, 0, 1), InteriorNormal, WallDir);
            Assert.Equal(WallFaceKind.Top, top.Kind);
            Assert.False(top.IsSideFace);

            var bottom = FaceClassificationHelper.Classify(new Vec3(0, 0, -1), InteriorNormal, WallDir);
            Assert.Equal(WallFaceKind.Bottom, bottom.Kind);
            Assert.False(bottom.IsSideFace);

            var left = FaceClassificationHelper.Classify(new Vec3(-1, 0, 0), InteriorNormal, WallDir);
            Assert.Equal(WallFaceKind.LeftEdge, left.Kind);
            Assert.False(left.IsSideFace);

            var right = FaceClassificationHelper.Classify(new Vec3(1, 0, 0), InteriorNormal, WallDir);
            Assert.Equal(WallFaceKind.RightEdge, right.Kind);
            Assert.False(right.IsSideFace);
        }

        [Fact]
        public void Classify_IdentifiesSlopedChamferFace()
        {
            var sloped = FaceClassificationHelper.Classify(new Vec3(0, 0.707, 0.707), InteriorNormal, WallDir, fallbackIndex: 4);
            Assert.Equal(WallFaceKind.SlopedOrOther, sloped.Kind);
            Assert.Equal("Sloped Face #4", sloped.Label);
            Assert.False(sloped.IsSideFace);
        }
    }
}
