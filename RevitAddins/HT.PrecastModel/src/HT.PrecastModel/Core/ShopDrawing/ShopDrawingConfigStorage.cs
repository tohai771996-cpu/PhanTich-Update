using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace HT.PrecastModel.Core.ShopDrawing
{
    [DataContract]
    public sealed class ShopDrawingUserPrefs
    {
        [DataMember]
        public string LastTemplateSheetNumber { get; set; } = string.Empty;

        [DataMember]
        public Dictionary<string, string> LastTemplateByProject { get; set; } = new Dictionary<string, string>();

        public string GetPreferredTemplateSheetNumber(string projectKey)
        {
            if (!string.IsNullOrWhiteSpace(projectKey) && LastTemplateByProject != null)
            {
                foreach (var kv in LastTemplateByProject)
                {
                    if (string.Equals(kv.Key, projectKey, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        return kv.Value;
                    }
                }
            }
            return LastTemplateSheetNumber ?? string.Empty;
        }

        public void SetPreferredTemplateSheetNumber(string projectKey, string sheetNumber)
        {
            if (string.IsNullOrWhiteSpace(sheetNumber)) return;
            string cleanNum = sheetNumber.Trim();
            LastTemplateSheetNumber = cleanNum;

            if (!string.IsNullOrWhiteSpace(projectKey))
            {
                if (LastTemplateByProject == null)
                    LastTemplateByProject = new Dictionary<string, string>();

                string existingKey = null;
                foreach (var k in LastTemplateByProject.Keys)
                {
                    if (string.Equals(k, projectKey, StringComparison.OrdinalIgnoreCase))
                    {
                        existingKey = k;
                        break;
                    }
                }
                LastTemplateByProject[existingKey ?? projectKey.Trim()] = cleanNum;
            }
        }
    }

    /// <summary>
    /// Atomically persists Shop Drawing Pro user preferences (last chosen Template Sheet per project)
    /// to %APPDATA%\HT_Tool\ShopDrawingPro.json (UTF-8 without BOM).
    /// </summary>
    public static class ShopDrawingConfigStorage
    {
        public static string GetConfigPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
                appData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(appData, "HT_Tool", "ShopDrawingPro.json");
        }

        public static ShopDrawingUserPrefs Load(string overridePath = null)
        {
            string path = overridePath ?? GetConfigPath();
            if (!File.Exists(path))
                return new ShopDrawingUserPrefs();

            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                return Deserialize(raw);
            }
            catch
            {
                return new ShopDrawingUserPrefs();
            }
        }

        public static void Save(ShopDrawingUserPrefs prefs, string overridePath = null)
        {
            if (prefs == null) return;
            try
            {
                string path = overridePath ?? GetConfigPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string json = Serialize(prefs);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path))
                    File.Delete(path);
                File.Move(tmp, path);
            }
            catch { }
        }

        public static string Serialize(ShopDrawingUserPrefs prefs)
        {
            var ser = new DataContractJsonSerializer(typeof(ShopDrawingUserPrefs));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, prefs);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static ShopDrawingUserPrefs Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new ShopDrawingUserPrefs();
            string cleaned = json.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            var ser = new DataContractJsonSerializer(typeof(ShopDrawingUserPrefs));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(cleaned)))
            {
                var res = (ShopDrawingUserPrefs)ser.ReadObject(ms) ?? new ShopDrawingUserPrefs();
                if (res.LastTemplateByProject == null)
                    res.LastTemplateByProject = new Dictionary<string, string>();
                return res;
            }
        }
    }
}
