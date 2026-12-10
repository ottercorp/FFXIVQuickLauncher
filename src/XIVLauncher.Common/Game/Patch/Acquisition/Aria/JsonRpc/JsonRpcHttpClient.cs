using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using AriaNet.Attributes;
using Serilog;
using XIVLauncher.Common.Serialization;

namespace XIVLauncher.Common.Game.Patch.Acquisition.Aria.JsonRpc
{
    /// <summary>
    /// Bodge JSON-RPC 2.0 http client implementation
    /// </summary>
    public class JsonRpcHttpClient
    {
        private readonly string _endpoint;
        private readonly HttpClient _client;

        public JsonRpcHttpClient(string endpoint)
        {
            _endpoint = endpoint;
            _client = new HttpClient
            {
                Timeout = new TimeSpan(0, 5, 0)
            };
        }

        private static string Base64Encode(string plainText)
        {
            var plainTextBytes = Encoding.UTF8.GetBytes(plainText);
            return Convert.ToBase64String(plainTextBytes);
        }

        public async Task<T> Invoke<T>(string method, JsonTypeInfo<JsonRpcResponse<T>> responseTypeInfo, params object[] args)
        {
            var argsJson = SerializeArgs(args);
            Log.Debug($"[JSONRPC] method({method}) arg({argsJson})");

            var httpResponse = await _client.GetAsync(_endpoint + $"?method={method}&id={Guid.NewGuid()}&params={Base64Encode(argsJson)}");
            httpResponse.EnsureSuccessStatusCode();

            var body = await httpResponse.Content.ReadAsStringAsync();
            var rpcResponse = JsonSerializer.Deserialize(body, responseTypeInfo);
            return rpcResponse.Result;
        }

        private static string SerializeArgs(object[] args)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartArray();
                foreach (var arg in args)
                {
                    switch (arg)
                    {
                        case null:
                            writer.WriteNullValue();
                            break;
                        case string s:
                            writer.WriteStringValue(s);
                            break;
                        case bool b:
                            writer.WriteBooleanValue(b);
                            break;
                        case int i:
                            writer.WriteNumberValue(i);
                            break;
                        case long l:
                            writer.WriteNumberValue(l);
                            break;
                        case List<string> list:
                            JsonSerializer.Serialize(writer, list, CommonJsonContext.Default.ListString);
                            break;
                        case Dictionary<string, string> dict:
                            JsonSerializer.Serialize(writer, dict, CommonJsonContext.Default.DictionaryStringString);
                            break;
                        case AriaOption option:
                            JsonSerializer.Serialize(writer, option, CommonJsonContext.Default.AriaOption);
                            break;
                        default:
                            throw new NotSupportedException($"Unsupported Aria JSON-RPC argument type: {arg.GetType().FullName}");
                    }
                }
                writer.WriteEndArray();
            }

            return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
        }
    }
}
