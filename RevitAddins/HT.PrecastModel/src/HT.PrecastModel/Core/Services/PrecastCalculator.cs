using System;
using System.Collections.Generic;
using System.Linq;
using HT.PrecastModel.Core.Models;

namespace HT.PrecastModel.Core.Services
{
    /// <summary>
    /// Pure geometric & layout calculator with 100% parity to the original pyRevit Precast Model rules.
    /// </summary>
    public static class PrecastCalculator
    {
        public const double MmPerFoot = 304.8;

        public static double MmToFt(double mm) => mm / MmPerFoot;

        public static double FtToMm(double ft) => ft * MmPerFoot;

        public static int RoundUpToMultiple(double val, int multiple = 100)
        {
            if (multiple == 0)
                return (int)Math.Round(val);
            return (int)Math.Ceiling(val / (double)multiple) * multiple;
        }

        public static int RoundDownToMultiple(double val, int multiple = 100)
        {
            if (multiple == 0)
                return (int)Math.Round(val);
            return (int)Math.Floor(val / (double)multiple) * multiple;
        }

        /// <summary>
        /// Projects a 3D point orthogonally onto a plane defined by unit normal & origin.
        /// Eliminates Face-Based Offset (-125mm) bug in Revit NewFamilyInstance.
        /// </summary>
        public static Vec3 ProjectPointOnPlane(Vec3 pt, Vec3 faceNormal, Vec3 faceOrigin)
        {
            double dist = (pt - faceOrigin).Dot(faceNormal);
            return pt - (faceNormal * dist);
        }

        /// <summary>
        /// Symmetric offsets around CG preserving the exact pyRevit convention:
        /// For i = 1..qty/2: +i*space, -i*space; if qty is odd, also include 0.
        /// </summary>
        public static List<double> ComputeSymmetricOffsetsFromCenter(int qty, double spaceMm)
        {
            var offsets = new List<double>();
            if (qty <= 0)
                return offsets;

            int half = qty / 2;
            for (int i = 1; i <= half; i++)
            {
                offsets.Add(i * spaceMm);
                offsets.Add(-i * spaceMm);
            }

            if (qty % 2 != 0)
                offsets.Add(0.0);

            return offsets;
        }

        /// <summary>
        /// Computes Grout Tube or Void Tube X positions along wall length [0..L].
        /// Supports Equal Edge (L/R) distribution and centered fixed-spacing distribution.
        /// </summary>
        public static List<double> ComputeTubeXPositions(
            double wallLengthMm,
            int qty,
            double spacingMm,
            bool equalEdgeMode,
            double edgeLeftMm,
            double edgeRightMm)
        {
            var result = new List<double>();
            if (qty <= 0)
                return result;

            double currSpacing;
            double startOffset;

            if (equalEdgeMode)
            {
                if (qty > 1)
                {
                    currSpacing = (wallLengthMm - edgeLeftMm - edgeRightMm) / (qty - 1);
                    startOffset = edgeLeftMm;
                }
                else
                {
                    currSpacing = 0.0;
                    startOffset = edgeLeftMm + (wallLengthMm - edgeLeftMm - edgeRightMm) / 2.0;
                }
            }
            else
            {
                currSpacing = spacingMm;
                startOffset = (wallLengthMm - (currSpacing * (qty - 1))) / 2.0;
            }

            for (int i = 0; i < qty; i++)
                result.Add(startOffset + i * currSpacing);

            return result;
        }

