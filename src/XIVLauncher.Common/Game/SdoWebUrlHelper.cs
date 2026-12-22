#nullable enable

using System;
using System.Collections.Generic;
using System.Text;

namespace XIVLauncher.Common.Game
{
    /// <summary>
    /// 盛趣（SDO）外部网页免登链接构建辅助工具。
    /// </summary>
    public static class SdoWebUrlHelper
    {
        /// <summary>
        /// FFXIV 游戏及通用活动页应用 ID（ff.web.sdo.com / actff1.web.sdo.com / ff14bjz.sdo.com）。
        /// </summary>
        public const int GameAppId = 100001900;

        /// <summary>
        /// 盛趣充值中心与领奖中心应用 ID（pay.sdo.com / ffpay.sdo.com）。
        /// </summary>
        public const int PaymentAppId = 211;

        /// <summary>
        /// 盛趣道具商城应用 ID（qu.sdo.com）。
        /// </summary>
        public const int ShoppingAppId = 6666;

        /// <summary>
        /// 石之家社区应用 ID（ff14risingstones.web.sdo.com）。
        /// </summary>
        public const int RisingStonesAppId = 6788;

        /// <summary>
        /// 根据目标盛趣网页域名解析对应的 CAS 应用 ID；若调用方或远程 JSON 显式指定了 appId 则优先采用。
        /// </summary>
        public static int ResolveWebAppId(string? url, int? explicitAppId = null)
        {
            if (explicitAppId is > 0)
                return explicitAppId.Value;

            if (!string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            {
                var host = uri.Host;
                if (host.Equals("pay.sdo.com", StringComparison.OrdinalIgnoreCase)
                    || host.Equals("ffpay.sdo.com", StringComparison.OrdinalIgnoreCase))
                {
                    return PaymentAppId;
                }

                if (host.Equals("qu.sdo.com", StringComparison.OrdinalIgnoreCase))
                {
                    return ShoppingAppId;
                }

                if (host.Equals("ff14risingstones.web.sdo.com", StringComparison.OrdinalIgnoreCase)
                    || host.Equals("apiff14risingstones.web.sdo.com", StringComparison.OrdinalIgnoreCase))
                {
                    return RisingStonesAppId;
                }
            }

            return GameAppId;
        }

        /// <summary>
        /// 判断目标网址是否属于 HTTPS 盛趣域名（https://sdo.com 或 https://*.sdo.com），
        /// 既避免将登录票据泄露给第三方站点，也避免通过明文 HTTP 传输票据。
        /// </summary>
        public static bool ShouldAttachSdoTicket(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
                return false;

            if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                return false;

            var host = uri.Host;
            return host.Equals("sdo.com", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".sdo.com", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 将 ticket 参数安全写入目标 URL 的查询参数中（如已存在 ticket 参数则替换为最新值），
        /// 同时完整保留原有查询参数顺序与 #fragment 锚点。
        /// 石之家入口不读取落地页 URL 中的 ticket，需通过 GHome/login 消费 ticket 并写入登录 Cookie。
        /// </summary>
        public static string AppendTicketQueryParam(string url, string ticket)
        {
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(ticket))
                return url;

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
                return url;

            if (uri.Host.Equals("ff14risingstones.web.sdo.com", StringComparison.OrdinalIgnoreCase))
            {
                var redirectUrl = Uri.EscapeDataString(uri.AbsoluteUri);
                var encodedTicket = Uri.EscapeDataString(ticket.Trim());
                return $"https://apiff14risingstones.web.sdo.com/api/home/GHome/login?redirectUrl={redirectUrl}&ticket={encodedTicket}";
            }

            var builder = new UriBuilder(uri);
            var rawQuery = builder.Query;
            if (rawQuery.StartsWith("?", StringComparison.Ordinal))
                rawQuery = rawQuery.Substring(1);

            var preservedParams = new List<string>();
            if (!string.IsNullOrEmpty(rawQuery))
            {
                var segments = rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries);
                foreach (var segment in segments)
                {
                    var eqIndex = segment.IndexOf('=');
                    var key = eqIndex >= 0 ? segment.Substring(0, eqIndex) : segment;
                    if (key.Equals("ticket", StringComparison.OrdinalIgnoreCase))
                        continue;

                    preservedParams.Add(segment);
                }
            }

            preservedParams.Add($"ticket={Uri.EscapeDataString(ticket.Trim())}");

            var sb = new StringBuilder();
            for (var i = 0; i < preservedParams.Count; i++)
            {
                if (i > 0)
                    sb.Append('&');
                sb.Append(preservedParams[i]);
            }

            builder.Query = sb.ToString();

            // 省略默认端口（https:443 / http:80），避免输出 https://qu.sdo.com:443/...
            if ((builder.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) && builder.Port == 443)
                || (builder.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) && builder.Port == 80))
            {
                builder.Port = -1;
            }

            return builder.Uri.AbsoluteUri;
        }
    }
}
