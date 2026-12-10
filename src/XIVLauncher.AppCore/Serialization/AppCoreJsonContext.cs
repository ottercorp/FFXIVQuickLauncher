using System.Text.Json.Serialization;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Support;

namespace XIVLauncher.Serialization
{
    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        IncludeFields = true)]
    [JsonSerializable(typeof(Troubleshooting.ExceptionPayload))]
    [JsonSerializable(typeof(Troubleshooting.TroubleshootingPayload))]
    [JsonSerializable(typeof(Updates.ErrorNewsData))]
    [JsonSerializable(typeof(CredData))]
    internal sealed partial class AppCoreJsonContext : JsonSerializerContext
    {
    }
}
