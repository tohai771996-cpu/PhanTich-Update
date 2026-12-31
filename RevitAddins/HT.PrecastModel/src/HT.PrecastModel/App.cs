using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using HT.PrecastModel.Commands;

namespace HT.PrecastModel
{
    public sealed class App : IExternalApplication
    {
        public const string TabName = "HT Tool C#";
        private const string PrecastPanelName = "Precast Model";
        private const string DimPanelName = "Precast Dim";
        private const string SheetPanelName = "Precast Sheet";
        private const string AssemblyPanelName = "Assembly";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                string assemblyPath = Assembly.GetExecutingAssembly().Location;
                EnsureAllRibbonButtons(
                    tab => application.CreateRibbonTab(tab),
                    tab => application.GetRibbonPanels(tab),
                    (tab, panel) => application.CreateRibbonPanel(tab, panel),
                    assemblyPath);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("HT Tool C# — Startup Error", ex.Message);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;

        /// <summary>
        /// Dynamically synchronizes all HT Tool C# panels and buttons onto the live Revit Ribbon
        /// without requiring a Revit restart. Returns names of newly added buttons.
        /// </summary>
        public static List<string> EnsureAllRibbonButtons(UIApplication uiApp, string assemblyPath)
        {
            if (uiApp == null) return new List<string>();
            if (string.IsNullOrWhiteSpace(assemblyPath) || !File.Exists(assemblyPath))
                assemblyPath = Assembly.GetExecutingAssembly().Location;

            return EnsureAllRibbonButtons(
                tab => uiApp.CreateRibbonTab(tab),
                tab => uiApp.GetRibbonPanels(tab),
                (tab, panel) => uiApp.CreateRibbonPanel(tab, panel),
                assemblyPath);
        }

