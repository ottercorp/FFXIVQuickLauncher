#nullable enable

using System;
using System.Globalization;
using System.Web;

namespace XIVLauncher.Common.Game
{
    /// <summary>
    /// 识别并规范化最终幻想14国服官网新闻详情链接。
    /// 支持 web8 规范格式（https://ff.web.sdo.com/web8/index.html#/newstab/newscont/{news_id}）
    /// 以及轮播图接口仍常返回的 web7 跳转格式（https://ff.web.sdo.com/web7/news/news.html?id={news_id}）。
    /// </summary>
    public static class OfficialNewsUrl
    {
        private const string Web8NewsFragmentPrefix = "/newstab/newscont/";

        /// <summary>
        /// 构造指定新闻 ID 对应的官网规范详情地址。
        /// </summary>
        public static string BuildCanonicalUrl(string newsId)
        {
            if (string.IsNullOrWhiteSpace(newsId))
                throw new ArgumentException("新闻 ID 不能为空。", nameof(newsId));

            return $"https://ff.web.sdo.com/web8/index.html#/newstab/newscont/{newsId.Trim()}";
        }

        /// <summary>
        /// 判断给定 URL 是否指向官网新闻详情页，并在匹配时提取纯数字 news_id。
        /// 非官网新闻链接（如专题活动页、商城页、客服页等）返回 false，由调用方交由外部浏览器打开。
        /// </summary>
        public static bool TryExtractNewsId(string? url, out string newsId)
        {
            newsId = string.Empty;
            if (string.IsNullOrWhiteSpace(url))
                return false;

            var trimmed = url.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
                return false;

            if (!IsHttpScheme(uri.Scheme) || !IsOfficialNewsHost(uri.Host))
                return false;

            if (TryExtractFromWeb8Fragment(uri, out newsId))
                return true;

            if (TryExtractFromWeb7Query(uri, out newsId))
                return true;

            return false;
        }

        private static bool IsHttpScheme(string scheme) =>
            string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

        private static bool IsOfficialNewsHost(string host) =>
            string.Equals(host, "ff.web.sdo.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "ff.sdo.com", StringComparison.OrdinalIgnoreCase);

        private static bool TryExtractFromWeb8Fragment(Uri uri, out string newsId)
        {
            newsId = string.Empty;

            var path = uri.AbsolutePath.TrimEnd('/');
            if (!string.Equals(path, "/web8/index.html", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(path, "/web8", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var fragment = uri.Fragment;
            if (string.IsNullOrWhiteSpace(fragment))
                return false;

            if (fragment.StartsWith('#'))
                fragment = fragment[1..];

            var queryIndex = fragment.IndexOf('?');
            if (queryIndex >= 0)
                fragment = fragment[..queryIndex];

            if (!fragment.StartsWith(Web8NewsFragmentPrefix, StringComparison.OrdinalIgnoreCase))
                return false;

            var candidate = fragment[Web8NewsFragmentPrefix.Length..].Trim('/');
            return TryValidateNumericId(candidate, out newsId);
        }

        private static bool TryExtractFromWeb7Query(Uri uri, out string newsId)
        {
            newsId = string.Empty;

            var path = uri.AbsolutePath;
            if (!string.Equals(path, "/web7/news/news.html", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(path, "/web7/mobile/news.html", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(uri.Query))
                return false;

            var query = HttpUtility.ParseQueryString(uri.Query);
            var candidate = query["id"] ?? query["ID"] ?? query["Id"];
            return TryValidateNumericId(candidate, out newsId);
        }

        private static bool TryValidateNumericId(string? candidate, out string newsId)
        {
            newsId = string.Empty;
            if (string.IsNullOrWhiteSpace(candidate))
                return false;

            var trimmed = candidate.Trim();
            foreach (var ch in trimmed)
            {
                if (ch is < '0' or > '9')
                    return false;
            }

            // 确认能解析为正整数，避免全 0 或溢出异常 ID
            if (!long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
                return false;

            newsId = trimmed;
            return true;
        }
    }
}
