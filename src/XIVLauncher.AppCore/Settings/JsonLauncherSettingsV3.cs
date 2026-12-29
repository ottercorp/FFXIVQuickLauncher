#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Serilog;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Common;
using XIVLauncher.Common.Addon;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Patch.Acquisition;
using XIVLauncher.Xaml;

namespace XIVLauncher.Settings
{
    [JsonSourceGenerationOptions(IncludeFields = true)]
    [JsonSerializable(typeof(List<AddonEntry>))]
    [JsonSerializable(typeof(PreserveWindowPosition.WindowPlacement))]
    internal sealed partial class SettingsJsonContext : JsonSerializerContext
    {
    }

    /// <summary>
    /// NativeAOT-compatible implementation of <see cref="ILauncherSettingsV3"/> backed by a flat JSON file
    /// compatible with legacy Config.Net.Json (<c>launcherConfigV3.json</c>).
    /// </summary>
    public sealed class JsonLauncherSettingsV3 : ILauncherSettingsV3
    {
        private readonly string _configPath;
        private readonly object _syncRoot = new();
        private readonly JsonObject _root;
        private int _batchDepth;
        private bool _hasPendingSave;

        /// <summary>
        /// 暴露给单测验证落盘次数，避免批量保存时重复写盘回退。
        /// </summary>
        internal int SaveCount { get; private set; }

        public IDisposable BeginBatchUpdate()
        {
            lock (_syncRoot)
            {
                _batchDepth++;
            }

            return new BatchUpdateScope(this);
        }

        private void EndBatchUpdate()
        {
            lock (_syncRoot)
            {
                if (_batchDepth > 0)
                    _batchDepth--;

                if (_batchDepth == 0 && _hasPendingSave)
                {
                    _hasPendingSave = false;
                    SaveLocked();
                }
            }
        }

        private sealed class BatchUpdateScope : IDisposable
        {
            private JsonLauncherSettingsV3? _owner;

            public BatchUpdateScope(JsonLauncherSettingsV3 owner)
            {
                _owner = owner;
            }

            public void Dispose()
            {
                var owner = System.Threading.Interlocked.Exchange(ref _owner, null);
                owner?.EndBatchUpdate();
            }
        }

        public JsonLauncherSettingsV3(string configPath)
        {
            _configPath = configPath ?? throw new ArgumentNullException(nameof(configPath));

            var dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            if (File.Exists(_configPath))
            {
                var content = File.ReadAllText(_configPath);
                if (!string.IsNullOrWhiteSpace(content))
                {
                    var parsed = JsonNode.Parse(content);
                    _root = parsed as JsonObject ?? throw new InvalidDataException("Settings root must be a JSON object.");
                    return;
                }
            }

            _root = new JsonObject();
        }

        public DirectoryInfo GamePath
        {
            get => GetDirectoryInfo(nameof(GamePath))!;
            set => SetDirectoryInfo(nameof(GamePath), value);
        }

        public string CompatibilityToolPath
        {
            get => GetString(nameof(CompatibilityToolPath)) ?? string.Empty;
            set => SetString(nameof(CompatibilityToolPath), value);
        }

        public bool AutologinEnabled
        {
            get => GetBool(nameof(AutologinEnabled)) ?? false;
            set => SetBool(nameof(AutologinEnabled), value);
        }

        public List<AddonEntry> AddonList
        {
            get => GetAddonList(nameof(AddonList))!;
            set => SetAddonList(nameof(AddonList), value);
        }

        public bool UniqueIdCacheEnabled
        {
            get => GetBool(nameof(UniqueIdCacheEnabled)) ?? false;
            set => SetBool(nameof(UniqueIdCacheEnabled), value);
        }

        public string AdditionalLaunchArgs
        {
            get => GetString(nameof(AdditionalLaunchArgs))!;
            set => SetString(nameof(AdditionalLaunchArgs), value);
        }

        public bool InGameAddonEnabled
        {
            get => GetBool(nameof(InGameAddonEnabled)) ?? false;
            set => SetBool(nameof(InGameAddonEnabled), value);
        }

        public DalamudLoadMethod? InGameAddonLoadMethod
        {
            get => GetEnum(nameof(InGameAddonLoadMethod), ParseDalamudLoadMethod);
            set => SetEnum(nameof(InGameAddonLoadMethod), value, FormatDalamudLoadMethod);
        }