        private static List<string> EnsureAllRibbonButtons(
            Action<string> createTab,
            Func<string, List<RibbonPanel>> getPanels,
            Func<string, string, RibbonPanel> createPanel,
            string assemblyPath)
        {
            var addedNames = new List<string>();

            try { createTab(TabName); }
            catch { /* Tab already exists */ }

            List<RibbonPanel> existingPanels;
            try { existingPanels = getPanels(TabName) ?? new List<RibbonPanel>(); }
            catch { existingPanels = new List<RibbonPanel>(); }

            RibbonPanel GetOrCreatePanel(string panelName)
            {
                RibbonPanel found = existingPanels.FirstOrDefault(
                    p => string.Equals(p.Name, panelName, StringComparison.Ordinal));
                if (found != null) return found;
                RibbonPanel created = createPanel(TabName, panelName);
                existingPanels.Add(created);
                return created;
            }

            void EnsureButton(RibbonPanel panel, PushButtonData data, string displayLabel)
            {
                bool exists = panel.GetItems().Any(
                    it => string.Equals(it.Name, data.Name, StringComparison.Ordinal));
                if (exists) return;
                panel.AddItem(data);
                addedNames.Add(displayLabel);
            }

            // 1. Precast Model Panel
            RibbonPanel precastPanel = GetOrCreatePanel(PrecastPanelName);
            var precastData = new PushButtonData(
                "HT_PrecastModel_Cmd",
                "Precast\nModel",
                assemblyPath,
                typeof(PrecastModelCommand).FullName)
            {
                ToolTip = "Auto place Grout, Void, Lifters, Ferrules, and Bracings (C# Native Add-in)",
                LongDescription = "Automated placement of Precast panel components with real 3D/2D preview, 3D face picking, and curved wall support."
            };
            AttachIcon(precastData, "icon.png");
            EnsureButton(precastPanel, precastData, "Precast Model");

            var copyCompData = new PushButtonData(
                "HT_CopyAssemblyComponents_Cmd",
                "Copy Assembly\nComponents",
                assemblyPath,
                typeof(CopyAssemblyComponentsCommand).FullName)
            {
                ToolTip = "Sao chép thông minh các cấu kiện 3D (Bản mã, Lifter, Ferrule, Tube, Bracing...) từ một Precast Assembly/Tường nguồn sang nhiều Assembly/Tường đích theo hệ trục 3D tự động (C# Native Modeless)",
                LongDescription = "Hỗ trợ Tường thẳng & Tường cong (Arc), ánh xạ 3 chế độ (Smart 9-Zone / Center / Origin), đảo mặt 180°, động cơ đặt 4 tầng (CylFace / PlanarFace / EphemeralRefPlane / CopyTransform) và bảo vệ tên AssemblyType."
            };
            AttachIcon(copyCompData, "copy_components_icon.png");
            EnsureButton(precastPanel, copyCompData, "Copy Assembly Components");

            var reloadData = new PushButtonData(
                "HT_PrecastModel_Reload",
                "Reload\nC#",
                assemblyPath,
                typeof(ReloadCSharpCommand).FullName)
            {
                ToolTip = "Rebuild, Sync New Ribbon Tools & Hot-Reload HT Tool C# without closing Revit",
                LongDescription = "Compiles the latest C#/XAML changes, adds any newly created tools onto the Ribbon live, and activates the latest build immediately."
            };
            AttachIcon(reloadData, "reload_icon.png");
            EnsureButton(precastPanel, reloadData, "Reload C#");

            // 2. Precast Dim Panel (Auto Dim Pro)
            RibbonPanel dimPanel = GetOrCreatePanel(DimPanelName);
            var autoDimData = new PushButtonData(
                "HT_AutoDimPro_Cmd",
                "Auto Dim\nPro",
                assemblyPath,
                typeof(AutoDimProCommand).FullName)
            {
                ToolTip = "Auto Dimension Precast Assembly with Interactive 2D CAD Live View (C# Native)",
                LongDescription = "Modeless C# Auto Dimension tool with 60fps Zoom/Pan 2D CAD Live View, Hover Inspect, Auto-Scan on View Switch, Openings, Diagonal Check, and Spot Elevations."
            };
            AttachIcon(autoDimData, "auto_dim_icon.png");
            EnsureButton(dimPanel, autoDimData, "Auto Dim Pro");

            // 3. Precast Sheet Panel (Shop Drawing Pro — 3-Tab Studio)
            RibbonPanel sheetPanel = GetOrCreatePanel(SheetPanelName);
            var shopDrawingData = new PushButtonData(
                "HT_ShopDrawingPro_Cmd",
                "Shop Drawing\nPro",
                assemblyPath,
                typeof(ShopDrawingProCommand).FullName)
            {
                ToolTip = "3-Tab Precast Shop Drawing Studio: Layout & Schedules • Auto Dim • Full Clone 3.0",
                LongDescription = "Automatically creates Assembly Detail Views (3D wall-frame), Part List & Wall Schedules, Legends, TitleBlock flags, Auto Dim Pro, or Full Clone 3.0 from any Template Sheet."
            };
            AttachIcon(shopDrawingData, "shop_drawing_icon.png");
            EnsureButton(sheetPanel, shopDrawingData, "Shop Drawing Pro");

            // 4. Assembly Panel (Assembly Manager — 3-Tab Modeless Dashboard)
            RibbonPanel assemblyPanel = GetOrCreatePanel(AssemblyPanelName);
            var asmManagerData = new PushButtonData(
                "HT_AssemblyManager_Cmd",
                "Assembly\nManager",
                assemblyPath,
                typeof(AssemblyManagerCommand).FullName)
            {
                ToolTip = "Bảng điều khiển quản lý toàn bộ Precast Assemblies, Kiểm soát Revision Clouds & Sổ Bản Vẽ Drawing Register (C# Native Modeless)",
                LongDescription = "3-Tab Modeless Dashboard: Quản lý tiến độ/giai đoạn (IFC, IFA, PREP), đổi tên hàng loạt 2 pha, kiểm soát Revision Cloud (Theo Sheet & Từng Cloud), và xuất Sổ Bản Vẽ Drawing Issue Register (.xlsx / .csv)."
            };
            AttachIcon(asmManagerData, "assembly_manager_icon.png");
            EnsureButton(assemblyPanel, asmManagerData, "Assembly Manager");

            return addedNames;
        }

        private static void AttachIcon(PushButtonData data, string iconFileName)
        {
            ImageSource icon32 = LoadEmbeddedIcon(iconFileName, 32);
            ImageSource icon16 = LoadEmbeddedIcon(iconFileName, 16);
            if (icon32 != null) data.LargeImage = icon32;
            if (icon16 != null) data.Image = icon16;
        }

        private static ImageSource LoadEmbeddedIcon(string fileName, int decodePixelWidth)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string resName = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase));
                if (resName == null)
                    return null;

                using (Stream stream = asm.GetManifestResourceStream(resName))
                {
                    if (stream == null) return null;
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = decodePixelWidth;
                    bmp.StreamSource = stream;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
