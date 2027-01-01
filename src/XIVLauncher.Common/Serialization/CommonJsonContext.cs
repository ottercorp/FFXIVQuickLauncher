#nullable enable

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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

            // 服务端返回非字符串（如数字、布尔、数组或对象）时跳过该字段，避免整批公告反序列化失败
            if (reader.TokenType != JsonTokenType.String)
            {
                reader.Skip();
                return null;
            }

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

    public sealed class LenientStringConverter : JsonConverter<string>
    {
        internal static string? ReadTokenAsString(ref Utf8JsonReader reader)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Null:
                    return null;
                case JsonTokenType.String:
                    return reader.GetString();
                case JsonTokenType.Number:
                    return reader.HasValueSequence
                        ? Encoding.UTF8.GetString(reader.ValueSequence.ToArray())
                        : Encoding.UTF8.GetString(reader.ValueSpan);
                case JsonTokenType.True:
                    return "true";
                case JsonTokenType.False:
                    return "false";
                default:
                    throw new JsonException($"Unexpected token type {reader.TokenType} when reading string.");
            }
        }

        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => ReadTokenAsString(ref reader);

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            if (value == null)
                writer.WriteNullValue();
            else
                writer.WriteStringValue(value);
        }

        public override string ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetString() ?? string.Empty;

        public override void WriteAsPropertyName(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
            => writer.WritePropertyName(value);
    }

    internal sealed class LenientBoolConverter : JsonConverter<bool>
    {
        public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.True:
                    return true;
                case JsonTokenType.False:
                case JsonTokenType.Null:
                    return false;
                case JsonTokenType.Number:
                    return reader.TryGetInt64(out var l) ? l != 0 : reader.GetDouble() != 0;
                case JsonTokenType.String:
                {
                    var raw = reader.GetString()?.Trim();
                    if (string.IsNullOrEmpty(raw))
                        return false;
                    if (string.Equals(raw, "1", StringComparison.Ordinal))
                        return true;
                    if (string.Equals(raw, "0", StringComparison.Ordinal))
                        return false;
                    if (bool.TryParse(raw, out var b))
                        return b;
                    throw new JsonException($"Invalid boolean string: '{raw}'.");
                }
                default:
                    throw new JsonException($"Unexpected token type {reader.TokenType} when reading bool.");
            }
        }

        public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options)
        {
            writer.WriteBooleanValue(value);
        }
    }

    internal sealed class LenientNullableInt32Converter : JsonConverter<int?>
    {
        public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Null:
                    return null;
                case JsonTokenType.Number:
                    return reader.GetInt32();
                case JsonTokenType.String:
                {
                    var raw = reader.GetString();
                    if (string.IsNullOrWhiteSpace(raw))
                        return null;
                    return int.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture);
                }
                default:
                    throw new JsonException($"Unexpected token type {reader.TokenType} when reading nullable Int32.");
            }
        }

        public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
        {
            if (value.HasValue)
                writer.WriteNumberValue(value.Value);
            else
                writer.WriteNullValue();
        }
    }

    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        IncludeFields = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = [typeof(LenientStringConverter), typeof(LenientBoolConverter), typeof(LenientNullableInt32Converter)])]
    [JsonSerializable(typeof(List<CommonUniqueIdCache.UniqueIdCacheEntry>))]
    [JsonSerializable(typeof(AssetManager.AssetInfo))]
    [JsonSerializable(typeof(DalamudConsoleOutput))]
    [JsonSerializable(typeof(DalamudSettings))]
    [JsonSerializable(typeof(DalamudVersionInfo))]
    [JsonSerializable(typeof(Dictionary<string, string>))]
    [JsonSerializable(typeof(GateStatus))]
    [JsonSerializable(typeof(SdoBanner))]
    [JsonSerializable(typeof(SdoNews))]
    [JsonSerializable(typeof(SdoNewsDetailResponse))]
    [JsonSerializable(typeof(NewsDetailData))]
    [JsonSerializable(typeof(SdoServerStatusResponse))]
    [JsonSerializable(typeof(SdoServerStatusArea))]
    [JsonSerializable(typeof(SdoServerStatusEntry))]
    [JsonSerializable(typeof(XivUpStatusResponse))]
    [JsonSerializable(typeof(XivUpHeader))]
    [JsonSerializable(typeof(XivUpGlobalServices))]
    [JsonSerializable(typeof(XivUpLoginProbe))]
    [JsonSerializable(typeof(XivUpRegion))]
    [JsonSerializable(typeof(XivUpDataCenter))]
    [JsonSerializable(typeof(XivUpWorld))]
    [JsonSerializable(typeof(XivUpNews))]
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
    [JsonSerializable(typeof(ActivityFeedPayload))]
    [JsonSerializable(typeof(ActivityEventItem))]
    [JsonSerializable(typeof(List<ActivityEventItem>))]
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