        /// <summary>
        /// Computes Ferrule X positions along [0..wallLengthMm] starting at startMm,
        /// stepping by spacingMm while (curr + spacing + end <= L + 0.1), and appending
        /// (L - endMm) if not already within 0.1 mm of the last point.
        /// </summary>
        public static List<double> ComputeFerruleXPositions(
            double wallLengthMm,
            double startMm,
            double endMm,
            double spacingMm)
        {
            var pts = new List<double>();
            if (wallLengthMm <= 0)
                return pts;

            pts.Add(startMm);
            double curr = startMm;

            if (spacingMm > 0.001)
            {
                while (curr + spacingMm + endMm <= wallLengthMm + 0.1)
                {
                    curr += spacingMm;
                    pts.Add(curr);
                }
            }

            double lastTarget = wallLengthMm - endMm;
            if (pts.Count > 0 && Math.Abs(pts[pts.Count - 1] - lastTarget) > 0.1 && pts[pts.Count - 1] < lastTarget - 0.1)
            {
                pts.Add(lastTarget);
            }

            return pts;
        }

        /// <summary>
        /// Deduplicates and sorts coordinates for dimension strings (tolerance 0.1 mm).
        /// </summary>
        public static List<double> GetCleanSortedPoints(IEnumerable<double> rawPoints)
        {
            var sorted = rawPoints.OrderBy(p => p).ToList();
            var finalPts = new List<double>();
            foreach (double p in sorted)
            {
                if (finalPts.Count == 0 || Math.Abs(p - finalPts[finalPts.Count - 1]) > 0.1)
                    finalPts.Add(p);
            }
            return finalPts;
        }

