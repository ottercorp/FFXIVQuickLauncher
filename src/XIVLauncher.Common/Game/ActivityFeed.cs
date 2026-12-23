#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using XIVLauncher.Common.Serialization;

namespace XIVLauncher.Common.Game
{
    /// <summary>
    /// 远程“当前活动”JSON 根节点协议约定。
    /// </summary>
    public sealed class ActivityFeedPayload
    {
        /// <summary>
        /// 协议版本号（当前为 1，预留后续扩展）。
        /// </summary>
        [JsonPropertyName("version")]
        public int Version { get; set; } = 1;

        /// <summary>
        /// 判定“即将结束”的剩余天数阈值（默认 3 天，即剩余不足 72 小时归入“即将结束”）。
        /// </summary>
        [JsonPropertyName("endingSoonDays")]
        public int? EndingSoonDays { get; set; }

        /// <summary>
        /// 活动列表。
        /// </summary>
        [JsonPropertyName("events")]
        public List<ActivityEventItem>? Events { get; set; }
    }

    /// <summary>
    /// 远程 JSON 中的单条活动记录。
    /// </summary>
    public sealed class ActivityEventItem
    {
        /// <summary>
        /// 活动标题（必填）。
        /// </summary>
        [JsonPropertyName("title")]
        public string? Title { get; set; }

        /// <summary>
        /// 活动详情页完整网址（必填，仅支持 http/https）。
        /// </summary>
        [JsonPropertyName("url")]
        public string? Url { get; set; }

        /// <summary>
        /// 活动开始时间（必填，推荐 ISO 8601 带时区格式如 2026-05-01T14:00:00+08:00；缺省时区默认按北京时间 UTC+8 解析）。
        /// </summary>
        [JsonPropertyName("startTime")]
        public string? StartTime { get; set; }

        /// <summary>
        /// 活动结束时间（可选；为空表示长期进行，开始后归入“正在进行”）。
        /// </summary>
        [JsonPropertyName("endTime")]
        public string? EndTime { get; set; }

        /// <summary>
        /// 可选的盛趣网页应用 ID（不填时客户端根据目标域名自动识别，例如 pay.sdo.com=211、qu.sdo.com=6666、常规活动页=100001900）。
        /// </summary>
        [JsonPropertyName("appId")]
        public int? AppId { get; set; }
    }

    /// <summary>
    /// 客户端计算后的活动分组类型，展示顺序固定为：即将结束 -> 正在进行 -> 即将开始。
    /// </summary>
    public enum ActivityGroupKind
    {
        EndingSoon = 0,
        Ongoing = 1,
        Upcoming = 2,
    }

    /// <summary>
    /// 经过客户端校验、时间计算与分组后的单条可展示活动项。
    /// </summary>
    public sealed class ClassifiedActivityEvent
    {
        public ClassifiedActivityEvent(
            string title,
            string url,
            DateTimeOffset startTimeUtc,
            DateTimeOffset? endTimeUtc,
            ActivityGroupKind group,
            string timeHintText,
            string dateRangeText,
            int? appId = null)
        {
            Title = title;
            Url = url;
            StartTimeUtc = startTimeUtc;
            EndTimeUtc = endTimeUtc;
            Group = group;
            TimeHintText = timeHintText;
            DateRangeText = dateRangeText;
            AppId = appId;
        }

        public string Title { get; }
        public string Url { get; }
        public DateTimeOffset StartTimeUtc { get; }
        public DateTimeOffset? EndTimeUtc { get; }
        public ActivityGroupKind Group { get; }
        public int? AppId { get; }

        /// <summary>
        /// 右侧简洁时间提示（如“剩余 2 天”、“剩余 15 天”、“长期进行”、“3 天后”）。
        /// </summary>
        public string TimeHintText { get; }

        /// <summary>
        /// 完整起止时间区间文案，供 Tooltip 或辅助说明展示。
        /// </summary>
        public string DateRangeText { get; }
    }

    /// <summary>
    /// 按【即将结束 — 正在进行 — 即将开始】分组后的活动快照。
    /// </summary>
    public sealed class ActivityFeedSnapshot
    {
        public static readonly ActivityFeedSnapshot Empty = new(
            Array.Empty<ClassifiedActivityEvent>(),
            Array.Empty<ClassifiedActivityEvent>(),
            Array.Empty<ClassifiedActivityEvent>());

        public ActivityFeedSnapshot(
            IReadOnlyList<ClassifiedActivityEvent> endingSoon,
            IReadOnlyList<ClassifiedActivityEvent> ongoing,
            IReadOnlyList<ClassifiedActivityEvent> upcoming)
        {
            EndingSoon = endingSoon;
            Ongoing = ongoing;
            Upcoming = upcoming;
        }

        public IReadOnlyList<ClassifiedActivityEvent> EndingSoon { get; }
        public IReadOnlyList<ClassifiedActivityEvent> Ongoing { get; }
        public IReadOnlyList<ClassifiedActivityEvent> Upcoming { get; }
        public int TotalCount => EndingSoon.Count + Ongoing.Count + Upcoming.Count;
    }