        public bool OtpServerEnabled
        {
            get => GetBool(nameof(OtpServerEnabled)) ?? false;
            set => SetBool(nameof(OtpServerEnabled), value);
        }

        public ClientLanguage? Language
        {
            get => GetEnum(nameof(Language), ParseClientLanguage);
            set => SetEnum(nameof(Language), value, FormatClientLanguage);
        }

        public LauncherLanguage? LauncherLanguage
        {
            get => GetEnum(nameof(LauncherLanguage), ParseLauncherLanguage);
            set => SetEnum(nameof(LauncherLanguage), value, FormatLauncherLanguage);
        }

        public string CurrentAccountId
        {
            get => GetString(nameof(CurrentAccountId))!;
            set => SetString(nameof(CurrentAccountId), value);
        }

        public bool? EncryptArguments
        {
            get => GetBool(nameof(EncryptArguments));
            set => SetBool(nameof(EncryptArguments), value);
        }

        public bool? EncryptArgumentsV2
        {
            get => GetBool(nameof(EncryptArgumentsV2));
            set => SetBool(nameof(EncryptArgumentsV2), value);
        }

        public DirectoryInfo PatchPath
        {
            get => GetDirectoryInfo(nameof(PatchPath))!;
            set => SetDirectoryInfo(nameof(PatchPath), value);
        }

        public bool? AskBeforePatchInstall
        {
            get => GetBool(nameof(AskBeforePatchInstall));
            set => SetBool(nameof(AskBeforePatchInstall), value);
        }

        public long SpeedLimitBytes
        {
            get => GetInt64(nameof(SpeedLimitBytes)) ?? 0L;
            set => SetInt64(nameof(SpeedLimitBytes), value);
        }

        public decimal DalamudInjectionDelayMs
        {
            get => GetDecimal(nameof(DalamudInjectionDelayMs)) ?? 0m;
            set => SetDecimal(nameof(DalamudInjectionDelayMs), value);
        }

        public bool? KeepPatches
        {
            get => GetBool(nameof(KeepPatches));
            set => SetBool(nameof(KeepPatches), value);
        }

        public bool? HasComplainedAboutAdmin
        {
            get => GetBool(nameof(HasComplainedAboutAdmin));
            set => SetBool(nameof(HasComplainedAboutAdmin), value);
        }

        public bool? HasComplainedAboutGShadeDxgi
        {
            get => GetBool(nameof(HasComplainedAboutGShadeDxgi));
            set => SetBool(nameof(HasComplainedAboutGShadeDxgi), value);
        }

        public bool? HasComplainedAboutNoOtp
        {
            get => GetBool(nameof(HasComplainedAboutNoOtp));
            set => SetBool(nameof(HasComplainedAboutNoOtp), value);
        }

        public string LastVersion
        {
            get => GetString(nameof(LastVersion))!;
            set => SetString(nameof(LastVersion), value);
        }

        public AcquisitionMethod? PatchAcquisitionMethod
        {
            get => GetEnum(nameof(PatchAcquisitionMethod), ParseAcquisitionMethod);
            set => SetEnum(nameof(PatchAcquisitionMethod), value, FormatAcquisitionMethod);
        }

        public bool? HasShownAutoLaunchDisclaimer
        {
            get => GetBool(nameof(HasShownAutoLaunchDisclaimer));
            set => SetBool(nameof(HasShownAutoLaunchDisclaimer), value);
        }

        public string AcceptLanguage
        {
            get => GetString(nameof(AcceptLanguage))!;
            set => SetString(nameof(AcceptLanguage), value);
        }

        public DpiAwareness? DpiAwareness
        {
            get => GetEnum(nameof(DpiAwareness), ParseDpiAwareness);
            set => SetEnum(nameof(DpiAwareness), value, FormatDpiAwareness);
        }

        public int? VersionUpgradeLevel
        {
            get => GetInt32(nameof(VersionUpgradeLevel));
            set => SetInt32(nameof(VersionUpgradeLevel), value);
        }

        public bool? TreatNonZeroExitCodeAsFailure
        {
            get => GetBool(nameof(TreatNonZeroExitCodeAsFailure));
            set => SetBool(nameof(TreatNonZeroExitCodeAsFailure), value);
        }

