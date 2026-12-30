using System;
using HT.PrecastModel.Core.Models;

namespace HT.PrecastModel.Core.Services
{
    /// <summary>
    /// Pure 3D coordinate transforms converting Revit World coordinates (feet) and
    /// NewFamilyInstance(faceRef, pt, refDir, symbol) bases into the Preview's
    /// Wall Local Frame (meters, right-handed, +Z up).
    /// </summary>
    public static class PreviewTransformMath
    {
        public const double FeetToMeters = 0.3048;

        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);

        public static double Length(Vec3 v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

        public static Vec3 Normalize(Vec3 v)
        {
            double len = Length(v);
            if (len < 1e-12)
                return new Vec3(1, 0, 0);
            return new Vec3(v.X / len, v.Y / len, v.Z / len);
        }

        public static WallLocalFrame CreateWallFrame(
            Vec3 p0WorldFt,
            Vec3 p1WorldFt,
            double bottomZFt,
            double topZFt,
            Vec3 interiorFaceNormal)
        {
            Vec3 horizontal = new Vec3(p1WorldFt.X - p0WorldFt.X, p1WorldFt.Y - p0WorldFt.Y, 0.0);
            Vec3 axisU = Normalize(horizontal);
            Vec3 axisW = new Vec3(0.0, 0.0, 1.0);
            // Right-handed: U x N = W => N = W x U
            Vec3 axisN = Normalize(Cross(axisW, axisU));

            Vec3 origin = new Vec3(
                (p0WorldFt.X + p1WorldFt.X) / 2.0,
                (p0WorldFt.Y + p1WorldFt.Y) / 2.0,
                (bottomZFt + topZFt) / 2.0);

            double sign = interiorFaceNormal.Dot(axisN) >= 0.0 ? 1.0 : -1.0;
            return new WallLocalFrame(origin, axisU, axisN, axisW, sign);
        }

        public static Vec3 WorldFtToLocalMeters(WallLocalFrame frame, Vec3 worldFt)
        {
            Vec3 d = worldFt - frame.OriginWorldFt;
            return new Vec3(
                d.Dot(frame.AxisU) * FeetToMeters,
                d.Dot(frame.AxisN) * FeetToMeters,
                d.Dot(frame.AxisW) * FeetToMeters);
        }

        public static Vec3 WorldDirToLocalDir(WallLocalFrame frame, Vec3 worldDir)
        {
            return new Vec3(
                worldDir.Dot(frame.AxisU),
                worldDir.Dot(frame.AxisN),
                worldDir.Dot(frame.AxisW));
        }

        /// <summary>
        /// Builds the exact local-space AffineMatrix3D (meters) for a family placed via
        /// doc.Create.NewFamilyInstance(faceRef, placePtWorldFt, refDirWorld, symbol).
        /// In Revit API: BasisZ = faceNormal, BasisX = refDir projected onto face plane,
        /// BasisY = BasisZ x BasisX (right-handed).
        /// </summary>
        public static AffineMatrix3D BuildFaceHostedInstanceMatrix(
            WallLocalFrame frame,
            Vec3 placePtWorldFt,
            Vec3 refDirWorld,
            Vec3 faceNormalWorld)
        {
            Vec3 fzWorld = Normalize(faceNormalWorld);

            // Project refDir orthogonally onto the host face plane
            Vec3 refProj = refDirWorld - (fzWorld * refDirWorld.Dot(fzWorld));
            if (Length(refProj) < 1e-6)
            {
                // Fallback if refDir is parallel to faceNormal
                Vec3 fallback = Math.Abs(fzWorld.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
                refProj = fallback - (fzWorld * fallback.Dot(fzWorld));
            }

            Vec3 fxWorld = Normalize(refProj);
            Vec3 fyWorld = Normalize(Cross(fzWorld, fxWorld));

            Vec3 fxLocal = WorldDirToLocalDir(frame, fxWorld);
            Vec3 fyLocal = WorldDirToLocalDir(frame, fyWorld);
            Vec3 fzLocal = WorldDirToLocalDir(frame, fzWorld);
            Vec3 originLocal = WorldFtToLocalMeters(frame, placePtWorldFt);

            return new AffineMatrix3D(
                fxLocal.X, fxLocal.Y, fxLocal.Z,
                fyLocal.X, fyLocal.Y, fyLocal.Z,
                fzLocal.X, fzLocal.Y, fzLocal.Z,
                originLocal.X, originLocal.Y, originLocal.Z);
        }

        /// <summary>
        /// Computes the OrthographicCamera Width (meters) required to fit a wall of (wallLengthM x wallHeightM)
        /// inside a viewport of (viewportW x viewportH) pixels while reserving pixel margins on all sides
        /// for CAD dimension strings.
        /// </summary>
        public static double ComputeFitOrthoWidthMeters(
            double wallLengthM,
            double wallHeightM,
            double viewportW,
            double viewportH,
            double padLeftPx,
            double padRightPx,
            double padTopPx,
            double padBottomPx)
        {
            if (viewportW <= 1 || viewportH <= 1)
                return Math.Max(1.0, wallLengthM * 1.5);

            double availW = Math.Max(60.0, viewportW - padLeftPx - padRightPx);
            double availH = Math.Max(60.0, viewportH - padTopPx - padBottomPx);

            double pxPerMeterX = availW / Math.Max(0.1, wallLengthM);
            double pxPerMeterY = availH / Math.Max(0.1, wallHeightM);
            double pxPerMeter = Math.Min(pxPerMeterX, pxPerMeterY);

            return viewportW / pxPerMeter;
        }

        /// <summary>
        /// Maps a wall-local point (xMm in [0..L], zMm in [0..H]) onto exact 2D screen pixels (px, py)
        /// matching a WPF OrthographicCamera with UpDirection=(0,0,1), LookDirection=(0, viewDirY, 0),
        /// Position=(panX_m, -viewDirY*D, panZ_m), Width=orthoWidthMeters.
        /// </summary>
        public static (double px, double py) OrthoWallMmToScreenPx(
            double xMm,
            double zMm,
            double wallLengthMm,
            double wallHeightMm,
            double viewportW,
            double viewportH,
            double orthoWidthMeters,
            double panXMeters,
            double panZMeters,
            double viewDirYSign)
        {
            double pxPerMeter = viewportW / Math.Max(1e-6, orthoWidthMeters);
            double screenXSign = viewDirYSign >= 0.0 ? 1.0 : -1.0;

            double xLocalM = (xMm - wallLengthMm / 2.0) / 1000.0;
            double zLocalM = (zMm - wallHeightMm / 2.0) / 1000.0;

            double px = viewportW / 2.0 + ((xLocalM - panXMeters) * screenXSign) * pxPerMeter;
            double py = viewportH / 2.0 - (zLocalM - panZMeters) * pxPerMeter;
            return (px, py);
        }

        /// <summary>
        /// Computes the signed rotation angle (radians) around actualBasisZ needed to rotate
        /// actualBasisX onto desiredRefDir (projected into the plane perpendicular to actualBasisZ).
        /// Fixes Revit API's CylindricalFace NewFamilyInstance singularity where refDir = +Z
        /// silently rotates instances 90 degrees sideways.
        /// </summary>
        public static double ComputeBasisXAlignmentAngleRad(
            Vec3 actualBasisX,
            Vec3 actualBasisZ,
            Vec3 desiredRefDir)
        {
            Vec3 bz = Normalize(actualBasisZ);
            Vec3 bx = Normalize(actualBasisX);

            Vec3 target = desiredRefDir - (bz * desiredRefDir.Dot(bz));
            if (Length(target) < 1e-6)
                return 0.0;
            target = Normalize(target);

            double dot = Math.Max(-1.0, Math.Min(1.0, bx.Dot(target)));
            if (dot > 0.99999)
                return 0.0;

            double sinTerm = Cross(bx, target).Dot(bz);
            return Math.Atan2(sinTerm, dot);
        }
    }
}