    /// <summary>
    /// 远程活动 JSON 解析与分组计算器（纯函数，便于单元测试覆盖与 NativeAOT 序列化）。
    /// </summary>
    public static class ActivityFeedClassifier
    {
        public const int DefaultEndingSoonDays = 3;
        private static readonly TimeSpan ChinaTimeOffset = TimeSpan.FromHours(8);

        /// <summary>
        /// 解析远程活动 JSON 为原始条目与“即将结束”阈值窗口，便于缓存后重复按时间分类而避免重复反序列化。
        /// </summary>
        public static (List<ActivityEventItem>? Items, TimeSpan EndingSoonWindow) ParsePayload(string json)
        {
            var defaultWindow = TimeSpan.FromDays(DefaultEndingSoonDays);
            if (string.IsNullOrWhiteSpace(json))
                return (null, defaultWindow);

            var trimmed = json.TrimStart('\uFEFF').TrimStart();
            if (string.IsNullOrEmpty(trimmed))
                return (null, defaultWindow);

            int endingSoonDays = DefaultEndingSoonDays;
            List<ActivityEventItem>? items;

            if (trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                items = JsonSerializer.Deserialize(trimmed, CommonJsonContext.Default.ListActivityEventItem);
            }
            else
            {
                var payload = JsonSerializer.Deserialize(trimmed, CommonJsonContext.Default.ActivityFeedPayload);
                if (payload?.EndingSoonDays is > 0 and <= 30)
                    endingSoonDays = payload.EndingSoonDays.Value;
                items = payload?.Events;
            }

            return (items, TimeSpan.FromDays(endingSoonDays));
        }

        /// <summary>
        /// 解析远程活动 JSON 并按当前时间分组为【即将结束 — 正在进行 — 即将开始】。
        /// 兼容标准对象格式 { "version": 1, "endingSoonDays": 3, "events": [...] } 与纯数组格式 [...]。
        /// </summary>
        public static ActivityFeedSnapshot ParseAndClassify(string json, DateTimeOffset nowUtc)
        {
            var (items, window) = ParsePayload(json);
            return Classify(items, nowUtc, window);
        }

        /// <summary>
        /// 将原始活动条目列表按给定基准时间与“即将结束”窗口完成过滤、分组与排序。
        /// </summary>
        public static ActivityFeedSnapshot Classify(
            IEnumerable<ActivityEventItem>? items,
            DateTimeOffset nowUtc,
            TimeSpan? endingSoonWindow = null)
        {
            if (items == null)
                return ActivityFeedSnapshot.Empty;

            var window = endingSoonWindow ?? TimeSpan.FromDays(DefaultEndingSoonDays);
            if (window <= TimeSpan.Zero)
                window = TimeSpan.FromDays(DefaultEndingSoonDays);

            var endingSoon = new List<ClassifiedActivityEvent>();
            var ongoing = new List<ClassifiedActivityEvent>();
            var upcoming = new List<ClassifiedActivityEvent>();

            foreach (var raw in items)
            {
                if (raw == null)
                    continue;

                var title = raw.Title?.Trim();
                var url = raw.Url?.Trim();
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url))
                    continue;

                if (!Uri.TryCreate(url, UriKind.Absolute, out var parsedUri)
                    || (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
                {
                    continue;
                }

                if (!TryParseEventTime(raw.StartTime, out var startUtc))
                    continue;

                DateTimeOffset? endUtc = null;
                if (!string.IsNullOrWhiteSpace(raw.EndTime))
                {
                    if (!TryParseEventTime(raw.EndTime, out var parsedEnd))
                        continue;

                    if (parsedEnd <= startUtc)
                        continue;

                    endUtc = parsedEnd;
                }

                // 已结束的活动不展示
                if (endUtc.HasValue && nowUtc >= endUtc.Value)
                    continue;

                var dateRangeText = FormatDateRange(startUtc, endUtc);

                var appId = raw.AppId is > 0 ? raw.AppId : null;

                if (nowUtc < startUtc)
                {
                    var hint = FormatUpcomingHint(startUtc, nowUtc);
                    upcoming.Add(new ClassifiedActivityEvent(title, url, startUtc, endUtc, ActivityGroupKind.Upcoming, hint, dateRangeText, appId));
                }
                else if (endUtc.HasValue && (endUtc.Value - nowUtc) <= window)
                {
                    var hint = FormatRemainingHint(endUtc.Value - nowUtc);
                    endingSoon.Add(new ClassifiedActivityEvent(title, url, startUtc, endUtc, ActivityGroupKind.EndingSoon, hint, dateRangeText, appId));
                }
                else
                {
                    var hint = FormatOngoingHint(endUtc, nowUtc);
                    ongoing.Add(new ClassifiedActivityEvent(title, url, startUtc, endUtc, ActivityGroupKind.Ongoing, hint, dateRangeText, appId));
                }
            }

            // 组内统一按剩余时间升序排列：即将结束/正在进行按截止剩余时间升序（长期活动排末尾），即将开始按距离开始时间升序
            endingSoon.Sort((a, b) => CompareByEndTimeThenStart(a, b));
            ongoing.Sort((a, b) => CompareByEndTimeThenStart(a, b));
            upcoming.Sort((a, b) => CompareByStartTimeThenEnd(a, b));

            return new ActivityFeedSnapshot(endingSoon, ongoing, upcoming);
        }

