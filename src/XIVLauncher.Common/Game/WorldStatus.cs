#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using XIVLauncher.Common.Serialization;
using XIVLauncher.Common.Util;

namespace XIVLauncher.Common.Game
{
    /// <summary>
    /// 服务器状态数据源类型。
    /// </summary>
    public enum WorldStatusSourceKind
    {
        CnOfficial = 0,
        XivUpGlobal = 1,
    }

    /// <summary>
    /// 单个服务器或全局服务的运行状态。
    /// </summary>
    public enum WorldRunState
    {
        Online = 0,
        Degraded = 1,
        Offline = 2,
        Unknown = 3,
    }

    /// <summary>
    /// 服务器优待 / 拥挤等级。
    /// </summary>
    public enum WorldTier
    {
        Standard = 0,
        Preferred = 1,
        SpecialPreferred = 2,
        Congested = 3,
    }

    /// <summary>
    /// 盛趣官网服务器状态接口（ff14act.web.sdo.com/api/serverStatus/getServerStatus）响应外层。
    /// </summary>
    public sealed class SdoServerStatusResponse
    {
        [JsonPropertyName("IsSuccess")]
        public bool IsSuccess { get; set; }

        [JsonPropertyName("Data")]
        public List<SdoServerStatusArea>? Data { get; set; }

        [JsonPropertyName("Errormsg")]
        public string? ErrorMessage { get; set; }

        [JsonPropertyName("Errorcode")]
        public int? ErrorCode { get; set; }
    }

    /// <summary>
    /// 盛趣官网单个大区数据。
    /// </summary>
    public sealed class SdoServerStatusArea
    {
        [JsonPropertyName("AreaName")]
        public string? AreaName { get; set; }

        [JsonPropertyName("Group")]
        public List<SdoServerStatusEntry>? Group { get; set; }
    }

