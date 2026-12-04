// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace BPbar
{
    [JsonSourceGenerationOptions(IncludeFields = true, GenerationMode = JsonSourceGenerationMode.Metadata)]
    [JsonSerializable(typeof(Settings))]
    [JsonSerializable(typeof(Snapshot))]
    [JsonSerializable(typeof(CatalogDevice[]))]
    internal partial class BatteryJsonContext : JsonSerializerContext { }

    internal static class JsonFiles
    {
        private static readonly BatteryJsonContext Json = new(new JsonSerializerOptions
        {
            IncludeFields = true,
            Converters = { new LegacyTimestamp() }
        });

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

        internal static Settings ParseSettings(string json) => JsonSerializer.Deserialize(json, Json.Settings) ?? new Settings();

        public static Settings ReadSettings()
        {
            try
            {
                return ParseSettings(File.ReadAllText(Files.SettingsFile));
            }
            catch { return new Settings(); }
        }

        public static void SaveSettings(Settings settings) { Save(Files.SettingsFile, settings, Json.Settings); }

        public static void SaveSnapshot(Snapshot snapshot)
        {
            Save(Path.Combine(Files.Runtime, "latest.json"), snapshot, Json.Snapshot);
        }

        public static void SaveDevices(CatalogDevice[] devices)
        {
            Save(Path.Combine(Files.Runtime, "devices.json"), devices, Json.CatalogDeviceArray);
        }

        private static void Save<T>(string path, T value, JsonTypeInfo<T> typeInfo)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, typeInfo), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }
    }
}