        /// <summary>
        /// Computes the unified PlacementPlan for both Live Preview and Revit 3D placement.
        /// </summary>
        public static PlacementPlan ComputePlan(WallMetrics wall, PrecastSettings cfg)
        {
            if (wall == null) throw new ArgumentNullException(nameof(wall));
            if (cfg == null) throw new ArgumentNullException(nameof(cfg));

            var plan = new PlacementPlan
            {
                WallLengthMm = wall.LengthMm,
                WallHeightMm = wall.HeightMm,
                RecessZMm = wall.RecessZMm,
                PlaceGrout = cfg.PlaceGrout,
                PlaceVoid = cfg.PlaceVoid,
                PlaceTopLifter = cfg.PlaceTopLifter,
                PlaceEdgeLifter = cfg.PlaceEdgeLifter,
                EdgePosition = cfg.EdgePosition,
                PlaceFerrule = cfg.PlaceFerrule,
                PlaceBracing = cfg.PlaceBracing,
                PlaceFaceLifter = cfg.PlaceFaceLifter
            };

            // 1. Grout Tubes
            int groutQty = PrecastSettings.ParseIntOrDefault(cfg.GroutQty, 0);
            double groutSpacing = PrecastSettings.ParseDoubleOrDefault(cfg.GroutSpacing, 0);
            double groutEdgeL = PrecastSettings.ParseDoubleOrDefault(cfg.GroutEdgeLeft, 150.0);
            double groutEdgeR = PrecastSettings.ParseDoubleOrDefault(cfg.GroutEdgeRight, 150.0);
            plan.GroutXMm = ComputeTubeXPositions(
                wall.LengthMm, groutQty, groutSpacing, cfg.GroutEqualEdge, groutEdgeL, groutEdgeR);

            // 2. Void Tubes
            int voidQty = PrecastSettings.ParseIntOrDefault(cfg.VoidQty, 0);
            double voidSpacing = PrecastSettings.ParseDoubleOrDefault(cfg.VoidSpacing, 0);
            double voidEdgeL = PrecastSettings.ParseDoubleOrDefault(cfg.VoidEdgeLeft, 150.0);
            double voidEdgeR = PrecastSettings.ParseDoubleOrDefault(cfg.VoidEdgeRight, 150.0);
            plan.VoidXMm = ComputeTubeXPositions(
                wall.LengthMm, voidQty, voidSpacing, cfg.VoidEqualEdge, voidEdgeL, voidEdgeR);

            // 3. Top Lifters
            int topQty = cfg.TopLifterCustom
                ? PrecastSettings.ParseIntOrDefault(cfg.TopLifterCustomQty, 2)
                : 2;
            double topSpace = cfg.TopLifterCustom
                ? PrecastSettings.ParseDoubleOrDefault(cfg.TopLifterCustomDist, 0)
                : RoundUpToMultiple(wall.LengthMm / 4.0, 100);
            plan.TopLifterXMm = ComputeSymmetricOffsetsFromCenter(topQty, topSpace)
                .Select(off => wall.LengthMm / 2.0 + off)
                .ToList();

            // 4. Edge Lifters
            int edgeQty = cfg.EdgeLifterCustom
                ? PrecastSettings.ParseIntOrDefault(cfg.EdgeLifterCustomQty, 2)
                : 2;
            double edgeSpace = cfg.EdgeLifterCustom
                ? PrecastSettings.ParseDoubleOrDefault(cfg.EdgeLifterCustomDist, 0)
                : RoundDownToMultiple(wall.HeightMm / 4.0, 100);
            plan.EdgeLifterZMm = ComputeSymmetricOffsetsFromCenter(edgeQty, edgeSpace)
                .Select(off => wall.HeightMm / 2.0 + off)
                .ToList();

            // 5. Ferrules
            double fStart = PrecastSettings.ParseDoubleOrDefault(cfg.FerruleStart, 0);
            double fEnd = PrecastSettings.ParseDoubleOrDefault(cfg.FerruleEnd, 0);
            double fSpacing = PrecastSettings.ParseDoubleOrDefault(cfg.FerruleSpacing, 0);
            plan.FerruleXMm = ComputeFerruleXPositions(wall.LengthMm, fStart, fEnd, fSpacing);

            // 6. Bracings
            plan.BracingZMm = cfg.BracingHeightCustom
                ? PrecastSettings.ParseDoubleOrDefault(cfg.BracingCustomHeight, 1500.0)
                : RoundUpToMultiple(wall.HeightMm * 3.0 / 5.0, 100);

            int braceQty = cfg.BracingCustom
                ? PrecastSettings.ParseIntOrDefault(cfg.BracingCustomQty, 2)
                : 2;
            double braceSpace = cfg.BracingCustom
                ? PrecastSettings.ParseDoubleOrDefault(cfg.BracingCustomDist, 0)
                : RoundUpToMultiple(wall.LengthMm / 4.0, 100);
            plan.BracingXMm = ComputeSymmetricOffsetsFromCenter(braceQty, braceSpace)
                .Select(off => wall.LengthMm / 2.0 + off)
                .ToList();

            // 7. Face Lifters (2D symmetric grid X x Z around CG)
            int faceQtyX = cfg.FaceLifterCustomX
                ? PrecastSettings.ParseIntOrDefault(cfg.FaceLifterCustomQtyX, 2)
                : 2;
            double faceSpaceX = cfg.FaceLifterCustomX
                ? PrecastSettings.ParseDoubleOrDefault(cfg.FaceLifterCustomDistX, 0)
                : RoundUpToMultiple(wall.LengthMm / 4.0, 100);
            plan.FaceLifterXMm = ComputeSymmetricOffsetsFromCenter(faceQtyX, faceSpaceX)
                .Select(off => wall.LengthMm / 2.0 + off)
                .ToList();

            int faceQtyZ = cfg.FaceLifterCustomZ
                ? PrecastSettings.ParseIntOrDefault(cfg.FaceLifterCustomQtyZ, 2)
                : 2;
            double faceSpaceZ = cfg.FaceLifterCustomZ
                ? PrecastSettings.ParseDoubleOrDefault(cfg.FaceLifterCustomDistZ, 0)
                : RoundDownToMultiple(wall.HeightMm / 4.0, 100);
            double faceOffsetZ = PrecastSettings.ParseDoubleOrDefault(cfg.FaceLifterOffsetZ, 0);
            plan.FaceLifterZMm = ComputeSymmetricOffsetsFromCenter(faceQtyZ, faceSpaceZ)
                .Select(off => wall.HeightMm / 2.0 + faceOffsetZ + off)
                .ToList();

            return plan;
        }
    }
}
