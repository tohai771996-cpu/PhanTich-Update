using System;
using System.Collections.Generic;
using System.Linq;

namespace HT.PrecastModel.Core.AutoDim
{
    /// <summary>
    /// Pure C# Auto Dim Pro classification, coordinate deduplication, and 2D simulation layout engine.
    /// Mirrors 100% of the Revit dimension placement rules in AutoDimExecutionService.
    /// </summary>
    public static class AutoDimLayoutEngine
    {
        public const double MmToFeet = 1.0 / 304.8;
        public const double FeetToMm = 304.8;

        public static readonly string[] PaletteHex =
        {
            "#0284C7", // Sky Blue
            "#10B981", // Emerald
            "#D97706", // Amber
            "#7C3AED", // Purple
            "#DC2626", // Red
            "#DB2777", // Pink
            "#0891B2", // Cyan
            "#0D9488", // Teal
            "#4F46E5", // Indigo
            "#EA580C", // Orange
        };

        /// <summary>
        /// GEMINI.md Lesson 11: Exclude pure VOID cutting families while keeping Void Tube.
        /// </summary>
        public static bool IsExcludedVoidFamily(string familyName)
        {
            if (string.IsNullOrWhiteSpace(familyName))
                return false;
            string low = familyName.ToLowerInvariant();
            return low.Contains("void") && !low.Contains("tube");
        }

        public static AutoDimFamilyCategory ClassifyFamily(string familyName)
        {
            if (string.IsNullOrWhiteSpace(familyName))
                return AutoDimFamilyCategory.Generic;

            string low = familyName.ToLowerInvariant();
            if (low.Contains("void tube")) return AutoDimFamilyCategory.VoidTube;
            if (low.Contains("grout tube")) return AutoDimFamilyCategory.GroutTube;
            if (low.Contains("ferrule") && low.Contains("bracing")) return AutoDimFamilyCategory.BracingFerrule;
            if (low.Contains("ferrule")) return AutoDimFamilyCategory.StandardFerrule;
            if (low.Contains("lifter")) return AutoDimFamilyCategory.Lifter;
            if (low.Contains("cast in plate") || low.Contains("plate")) return AutoDimFamilyCategory.CastInPlate;
            return AutoDimFamilyCategory.Generic;
        }

        /// <summary>
        /// Builds a deduplicated sorted list of coordinates between [startCoord, endCoord]
        /// with no two points closer than minGapFt (~3 mm), matching build_deduped_ref_array.
        /// </summary>
        public static List<double> DeduplicateCoordinates(
            double startCoord,
            IEnumerable<double> midCoords,
            double endCoord,
            double minGapFt = 0.01)
        {
            var result = new List<double> { startCoord };

            if (midCoords != null)
            {
                foreach (double c in midCoords.OrderBy(v => v))
                {
                    if (Math.Abs(c - endCoord) < minGapFt)
                        continue;
                    if (result.Any(prev => Math.Abs(c - prev) < minGapFt))
                        continue;
                    result.Add(c);
                }
            }

            if (Math.Abs(endCoord - result[result.Count - 1]) >= minGapFt)
                result.Add(endCoord);

            return result;
        }

