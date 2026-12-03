// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace BPbar.Portable;

internal static class PortableJson
{
    private static readonly PortableJsonContext Json = new(new JsonSerializerOptions
    {
        IncludeFields = true,
        Converters = { new LegacyTimestamp() }
    });

    internal static Settings ReadSettings()
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(Files.SettingsFile), Json.Settings) ?? new Settings();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Settings();
        }
    }

    internal static void SaveSettings(Settings settings) => Save(Files.SettingsFile, settings, Json.Settings);

    internal static void SaveDevices(CatalogDevice[] devices) =>
        Save(Path.Combine(Files.AppDir, "devices.json"), devices, Json.CatalogDeviceArray);

    internal static void SaveSnapshot(Snapshot snapshot) =>
        Save(Path.Combine(Files.AppDir, "latest.json"), snapshot, Json.Snapshot);

    private static void Save<T>(string path, T value, JsonTypeInfo<T> type)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream, value, type);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private sealed class LegacyTimestamp : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            string value = reader.GetString();
            if (value != null && value.StartsWith("/Date(", StringComparison.Ordinal) &&
                value.EndsWith(")/", StringComparison.Ordinal) &&
                long.TryParse(value.AsSpan(6, value.Length - 8), NumberStyles.Integer, CultureInfo.InvariantCulture, out long milliseconds))
                return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;
            return reader.GetDateTime();
        }

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        {
            long milliseconds = new DateTimeOffset(value.ToUniversalTime()).ToUnixTimeMilliseconds();
            writer.WriteStringValue("/Date(" + milliseconds.ToString(CultureInfo.InvariantCulture) + ")/");
        }
    }
}

[JsonSourceGenerationOptions(IncludeFields = true)]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(Snapshot))]
[JsonSerializable(typeof(CatalogDevice[]))]
internal sealed partial class PortableJsonContext : JsonSerializerContext;
