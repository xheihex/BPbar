// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;

namespace BPbar;

internal static class JsonFiles
{
    private static readonly BPbarJsonContext Json = new(new JsonSerializerOptions
    {
        IgnoreReadOnlyProperties = true, IncludeFields = true,
        Converters = { new LegacyTimestamp() }
    });

    internal static Settings ParseSettings(string json)
    {
        var settings = JsonSerializer.Deserialize(json, Json.Settings) ?? throw new JsonException("需要 JSON 配置对象。");
        settings.Normalize();
        return settings;
    }

    internal static Settings ReadSettings() =>
        ReadSettings(Files.SettingsFile, Path.Combine(Files.AppDir, "settings.json"));

    internal static Settings ReadSettings(string path, string legacyPath = null) => WithSettingsLock(() =>
    {
        if (File.Exists(path))
        {
            try { return ParseSettings(File.ReadAllText(path)); }
            catch (JsonException)
            {
                // Keep the exact bytes for recovery before replacing malformed JSON.
                string backup = path + ".corrupt-" + Guid.NewGuid().ToString("N") + ".bak";
                File.Copy(path, backup);
                Files.Log("invalid settings backed up to " + backup);
            }
        }
        else if (legacyPath != null && File.Exists(legacyPath))
        {
            string legacy = File.ReadAllText(legacyPath);
            try
            {
                var migrated = ParseSettings(legacy);
                WriteAtomic(path, stream => stream.Write(Encoding.UTF8.GetBytes(legacy)));
                return migrated;
            }
            catch (JsonException error) { Files.Log("invalid legacy settings retained: " + error.Message); }
        }
        WriteAtomic(path, stream => stream.Write("{}"u8));
        return new Settings();
    });

    internal static void SaveSettings(Settings settings) => SaveSettings(Files.SettingsFile, settings);
    internal static void SaveSettings(string path, Settings settings) =>
        WithSettingsLock(() => { Save(path, settings, Json.Settings); return true; });

    private static T WithSettingsLock<T>(Func<T> operation)
    {
        using var mutex = new Mutex(false, @"Local\BPbar-SettingsFile");
        try { mutex.WaitOne(); }
        catch (AbandonedMutexException) { /* Ownership passes to this thread. */ }
        try { return operation(); }
        finally { mutex.ReleaseMutex(); }
    }

    internal static void SaveDevices(CatalogDevice[] devices) =>
        Save(Path.Combine(Files.Runtime, "devices.json"), devices, Json.CatalogDeviceArray);

    internal static void SaveSnapshot(Snapshot snapshot) =>
        Save(Path.Combine(Files.Runtime, "latest.json"), snapshot, Json.Snapshot);

    private static void Save<T>(string path, T value, JsonTypeInfo<T> type) =>
        WriteAtomic(path, stream => JsonSerializer.Serialize(stream, value, type));

    private static void WriteAtomic(string path, Action<Stream> write)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        bool created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                write(stream);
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

[JsonSourceGenerationOptions(IgnoreReadOnlyProperties = true, IncludeFields = true)]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(Snapshot))]
[JsonSerializable(typeof(CatalogDevice[]))]
internal sealed partial class BPbarJsonContext : JsonSerializerContext;