        /// <summary>
        /// Computes the complete 2D preview dimension layout matching Revit's exact layer offsets.
        /// </summary>
        public static AutoDimLayoutPlan BuildLayout(
            ScannedWallModel model,
            AutoDimSettings cfg,
            HashSet<string> checkedFamilies)
        {
            var plan = new AutoDimLayoutPlan();
            if (model == null || !model.HasWall || cfg == null)
                return plan;

            double uMin = model.WallMinU;
            double uMax = model.WallMaxU;
            double vMin = model.WallMinV;
            double vMax = model.WallMaxV;
            double uMid = 0.5 * (uMin + uMax);

            double topOffFt = cfg.TopOffsetMm * MmToFeet;
            double botOffFt = cfg.BottomOffsetMm * MmToFeet;
            double leftOffFt = cfg.LeftOffsetMm * MmToFeet;
            double layerSpFt = Math.Max(50.0, cfg.LayerSpacingMm) * MmToFeet;

            int idSeq = 1;
            DimChainModel AddChain(
                string name,
                string familyName,
                DimChainOrientation orient,
                DimChainZone zone,
                string colorHex,
                double lineCoordFt,
                double anchorCoordFt,
                IEnumerable<double> rawCoords,
                int layerIdx = 0,
                bool isBold = false)
            {
                var coords = rawCoords.ToList();
                if (coords.Count < 2)
                    return null;

                var ch = new DimChainModel
                {
                    Id = $"D{idSeq++:00}",
                    Name = name,
                    FamilyName = familyName,
                    Orientation = orient,
                    Zone = zone,
                    ColorHex = colorHex,
                    LineCoordFt = lineCoordFt,
                    AnchorCoordFt = anchorCoordFt,
                    LayerIndex = layerIdx,
                    IsBold = isBold
                };
                ch.TickCoordsFt.AddRange(coords);

                for (int i = 0; i < coords.Count - 1; i++)
                {
                    var seg = new DimSegmentModel { StartFt = coords[i], EndFt = coords[i + 1] };
                    if (seg.LengthMm >= 0.5)
                    {
                        ch.Segments.Add(seg);
                        if (seg.IsTight) plan.TightSegmentCount++;
                    }
                }

                if (ch.Segments.Count > 0)
                {
                    plan.Chains.Add(ch);
                    return ch;
                }
                return null;
            }

            // 0. Wall Openings
            if (cfg.IncludeOpenings && model.Openings.Count > 0)
            {
                int opIdx = 1;
                foreach (ScannedOpening2D op in model.Openings)
                {
                    var hCoords = DeduplicateCoordinates(uMin, new[] { op.MinU, op.MaxU }, uMax);
                    AddChain($"Opening {opIdx} Horizontal", "Wall Opening", DimChainOrientation.Horizontal,
                        DimChainZone.Opening, "#64748B", op.CenterV, op.CenterV, hCoords);

                    var vCoords = DeduplicateCoordinates(vMin, new[] { op.MinV, op.MaxV }, vMax);
                    AddChain($"Opening {opIdx} Vertical", "Wall Opening", DimChainOrientation.Vertical,
                        DimChainZone.Opening, "#64748B", op.CenterU, op.CenterU, vCoords);
                    opIdx++;
                }
            }

            // 0b. Dummy Joints (Red Dim: Top Layer 0 Horizontal + Right Inner Top/Bottom Setbacks)
            int topLayerShift = 0;
            if (cfg.IncludeDummyJoints && model.DummyJoints.Count > 0)
            {
                const string redHex = "#DC2626";
                const double setbackMinFt = 10.0 * MmToFeet;

                var vertDjs = model.DummyJoints.Where(d => d.IsVertical).OrderBy(d => d.MinU).ToList();
                if (vertDjs.Count > 0)
                {
                    var midUs = new List<double>();
                    foreach (var dj in vertDjs)
                    {
                        midUs.Add(dj.MinU);
                        midUs.Add(dj.MaxU);
                    }
                    var hCoords = DeduplicateCoordinates(uMin, midUs, uMax, minGapFt: 0.005);
                    if (hCoords.Count >= 3)
                    {
                        string sideTag = vertDjs[0].FaceSide;
                        AddChain($"Dummy Joint ({sideTag})", "Dummy Joint", DimChainOrientation.Horizontal,
                            DimChainZone.DummyJoint, redHex, vMax + topOffFt, vMax, hCoords, layerIdx: 0);
                        topLayerShift = 1;
                    }

                    // Top/Bottom setback dims on Right inner side (e.g. 100 mm from T.O.P / B.O.P)
                    var repDj = vertDjs[vertDjs.Count - 1];
                    double rightInnerU = uMax + Math.Max(220.0 * MmToFeet, leftOffFt - layerSpFt);
                    if ((vMax - repDj.MaxV) > setbackMinFt)
                    {
                        AddChain("Dummy Joint Top Setback", "Dummy Joint", DimChainOrientation.Vertical,
                            DimChainZone.DummyJoint, redHex, rightInnerU, uMax, new[] { repDj.MaxV, vMax }, layerIdx: 0);
                    }
                    if ((repDj.MinV - vMin) > setbackMinFt)
                    {
                        AddChain("Dummy Joint Bottom Setback", "Dummy Joint", DimChainOrientation.Vertical,
                            DimChainZone.DummyJoint, redHex, rightInnerU, uMax, new[] { vMin, repDj.MinV }, layerIdx: 0);
                    }
                }

                var horizDjs = model.DummyJoints.Where(d => !d.IsVertical).OrderBy(d => d.MinV).ToList();
                if (horizDjs.Count > 0)
                {
                    var midVs = new List<double>();
                    foreach (var dj in horizDjs)
                    {
                        midVs.Add(dj.MinV);
                        midVs.Add(dj.MaxV);
                    }
                    var vCoords = DeduplicateCoordinates(vMin, midVs, vMax, minGapFt: 0.005);
                    if (vCoords.Count >= 3)
                    {
                        // Place cleanly on Right outer lane (+1 layer past leftOff) so it never collides with Right Ferrule dims
                        double rightDjU = uMax + leftOffFt + layerSpFt;
                        AddChain($"Dummy Joint Horizontal ({horizDjs[0].FaceSide})", "Dummy Joint", DimChainOrientation.Vertical,
                            DimChainZone.DummyJoint, redHex, rightDjU, uMax, vCoords, layerIdx: 1);
                    }
                }
            }

            var colorByFam = model.FamilyGroups.ToDictionary(g => g.FamilyName, g => g.ColorHex);
            var activeGroups = model.Elements
                .Where(e => checkedFamilies == null || checkedFamilies.Contains(e.FamilyName))
                .GroupBy(e => e.FamilyName)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            double curBotOffFt = botOffFt;
            double curGenTopOffFt = topOffFt + topLayerShift * layerSpFt;
            bool hasVoidTop = false;
            bool hasTopLifter = false;
            bool hasLeftPlates = activeGroups.Any(g => ClassifyFamily(g.Key) == AutoDimFamilyCategory.CastInPlate && g.Any(e => e.U < uMid));
            bool hasRightPlates = activeGroups.Any(g => ClassifyFamily(g.Key) == AutoDimFamilyCategory.CastInPlate && g.Any(e => e.U >= uMid));
            bool hasLeftSideLifter = activeGroups.Any(g => ClassifyFamily(g.Key) == AutoDimFamilyCategory.Lifter && g.Any(e => (vMax - e.V) >= 550.0 * MmToFeet && e.U < uMid));
            bool hasRightSideLifter = activeGroups.Any(g => ClassifyFamily(g.Key) == AutoDimFamilyCategory.Lifter && g.Any(e => (vMax - e.V) >= 550.0 * MmToFeet && e.U >= uMid));
            bool hasRecesses = cfg.IncludeRecesses && model.Recesses.Count > 0;

            // Dynamic Left-side layer allocation matching HPCE drafting order:
            // L0: Left Plates | L1: Grout/Void Tube Heights | [Side Lifters Left] | [Ferrule in Recess] | [Wall Recess] | [Bracing Height] | [Overall Height] | [+2 Spots]
            int nextLeftLayer = 2;
            int leftSideLifterLayer = hasLeftSideLifter ? nextLeftLayer++ : 2;
            int ferruleInRecessLayer = hasRecesses ? nextLeftLayer++ : 2;
            int recessVerticalLayer = hasRecesses ? nextLeftLayer++ : 2;
            bool hasBracing = activeGroups.Any(g => ClassifyFamily(g.Key) == AutoDimFamilyCategory.BracingFerrule);
            int bracingLayer = hasBracing ? nextLeftLayer++ : nextLeftLayer;
            int overallLeftLayer = Math.Max(4, nextLeftLayer);

            // Right-side next free layer for Outside-Recess Ferrule vertical dims
            int rightOutsideFerruleLayer = (hasRightPlates ? 1 : 0) + (hasRightSideLifter ? 1 : 0);

            // 0c. Horizontal Wall Recesses vertical chain (e.g. [1790, 190, 1120] on L1P010, [3050, 160, 3040, 160, 1130] on TL5-CP010)
            if (hasRecesses)
            {
                var recMids = new List<double>();
                foreach (ScannedWallRecess2D rec in model.Recesses.OrderBy(r => r.MinV))
                {
                    recMids.Add(rec.MinV);
                    recMids.Add(rec.MaxV);
                }
                var recCoords = DeduplicateCoordinates(vMin, recMids, vMax, minGapFt: 0.005);
                if (recCoords.Count >= 3)
                {
                    double xLine = uMin - (leftOffFt + recessVerticalLayer * layerSpFt);
                    AddChain("Wall Recess (Vertical)", "Wall Recess", DimChainOrientation.Vertical,
                        DimChainZone.Recess, "#475569", xLine, uMin, recCoords, layerIdx: recessVerticalLayer);
                }
            }

            foreach (var grp in activeGroups)
            {
                string fname = grp.Key;
                List<ScannedElement2D> items = grp.ToList();
                AutoDimFamilyCategory cat = ClassifyFamily(fname);
                string cHex = colorByFam.TryGetValue(fname, out string chx) ? chx : "#0284C7";

                switch (cat)
                {
                    case AutoDimFamilyCategory.VoidTube:
                    {
                        var coords = DeduplicateCoordinates(uMin, items.Select(x => x.U), uMax);
                        if (coords.Count >= 3)
                        {
                            AddChain($"{fname} (Top)", fname, DimChainOrientation.Horizontal,
                                DimChainZone.Top, cHex, vMax + topOffFt + topLayerShift * layerSpFt, vMax, coords, layerIdx: topLayerShift);
                            hasVoidTop = true;
                        }
                        double hFt = items.Max(x => x.HeightFt > 0.1 ? x.HeightFt : 1150.0 * MmToFeet);
                        double xLine = uMin - (leftOffFt + 1 * layerSpFt);
                        AddChain("Void Tube Height", fname, DimChainOrientation.Vertical,
                            DimChainZone.Left, cHex, xLine, uMin, new[] { vMax - hFt, vMax }, layerIdx: 1);
                        break;
                    }

                    case AutoDimFamilyCategory.GroutTube:
                    {
                        var coords = DeduplicateCoordinates(uMin, items.Select(x => x.U), uMax);
                        if (coords.Count >= 3)
                        {
                            AddChain($"{fname} (Bottom)", fname, DimChainOrientation.Horizontal,
                                DimChainZone.Bottom, cHex, vMin - curBotOffFt, vMin, coords, layerIdx: 0);
                            curBotOffFt += layerSpFt;
                        }
                        double hFt = items.Max(x => x.HeightFt > 0.1 ? x.HeightFt : 1100.0 * MmToFeet);
                        double xLine = uMin - (leftOffFt + 1 * layerSpFt);
                        AddChain("Grout Tube Height", fname, DimChainOrientation.Vertical,
                            DimChainZone.Left, cHex, xLine, uMin, new[] { vMin, vMin + hFt }, layerIdx: 1);
                        break;
                    }

                    case AutoDimFamilyCategory.BracingFerrule:
                    {
                        var coords = DeduplicateCoordinates(uMin, items.Select(x => x.U), uMax);
                        double avgV = items.Average(x => x.V);
                        if (coords.Count >= 3)
                        {
                            AddChain($"{fname} (Horizontal)", fname, DimChainOrientation.Horizontal,
                                DimChainZone.Internal, cHex, avgV - 350.0 * MmToFeet, avgV, coords);
                        }
                        double xLine = uMin - (leftOffFt + bracingLayer * layerSpFt);
                        AddChain("Bracing Ferrule Height", fname, DimChainOrientation.Vertical,
                            DimChainZone.Left, cHex, xLine, uMin, new[] { vMin, avgV }, layerIdx: bracingLayer);
                        break;
                    }

                    case AutoDimFamilyCategory.StandardFerrule:
                    {
                        // Group ferrules into horizontal elevation rows (150 mm band tolerance)
                        // so multi-storey / multi-rebate panels produce clean per-row dim chains without false overlaps.
                        double bandTolFt = 150.0 * MmToFeet;
                        var rows = new List<List<ScannedElement2D>>();
                        foreach (var el in items.OrderBy(x => x.V))
                        {
                            if (rows.Count == 0 || Math.Abs(el.V - rows[rows.Count - 1][0].V) > bandTolFt)
                                rows.Add(new List<ScannedElement2D> { el });
                            else
                                rows[rows.Count - 1].Add(el);
                        }

                        const double recessPadFt = 10.0 * MmToFeet;
                        const double stepVTolFt = 3.0 * MmToFeet; // 3 mm: distinct elevation sub-groups inside same recess
                        int outIdx = 0;
                        for (int rIdx = 0; rIdx < rows.Count; rIdx++)
                        {
                            var row = rows[rIdx];
                            double avgV = row.Average(x => x.V);

                            var coords = DeduplicateCoordinates(uMin, row.Select(x => x.U), uMax);
                            if (coords.Count >= 3)
                            {
                                double dimOffFt = rows.Count > 1 ? 300.0 * MmToFeet : 600.0 * MmToFeet;
                                string rowLabel = rows.Count > 1
                                    ? $"{fname} Row {rIdx + 1}"
                                    : $"{fname} (Horizontal)";
                                AddChain(rowLabel, fname, DimChainOrientation.Horizontal,
                                    DimChainZone.Internal, cHex, avgV + dimOffFt, avgV, coords);
                            }

                            // Cluster ferrules in this row into distinct elevation sub-groups (> 3 mm apart)
                            var vSubGroups = new List<List<ScannedElement2D>>();
                            foreach (var el in row.OrderBy(e => e.V))
                            {
                                if (vSubGroups.Count == 0 || Math.Abs(el.V - vSubGroups[vSubGroups.Count - 1][0].V) > stepVTolFt)
                                    vSubGroups.Add(new List<ScannedElement2D> { el });
                                else
                                    vSubGroups[vSubGroups.Count - 1].Add(el);
                            }
                            vSubGroups = vSubGroups.OrderBy(g => g.Average(e => e.U)).ToList();

                            // Vertical positioning rule:
                            // - Inside a Wall Recess -> dim EVERY distinct elevation sub-group [Recess Bottom -> Ferrule -> Recess Top].
                            //   * 1 elevation  -> Left side at ferruleInRecessLayer (e.g. L1P010 [95, 95])
                            //   * 2+ elevations -> Left sub-group on Left inner edge (e.g. [65, 95]), Right sub-group on Right inner edge (e.g. [80, 80])
                            // - Outside any Recess -> dim to NEAREST panel edge (Wall Top or Wall Bottom) on Right side.
                            ScannedWallRecess2D hostRec = hasRecesses
                                ? model.Recesses.FirstOrDefault(r => avgV >= r.MinV - recessPadFt && avgV <= r.MaxV + recessPadFt)
                                : null;

                            if (hostRec != null)
                            {
                                if (vSubGroups.Count == 1)
                                {
                                    double repV = vSubGroups[0].Average(e => e.V);
                                    double xLine = uMin - (leftOffFt + ferruleInRecessLayer * layerSpFt);
                                    AddChain($"{fname} in Recess", fname, DimChainOrientation.Vertical,
                                        DimChainZone.Recess, cHex, xLine, uMin,
                                        new[] { hostRec.MinV, repV, hostRec.MaxV }, layerIdx: ferruleInRecessLayer);
                                }
                                else
                                {
                                    int leftSubIdx = 0;
                                    int rightSubIdx = 0;
                                    for (int sgIdx = 0; sgIdx < vSubGroups.Count; sgIdx++)
                                    {
                                        var sg = vSubGroups[sgIdx];
                                        double repV = sg.Average(e => e.V);
                                        double sgAvgU = sg.Average(e => e.U);
                                        bool placeRight = vSubGroups.Count == 2 ? (sgIdx == 1) : (sgAvgU >= uMid);

                                        if (!placeRight)
                                        {
                                            double xLine = !hasLeftPlates
                                                ? uMin - (280.0 * MmToFeet + leftSubIdx * layerSpFt)
                                                : uMin - (leftOffFt + (ferruleInRecessLayer + leftSubIdx) * layerSpFt);
                                            AddChain($"{fname} in Recess (Left)", fname, DimChainOrientation.Vertical,
                                                DimChainZone.Recess, cHex, xLine, uMin,
                                                new[] { hostRec.MinV, repV, hostRec.MaxV }, layerIdx: leftSubIdx);
                                            leftSubIdx++;
                                        }
                                        else
                                        {
                                            double rightInnerOffFt = Math.Max(260.0 * MmToFeet, leftOffFt - layerSpFt);
                                            double xLine = uMax + rightInnerOffFt + rightSubIdx * layerSpFt;
                                            AddChain($"{fname} in Recess (Right)", fname, DimChainOrientation.Vertical,
                                                DimChainZone.Recess, cHex, xLine, uMax,
                                                new[] { hostRec.MinV, repV, hostRec.MaxV }, layerIdx: rightSubIdx);
                                            rightSubIdx++;
                                        }
                                    }
                                }
                            }
                            else
                            {
                                foreach (var sg in vSubGroups)
                                {
                                    double repV = sg.Average(e => e.V);
                                    double distTop = Math.Abs(vMax - repV);
                                    double distBot = Math.Abs(repV - vMin);
                                    bool nearTop = distTop <= distBot;
                                    double xLine = uMax + (leftOffFt + (rightOutsideFerruleLayer + outIdx) * layerSpFt);
                                    var vPair = nearTop ? new[] { repV, vMax } : new[] { vMin, repV };
                                    AddChain(nearTop ? $"{fname} to Top" : $"{fname} to Bottom", fname,
                                        DimChainOrientation.Vertical, DimChainZone.Right, cHex, xLine, uMax,
                                        vPair, layerIdx: rightOutsideFerruleLayer + outIdx);
                                    outIdx++;
                                }
                            }
                        }
                        break;
                    }

                    case AutoDimFamilyCategory.Lifter:
                    {
                        var topL = items.Where(x => (vMax - x.V) < 550.0 * MmToFeet).ToList();
                        var sideL = items.Where(x => (vMax - x.V) >= 550.0 * MmToFeet).ToList();

                        if (topL.Count > 0)
                        {
                            var coords = DeduplicateCoordinates(uMin, topL.Select(x => x.U), uMax);
                            if (coords.Count >= 3)
                            {
                                AddChain("Top Lifters", fname, DimChainOrientation.Horizontal,
                                    DimChainZone.Top, cHex, vMax + topOffFt + (1 + topLayerShift) * layerSpFt, vMax, coords, layerIdx: 1 + topLayerShift);
                                hasTopLifter = true;
                            }
                        }

                        var leftSL = sideL.Where(x => x.U < uMid).ToList();
                        var rightSL = sideL.Where(x => x.U >= uMid).ToList();
                        if (leftSL.Count > 0)
                        {
                            var coords = DeduplicateCoordinates(vMin, leftSL.Select(x => x.V), vMax);
                            if (coords.Count >= 3)
                            {
                                double xLine = uMin - (leftOffFt + leftSideLifterLayer * layerSpFt);
                                AddChain("Side Lifters Left", fname, DimChainOrientation.Vertical,
                                    DimChainZone.Left, cHex, xLine, uMin, coords, layerIdx: leftSideLifterLayer);
                            }
                        }
                        if (rightSL.Count > 0)
                        {
                            var coords = DeduplicateCoordinates(vMin, rightSL.Select(x => x.V), vMax);
                            if (coords.Count >= 3)
                            {
                                double xLine = uMax + (leftOffFt + 1 * layerSpFt);
                                AddChain("Side Lifters Right", fname, DimChainOrientation.Vertical,
                                    DimChainZone.Right, cHex, xLine, uMax, coords, layerIdx: 1);
                            }
                        }
                        break;
                    }

                    case AutoDimFamilyCategory.CastInPlate:
                    {
                        var leftPlates = items.Where(x => x.U < uMid).OrderByDescending(x => x.V).ToList();
                        var rightPlates = items.Where(x => x.U >= uMid).OrderByDescending(x => x.V).ToList();

                        if (leftPlates.Count > 0)
                        {
                            var midV = new List<double>();
                            foreach (var p in leftPlates)
                            {
                                double pTop = p.VMax ?? (p.V + Math.Max(0.1, p.HeightFt) * 0.5);
                                double pBot = p.VMin ?? (p.V - Math.Max(0.1, p.HeightFt) * 0.5);
                                midV.Add(pBot);
                                midV.Add(pTop);
                            }
                            var vCoords = DeduplicateCoordinates(vMin, midV, vMax, minGapFt: 0.005);
                            if (vCoords.Count >= 3)
                            {
                                AddChain($"{fname} Left Vertical", fname, DimChainOrientation.Vertical,
                                    DimChainZone.Left, cHex, uMin - leftOffFt, uMin, vCoords, layerIdx: 0);
                            }

                            var topP = leftPlates[0];
                            double pL = topP.UMin ?? (topP.U - Math.Max(0.1, topP.WidthFt) * 0.5);
                            double pR = topP.UMax ?? (topP.U + Math.Max(0.1, topP.WidthFt) * 0.5);
                            AddChain($"{fname} Top-Left Horizontal", fname, DimChainOrientation.Horizontal,
                                DimChainZone.Internal, cHex, topP.V, topP.V,
                                new[] { uMin, pL, pR }.OrderBy(v => v));
                        }

                        if (rightPlates.Count > 0)
                        {
                            var midV = new List<double>();
                            foreach (var p in rightPlates)
                            {
                                double pTop = p.VMax ?? (p.V + Math.Max(0.1, p.HeightFt) * 0.5);
                                double pBot = p.VMin ?? (p.V - Math.Max(0.1, p.HeightFt) * 0.5);
                                midV.Add(pBot);
                                midV.Add(pTop);
                            }
                            var vCoords = DeduplicateCoordinates(vMin, midV, vMax, minGapFt: 0.005);
                            if (vCoords.Count >= 3)
                            {
                                AddChain($"{fname} Right Vertical", fname, DimChainOrientation.Vertical,
                                    DimChainZone.Right, cHex, uMax + leftOffFt, uMax, vCoords, layerIdx: 0);
                            }

                            var topP = rightPlates[0];
                            double pL = topP.UMin ?? (topP.U - Math.Max(0.1, topP.WidthFt) * 0.5);
                            double pR = topP.UMax ?? (topP.U + Math.Max(0.1, topP.WidthFt) * 0.5);
                            AddChain($"{fname} Top-Right Horizontal", fname, DimChainOrientation.Horizontal,
                                DimChainZone.Internal, cHex, topP.V, topP.V,
                                new[] { pL, pR, uMax }.OrderBy(v => v));
                        }
                        break;
                    }

                    default:
                    {
                        var coords = DeduplicateCoordinates(uMin, items.Select(x => x.U), uMax);
                        if (coords.Count >= 3)
                        {
                            AddChain($"{fname} (Top)", fname, DimChainOrientation.Horizontal,
                                DimChainZone.Top, cHex, vMax + curGenTopOffFt, vMax, coords, layerIdx: 0);
                            curGenTopOffFt += layerSpFt;
                        }
                        break;
                    }
                }
            }

            // Overall Wall Dimensions (Width & Height)
            if (cfg.IncludeOverall)
            {
                double owV = vMax + topOffFt + (2 + topLayerShift) * layerSpFt;
                if (curGenTopOffFt > topOffFt + (2 + topLayerShift) * layerSpFt) owV = vMax + curGenTopOffFt;
                AddChain("Overall Width", "Wall Overall", DimChainOrientation.Horizontal,
                    DimChainZone.Overall, "#0F172A", owV, vMax, new[] { uMin, uMax }, layerIdx: 2 + topLayerShift, isBold: true);

                double ohU = uMin - (leftOffFt + overallLeftLayer * layerSpFt);
                AddChain("Overall Height", "Wall Overall", DimChainOrientation.Vertical,
                    DimChainZone.Overall, "#0F172A", ohU, uMin, new[] { vMin, vMax }, layerIdx: overallLeftLayer, isBold: true);
            }

            // Spot Elevations (Overall Layer + 2 Left)
            if (cfg.SpotElevTop || cfg.SpotElevBottom)
            {
                double bendU = uMin - (leftOffFt + (overallLeftLayer + 2.0) * layerSpFt);
                double endU = bendU - 0.8 * layerSpFt;
                if (cfg.SpotElevTop)
                {
                    plan.Spots.Add(new SpotElevationModel
                    {
                        Label = "TOP",
                        TypeName = cfg.SpotTypeTopName ?? "TOP",
                        IsTop = true,
                        AnchorU = uMin,
                        AnchorV = vMax,
                        BendU = bendU,
                        EndU = endU,
                        ElevationMm = vMax * FeetToMm
                    });
                }
                if (cfg.SpotElevBottom)
                {
                    plan.Spots.Add(new SpotElevationModel
                    {
                        Label = "BOP",
                        TypeName = cfg.SpotTypeBottomName ?? "BOP",
                        IsTop = false,
                        AnchorU = uMin,
                        AnchorV = vMin,
                        BendU = bendU,
                        EndU = endU,
                        ElevationMm = vMin * FeetToMm
                    });
                }
            }

            // Diagonal Dimension
            if (cfg.IncludeDiagonal)
            {
                var diag = new DimChainModel
                {
                    Id = $"D{idSeq++:00}",
                    Name = "Diagonal Check (BL → TR)",
                    FamilyName = "Wall Diagonal",
                    Orientation = DimChainOrientation.Diagonal,
                    Zone = DimChainZone.Diagonal,
                    ColorHex = "#0284C7",
                    IsBold = true,
                    DiagStart = new Point2DFt(uMin, vMin),
                    DiagEnd = new Point2DFt(uMax, vMax)
                };
                plan.Chains.Add(diag);
            }

            // Compute exact world extents for Auto-Fit Zoom/Pan
            double bMinU = uMin - leftOffFt - 1.5 * layerSpFt;
            double bMaxU = uMax + leftOffFt + 1.5 * layerSpFt;
            double bMinV = vMin - botOffFt - 1.5 * layerSpFt;
            double bMaxV = vMax + topOffFt + (hasVoidTop || hasTopLifter ? 2.5 : 1.5) * layerSpFt;

            foreach (DimChainModel ch in plan.Chains)
            {
                if (ch.Orientation == DimChainOrientation.Horizontal)
                {
                    bMinV = Math.Min(bMinV, ch.LineCoordFt - layerSpFt);
                    bMaxV = Math.Max(bMaxV, ch.LineCoordFt + layerSpFt);
                }
                else if (ch.Orientation == DimChainOrientation.Vertical)
                {
                    bMinU = Math.Min(bMinU, ch.LineCoordFt - layerSpFt);
                    bMaxU = Math.Max(bMaxU, ch.LineCoordFt + layerSpFt);
                }
            }

            foreach (SpotElevationModel sp in plan.Spots)
            {
                bMinU = Math.Min(bMinU, sp.EndU - 1.4 * layerSpFt);
            }

            plan.BoundsMinU = bMinU;
            plan.BoundsMaxU = bMaxU;
            plan.BoundsMinV = bMinV;
            plan.BoundsMaxV = bMaxV;
            return plan;
        }
    }
}
