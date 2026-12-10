using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using XIVLauncher.Common.Serialization;

namespace XIVLauncher.Common.Util
{
    public sealed class MaskMiddleStringConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return LenientStringConverter.ReadTokenAsString(ref reader);
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStringValue(MaskString(value));
        }

        internal static string MaskString(string input)
        {
            if (string.IsNullOrEmpty(input) || input.Length <= 2)
            {
                return input.Length == 1 ? "*" : new string('*', input.Length);
            }

            int maskLength = input.Length - 2;
            return $"{input[0]}{new string('*', maskLength)}{input[input.Length - 1]}";
        }
    }

    public sealed class MaskMiddleStringListConverter : JsonConverter<List<string>>
    {
        public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return null;

            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException($"Unexpected token type: {reader.TokenType}");

            var list = new List<string>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                    break;

                if (reader.TokenType == JsonTokenType.Null)
                    continue;

                var item = LenientStringConverter.ReadTokenAsString(ref reader);
                if (item != null)
                    list.Add(item);
            }

            return list;
        }

        public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStartArray();
            foreach (var item in value)
            {
                writer.WriteStringValue(item == null ? null : MaskMiddleStringConverter.MaskString(item));
            }
            writer.WriteEndArray();
        }
    }
}
