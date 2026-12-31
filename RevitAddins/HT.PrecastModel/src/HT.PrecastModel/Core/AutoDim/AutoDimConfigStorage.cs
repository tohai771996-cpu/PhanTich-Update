using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace HT.PrecastModel.Core.AutoDim
{
    /// <summary>
    /// Atomically persists AutoDimSettings to %APPDATA%\HT_Tool\AutoDimPro.json (UTF-8 without BOM).
    /// </summary>
    public static class AutoDimConfigStorage
    {
        public static string GetConfigPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
                appData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(appData, "HT_Tool", "AutoDimPro.json");
        }

        public static AutoDimSettings Load(string overridePath = null)
        {
            string path = overridePath ?? GetConfigPath();
            if (!File.Exists(path))
                return new AutoDimSettings();

            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                return Deserialize(raw);
            }
            catch
            {
                return new AutoDimSettings();
            }
        }

        public static void Save(AutoDimSettings settings, string overridePath = null)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            string path = overridePath ?? GetConfigPath();
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string json = Serialize(settings);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(path))
                File.Delete(path);
            File.Move(tmp, path);
        }

        public static string Serialize(AutoDimSettings settings)
        {
            var ser = new DataContractJsonSerializer(typeof(AutoDimSettings));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, settings);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static AutoDimSettings Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new AutoDimSettings();
            string cleaned = json.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            var ser = new DataContractJsonSerializer(typeof(AutoDimSettings));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(cleaned)))
            {
                return (AutoDimSettings)ser.ReadObject(ms) ?? new AutoDimSettings();
            }
        }
    }
}
