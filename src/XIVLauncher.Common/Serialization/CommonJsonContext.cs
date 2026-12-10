#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AriaNet.Attributes;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Common.Game.Patch.Acquisition.Aria.JsonRpc;
using XIVLauncher.Common.Game.Patch.PatchList;
using XIVLauncher.Common.PatcherIpc;
using XIVLauncher.PlatformAbstractions;

namespace XIVLauncher.Common.Serialization
{
    internal sealed class LenientDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                var raw = reader.GetString();
                if (string.IsNullOrWhiteSpace(raw))
                    return default;

                if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dto))
                    return dto;
            }

            return reader.GetDateTimeOffset();
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value);
        }
    }

    internal sealed class LenientUriConverter : JsonConverter<Uri?>
    {
        public override Uri? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            var raw = reader.GetString();
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            return Uri.TryCreate(raw, UriKind.RelativeOrAbsolute, out var uri) ? uri : null;
        }

        public override void Write(Utf8JsonWriter writer, Uri? value, JsonSerializerOptions options)
        {
            if (value == null)
                writer.WriteNullValue();
            else
                writer.WriteStringValue(value.OriginalString);
        }
    }

    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        IncludeFields = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString)]
    [JsonSerializable(typeof(List<CommonUniqueIdCache.UniqueIdCacheEntry>))]
    [JsonSerializable(typeof(AssetManager.AssetInfo))]
    [JsonSerializable(typeof(DalamudConsoleOutput))]
    [JsonSerializable(typeof(DalamudSettings))]
    [JsonSerializable(typeof(DalamudVersionInfo))]
    [JsonSerializable(typeof(Dictionary<string, string>))]
    [JsonSerializable(typeof(GateStatus))]
    [JsonSerializable(typeof(SdoBanner))]
    [JsonSerializable(typeof(SdoNews))]
    [JsonSerializable(typeof(SdoArea))]
    [JsonSerializable(typeof(SdoArea[]))]
    [JsonSerializable(typeof(SdoAuthClient.SdoLoginResult))]
    [JsonSerializable(typeof(PatchVerifier.VerifyVersions))]
    [JsonSerializable(typeof(IntegrityCheck.IntegrityCheckResult))]
    [JsonSerializable(typeof(Dictionary<string, IntegrityCheck.VersionInfo>))]
    [JsonSerializable(typeof(PatchListEntry[]))]
    [JsonSerializable(typeof(PatcherIpcStartInstall))]
    [JsonSerializable(typeof(PatcherIpcWireEnvelope))]
    [JsonSerializable(typeof(DateTime))]
    [JsonSerializable(typeof(DcTraveler.Area))]
    [JsonSerializable(typeof(List<DcTraveler.Area>))]
    [JsonSerializable(typeof(DcTraveler.Character))]
    [JsonSerializable(typeof(List<DcTraveler.Character>))]
    [JsonSerializable(typeof(JsonRpcResponse<string>))]
    [JsonSerializable(typeof(JsonRpcResponse<AriaStatus>))]
    [JsonSerializable(typeof(JsonRpcResponse<AriaUri>))]
    [JsonSerializable(typeof(JsonRpcResponse<AriaFile>))]
    [JsonSerializable(typeof(JsonRpcResponse<AriaTorrent>))]
    [JsonSerializable(typeof(JsonRpcResponse<AriaServer>))]
    [JsonSerializable(typeof(JsonRpcResponse<AriaOption>))]
    [JsonSerializable(typeof(JsonRpcResponse<AriaGlobalStatus>))]
    [JsonSerializable(typeof(JsonRpcResponse<AriaVersionInfo>))]
    [JsonSerializable(typeof(JsonRpcResponse<AriaSession>))]
    [JsonSerializable(typeof(AriaOption))]
    [JsonSerializable(typeof(List<string>))]
    public sealed partial class CommonJsonContext : JsonSerializerContext
    {
    }

    [JsonSourceGenerationOptions(
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString)]
    [JsonSerializable(typeof(List<CommonUniqueIdCache.UniqueIdCacheEntry>))]
    [JsonSerializable(typeof(IntegrityCheck.IntegrityCheckResult))]
    [JsonSerializable(typeof(PatchListEntry[]))]
    public sealed partial class CommonIndentedJsonContext : JsonSerializerContext
    {
    }

    [JsonSourceGenerationOptions(
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        IncludeFields = true)]
    [JsonSerializable(typeof(SdoAuthClient.SdoLoginResult))]
    internal sealed partial class CommonLogJsonContext : JsonSerializerContext
    {
    }
}
