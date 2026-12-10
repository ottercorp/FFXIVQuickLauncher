using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;
using XIVLauncher.Common.Serialization;

namespace XIVLauncher.Common.Dalamud
{
    public class DalamudSettings
    {
        public const string ReleaseChannel = "release";
        public const string CanaryChannel = "canary";
        public const string StagingChannel = "staging";

        public string? DalamudBetaKey { get; set; } = null;
        public bool DoDalamudRuntime { get; set; } = false;
        public string DalamudBetaKind { get; set; } = ReleaseChannel;

        public static string GetConfigPath(DirectoryInfo configFolder) => Path.Combine(configFolder.FullName, "dalamudConfig.json");

        public static string NormalizeDalamudBetaKind(string dalamudBetaKind)
        {
            if (string.Equals(dalamudBetaKind, CanaryChannel, StringComparison.OrdinalIgnoreCase))
                return CanaryChannel;

            if (string.Equals(dalamudBetaKind, StagingChannel, StringComparison.OrdinalIgnoreCase))
                return StagingChannel;

            return ReleaseChannel;
        }

        public static bool IsCanaryChannel(string dalamudBetaKind) =>
            string.Equals(NormalizeDalamudBetaKind(dalamudBetaKind), CanaryChannel, StringComparison.OrdinalIgnoreCase);

        public static bool IsStagingChannel(string dalamudBetaKind) =>
            string.Equals(NormalizeDalamudBetaKind(dalamudBetaKind), StagingChannel, StringComparison.OrdinalIgnoreCase);

        public static DalamudSettings GetSettings(DirectoryInfo configFolder)
        {
            var configPath = GetConfigPath(configFolder);
            DalamudSettings deserialized = null;

            try
            {
                deserialized = File.Exists(configPath)
                    ? JsonSerializer.Deserialize(File.ReadAllText(configPath), CommonJsonContext.Default.DalamudSettings)
                    : new DalamudSettings();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Couldn't deserialize Dalamud settings");
            }

            deserialized ??= new DalamudSettings(); // In case the .json is corrupted
            deserialized.DalamudBetaKind = NormalizeDalamudBetaKind(deserialized.DalamudBetaKind);
            return deserialized;
        }

        public static void SaveUpdateChannel(DirectoryInfo configFolder, string updateChannel, string stagingKey = null)
        {
            Directory.CreateDirectory(configFolder.FullName);

            var configPath = GetConfigPath(configFolder);
            var configJson = new JsonObject();

            try
            {
                if (File.Exists(configPath))
                    configJson = JsonNode.Parse(File.ReadAllText(configPath)) as JsonObject ?? new JsonObject();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Couldn't deserialize Dalamud settings");
            }

            var normalizedUpdateChannel = NormalizeDalamudBetaKind(updateChannel);

            configJson[nameof(DalamudBetaKind)] = normalizedUpdateChannel == ReleaseChannel ? null : JsonValue.Create(normalizedUpdateChannel);

            if (!string.IsNullOrWhiteSpace(stagingKey))
                configJson[nameof(DalamudBetaKey)] = JsonValue.Create(stagingKey.Trim());
            else if (IsStagingChannel(normalizedUpdateChannel))
                configJson[nameof(DalamudBetaKey)] = null;

            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                configJson.WriteTo(writer);
            }

            File.WriteAllText(configPath, Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        }
    }
}