        public bool? ExitLauncherAfterGameExit
        {
            get => GetBool(nameof(ExitLauncherAfterGameExit));
            set => SetBool(nameof(ExitLauncherAfterGameExit), value);
        }

        public bool? IsFt
        {
            get => GetBool(nameof(IsFt));
            set => SetBool(nameof(IsFt), value);
        }

        public string DalamudRolloutBucket
        {
            get => GetString(nameof(DalamudRolloutBucket))!;
            set => SetString(nameof(DalamudRolloutBucket), value);
        }

        public bool? AutoStartSteam
        {
            get => GetBool(nameof(AutoStartSteam));
            set => SetBool(nameof(AutoStartSteam), value);
        }

        public bool? ForceNorthAmerica
        {
            get => GetBool(nameof(ForceNorthAmerica));
            set => SetBool(nameof(ForceNorthAmerica), value);
        }

        public PreserveWindowPosition.WindowPlacement? MainWindowPlacement
        {
            get => GetWindowPlacement(nameof(MainWindowPlacement));
            set => SetWindowPlacement(nameof(MainWindowPlacement), value);
        }

        public LoginType? SelectedLoginType
        {
            get => GetEnum(nameof(SelectedLoginType), ParseLoginType);
            set => SetEnum(nameof(SelectedLoginType), value, FormatLoginType);
        }

        public int? SelectedServer
        {
            get => GetInt32(nameof(SelectedServer));
            set => SetInt32(nameof(SelectedServer), value);
        }

        public bool FastLogin
        {
            get => GetBool(nameof(FastLogin)) ?? false;
            set => SetBool(nameof(FastLogin), value);
        }

        public bool EnableInjector
        {
            get => GetBool(nameof(EnableInjector)) ?? false;
            set => SetBool(nameof(EnableInjector), value);
        }

        public string UpdateChannel
        {
            get
            {
                var channel = GetString(nameof(UpdateChannel));
                if (!string.IsNullOrWhiteSpace(channel))
                    return channel;
                return Updates.PreviewChannel ?? (EnableBeta == true ? "beta" : "win");
            }
            set => SetString(nameof(UpdateChannel), value);
        }

        public bool? EnableBeta
        {
            get => GetBool(nameof(EnableBeta));
            set => SetBool(nameof(EnableBeta), value);
        }

        public bool? HasAgreeWeGameUsage
        {
            get => GetBool(nameof(HasAgreeWeGameUsage));
            set => SetBool(nameof(HasAgreeWeGameUsage), value);
        }

        public bool? ShowWeGameTokenLogin
        {
            get => GetBool(nameof(ShowWeGameTokenLogin));
            set => SetBool(nameof(ShowWeGameTokenLogin), value);
        }

        public string WeGameLauncherPath
        {
            get => GetString(nameof(WeGameLauncherPath))!;
            set => SetString(nameof(WeGameLauncherPath), value);
        }

        public CredType? CredType
        {
            get => GetEnum(nameof(CredType), ParseCredType);
            set => SetEnum(nameof(CredType), value, FormatCredType);
        }

        public bool? EnableVerboseLog
        {
            get => GetBool(nameof(EnableVerboseLog));
            set => SetBool(nameof(EnableVerboseLog), value);
        }

        public bool? UseWeGameSid
        {
            get => GetBool(nameof(UseWeGameSid));
            set => SetBool(nameof(UseWeGameSid), value);
        }

        public LauncherUiStyle? UiStyle
        {
            get => GetEnum(nameof(UiStyle), ParseUiStyle);
            set => SetEnum(nameof(UiStyle), value, FormatUiStyle);
        }

        public ModernThemeMode? ModernThemeMode
        {
            get => GetEnum(nameof(ModernThemeMode), ParseModernThemeMode);
            set => SetEnum(nameof(ModernThemeMode), value, FormatModernThemeMode);
        }

        public string? ModernAccentColor
        {
            get
            {
                var value = GetString(nameof(ModernAccentColor));
                return string.IsNullOrWhiteSpace(value) ? null : ModernAccentColors.Normalize(value);
            }
            set => SetString(nameof(ModernAccentColor), string.IsNullOrWhiteSpace(value) ? null : ModernAccentColors.Normalize(value));
        }

        public int? ModernWallpaperIndex
        {
            get => GetInt32(nameof(ModernWallpaperIndex));
            set => SetInt32(nameof(ModernWallpaperIndex), value);
        }

