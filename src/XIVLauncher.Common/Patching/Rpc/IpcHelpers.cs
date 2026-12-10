#nullable enable

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using XIVLauncher.Common.Serialization;

namespace XIVLauncher.Common.PatcherIpc;

public sealed class PatcherIpcWireEnvelope
{
    public PatcherIpcOpCode OpCode { get; set; }
    public JsonElement? Data { get; set; }
}

public static class IpcHelpers
{
    public static string Base64Encode(string plainText)
    {
        var plainTextBytes = Encoding.UTF8.GetBytes(plainText);
        return Convert.ToBase64String(plainTextBytes);
    }

    public static string Base64Decode(string base64EncodedData)
    {
        var base64EncodedBytes = Convert.FromBase64String(base64EncodedData);
        return Encoding.UTF8.GetString(base64EncodedBytes);
    }

    public static string SerializeEnvelope(PatcherIpcEnvelope envelope)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteNumber(nameof(PatcherIpcEnvelope.OpCode), (int)envelope.OpCode);
            writer.WritePropertyName(nameof(PatcherIpcEnvelope.Data));

            switch (envelope.Data)
            {
                case null:
                    writer.WriteNullValue();
                    break;
                case PatcherIpcStartInstall startInstall:
                    JsonSerializer.Serialize(writer, startInstall, CommonJsonContext.Default.PatcherIpcStartInstall);
                    break;
                case string str:
                    writer.WriteStringValue(str);
                    break;
                case DateTime dt:
                    JsonSerializer.Serialize(writer, dt, CommonJsonContext.Default.DateTime);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported IPC payload type: {envelope.Data.GetType().FullName}");
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    public static PatcherIpcEnvelope DeserializeEnvelope(string json)
    {
        var wire = JsonSerializer.Deserialize(json, CommonJsonContext.Default.PatcherIpcWireEnvelope)
            ?? throw new InvalidDataException("Failed to deserialize PatcherIpcEnvelope.");

        object? data = wire.OpCode switch
        {
            PatcherIpcOpCode.Hello => wire.Data is { ValueKind: JsonValueKind.String } dtEl
                ? dtEl.Deserialize(CommonJsonContext.Default.DateTime)
                : null,
            PatcherIpcOpCode.StartInstall => wire.Data is { ValueKind: JsonValueKind.Object } installEl
                ? installEl.Deserialize(CommonJsonContext.Default.PatcherIpcStartInstall)
                : null,
            PatcherIpcOpCode.InstallRunning or PatcherIpcOpCode.Finish => wire.Data is { ValueKind: JsonValueKind.String } strEl
                ? strEl.GetString()
                : null,
            _ => null,
        };

        return new PatcherIpcEnvelope
        {
            OpCode = wire.OpCode,
            Data = data,
        };
    }
}
