using System;
using HT.PrecastModel.Core.Models;

namespace HT.PrecastModel.Core.Services
{
    public enum WallFaceKind
    {
        FrontInterior,
        BackExterior,
        Top,
        Bottom,
        LeftEdge,
        RightEdge,
        SlopedOrOther
    }

    public readonly struct WallFaceClassification
    {
        public WallFaceKind Kind { get; }
        public string Label { get; }
        public bool IsSideFace { get; }

        public WallFaceClassification(WallFaceKind kind, string label, bool isSideFace)
        {
            Kind = kind;
            Label = label;
            IsSideFace = isSideFace;
        }
    }

    /// <summary>
    /// Classifies any PlanarFace normal on a precast wall relative to the wall's local frame
    /// and Interior face normal so 3D face picking shows clear human-readable labels and knows
    /// whether Bracing should follow the picked face.
    /// </summary>
    public static class FaceClassificationHelper
    {
        private const double AxisTolerance = 0.92;

        public static WallFaceClassification Classify(
            Vec3 faceNormalWorld,
            Vec3 interiorNormalWorld,
            Vec3 wallDirWorld,
            int fallbackIndex = 1)
        {
            Vec3 n = PreviewTransformMath.Normalize(faceNormalWorld);
            Vec3 intN = PreviewTransformMath.Normalize(interiorNormalWorld);
            Vec3 dir = PreviewTransformMath.Normalize(wallDirWorld);

            double dotInt = n.Dot(intN);
            if (dotInt >= AxisTolerance)
                return new WallFaceClassification(WallFaceKind.FrontInterior, "Front (Interior)", isSideFace: true);
            if (dotInt <= -AxisTolerance)
                return new WallFaceClassification(WallFaceKind.BackExterior, "Back (Exterior)", isSideFace: true);

            if (n.Z >= AxisTolerance)
                return new WallFaceClassification(WallFaceKind.Top, "Top Face", isSideFace: false);
            if (n.Z <= -AxisTolerance)
                return new WallFaceClassification(WallFaceKind.Bottom, "Bottom Face", isSideFace: false);

            double dotDir = n.Dot(dir);
            if (dotDir <= -AxisTolerance)
                return new WallFaceClassification(WallFaceKind.LeftEdge, "Left Edge", isSideFace: false);
            if (dotDir >= AxisTolerance)
                return new WallFaceClassification(WallFaceKind.RightEdge, "Right Edge", isSideFace: false);

            return new WallFaceClassification(WallFaceKind.SlopedOrOther, $"Sloped Face #{fallbackIndex}", isSideFace: false);
        }
    }
}
