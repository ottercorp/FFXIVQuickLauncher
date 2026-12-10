#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CheapLoc
{
    internal sealed class LocEntry
    {
        [JsonPropertyName("message")]
        public string? Message { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }
    }

    [JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(Dictionary<string, LocEntry>))]
    internal sealed partial class LocJsonContext : JsonSerializerContext
    {
    }

    /// <summary>
    /// NativeAOT-compatible drop-in replacement for CheapLoc.Loc using System.Text.Json source generation.
    /// </summary>
    public static class Loc
    {
        private static volatile Dictionary<string, LocEntry> _strings = new(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, string> _fallbacks = new(StringComparer.Ordinal);

        public static void Setup(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                _strings = new Dictionary<string, LocEntry>(StringComparer.Ordinal);
                return;
            }

            var parsed = JsonSerializer.Deserialize(json, LocJsonContext.Default.DictionaryStringLocEntry);
            _strings = parsed != null
                ? new Dictionary<string, LocEntry>(parsed, StringComparer.Ordinal)
                : new Dictionary<string, LocEntry>(StringComparer.Ordinal);
        }

        public static void SetupWithFallbacks()
        {
            _strings = new Dictionary<string, LocEntry>(StringComparer.Ordinal);
        }

        public static string Localize(string key, string fallback)
        {
            _fallbacks.TryAdd(key, fallback);

            if (_strings.TryGetValue(key, out var entry) && !string.IsNullOrEmpty(entry.Message))
                return entry.Message;

            return fallback;
        }

        public static void ExportLocalizable()
        {
            var export = new SortedDictionary<string, LocEntry>(StringComparer.Ordinal);
            foreach (var kv in _fallbacks)
            {
                export[kv.Key] = new LocEntry
                {
                    Message = kv.Value,
                    Description = string.Empty,
                };
            }

            var outputPath = Path.Combine(AppContext.BaseDirectory, "XIVLauncher_Localizable.json");
            var json = JsonSerializer.Serialize(new Dictionary<string, LocEntry>(export), LocJsonContext.Default.DictionaryStringLocEntry);
            File.WriteAllText(outputPath, json);
        }
    }
}
