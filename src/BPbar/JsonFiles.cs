// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Text;
#if NET
using System.Text.Json;
using System.Text.Json.Serialization;
#else
using System.Web.Script.Serialization;
#endif

namespace BPbar
{
    internal static class JsonFiles
    {
#if NET
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            IncludeFields = true,
            Converters = { new LegacyTimestamp() }
        };

        private sealed class LegacyTimestamp : JsonConverter<DateTime>
        {
            public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            {
                string value = reader.GetString();
                if (value != null && value.StartsWith("/Date(", StringComparison.Ordinal) &&
                    value.EndsWith(")/", StringComparison.Ordinal) &&
                    Int64.TryParse(value.AsSpan(6, value.Length - 8), out long milliseconds))
                    return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;
                return reader.GetDateTime();
            }

            public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            {
                long milliseconds = new DateTimeOffset(value.ToUniversalTime()).ToUnixTimeMilliseconds();
                writer.WriteStringValue("/Date(" + milliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")/");
            }
        }
#else
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
#endif

        public static Settings ReadSettings()
        {
            try
            {
                string json = File.ReadAllText(Files.SettingsFile);
#if NET
                return JsonSerializer.Deserialize<Settings>(json, Json) ?? new Settings();
#else
                return Json.Deserialize<Settings>(json) ?? new Settings();
#endif
            }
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
#if NET
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json), new UTF8Encoding(false));
#else
            File.WriteAllText(temp, Json.Serialize(value), new UTF8Encoding(false));
#endif
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }
    }
}
