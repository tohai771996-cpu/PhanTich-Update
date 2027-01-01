using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace HT.PrecastModel.Revit
{
    public sealed class FamilyItem
    {
        public FamilySymbol Symbol { get; }
        public string Name { get; }

        public FamilyItem(FamilySymbol symbol, string name)
        {
            Symbol = symbol;
            Name = name;
        }

        public override string ToString() => Name;
    }

    public sealed class FamilyCatalog
    {
        public List<FamilyItem> Grout { get; } = new List<FamilyItem>();
        public List<FamilyItem> Void { get; } = new List<FamilyItem>();
        public List<FamilyItem> TopLifter { get; } = new List<FamilyItem>();
        public List<FamilyItem> EdgeLifter { get; } = new List<FamilyItem>();
        public List<FamilyItem> FaceLifter { get; } = new List<FamilyItem>();
        public List<FamilyItem> Ferrule { get; } = new List<FamilyItem>();
        public List<FamilyItem> Bracing { get; } = new List<FamilyItem>();
    }

    public static class FamilyCatalogService
    {
        public static FamilyCatalog Collect(Document doc)
        {
            var catalog = new FamilyCatalog();
            if (doc == null)
                return catalog;

            var collector = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol));
            foreach (Element elem in collector)
            {
                if (!(elem is FamilySymbol fs))
                    continue;

                try
                {
                    string famName = fs.FamilyName;
                    if (string.IsNullOrEmpty(famName))
                    {
                        var pFam = fs.get_Parameter(BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM);
                        famName = pFam?.AsString() ?? "Unknown";
                    }

                    var pSym = fs.get_Parameter(BuiltInParameter.SYMBOL_NAME_PARAM);
                    string symName = pSym?.AsString() ?? fs.Name ?? string.Empty;

                    string displayName = famName + " - " + symName;
                    string lower = (famName + " " + symName).ToLowerInvariant();
                    var item = new FamilyItem(fs, displayName);

                    if (ContainsAny(lower, "grout", "ong bom", "\u1ed1ng b\u01a1m"))
                        catalog.Grout.Add(item);

                    if (lower.Contains("void") && !ContainsAny(lower, "circle", "dummy"))
                        catalog.Void.Add(item);

                    if (ContainsAny(lower, "lifter", "cau", "c\u1ea9u"))
                    {
                        catalog.TopLifter.Add(item);
                        catalog.EdgeLifter.Add(item);
                        catalog.FaceLifter.Add(item);
                    }

                    if (ContainsAny(lower, "ferrule", "insert", "noi", "n\u1ed1i"))
                        catalog.Ferrule.Add(item);

                    if (ContainsAny(lower, "bracing", "chong", "ch\u1ed1ng"))
                        catalog.Bracing.Add(item);
                }
                catch
                {
                    // Skip unreadable symbols safely
                }
            }

            SortByName(catalog.Grout);
            SortByName(catalog.Void);
            SortByName(catalog.TopLifter);
            SortByName(catalog.EdgeLifter);
            catalog.FaceLifter.Sort((a, b) =>
            {
                bool aFace = a.Name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0;
                bool bFace = b.Name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0;
                if (aFace != bFace) return aFace ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            SortByName(catalog.Ferrule);
            SortByName(catalog.Bracing);

            return catalog;
        }

        private static bool ContainsAny(string haystack, params string[] needles)
        {
            foreach (string needle in needles)
            {
                if (haystack.Contains(needle))
                    return true;
            }
            return false;
        }

        private static void SortByName(List<FamilyItem> items)
        {
            items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }
    }
}