        private static int CompareByEndTimeThenStart(ClassifiedActivityEvent a, ClassifiedActivityEvent b)
        {
            if (a.EndTimeUtc.HasValue && b.EndTimeUtc.HasValue)
            {
                var endCmp = a.EndTimeUtc.Value.CompareTo(b.EndTimeUtc.Value);
                if (endCmp != 0)
                    return endCmp;
            }
            else if (a.EndTimeUtc.HasValue)
            {
                return -1;
            }
            else if (b.EndTimeUtc.HasValue)
            {
                return 1;
            }

            var startCmp = a.StartTimeUtc.CompareTo(b.StartTimeUtc);
            return startCmp != 0 ? startCmp : StringComparer.Ordinal.Compare(a.Title, b.Title);
        }

        private static int CompareByStartTimeThenEnd(ClassifiedActivityEvent a, ClassifiedActivityEvent b)
        {
            var startCmp = a.StartTimeUtc.CompareTo(b.StartTimeUtc);
            if (startCmp != 0)
                return startCmp;

            var endCmp = Nullable.Compare(a.EndTimeUtc, b.EndTimeUtc);
            return endCmp != 0 ? endCmp : StringComparer.Ordinal.Compare(a.Title, b.Title);
        }

        /// <summary>
        /// 解析活动时间字符串：若自带时区偏移（Z / +08:00 等）按原偏移转换 UTC；否则按北京时间 UTC+8 解析。
        /// </summary>
        public static bool TryParseEventTime(string? value, out DateTimeOffset utcTime)
        {
            utcTime = default;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            var text = value.Trim();

            // 显式携带时区信息时直接解析并转为 UTC
            if (HasExplicitTimeZone(text))
            {
                if (DateTimeOffset.TryParse(
                        text,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out var parsedWithOffset))
                {
                    utcTime = parsedWithOffset.ToUniversalTime();
                    return true;
                }

                return false;
            }

            // 未携带时区时统一按国服北京时间（UTC+8）解释
            if (DateTime.TryParse(
                    text,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var localChinaTime))
            {
                var unspecified = DateTime.SpecifyKind(localChinaTime, DateTimeKind.Unspecified);
                utcTime = new DateTimeOffset(unspecified, ChinaTimeOffset).ToUniversalTime();
                return true;
            }

            return false;
        }

        private static bool HasExplicitTimeZone(string text)
        {
            if (text.EndsWith("Z", StringComparison.OrdinalIgnoreCase))
                return true;

            // 检查时间分隔符（T 或空格）之后是否出现 +HH:mm / -HH:mm 偏移后缀
            var timeSeparatorIndex = Math.Max(text.IndexOf('T'), text.IndexOf(' '));
            if (timeSeparatorIndex < 0 || timeSeparatorIndex >= text.Length - 1)
                return false;

            var timePart = text.AsSpan(timeSeparatorIndex + 1);
            return timePart.IndexOf('+') >= 0 || timePart.IndexOf('-') >= 0;
        }

        private static string FormatRemainingHint(TimeSpan remaining)
        {
            if (remaining.TotalHours < 1.0)
                return "不足 1 小时";

            if (remaining.TotalHours < 24.0)
                return $"剩余 {Math.Max(1, (int)Math.Ceiling(remaining.TotalHours))} 小时";

            var days = (int)Math.Ceiling(remaining.TotalDays);
            return $"剩余 {days} 天";
        }

        private static string FormatOngoingHint(DateTimeOffset? endUtc, DateTimeOffset nowUtc)
        {
            if (!endUtc.HasValue)
                return "长期进行";

            return FormatRemainingHint(endUtc.Value - nowUtc);
        }

        private static string FormatUpcomingHint(DateTimeOffset startUtc, DateTimeOffset nowUtc)
        {
            var untilStart = startUtc - nowUtc;
            if (untilStart.TotalHours < 1.0)
                return "即将开始";

            if (untilStart.TotalHours < 24.0)
                return $"{Math.Max(1, (int)Math.Ceiling(untilStart.TotalHours))} 小时后";

            var days = (int)Math.Ceiling(untilStart.TotalDays);
            return $"{days} 天后";
        }

        private static string FormatDateRange(DateTimeOffset startUtc, DateTimeOffset? endUtc)
        {
            var startChina = startUtc.ToOffset(ChinaTimeOffset);
            if (!endUtc.HasValue)
                return $"{startChina:yyyy/MM/dd HH:mm} 起（长期）";

            var endChina = endUtc.Value.ToOffset(ChinaTimeOffset);
            return $"{startChina:yyyy/MM/dd HH:mm} - {endChina:yyyy/MM/dd HH:mm}";
        }
    }
}
