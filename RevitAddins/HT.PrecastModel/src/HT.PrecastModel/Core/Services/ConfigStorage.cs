using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using HT.PrecastModel.Core.Models;

namespace HT.PrecastModel.Core.Services
{
    /// <summary>
    /// Reads and atomically persists PrecastSettings to %APPDATA%\HT_Tool\Precast_Model.json,
    /// sharing the exact same location and JSON schema as the pyRevit version.
    /// </summary>
    public static class ConfigStorage
    {
        public const string DefaultToolName = "Precast_Model";

        public static string GetUserConfigPath(string toolName = DefaultToolName)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
                appData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(appData, "HT_Tool", toolName + ".json");
        }

        public static PrecastSettings Load(string overridePath = null, string fallbackJsonPath = null)
        {
            string userPath = overridePath ?? GetUserConfigPath();

            // 1. Try user config first
            if (File.Exists(userPath))
            {
                var loaded = TryDeserializeFile(userPath);
                if (loaded != null)
                    return loaded;
            }

            // 2. Fallback to external default file if provided
            if (!string.IsNullOrWhiteSpace(fallbackJsonPath) && File.Exists(fallbackJsonPath))
            {
                var loaded = TryDeserializeFile(fallbackJsonPath);
                if (loaded != null)
                    return loaded;
            }

            // 3. Fallback to embedded config.default.json resource
            var embedded = TryDeserializeEmbeddedDefault();
            if (embedded != null)
                return embedded;

            return new PrecastSettings();
        }

        public static void Save(PrecastSettings settings, string overridePath = null)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            string path = overridePath ?? GetUserConfigPath();
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string json = SerializeToJson(settings);
            string tmpPath = path + ".tmp";

            // UTF-8 without BOM
            File.WriteAllText(tmpPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            if (File.Exists(path))
                File.Delete(path);
            File.Move(tmpPath, path);
        }

        public static string SerializeToJson(PrecastSettings settings)
        {
            var serializer = new DataContractJsonSerializer(typeof(PrecastSettings));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, settings);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static PrecastSettings DeserializeFromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new PrecastSettings();

            string cleaned = json.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            var serializer = new DataContractJsonSerializer(typeof(PrecastSettings));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(cleaned)))
            {
                return (PrecastSettings)serializer.ReadObject(ms) ?? new PrecastSettings();
            }
        }

        private static PrecastSettings TryDeserializeFile(string path)
        {
            try
            {
                string content = File.ReadAllText(path, Encoding.UTF8);
                return DeserializeFromJson(content);
            }
            catch
            {
                return null;
            }
        }

        private static PrecastSettings TryDeserializeEmbeddedDefault()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                foreach (string name in asm.GetManifestResourceNames())
                {
                    if (name.EndsWith("config.default.json", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var stream = asm.GetManifestResourceStream(name))
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            return DeserializeFromJson(reader.ReadToEnd());
                        }
                    }
                }
            }
            catch
            {
                // Ignore resource errors and fall back to constructor defaults
            }
            return null;
        }
    }
}
