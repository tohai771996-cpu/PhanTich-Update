using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.AutoDim;
using HT.PrecastModel.Core.Licensing;
using HT.PrecastModel.Core.ShopDrawing;
using HT.PrecastModel.Revit.AutoDim;

namespace HT.PrecastModel.Revit.ShopDrawing
{
    /// <summary>
    /// Unified orchestrator for all 3 Tabs of Shop Drawing Pro:
    /// - Tab 1 (LayoutOnly): Sheet + Views + Schedules + Legends + TitleBlock
    /// - Tab 2 (SheetAndAutoDim): Tab 1 + AutoDimExecutionService on PLAN + Viewport Resync
    /// - Tab 3 (FullClone): Tab 1 + ShopDrawingCloneService (2D Details, Groups, Tags, Spots, Dims) + Viewport Resync
    /// </summary>
    public static class ShopDrawingExecutionOrchestrator
    {
        public static ShopDrawingRunReport Execute(UIDocument uidoc, ShopDrawingRunOptions opts)
        {
            var sw = Stopwatch.StartNew();
            var report = new ShopDrawingRunReport { Mode = opts?.Mode ?? ShopDrawingTabMode.LayoutOnly };

            if (uidoc?.Document == null || opts == null || opts.TargetAssemblyIds.Count == 0)
            {
                report.Summary = "Vui lòng chọn ít nhất 1 Assembly đích.";
                return report;
            }

            // Hard backend License Gate for Package C (Full Clone 3.0) — cannot be bypassed by calling API directly!
            if (opts.Mode == ShopDrawingTabMode.FullClone)
            {
                LicenseValidationResult lic = FullCloneLicenseService.ValidateInstalledLicense();
                if (!lic.IsValid)
                {
                    report.OverallSuccess = false;
                    report.Summary = "🔒 Gói C bị khóa bản quyền: " + lic.Message;
                    return report;
                }
            }

            Document doc = uidoc.Document;
            ViewSheet tmplSheet = doc.GetElement(new ElementId(opts.TemplateSheetId)) as ViewSheet;
            if (tmplSheet == null)
            {
                report.Summary = "Không tìm thấy Sheet mẫu đã chọn.";
                return report;
            }

            SheetTemplateSnapshot tmpl = SheetTemplateAnalyzer.AnalyzeTemplateSheet(doc, tmplSheet);
            if (tmpl == null)
            {
                report.Summary = "Không thể phân tích cấu trúc Sheet mẫu.";
                return report;
            }

            Wall tmplWall = tmpl.AssemblyId > 0
                ? SheetTemplateAnalyzer.FindMainWall(doc, doc.GetElement(new ElementId(tmpl.AssemblyId)) as AssemblyInstance)
                : null;

            Transaction ownTx = null;
            SubTransaction subTx = null;

            if (doc.IsModifiable)
            {
                subTx = new SubTransaction(doc);
                subTx.Start();
            }
            else
            {
                ownTx = new Transaction(doc, $"Shop Drawing Pro ({opts.Mode})");
                FailureHandlingOptions fho = ownTx.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new SilentFailuresPreprocessor());
                fho.SetClearAfterRollback(true);
                ownTx.SetFailureHandlingOptions(fho);
                ownTx.Start();
            }