        public int? ModernWindowWidth
        {
            get => GetInt32(nameof(ModernWindowWidth));
            set => SetInt32(nameof(ModernWindowWidth), value);
        }

        public int? ModernWindowHeight
        {
            get => GetInt32(nameof(ModernWindowHeight));
            set => SetInt32(nameof(ModernWindowHeight), value);
        }

        public bool? ModernNoticeListExpanded
        {
            get => GetBool(nameof(ModernNoticeListExpanded));
            set => SetBool(nameof(ModernNoticeListExpanded), value);
        }

        public ModernNoticePosition? ModernNoticePosition
        {
            get => GetEnum(nameof(ModernNoticePosition), ParseModernNoticePosition);
            set => SetEnum(nameof(ModernNoticePosition), value, FormatModernNoticePosition);
        }

        public string ModernCustomWallpaperPath
        {
            get => GetString(nameof(ModernCustomWallpaperPath))!;
            set => SetString(nameof(ModernCustomWallpaperPath), value);
        }

        public List<string>? ModernCustomWallpaperPaths
        {
            get => GetStringList(nameof(ModernCustomWallpaperPaths));
            set => SetStringList(nameof(ModernCustomWallpaperPaths), value);
        }

        public List<string>? ModernSelectedWallpapers
        {
            get => GetStringList(nameof(ModernSelectedWallpapers));
            set => SetStringList(nameof(ModernSelectedWallpapers), value);
        }

        public bool? ModernAutoSignIn
        {
            get => GetBool(nameof(ModernAutoSignIn));
            set => SetBool(nameof(ModernAutoSignIn), value);
        }

        public bool? MacMetalFxSpatialEnabled
        {
            get => GetBool(nameof(MacMetalFxSpatialEnabled));
            set => SetBool(nameof(MacMetalFxSpatialEnabled), value);
        }

        public double? MacMetalFxSpatialUpscaleFactor
        {
            get => GetDouble(nameof(MacMetalFxSpatialUpscaleFactor));
            set => SetDouble(nameof(MacMetalFxSpatialUpscaleFactor), value);
        }

        public bool? MacRetinaMode
        {
            get => GetBool(nameof(MacRetinaMode));
            set => SetBool(nameof(MacRetinaMode), value);
        }

        public bool? MacMetalHud
        {
            get => GetBool(nameof(MacMetalHud));
            set => SetBool(nameof(MacMetalHud), value);
        }

        public bool? MacMSync
        {
            get => GetBool(nameof(MacMSync));
            set => SetBool(nameof(MacMSync), value);
        }

        public string UnixWineDebug
        {
            get => GetString(nameof(UnixWineDebug)) ?? string.Empty;
            set => SetString(nameof(UnixWineDebug), value);
        }

        public string UnixEnvironment
        {
            get => GetString(nameof(UnixEnvironment)) ?? string.Empty;
            set => SetString(nameof(UnixEnvironment), value);
        }

        public int? MacDxmtMaxFrameRate
        {
            get => GetInt32(nameof(MacDxmtMaxFrameRate));
            set => SetInt32(nameof(MacDxmtMaxFrameRate), value);
        }

        public string? CustomEnglishFont
        {
            get => LauncherFonts.NormalizeFontName(GetString(nameof(CustomEnglishFont)));
            set => SetString(nameof(CustomEnglishFont), LauncherFonts.NormalizeFontName(value));
        }

        public string? CustomChineseFont
        {
            get => LauncherFonts.NormalizeFontName(GetString(nameof(CustomChineseFont)));
            set => SetString(nameof(CustomChineseFont), LauncherFonts.NormalizeFontName(value));
        }

        private string? GetString(string key)
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node == null)
                    return null;