    /// <summary>
    /// 盛趣官网单个服务器状态记录。
    /// </summary>
    public sealed class SdoServerStatusEntry
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("runing")]
        public bool Running { get; set; }

        [JsonPropertyName("isnew")]
        public bool IsNew { get; set; }

        [JsonPropertyName("isint")]
        public bool CanTransferIn { get; set; }

        [JsonPropertyName("isout")]
        public bool CanTransferOut { get; set; }

        [JsonPropertyName("iscreate")]
        public bool CanCreate { get; set; }

        [JsonPropertyName("isupgrade")]
        public bool IsPreferred { get; set; }

        [JsonPropertyName("isbusy")]
        public bool IsBusy { get; set; }

        [JsonPropertyName("iskong")]
        public bool IsPlaceholder { get; set; }
    }

    /// <summary>
    /// is.xivup.com/v2indexdata 接口响应实体。
    /// </summary>
    public sealed class XivUpStatusResponse
    {
        [JsonPropertyName("Header")]
        public XivUpHeader? Header { get; set; }

        [JsonPropertyName("Global")]
        public XivUpGlobalServices? Global { get; set; }

        [JsonPropertyName("login_probe")]
        public XivUpLoginProbe? LoginProbe { get; set; }

        [JsonPropertyName("NARegion")]
        public XivUpRegion? NARegion { get; set; }

        [JsonPropertyName("EURegion")]
        public XivUpRegion? EURegion { get; set; }

        [JsonPropertyName("AURegion")]
        public XivUpRegion? AURegion { get; set; }

        [JsonPropertyName("JPRegion")]
        public XivUpRegion? JPRegion { get; set; }

        [JsonPropertyName("News")]
        public XivUpNews? News { get; set; }
    }

    public sealed class XivUpHeader
    {
        [JsonPropertyName("PageGenerationTime")]
        public long PageGenerationTime { get; set; }
    }

    public sealed class XivUpGlobalServices
    {
        [JsonPropertyName("LoginServerStatus")]
        public int LoginServerStatus { get; set; }

        [JsonPropertyName("GateServerStatus")]
        public int GateServerStatus { get; set; }
    }

    public sealed class XivUpLoginProbe
    {
        [JsonPropertyName("available")]
        public bool Available { get; set; }

        [JsonPropertyName("latency_ms")]
        public double LatencyMs { get; set; }
    }

    public sealed class XivUpRegion
    {
        [JsonPropertyName("DCs")]
        public List<XivUpDataCenter>? DCs { get; set; }
    }

    public sealed class XivUpDataCenter
    {
        [JsonPropertyName("Name")]
        public string? Name { get; set; }

        [JsonPropertyName("LobbyPing")]
        public int LobbyPing { get; set; }

        [JsonPropertyName("ServersPing")]
        public int ServersPing { get; set; }

        [JsonPropertyName("PacketLoss")]
        public int PacketLoss { get; set; }

        [JsonPropertyName("QueueDelay")]
        public bool QueueDelay { get; set; }

        [JsonPropertyName("QueueDelayReason")]
        public string? QueueDelayReason { get; set; }

        [JsonPropertyName("Servers")]
        public List<XivUpWorld>? Servers { get; set; }
    }

    public sealed class XivUpWorld
    {
        [JsonPropertyName("Name")]
        public string? Name { get; set; }

        [JsonPropertyName("Status")]
        public int Status { get; set; }

        [JsonPropertyName("creation_status")]
        public int CreationStatus { get; set; }

        [JsonPropertyName("creation_category")]
        public int CreationCategory { get; set; }
    }

    public sealed class XivUpNews
    {
        [JsonPropertyName("ShowNews")]
        public bool ShowNews { get; set; }

        [JsonPropertyName("News")]
        public List<string>? News { get; set; }

        [JsonPropertyName("ShowMessage")]
        public bool ShowMessage { get; set; }

        [JsonPropertyName("Message")]
        public List<string>? Message { get; set; }
    }

    /// <summary>
    /// 全局服务探针项（国际服 Login/Gate/Auth 服务状态）。
    /// </summary>
    public sealed record WorldServiceStatusItem(
        string Name,
        WorldRunState State,
        string? DetailText = null);

    /// <summary>
    /// 单个服务器归一化展示模型。
    /// </summary>
    public sealed record WorldStatusItem(
        string Name,
        string GroupName,
        string? RegionName,
        WorldRunState State,
        WorldTier Tier,
        bool? CanCreateCharacter,
        bool? CanTransferIn,
        bool? CanTransferOut);

    /// <summary>
    /// 单个大区（Data Center）归一化展示模型。
    /// </summary>
    public sealed record WorldStatusGroup(
        string Name,
        string? RegionName,
        string? MetricsText,
        bool HasQueueDelay,
        string? QueueDelayReason,
        IReadOnlyList<WorldStatusItem> Worlds)
    {
        public int TotalCount => Worlds.Count;
        public int OnlineCount => Worlds.Count(w => w.State == WorldRunState.Online);
        public int OfflineCount => Worlds.Count(w => w.State == WorldRunState.Offline);
        public int CreatableCount => Worlds.Count(w => w.CanCreateCharacter == true);
    }

    /// <summary>
    /// 官网说明框中的单行文本（保留小标题分段与高亮样式）。
    /// </summary>
    public sealed record WorldStatusPolicyLine(
        string Text,
        bool IsSubheading = false,
        bool IsHighlighted = false);

    /// <summary>
    /// 官网页面附带的说明分组（原样对应官网 infobox）。
    /// </summary>
    public sealed record WorldStatusPolicySection(
        string Title,
        IReadOnlyList<WorldStatusPolicyLine> Lines);

    /// <summary>
    /// 官网服务器状态页底部的原版提示与说明集合。
    /// </summary>
    public sealed record WorldStatusOfficialDescriptions(
        IReadOnlyList<string> Footnotes,
        IReadOnlyList<WorldStatusPolicySection> PolicySections);

    /// <summary>
    /// 完整的服务器状态快照。
    /// </summary>
    public sealed record WorldStatusSnapshot(
        WorldStatusSourceKind SourceKind,
        string BrowserUrl,
        DateTimeOffset FetchedAt,
        IReadOnlyList<WorldStatusGroup> Groups,
        IReadOnlyList<WorldServiceStatusItem> GlobalServices,
        IReadOnlyList<string> Announcements,
        IReadOnlyList<string> Footnotes,
        IReadOnlyList<WorldStatusPolicySection> PolicySections)
    {
        public int TotalWorldCount => Groups.Sum(g => g.TotalCount);
        public int OnlineWorldCount => Groups.Sum(g => g.OnlineCount);
        public int OfflineWorldCount => Groups.Sum(g => g.OfflineCount);
        public int CreatableWorldCount => Groups.Sum(g => g.CreatableCount);
        public bool SupportsTransferFlags => SourceKind == WorldStatusSourceKind.CnOfficial;
    }

    /// <summary>
    /// 服务器状态抓取与解析客户端（同时支持国服官网与国际服 is.xivup.com）。
    /// </summary>
    public static class WorldStatusClient
    {
        public const string CnBrowserUrl = "https://ff.web.sdo.com/web8/index.html#/servers";
        public const string GlobalBrowserUrl = "https://is.xivup.com/";

        private const string CnPageBaseUrl = "https://ff.web.sdo.com/web8/";
        private const string CnPageIndexUrl = "https://ff.web.sdo.com/web8/index.html";
        private const string CnApiUrl = "https://ff14act.web.sdo.com/api/serverStatus/getServerStatus";
        private const string GlobalApiUrl = "https://is.xivup.com/v2indexdata";
        private const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        private static readonly HttpClient SharedHttpClient = CreateHttpClient();
        private static readonly Regex ManifestScriptRegex = new(@"static/js/manifest\.[a-zA-Z0-9]+\.js", RegexOptions.Compiled);
        private static readonly Regex ServersChunkHashRegex = new(@"(?<![0-9])8:""([a-zA-Z0-9]+)""", RegexOptions.Compiled);
        private static readonly Regex VueTextCallRegex = new(@"_v\(""((?:\\.|[^""\\])*)""\)", RegexOptions.Compiled);
        private static readonly Regex InfoboxParagraphRegex = new(@"t\(""p"",(?:\{((?:[^{}]|\{[^{}]*\})*)\},)?\[(.*?)\]\)", RegexOptions.Compiled | RegexOptions.Singleline);

        private static readonly object OfficialDescriptionsCacheLock = new();
        private static WorldStatusOfficialDescriptions? _cachedCnOfficialDescriptions;

        // 官网页面（https://ff.web.sdo.com/web8/index.html#/servers）原版说明的离线兜底副本，
        // 仅在无法动态读取官网静态页面脚本时使用，逐字保持与官网一致。
        private static readonly WorldStatusOfficialDescriptions FallbackCnOfficialDescriptions = new(
            Footnotes:
            [
                "※可创建角色的服务器将根据服务器承载状态动态开启/关闭新角色创建。",
                "※ 特别优待代表此服务器为特别优待服务器，享受下方特别优待服务器奖励。",
                "※ 优待代表此服务器为优待服务器，享受下方优待服务器奖励。",
                "※ 每个正式账号最多可创建使用40个角色。",
                "※ 每个角色或雇员最多携带999,999,999金币，超出部分将废除。",
            ],
            PolicySections:
            [
                new WorldStatusPolicySection(
                    "在优待服务器创建新角色的奖励",
                    [
                        new WorldStatusPolicyLine("取得的经验值增加100%（等级89之前有效）赠送10枚白银陆行鸟羽毛（可用于交换中低等级装备）。"),
                    ]),
                new WorldStatusPolicySection(
                    "在特别优待服务器创建新角色的奖励",
                    [
                        new WorldStatusPolicyLine("《创建新角色时给与的奖励》", IsSubheading: true),
                        new WorldStatusPolicyLine("取得的经验值增加100%（等级89之前有效）赠送10枚白银陆行鸟羽毛（可用于交换中低等级装备）。"),
                        new WorldStatusPolicyLine("《任意职业达到30级后给与的奖励》", IsSubheading: true),
                        new WorldStatusPolicyLine("①准备金100万金币"),
                        new WorldStatusPolicyLine("※每个大区仅限获得1次100万金币，且仅限正式账号"),
                        new WorldStatusPolicyLine("※特别优待服务器会在服务器选择界面显示★的标记"),
                    ]),
                new WorldStatusPolicySection(
                    "转入特别优待服务器时的限时奖励",
                    [
                        new WorldStatusPolicyLine("※奖励持续时间会根据情况做出调整。"),
                        new WorldStatusPolicyLine("《使用转移服务时给与的奖励》", IsSubheading: true),
                        new WorldStatusPolicyLine("赠送10枚黄金陆行鸟羽毛（会直接添加到背包中，请申请转服前确保背包内有足够剩余空间）。"),
                        new WorldStatusPolicyLine("向特别优待服务器转服时将会获得90天的「取得的经验值增加100%（等级89之前有效）」的转服奖励。"),
                        new WorldStatusPolicyLine("《当转服角色拥有个人房屋或者公寓时》", IsSubheading: true),
                        new WorldStatusPolicyLine("-个人房屋"),
                        new WorldStatusPolicyLine("全额返还购入时的土地价格。转服将导致家具及庭具的损坏，故额外给予300万金币补偿。"),
                        new WorldStatusPolicyLine("-公寓"),
                        new WorldStatusPolicyLine("全额返还购入价格的50万金币。转服将导致家具的损坏，故额外给予50万金币补偿。"),
                        new WorldStatusPolicyLine("※若在转服前，放弃土地所有权，将无法获得房屋类补偿"),
                        new WorldStatusPolicyLine("※上述补偿金与玩家自身的金币总和超出999,999,999时，将废除超出部分"),
                        new WorldStatusPolicyLine("※转服费用与该限时奖励政策无关，具体费用请以实际转服时为准。", IsHighlighted: true),
                    ]),
            ]);

        /// <summary>
        /// 返回当前语言对应的服务器状态网页地址。
        /// </summary>
        public static string GetBrowserUrl(ClientLanguage language) =>
            language == ClientLanguage.ChineseSimplified ? CnBrowserUrl : GlobalBrowserUrl;

        /// <summary>
        /// 拉取并解析当前语言对应的实时服务器状态。
        /// </summary>
        public static Task<WorldStatusSnapshot> FetchAsync(
            ClientLanguage language,
            CancellationToken cancellationToken = default)
        {
            return language == ClientLanguage.ChineseSimplified
                ? FetchCnOfficialAsync(cancellationToken)
                : FetchXivUpGlobalAsync(cancellationToken);
        }

        private static async Task<WorldStatusSnapshot> FetchCnOfficialAsync(CancellationToken cancellationToken)
        {
            // 并行拉取实时服务器接口与官网页面原版说明（后者按会话缓存，失败时平滑降级为内置原版文案）
            var statusTask = FetchCnStatusJsonAsync(cancellationToken);
            var descriptionsTask = TryFetchCnOfficialDescriptionsAsync(cancellationToken);

            var json = await statusTask.ConfigureAwait(false);
            var descriptions = await descriptionsTask.ConfigureAwait(false) ?? FallbackCnOfficialDescriptions;

            return ParseCnServerStatusJson(json, DateTimeOffset.Now, descriptions);
        }

        private static async Task<string> FetchCnStatusJsonAsync(CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, CnApiUrl);
            request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            request.Headers.TryAddWithoutValidation("Referer", "https://ff.web.sdo.com/");
            request.Headers.TryAddWithoutValidation("Origin", "https://ff.web.sdo.com");
            request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");

            using var response = await SharedHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"官网服务器状态接口响应异常（HTTP {(int)response.StatusCode}），请稍后重试或在浏览器打开。");
            }

            var rawBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            return Encoding.UTF8.GetString(rawBytes).TrimStart('\uFEFF');
        }

        private static async Task<WorldStatusOfficialDescriptions?> TryFetchCnOfficialDescriptionsAsync(CancellationToken cancellationToken)
        {
            lock (OfficialDescriptionsCacheLock)
            {
                if (_cachedCnOfficialDescriptions != null)
                    return _cachedCnOfficialDescriptions;
            }

            try
            {
                var indexHtml = await GetTextBestEffortAsync(CnPageIndexUrl, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(indexHtml))
                    return null;

                var manifestMatch = ManifestScriptRegex.Match(indexHtml);
                if (!manifestMatch.Success)
                    return null;

                var manifestJs = await GetTextBestEffortAsync(CnPageBaseUrl + manifestMatch.Value, cancellationToken)
                    .ConfigureAwait(false);
                if (string.IsNullOrEmpty(manifestJs))
                    return null;

                var chunkHashMatch = ServersChunkHashRegex.Match(manifestJs);
                if (!chunkHashMatch.Success)
                    return null;

                var chunkUrl = $"{CnPageBaseUrl}static/js/8.{chunkHashMatch.Groups[1].Value}.js";
                var chunkJs = await GetTextBestEffortAsync(chunkUrl, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(chunkJs))
                    return null;

                var parsed = ParseCnOfficialDescriptionsFromChunkJs(chunkJs);
                if (parsed == null)
                    return null;

                lock (OfficialDescriptionsCacheLock)
                {
                    _cachedCnOfficialDescriptions = parsed;
                }

                return parsed;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 静态页脚本解析失败不应阻断服务器实时状态展示
                return null;
            }
        }

        private static async Task<string?> GetTextBestEffortAsync(string url, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            request.Headers.TryAddWithoutValidation("Referer", CnPageIndexUrl);

            using var response = await SharedHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        }

        /// <summary>
        /// 从国服官网服务器状态页静态脚本（chunk 8）中提取原版底部说明与奖励文案。
        /// </summary>
        public static WorldStatusOfficialDescriptions? ParseCnOfficialDescriptionsFromChunkJs(string chunkJs)
        {
            if (string.IsNullOrWhiteSpace(chunkJs))
                return null;

            var arrayStart = chunkJs.IndexOf("c=[", StringComparison.Ordinal);
            if (arrayStart < 0)
                return null;

            var arrayEnd = chunkJs.IndexOf("],g={render", arrayStart, StringComparison.Ordinal);
            if (arrayEnd < 0)
                arrayEnd = chunkJs.IndexOf("],", arrayStart, StringComparison.Ordinal);
            if (arrayEnd <= arrayStart)
                return null;

            var staticFnsBlock = chunkJs.Substring(arrayStart + 3, arrayEnd - (arrayStart + 3));
            var fnSegments = staticFnsBlock.Split(new[] { "function(){" }, StringSplitOptions.RemoveEmptyEntries);

            var footnotes = new List<string>();
            var sections = new List<WorldStatusPolicySection>();

            foreach (var segment in fnSegments)
            {
                if (segment.Contains(@"staticClass:""tplis", StringComparison.Ordinal))
                {
                    ExtractTplisFootnotes(segment, footnotes);
                }
                else if (segment.Contains(@"staticClass:""infobox""", StringComparison.Ordinal))
                {
                    var section = ExtractInfoboxSection(segment);
                    if (section != null)
                        sections.Add(section);
                }
            }

            if (footnotes.Count == 0 && sections.Count == 0)
                return null;

            return new WorldStatusOfficialDescriptions(footnotes, sections);
        }

        private static void ExtractTplisFootnotes(string segment, List<string> target)
        {
            // 一个 staticRenderFn 内可能嵌套多个 staticClass:"tplis" 的 div，按该标记切分即可逐行提取
            var parts = segment.Split(new[] { @"staticClass:""tplis" }, StringSplitOptions.None);
            for (var i = 1; i < parts.Length; i++)
            {
                var sb = new StringBuilder();
                foreach (Match match in VueTextCallRegex.Matches(parts[i]))
                {
                    var text = UnescapeJsString(match.Groups[1].Value);
                    if (!string.IsNullOrEmpty(text))
                        sb.Append(text);
                }

                var line = NormalizeSingleLine(sb.ToString());
                if (!string.IsNullOrEmpty(line))
                    target.Add(line);
            }
        }

        private static WorldStatusPolicySection? ExtractInfoboxSection(string segment)
        {
            var titleIdx = segment.IndexOf(@"staticClass:""title""", StringComparison.Ordinal);
            if (titleIdx < 0)
                return null;

            var firstPIdx = segment.IndexOf(@"t(""p""", titleIdx, StringComparison.Ordinal);
            if (firstPIdx < 0)
                return null;

            var titleSlice = segment.Substring(titleIdx, firstPIdx - titleIdx);
            var titleMatch = VueTextCallRegex.Match(titleSlice);
            if (!titleMatch.Success)
                return null;

            var title = NormalizeSingleLine(UnescapeJsString(titleMatch.Groups[1].Value));
            if (string.IsNullOrEmpty(title))
                return null;

            var lines = new List<WorldStatusPolicyLine>();
            var bodySlice = segment.Substring(firstPIdx);
            foreach (Match pMatch in InfoboxParagraphRegex.Matches(bodySlice))
            {
                var attrs = pMatch.Groups[1].Value;
                var children = pMatch.Groups[2].Value;
                var sb = new StringBuilder();
                foreach (Match textMatch in VueTextCallRegex.Matches(children))
                {
                    sb.Append(UnescapeJsString(textMatch.Groups[1].Value));
                }

                var text = NormalizeSingleLine(sb.ToString());
                if (string.IsNullOrEmpty(text))
                    continue;

                var isHighlighted = attrs.Contains("#f88407", StringComparison.OrdinalIgnoreCase);
                var isSubheading = text.StartsWith("《", StringComparison.Ordinal) && text.EndsWith("》", StringComparison.Ordinal);
                lines.Add(new WorldStatusPolicyLine(text, isSubheading, isHighlighted));
            }

            return lines.Count > 0 ? new WorldStatusPolicySection(title, lines) : null;
        }

        private static string UnescapeJsString(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            var sb = new StringBuilder(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                var ch = raw[i];
                if (ch == '\\' && i + 1 < raw.Length)
                {
                    var next = raw[++i];
                    switch (next)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case '"': sb.Append('"'); break;
                        case '\'': sb.Append('\''); break;
                        case '\\': sb.Append('\\'); break;
                        case 'u' when i + 4 < raw.Length
                            && int.TryParse(raw.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code):
                            sb.Append((char)code);
                            i += 4;
                            break;
                        default:
                            sb.Append(next);
                            break;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        private static string NormalizeSingleLine(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            return raw.Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        }

        private static async Task<WorldStatusSnapshot> FetchXivUpGlobalAsync(CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, GlobalApiUrl);
            request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            request.Headers.TryAddWithoutValidation("Referer", GlobalBrowserUrl);

            using var response = await SharedHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"is.xivup.com 接口响应异常（HTTP {(int)response.StatusCode}），请稍后重试或在浏览器打开。");
            }

            var rawBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            var json = Encoding.UTF8.GetString(rawBytes).TrimStart('\uFEFF');
            return ParseXivUpStatusJson(json, DateTimeOffset.Now);
        }

        /// <summary>
        /// 解析国服官网服务器状态接口 JSON。
        /// </summary>
        public static WorldStatusSnapshot ParseCnServerStatusJson(
            string json,
            DateTimeOffset fetchedAt,
            WorldStatusOfficialDescriptions? descriptions = null)
        {
            if (string.IsNullOrWhiteSpace(json) || json.TrimStart().StartsWith('<'))
            {
                throw new InvalidOperationException(
                    "官网服务器状态接口返回了非 JSON 内容（可能触发站点校验），请稍后重试或在浏览器打开。");
            }

            SdoServerStatusResponse? payload;
            try
            {
                payload = JsonSerializer.Deserialize(json, CommonJsonContext.Default.SdoServerStatusResponse);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException("官网服务器状态数据格式异常，请稍后重试或在浏览器打开。", ex);
            }

            if (payload == null || !payload.IsSuccess || payload.Data == null)
            {
                var detail = string.IsNullOrWhiteSpace(payload?.ErrorMessage) ? "接口返回失败" : payload!.ErrorMessage!;
                throw new InvalidOperationException($"读取服务器状态失败：{detail}");
            }

            var groups = new List<WorldStatusGroup>();
            foreach (var area in payload.Data)
            {
                var areaName = area.AreaName?.Trim();
                if (string.IsNullOrWhiteSpace(areaName) || area.Group == null)
                    continue;

                var worlds = new List<WorldStatusItem>();
                foreach (var entry in area.Group)
                {
                    if (entry.IsPlaceholder)
                        continue;

                    var worldName = entry.Name?.Trim();
                    if (string.IsNullOrWhiteSpace(worldName))
                        continue;

                    var tier = entry.IsNew
                        ? WorldTier.SpecialPreferred
                        : entry.IsPreferred
                            ? WorldTier.Preferred
                            : entry.IsBusy
                                ? WorldTier.Congested
                                : WorldTier.Standard;

                    worlds.Add(new WorldStatusItem(
                        Name: worldName,
                        GroupName: areaName,
                        RegionName: null,
                        State: entry.Running ? WorldRunState.Online : WorldRunState.Offline,
                        Tier: tier,
                        CanCreateCharacter: entry.CanCreate,
                        CanTransferIn: entry.CanTransferIn,
                        CanTransferOut: entry.CanTransferOut));
                }

                if (worlds.Count > 0)
                {
                    groups.Add(new WorldStatusGroup(
                        Name: areaName,
                        RegionName: null,
                        MetricsText: null,
                        HasQueueDelay: false,
                        QueueDelayReason: null,
                        Worlds: worlds));
                }
            }

            if (groups.Count == 0)
                throw new InvalidOperationException("官网未返回任何服务器状态数据，请稍后重试或在浏览器打开。");

            var effectiveDescriptions = descriptions ?? FallbackCnOfficialDescriptions;

            return new WorldStatusSnapshot(
                SourceKind: WorldStatusSourceKind.CnOfficial,
                BrowserUrl: CnBrowserUrl,
                FetchedAt: fetchedAt,
                Groups: groups,
                GlobalServices: Array.Empty<WorldServiceStatusItem>(),
                Announcements: Array.Empty<string>(),
                Footnotes: effectiveDescriptions.Footnotes,
                PolicySections: effectiveDescriptions.PolicySections);
        }

        /// <summary>
        /// 解析国际服 is.xivup.com/v2indexdata JSON。
        /// </summary>
        public static WorldStatusSnapshot ParseXivUpStatusJson(string json, DateTimeOffset fetchedAt)
        {
            if (string.IsNullOrWhiteSpace(json) || json.TrimStart().StartsWith('<'))
            {
                throw new InvalidOperationException(
                    "is.xivup.com 返回了非 JSON 内容，请稍后重试或在浏览器打开。");
            }

            XivUpStatusResponse? payload;
            try
            {
                payload = JsonSerializer.Deserialize(json, CommonJsonContext.Default.XivUpStatusResponse);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException("is.xivup.com 服务器状态数据格式异常，请稍后重试或在浏览器打开。", ex);
            }

            if (payload == null)
                throw new InvalidOperationException("未能读取 is.xivup.com 服务器状态数据。");

            var effectiveFetchedAt = payload.Header?.PageGenerationTime > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(payload.Header.PageGenerationTime).ToLocalTime()
                : fetchedAt;

            var globalServices = new List<WorldServiceStatusItem>();
            if (payload.Global != null)
            {
                globalServices.Add(new WorldServiceStatusItem("Login Server", MapXivUpState(payload.Global.LoginServerStatus)));
                globalServices.Add(new WorldServiceStatusItem("Gate Server", MapXivUpState(payload.Global.GateServerStatus)));
            }

            if (payload.LoginProbe != null)
            {
                var latency = payload.LoginProbe.LatencyMs > 0
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0}ms", payload.LoginProbe.LatencyMs)
                    : null;
                globalServices.Add(new WorldServiceStatusItem(
                    "Auth Probe",
                    payload.LoginProbe.Available ? WorldRunState.Online : WorldRunState.Offline,
                    latency));
            }

            var announcements = new List<string>();
            if (payload.News != null)
            {
                if (payload.News.ShowMessage && payload.News.Message != null)
                    announcements.AddRange(payload.News.Message.Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()));
                if (payload.News.ShowNews && payload.News.News != null)
                    announcements.AddRange(payload.News.News.Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()));
            }

            var groups = new List<WorldStatusGroup>();
            AppendXivUpRegion(groups, "North America", payload.NARegion);
            AppendXivUpRegion(groups, "Europe", payload.EURegion);
            AppendXivUpRegion(groups, "Japan", payload.JPRegion);
            AppendXivUpRegion(groups, "Oceania", payload.AURegion);

            if (groups.Count == 0)
                throw new InvalidOperationException("is.xivup.com 未返回任何大区状态数据，请稍后重试或在浏览器打开。");

            return new WorldStatusSnapshot(
                SourceKind: WorldStatusSourceKind.XivUpGlobal,
                BrowserUrl: GlobalBrowserUrl,
                FetchedAt: effectiveFetchedAt,
                Groups: groups,
                GlobalServices: globalServices,
                Announcements: announcements,
                Footnotes: Array.Empty<string>(),
                PolicySections: Array.Empty<WorldStatusPolicySection>());
        }

        private static void AppendXivUpRegion(List<WorldStatusGroup> target, string regionName, XivUpRegion? region)
        {
            if (region?.DCs == null)
                return;

            foreach (var dc in region.DCs)
            {
                var dcName = dc.Name?.Trim();
                if (string.IsNullOrWhiteSpace(dcName) || dc.Servers == null)
                    continue;

                var worlds = new List<WorldStatusItem>();
                foreach (var world in dc.Servers)
                {
                    var worldName = world.Name?.Trim();
                    if (string.IsNullOrWhiteSpace(worldName))
                        continue;

                    var tier = world.CreationCategory switch
                    {
                        2 => WorldTier.Congested,
                        3 => WorldTier.SpecialPreferred,
                        4 => WorldTier.Preferred,
                        _ => WorldTier.Standard,
                    };

                    bool? canCreate = world.CreationStatus switch
                    {
                        1 => true,
                        2 => false,
                        _ => null,
                    };

                    worlds.Add(new WorldStatusItem(
                        Name: worldName,
                        GroupName: dcName,
                        RegionName: regionName,
                        State: MapXivUpState(world.Status),
                        Tier: tier,
                        CanCreateCharacter: canCreate,
                        CanTransferIn: null,
                        CanTransferOut: null));
                }

                if (worlds.Count == 0)
                    continue;

                var metricsParts = new List<string>(3);
                if (dc.LobbyPing > 0)
                    metricsParts.Add($"大厅 {dc.LobbyPing}ms");
                if (dc.ServersPing > 0)
                    metricsParts.Add($"节点 {dc.ServersPing}ms");
                if (dc.PacketLoss > 0)
                    metricsParts.Add($"丢包 {dc.PacketLoss}%");

                target.Add(new WorldStatusGroup(
                    Name: dcName,
                    RegionName: regionName,
                    MetricsText: metricsParts.Count > 0 ? string.Join(" · ", metricsParts) : null,
                    HasQueueDelay: dc.QueueDelay,
                    QueueDelayReason: string.IsNullOrWhiteSpace(dc.QueueDelayReason) ? null : dc.QueueDelayReason.Trim(),
                    Worlds: worlds));
            }
        }

        private static WorldRunState MapXivUpState(int rawStatus) => rawStatus switch
        {
            4 => WorldRunState.Online,
            2 => WorldRunState.Degraded,
            1 or 3 => WorldRunState.Offline,
            _ => WorldRunState.Unknown,
        };

        private static HttpClient CreateHttpClient()
        {
            var handler = PlatformHelpers.CreateGameHttpHandler(new CookieContainer());
            return new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(15),
            };
        }
    }
}