            try
            {
                foreach (long asmIdVal in opts.TargetAssemblyIds)
                {
                    AssemblyInstance targetAsm = doc.GetElement(new ElementId(asmIdVal)) as AssemblyInstance;
                    var itemRes = new AssemblyRunResultItem
                    {
                        AssemblyId = asmIdVal,
                        AssemblyName = targetAsm?.AssemblyTypeName ?? targetAsm?.Name ?? $"#{asmIdVal}"
                    };

                    if (targetAsm == null || !targetAsm.IsValidObject)
                    {
                        itemRes.Message = "Assembly không hợp lệ.";
                        report.Items.Add(itemRes);
                        continue;
                    }

                    try
                    {
                        // PHASE 1 (Shared by all 3 Tabs): Build/Sync Sheet + Views + Schedules + Legends + TitleBlock
                        SheetBuildOutcome built = SheetLayoutBuilderService.BuildOrSyncAssemblySheet(doc, tmpl, targetAsm, opts);
                        itemRes.SheetId = built.TargetSheet?.Id.Value ?? -1;
                        itemRes.SheetNumber = built.TargetSheet?.SheetNumber ?? string.Empty;
                        itemRes.ViewsCreated = built.ViewsCreated;
                        itemRes.SchedulesCreated = built.SchedulesCreated;
                        itemRes.LegendsPlaced = built.LegendsPlaced;

                        // PHASE 2A (Tab 2): Run Auto Dim Pro C# Engine
                        // - Straight walls: existing AutoDimExecutionService on PLAN (100% untouched)
                        // - Curved & Skewed/Bent walls: dedicated CurvedAndSkewedAutoDimService across ALL PLAN & SECTION A/B views!
                        if (opts.Mode == ShopDrawingTabMode.SheetAndAutoDim)
                        {
                            var baseDimReq = new AutoDimRunRequest
                            {
                                Settings = opts.AutoDimSettings ?? AutoDimConfigStorage.Load(),
                                SelectedDimTypeId = opts.AutoDimStyleId,
                                OverallDimTypeId = opts.AutoDimOverallStyleId,
                                RedDimTypeId = opts.AutoDimRedStyleId,
                                SelectedSpotTopId = opts.AutoDimSpotTopId,
                                SelectedSpotBottomId = opts.AutoDimSpotBottomId
                            };

                            if (built.TargetWall != null && CurvedAndSkewedAutoDimService.IsCurvedOrSkewedWall(built.TargetWall))
                            {
                                itemRes.AutoDimsCreated = CurvedAndSkewedAutoDimService.ExecuteForSheet(
                                    uidoc, built.ViewPairs, built.TargetWall, baseDimReq);
                            }
                            else
                            {
                                SynthesizedViewPair planPair = built.ViewPairs.FirstOrDefault(p => p.TemplateInfo.Role == ViewRoleKind.PlanAsCast)
                                    ?? built.ViewPairs.FirstOrDefault();

                                if (planPair?.TargetView != null)
                                {
                                    baseDimReq.TargetViewId = planPair.TargetView.Id.Value;
                                    AutoDimRunResult dimRes = AutoDimExecutionService.Execute(uidoc, baseDimReq);
                                    itemRes.AutoDimsCreated = dimRes.CreatedElementIds.Count;
                                }
                            }

                            doc.Regenerate();
                            SheetLayoutBuilderService.ResyncViewportPositions(doc, built.ViewPairs);
                        }
                        // PHASE 2B (Tab 3): Run Full Clone 3.0 C# Engine across every view pair
                        else if (opts.Mode == ShopDrawingTabMode.FullClone && tmplWall != null && built.TargetWall != null)
                        {
                            bool useCurvedEngine = CurvedWallCloneService.IsCurvedWall(tmplWall) &&
                                                   CurvedWallCloneService.IsCurvedWall(built.TargetWall);
                            bool useSkewedEngine = !useCurvedEngine &&
                                                   SkewedWallCloneService.IsSkewedOrBentWall(tmplWall) &&
                                                   SkewedWallCloneService.IsSkewedOrBentWall(built.TargetWall);
                            var cloneWarnings = new List<string>();
                            foreach (SynthesizedViewPair pair in built.ViewPairs)
                            {
                                if (pair.SourceView == null || pair.TargetView == null) continue;
                                ViewCloneCounts cc = useCurvedEngine
                                    ? CurvedWallCloneService.CloneCurvedViewPair(
                                        doc, pair.SourceView, pair.TargetView, tmplWall, built.TargetWall, opts)
                                    : (useSkewedEngine
                                        ? SkewedWallCloneService.CloneSkewedViewPair(
                                            doc, pair.SourceView, pair.TargetView, tmplWall, built.TargetWall, opts)
                                        : ShopDrawingCloneService.CloneSingleViewPair(
                                            doc, pair.SourceView, pair.TargetView, tmplWall, built.TargetWall, opts));
                                itemRes.Cloned2DCount += cc.Cloned2D;
                                itemRes.ClonedDimsCount += cc.ClonedDims;
                                itemRes.ClonedTagsCount += cc.ClonedTags;
                                itemRes.ClonedSpotsCount += cc.ClonedSpots;
                                if (!string.IsNullOrEmpty(cc.WarningMessage))
                                    cloneWarnings.Add(cc.WarningMessage);
                            }

                            doc.Regenerate();
                            if (opts.ResyncViewportsAfterClone)
                                SheetLayoutBuilderService.ResyncViewportPositions(doc, built.ViewPairs);

                            itemRes.Success = built.TargetSheet != null;
                            itemRes.Message = BuildItemMessage(opts.Mode, itemRes) +
                                (cloneWarnings.Count > 0 ? $" | ⚠ {string.Join("; ", cloneWarnings)}" : string.Empty);
                            report.Items.Add(itemRes);
                            continue;
                        }

                        itemRes.Success = built.TargetSheet != null;
                        itemRes.Message = BuildItemMessage(opts.Mode, itemRes);
                    }
                    catch (Exception ex)
                    {
                        itemRes.Success = false;
                        itemRes.Message = "Lỗi: " + ex.Message;
                    }

                    report.Items.Add(itemRes);
                }

                doc.Regenerate();
                if (subTx != null) subTx.Commit();
                else ownTx?.Commit();
            }
            catch (Exception ex)
            {
                if (subTx != null && subTx.GetStatus() == TransactionStatus.Started) subTx.RollBack();
                if (ownTx != null && ownTx.GetStatus() == TransactionStatus.Started) ownTx.RollBack();
                report.OverallSuccess = false;
                report.Summary = "Lỗi thực thi: " + ex.Message;
                return report;
            }
            finally
            {
                subTx?.Dispose();
                ownTx?.Dispose();
            }

            try { uidoc.RefreshActiveView(); } catch { }

            sw.Stop();
            report.ElapsedSeconds = sw.Elapsed.TotalSeconds;
            int okCount = report.Items.Count(i => i.Success);
            report.OverallSuccess = okCount > 0;
            report.Summary = $"Hoàn tất {okCount}/{report.Items.Count} Assembly trong {report.ElapsedSeconds:0.0}s ({opts.Mode}).";
            return report;
        }

        private static string BuildItemMessage(ShopDrawingTabMode mode, AssemblyRunResultItem it)
        {
            string baseMsg = $"Sheet {it.SheetNumber}: +{it.ViewsCreated}V, +{it.SchedulesCreated}S, +{it.LegendsPlaced}L";
            if (mode == ShopDrawingTabMode.SheetAndAutoDim)
                return $"{baseMsg} | AutoDim: {it.AutoDimsCreated}";
            if (mode == ShopDrawingTabMode.FullClone)
                return $"{baseMsg} | Clone: {it.Cloned2DCount} 2D, {it.ClonedDimsCount} Dim, {it.ClonedTagsCount} Tag, {it.ClonedSpotsCount} Spot";
            return baseMsg;
        }
    }
}
