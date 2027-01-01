using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace HT.PrecastModel.Core.CopyComponents
{
    [DataContract]
    public sealed class CopyComponentsUserPrefs
    {
        [DataMember]
        public string MappingMode { get; set; } = nameof(CoordinateMappingMode.NineZone);

        [DataMember]
        public string FaceFilter { get; set; } = nameof(TargetFaceFilter.All);

        [DataMember]
        public bool EnableAutoReArray { get; set; } = true;

        [DataMember]
        public bool AddToAssembly { get; set; } = true;

        [DataMember]
        public bool CopyParameters { get; set; } = true;

        [DataMember]
        public bool SkipDuplicates { get; set; } = true;

        [DataMember]
        public bool OverwriteDuplicates { get; set; } = false;

        [DataMember]
        public bool DarkBlueprintTheme { get; set; } = false;

        [DataMember]
        public string LastSourceName { get; set; } = string.Empty;

        [DataMember]
        public Dictionary<string, string> LastSourceByProject { get; set; } = new Dictionary<string, string>();

        public string GetPreferredSourceName(string projectKey)
        {
            if (!string.IsNullOrWhiteSpace(projectKey) && LastSourceByProject != null)
            {
                foreach (var kv in LastSourceByProject)
                {
                    if (string.Equals(kv.Key, projectKey, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        return kv.Value;
                    }
                }
            }
            return LastSourceName ?? string.Empty;
        }

        public void SetPreferredSourceName(string projectKey, string sourceName)
        {
            if (string.IsNullOrWhiteSpace(sourceName)) return;
            string cleanName = sourceName.Trim();
            LastSourceName = cleanName;

            if (!string.IsNullOrWhiteSpace(projectKey))
            {
                if (LastSourceByProject == null)
                    LastSourceByProject = new Dictionary<string, string>();

                string existingKey = null;
                foreach (string k in LastSourceByProject.Keys)
                {
                    if (string.Equals(k, projectKey, StringComparison.OrdinalIgnoreCase))
                    {
                        existingKey = k;
                        break;
                    }
                }
                LastSourceByProject[existingKey ?? projectKey.Trim()] = cleanName;
            }
        }
    }

    /// <summary>
    /// Atomically persists Copy Assembly Components user preferences to %APPDATA%\HT_Tool\CopyComponents.json (UTF-8 No BOM).
    /// </summary>
    public static class CopyComponentsConfigStorage
    {
        public static string GetConfigPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
                appData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(appData, "HT_Tool", "CopyComponents.json");
        }

        public static CopyComponentsUserPrefs Load(string overridePath = null)
        {
            string path = overridePath ?? GetConfigPath();
            if (!File.Exists(path))
                return new CopyComponentsUserPrefs();

            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                return Deserialize(raw);
            }
            catch
            {
                return new CopyComponentsUserPrefs();
            }
        }

        public static void Save(CopyComponentsUserPrefs prefs, string overridePath = null)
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

        public static string Serialize(CopyComponentsUserPrefs prefs)
        {
            var ser = new DataContractJsonSerializer(typeof(CopyComponentsUserPrefs));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, prefs);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static CopyComponentsUserPrefs Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new CopyComponentsUserPrefs();
            string cleaned = json.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            var ser = new DataContractJsonSerializer(typeof(CopyComponentsUserPrefs));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(cleaned)))
            {
                var res = (CopyComponentsUserPrefs)ser.ReadObject(ms) ?? new CopyComponentsUserPrefs();
                if (res.LastSourceByProject == null)
                    res.LastSourceByProject = new Dictionary<string, string>();
                return res;
            }
        }
    }
}
