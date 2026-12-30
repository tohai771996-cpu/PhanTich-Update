using System;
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
        private const string TabName = "HT Tool C#";
        private const string PanelName = "Precast Model";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                try
                {
                    application.CreateRibbonTab(TabName);
                }
                catch
                {
                    // Tab may already exist from another HT Tool C# add-in
                }

                RibbonPanel panel = application.GetRibbonPanels(TabName)
                    .FirstOrDefault(p => string.Equals(p.Name, PanelName, StringComparison.Ordinal))
                    ?? application.CreateRibbonPanel(TabName, PanelName);

                string assemblyPath = Assembly.GetExecutingAssembly().Location;
                var btnData = new PushButtonData(
                    "HT_PrecastModel_Cmd",
                    "Precast\nModel",
                    assemblyPath,
                    typeof(PrecastModelCommand).FullName)
                {
                    ToolTip = "Auto place Grout, Void, Lifters, Ferrules, and Bracings (C# Native Add-in)",
                    LongDescription = "Automated placement of Precast panel components with live 2D preview and persistent per-user config."
                };

                ImageSource icon32 = LoadEmbeddedIcon("icon.png", 32);
                ImageSource icon16 = LoadEmbeddedIcon("icon.png", 16);
                if (icon32 != null) btnData.LargeImage = icon32;
                if (icon16 != null) btnData.Image = icon16;

                panel.AddItem(btnData);

                var reloadData = new PushButtonData(
                    "HT_PrecastModel_Reload",
                    "Reload\nC#",
                    assemblyPath,
                    typeof(ReloadCSharpCommand).FullName)
                {
                    ToolTip = "Rebuild & Hot-Reload HT.PrecastModel C# without closing Revit",
                    LongDescription = "Compiles the latest C#/XAML changes into a fresh Hot-Reload assembly and makes it active immediately."
                };

                ImageSource rel32 = LoadEmbeddedIcon("reload_icon.png", 32);
                ImageSource rel16 = LoadEmbeddedIcon("reload_icon.png", 16);
                if (rel32 != null) reloadData.LargeImage = rel32;
                if (rel16 != null) reloadData.Image = rel16;

                panel.AddItem(reloadData);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("HT Precast Model — Startup Error", ex.Message);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;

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
