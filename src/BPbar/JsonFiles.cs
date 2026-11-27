// SPDX-License-Identifier: MIT
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace BPbar
{
    internal static class JsonFiles
    {
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        public static Settings ReadSettings()
        {
            try { return Json.Deserialize<Settings>(File.ReadAllText(Files.SettingsFile)); }
            catch { return new Settings(); }
        }

        public static void SaveSettings(Settings settings) { Save(Files.SettingsFile, settings); }

        public static void SaveSnapshot(Snapshot snapshot)
        {
            Save(Path.Combine(Files.Runtime, "latest.json"), snapshot);
        }

        public static void Save(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, Json.Serialize(value), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }
    }
}