                return node is JsonValue val && val.TryGetValue<string>(out var s) ? s : node.ToString();
            }
        }

        private void SetString(string key, string? value)
        {
            SetNode(key, value != null ? JsonValue.Create(value) : null);
        }

        private List<string>? GetStringList(string key)
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node == null)
                    return null;

                if (node is not JsonArray arr)
                    return null;

                var list = new List<string>(arr.Count);
                foreach (var item in arr)
                {
                    if (item is JsonValue val && val.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
                        list.Add(s);
                }

                return list;
            }
        }

        private void SetStringList(string key, List<string>? value)
        {
            if (value == null)
            {
                SetNode(key, null);
                return;
            }

            var arr = new JsonArray();
            foreach (var item in value)
            {
                if (!string.IsNullOrWhiteSpace(item))
                    arr.Add((JsonNode?)JsonValue.Create(item));
            }

            SetNode(key, arr);
        }

        private bool? GetBool(string key)
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node is not JsonValue val)
                    return null;

                if (val.TryGetValue<bool>(out var b))
                    return b;
                if (val.TryGetValue<string>(out var s) && bool.TryParse(s, out var bs))
                    return bs;
                if (val.TryGetValue<int>(out var i))
                    return i != 0;
                return null;
            }
        }

        private void SetBool(string key, bool? value)
        {
            SetNode(key, value.HasValue ? JsonValue.Create(value.Value) : null);
        }

        private int? GetInt32(string key)
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node is not JsonValue val)
                    return null;

                if (val.TryGetValue<int>(out var i))
                    return i;
                if (val.TryGetValue<long>(out var l))
                    return checked((int)l);
                if (val.TryGetValue<string>(out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    return parsed;
                return null;
            }
        }

        private void SetInt32(string key, int? value)
        {
            SetNode(key, value.HasValue ? JsonValue.Create(value.Value) : null);
        }

        private long? GetInt64(string key)
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node is not JsonValue val)
                    return null;

                if (val.TryGetValue<long>(out var l))
                    return l;
                if (val.TryGetValue<int>(out var i))
                    return i;
                if (val.TryGetValue<string>(out var s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    return parsed;
                return null;
            }
        }

        private void SetInt64(string key, long value)
        {
            SetNode(key, JsonValue.Create(value));
        }

        private decimal? GetDecimal(string key)
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node is not JsonValue val)
                    return null;

                if (val.TryGetValue<decimal>(out var d))
                    return d;
                if (val.TryGetValue<double>(out var dbl))
                    return (decimal)dbl;
                if (val.TryGetValue<string>(out var s) && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
                    return parsed;
                return null;
            }
        }

        private void SetDecimal(string key, decimal value)
        {
            SetNode(key, JsonValue.Create(value));
        }

        private double? GetDouble(string key)
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node is not JsonValue val)
                    return null;

                if (val.TryGetValue<double>(out var dbl) && double.IsFinite(dbl))
                    return dbl;
                if (val.TryGetValue<decimal>(out var dec))
                    return (double)dec;
                if (val.TryGetValue<string>(out var s)
                    && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    && double.IsFinite(parsed))
                    return parsed;
                return null;
            }
        }

        private void SetDouble(string key, double? value)
        {
            SetNode(key, value.HasValue && double.IsFinite(value.Value) ? JsonValue.Create(value.Value) : null);
        }

        private DirectoryInfo? GetDirectoryInfo(string key)
        {
            var path = GetString(key);
            if (string.IsNullOrWhiteSpace(path))
                return null;

            try
            {
                return new DirectoryInfo(path);
            }
            catch
            {
                return null;
            }
        }

        private void SetDirectoryInfo(string key, DirectoryInfo? value)
        {
            SetString(key, value?.FullName);
        }

        private List<AddonEntry>? GetAddonList(string key)
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node == null)
                    return null;

                try
                {
                    if (node is JsonValue val && val.TryGetValue<string>(out var raw))
                    {
                        return string.IsNullOrWhiteSpace(raw)
                            ? null
                            : JsonSerializer.Deserialize(raw, SettingsJsonContext.Default.ListAddonEntry);
                    }

                    return node.Deserialize(SettingsJsonContext.Default.ListAddonEntry);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to deserialize {Key} from settings", key);
                    return null;
                }
            }
        }

        private void SetAddonList(string key, List<AddonEntry>? value)
        {
            var nextNode = value == null
                ? null
                : JsonValue.Create(JsonSerializer.Serialize(value, SettingsJsonContext.Default.ListAddonEntry));
            SetNode(key, nextNode);
        }

        private PreserveWindowPosition.WindowPlacement? GetWindowPlacement(string key)
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node == null)
                    return null;

                try
                {
                    if (node is JsonValue val && val.TryGetValue<string>(out var raw))
                    {
                        return string.IsNullOrWhiteSpace(raw)
                            ? null
                            : JsonSerializer.Deserialize(raw, SettingsJsonContext.Default.WindowPlacement);
                    }

                    return node.Deserialize(SettingsJsonContext.Default.WindowPlacement);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to deserialize {Key} from settings", key);
                    return null;
                }
            }
        }

        private void SetWindowPlacement(string key, PreserveWindowPosition.WindowPlacement? value)
        {
            var nextNode = !value.HasValue
                ? null
                : JsonValue.Create(JsonSerializer.Serialize(value.Value, SettingsJsonContext.Default.WindowPlacement));
            SetNode(key, nextNode);
        }

        private T? GetEnum<T>(string key, Func<string, T?> parser) where T : struct, Enum
        {
            lock (_syncRoot)
            {
                if (!_root.TryGetPropertyValue(key, out var node) || node is not JsonValue val)
                    return null;

                if (val.TryGetValue<string>(out var s))
                    return string.IsNullOrWhiteSpace(s) ? null : parser(s.Trim());

                if (val.TryGetValue<int>(out var i))
                    return parser(i.ToString(CultureInfo.InvariantCulture));

                return null;
            }
        }

        private void SetEnum<T>(string key, T? value, Func<T, string> formatter) where T : struct, Enum
        {
            SetNode(key, value.HasValue ? JsonValue.Create(formatter(value.Value)) : null);
        }

        private void SetNode(string key, JsonNode? nextNode)
        {
            lock (_syncRoot)
            {
                // 值与当前已落盘内容完全一致时跳过写盘，消除冗余 I/O
                if (_root.TryGetPropertyValue(key, out var existing) && JsonNode.DeepEquals(existing, nextNode))
                    return;

                _root[key] = nextNode;
                if (_batchDepth > 0)
                {
                    _hasPendingSave = true;
                    return;
                }

                SaveLocked();
            }
        }

        private void SaveLocked()
        {
            using var ms = new MemoryStream(2048);
            using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                _root.WriteTo(writer);
            }

            var bytes = ms.ToArray();
            var tempPath = _configPath + ".tmp";
            try
            {
                File.WriteAllBytes(tempPath, bytes);
                File.Move(tempPath, _configPath, overwrite: true);
            }
            catch
            {
                File.WriteAllBytes(_configPath, bytes);
            }

            SaveCount++;
        }

        private static DalamudLoadMethod? ParseDalamudLoadMethod(string value) => value.ToLowerInvariant() switch
        {
            "entrypoint" or "0" => DalamudLoadMethod.EntryPoint,
            "dllinject" or "1" => DalamudLoadMethod.DllInject,
            "aclonly" or "2" => DalamudLoadMethod.ACLonly,
            _ => null,
        };

        private static string FormatDalamudLoadMethod(DalamudLoadMethod value) => value switch
        {
            DalamudLoadMethod.EntryPoint => nameof(DalamudLoadMethod.EntryPoint),
            DalamudLoadMethod.DllInject => nameof(DalamudLoadMethod.DllInject),
            DalamudLoadMethod.ACLonly => nameof(DalamudLoadMethod.ACLonly),
            _ => value.ToString(),
        };

        private static ClientLanguage? ParseClientLanguage(string value) => value.ToLowerInvariant() switch
        {
            "japanese" or "0" => ClientLanguage.Japanese,
            "english" or "1" => ClientLanguage.English,
            "german" or "2" => ClientLanguage.German,
            "french" or "3" => ClientLanguage.French,
            "chinesesimplified" or "4" => ClientLanguage.ChineseSimplified,
            _ => null,
        };

        private static string FormatClientLanguage(ClientLanguage value) => value switch
        {
            ClientLanguage.Japanese => nameof(ClientLanguage.Japanese),
            ClientLanguage.English => nameof(ClientLanguage.English),
            ClientLanguage.German => nameof(ClientLanguage.German),
            ClientLanguage.French => nameof(ClientLanguage.French),
            ClientLanguage.ChineseSimplified => nameof(ClientLanguage.ChineseSimplified),
            _ => value.ToString(),
        };

        private static global::XIVLauncher.Common.LauncherLanguage? ParseLauncherLanguage(string value) => value.ToLowerInvariant() switch
        {
            "japanese" or "0" => global::XIVLauncher.Common.LauncherLanguage.Japanese,
            "english" or "1" => global::XIVLauncher.Common.LauncherLanguage.English,
            "german" or "2" => global::XIVLauncher.Common.LauncherLanguage.German,
            "french" or "3" => global::XIVLauncher.Common.LauncherLanguage.French,
            "italian" or "4" => global::XIVLauncher.Common.LauncherLanguage.Italian,
            "spanish" or "5" => global::XIVLauncher.Common.LauncherLanguage.Spanish,
            "portuguese" or "6" => global::XIVLauncher.Common.LauncherLanguage.Portuguese,
            "korean" or "7" => global::XIVLauncher.Common.LauncherLanguage.Korean,
            "norwegian" or "8" => global::XIVLauncher.Common.LauncherLanguage.Norwegian,
            "russian" or "9" => global::XIVLauncher.Common.LauncherLanguage.Russian,
            "simplifiedchinese" or "10" => global::XIVLauncher.Common.LauncherLanguage.SimplifiedChinese,
            "traditionalchinese" or "11" => global::XIVLauncher.Common.LauncherLanguage.TraditionalChinese,
            "swedish" or "12" => global::XIVLauncher.Common.LauncherLanguage.Swedish,
            _ => null,
        };

        private static string FormatLauncherLanguage(global::XIVLauncher.Common.LauncherLanguage value) => value switch
        {
            global::XIVLauncher.Common.LauncherLanguage.Japanese => nameof(global::XIVLauncher.Common.LauncherLanguage.Japanese),
            global::XIVLauncher.Common.LauncherLanguage.English => nameof(global::XIVLauncher.Common.LauncherLanguage.English),
            global::XIVLauncher.Common.LauncherLanguage.German => nameof(global::XIVLauncher.Common.LauncherLanguage.German),
            global::XIVLauncher.Common.LauncherLanguage.French => nameof(global::XIVLauncher.Common.LauncherLanguage.French),
            global::XIVLauncher.Common.LauncherLanguage.Italian => nameof(global::XIVLauncher.Common.LauncherLanguage.Italian),
            global::XIVLauncher.Common.LauncherLanguage.Spanish => nameof(global::XIVLauncher.Common.LauncherLanguage.Spanish),
            global::XIVLauncher.Common.LauncherLanguage.Portuguese => nameof(global::XIVLauncher.Common.LauncherLanguage.Portuguese),
            global::XIVLauncher.Common.LauncherLanguage.Korean => nameof(global::XIVLauncher.Common.LauncherLanguage.Korean),
            global::XIVLauncher.Common.LauncherLanguage.Norwegian => nameof(global::XIVLauncher.Common.LauncherLanguage.Norwegian),
            global::XIVLauncher.Common.LauncherLanguage.Russian => nameof(global::XIVLauncher.Common.LauncherLanguage.Russian),
            global::XIVLauncher.Common.LauncherLanguage.SimplifiedChinese => nameof(global::XIVLauncher.Common.LauncherLanguage.SimplifiedChinese),
            global::XIVLauncher.Common.LauncherLanguage.TraditionalChinese => nameof(global::XIVLauncher.Common.LauncherLanguage.TraditionalChinese),
            global::XIVLauncher.Common.LauncherLanguage.Swedish => nameof(global::XIVLauncher.Common.LauncherLanguage.Swedish),
            _ => value.ToString(),
        };

        private static AcquisitionMethod? ParseAcquisitionMethod(string value) => value.ToLowerInvariant() switch
        {
            "netdownloader" or "0" => AcquisitionMethod.NetDownloader,
            "aria" or "1" => AcquisitionMethod.Aria,
            _ => null,
        };

        private static string FormatAcquisitionMethod(AcquisitionMethod value) => value switch
        {
            AcquisitionMethod.NetDownloader => nameof(AcquisitionMethod.NetDownloader),
            AcquisitionMethod.Aria => nameof(AcquisitionMethod.Aria),
            _ => value.ToString(),
        };

        private static DpiAwareness? ParseDpiAwareness(string value) => value.ToLowerInvariant() switch
        {
            "aware" or "0" => Common.DpiAwareness.Aware,
            "unaware" or "1" => Common.DpiAwareness.Unaware,
            _ => null,
        };

        private static string FormatDpiAwareness(DpiAwareness value) => value switch
        {
            Common.DpiAwareness.Aware => nameof(Common.DpiAwareness.Aware),
            Common.DpiAwareness.Unaware => nameof(Common.DpiAwareness.Unaware),
            _ => value.ToString(),
        };

        private static LoginType? ParseLoginType(string value) => value.ToLowerInvariant() switch
        {
            "sdostatic" or "0" => LoginType.SdoStatic,
            "sdoslide" or "1" => LoginType.SdoSlide,
            "sdoqrcode" or "2" => LoginType.SdoQrCode,
            "wegametoken" or "3" => LoginType.WeGameToken,
            "wegamesid" or "4" => LoginType.WeGameSid,
            "autologinsession" or "5" => LoginType.AutoLoginSession,
            "keeploginkeysession" or "6" => LoginType.KeepLoginKeySession,
            _ => null,
        };

        private static string FormatLoginType(LoginType value) => value switch
        {
            LoginType.SdoStatic => nameof(LoginType.SdoStatic),
            LoginType.SdoSlide => nameof(LoginType.SdoSlide),
            LoginType.SdoQrCode => nameof(LoginType.SdoQrCode),
            LoginType.WeGameToken => nameof(LoginType.WeGameToken),
            LoginType.WeGameSid => nameof(LoginType.WeGameSid),
            LoginType.AutoLoginSession => nameof(LoginType.AutoLoginSession),
            LoginType.KeepLoginKeySession => nameof(LoginType.KeepLoginKeySession),
            _ => value.ToString(),
        };

        private static CredType? ParseCredType(string value) => value.ToLowerInvariant() switch
        {
            "noencryption" or "0" => Accounts.Cred.CredType.NoEncryption,
            "windowscredmanager" or "1" => Accounts.Cred.CredType.WindowsCredManager,
            "windowshello" or "2" => Accounts.Cred.CredType.WindowsHello,
            "localkey" or "3" => Accounts.Cred.CredType.LocalKey,
            _ => null,
        };

        private static string FormatCredType(CredType value) => value switch
        {
            Accounts.Cred.CredType.NoEncryption => nameof(Accounts.Cred.CredType.NoEncryption),
            Accounts.Cred.CredType.WindowsCredManager => nameof(Accounts.Cred.CredType.WindowsCredManager),
            Accounts.Cred.CredType.WindowsHello => nameof(Accounts.Cred.CredType.WindowsHello),
            _ => value.ToString(),
        };

        private static LauncherUiStyle? ParseUiStyle(string value) => value.ToLowerInvariant() switch
        {
            "classic" or "0" => LauncherUiStyle.Classic,
            "modern" or "1" => LauncherUiStyle.Modern,
            _ => null,
        };

        private static string FormatUiStyle(LauncherUiStyle value) => value switch
        {
            LauncherUiStyle.Classic => nameof(LauncherUiStyle.Classic),
            LauncherUiStyle.Modern => nameof(LauncherUiStyle.Modern),
            _ => value.ToString(),
        };

        private static ModernThemeMode? ParseModernThemeMode(string value) => value.ToLowerInvariant() switch
        {
            "dark" or "0" => Settings.ModernThemeMode.Dark,
            "light" or "1" => Settings.ModernThemeMode.Light,
            _ => null,
        };

        private static string FormatModernThemeMode(ModernThemeMode value) => value switch
        {
            Settings.ModernThemeMode.Dark => nameof(Settings.ModernThemeMode.Dark),
            Settings.ModernThemeMode.Light => nameof(Settings.ModernThemeMode.Light),
            _ => value.ToString(),
        };

        private static ModernNoticePosition? ParseModernNoticePosition(string value) => value.ToLowerInvariant() switch
        {
            "topleft" or "0" => Settings.ModernNoticePosition.TopLeft,
            "topright" or "1" => Settings.ModernNoticePosition.TopRight,
            "bottomleft" or "2" => Settings.ModernNoticePosition.BottomLeft,
            "bottomright" or "3" => Settings.ModernNoticePosition.BottomRight,
            _ => null,
        };

        private static string FormatModernNoticePosition(ModernNoticePosition value) => value switch
        {
            Settings.ModernNoticePosition.TopLeft => nameof(Settings.ModernNoticePosition.TopLeft),
            Settings.ModernNoticePosition.TopRight => nameof(Settings.ModernNoticePosition.TopRight),
            Settings.ModernNoticePosition.BottomLeft => nameof(Settings.ModernNoticePosition.BottomLeft),
            Settings.ModernNoticePosition.BottomRight => nameof(Settings.ModernNoticePosition.BottomRight),
            _ => value.ToString(),
        };
    }
}
