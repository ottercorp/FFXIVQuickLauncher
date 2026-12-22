#nullable enable

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Game
{
    /// <summary>
    /// 石之家 API 客户端：使用盛趣票据换取 ff14risingstones Cookie，并复用该登录态发起后续请求。
    /// </summary>
    public sealed class RisingStonesClient : IDisposable
    {
        public const string ProfilePageUrl = "https://ff14risingstones.web.sdo.com/pc/";
        public const string ApiBaseUrl = "https://apiff14risingstones.web.sdo.com/api/";
        public const string ImageAcceptHeader =
            "image/avif,image/webp,image/apng,image/svg+xml,image/*,*/*;q=0.8";

        private const string BrowserUserAgent =
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/159.0.0.0 Safari/537.36";

        private readonly CookieContainer _cookies;
        private readonly HttpClient _httpClient;

        private RisingStonesClient(CookieContainer cookies, HttpMessageHandler handler)
        {
            _cookies = cookies;
            _httpClient = new HttpClient(handler, disposeHandler: true)
            {
                Timeout = TimeSpan.FromSeconds(20),
            };
        }

        public static async Task<RisingStonesClient> LoginAsync(
            SdoAuthClient sdoAuth,
            string tgt,
            string guid,
            Func<CookieContainer, HttpMessageHandler>? handlerFactory = null,
            CancellationToken cancellationToken = default)
        {
            if (sdoAuth == null)
                throw new ArgumentNullException(nameof(sdoAuth));
            if (string.IsNullOrWhiteSpace(tgt))
                throw new ArgumentException("TGT cannot be empty.", nameof(tgt));
            if (string.IsNullOrWhiteSpace(guid))
                throw new ArgumentException("GUID cannot be empty.", nameof(guid));

            var ticket = await sdoAuth
                .GetWebServiceTicketAsync(tgt, guid, ProfilePageUrl, SdoWebUrlHelper.RisingStonesAppId, cancellationToken)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(ticket))
                throw new InvalidOperationException("未能获取石之家免登票据。");

            return await LoginWithTicketAsync(ticket, handlerFactory, cancellationToken).ConfigureAwait(false);
        }

        public static async Task<RisingStonesClient> LoginWithTicketAsync(
            string ticket,
            Func<CookieContainer, HttpMessageHandler>? handlerFactory = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(ticket))
                throw new ArgumentException("Ticket cannot be empty.", nameof(ticket));

            var cookies = new CookieContainer();
            var handler = handlerFactory != null ? handlerFactory(cookies) : CreateHttpHandler(cookies);
            var client = new RisingStonesClient(cookies, handler);
            try
            {
                await client.AuthenticateAsync(ticket, cancellationToken).ConfigureAwait(false);
                return client;
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        /// <summary>
        /// 使用当前已登录 Cookie 请求石之家 API。路径可相对于 <see cref="ApiBaseUrl"/>，也可传完整盛趣 HTTPS 地址。
        /// 调用方负责释放返回的 <see cref="HttpResponseMessage"/>。
        /// </summary>
        public async Task<HttpResponseMessage> SendApiAsync(
            HttpMethod method,
            string apiPath,
            HttpContent? content = null,
            CancellationToken cancellationToken = default)
        {
            if (method == null)
                throw new ArgumentNullException(nameof(method));

            var uri = ResolveApiUri(apiPath);
            var request = CreateApiRequest(method, uri, content);
            return await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        public async Task<string> GetApiStringAsync(string apiPath, CancellationToken cancellationToken = default)
        {
            using var response = await SendApiAsync(HttpMethod.Get, apiPath, null, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"石之家接口请求失败（HTTP {(int)response.StatusCode}）。");

            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        public async Task<byte[]> DownloadBytesAsync(
            string url,
            string? requiredContentTypePrefix = null,
            int maxBytes = 5 * 1024 * 1024,
            string? accept = null,
            CancellationToken cancellationToken = default)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("只支持通过 HTTPS 下载石之家资源。");
            }

            if (maxBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxBytes));

            using var request = CreateDownloadRequest(uri, accept);
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"下载石之家资源失败（HTTP {(int)response.StatusCode}）。");

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!string.IsNullOrEmpty(requiredContentTypePrefix)
                && (string.IsNullOrWhiteSpace(mediaType)
                    || !mediaType.StartsWith(requiredContentTypePrefix, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("石之家资源响应类型不符合预期。");
            }

            if (response.Content.Headers.ContentLength is long contentLength && contentLength > maxBytes)
                throw new InvalidOperationException("石之家资源大小超出限制。");

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var memory = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (memory.Length + read > maxBytes)
                    throw new InvalidOperationException("石之家资源大小超出限制。");
                memory.Write(buffer, 0, read);
            }

            if (memory.Length == 0)
                throw new InvalidOperationException("石之家资源内容为空。");
            return memory.ToArray();
        }

        public void Dispose()
        {
            _httpClient.Dispose();
        }

        private async Task AuthenticateAsync(string ticket, CancellationToken cancellationToken)
        {
            var loginUrl = SdoWebUrlHelper.AppendTicketQueryParam(ProfilePageUrl, ticket);
            using var loginRequest = CreateLoginRequest(loginUrl);
            using var loginResponse = await _httpClient
                .SendAsync(loginRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            var sessionCookie = _cookies.GetCookies(new Uri(ApiBaseUrl))["ff14risingstones"];
            if (sessionCookie == null || string.IsNullOrWhiteSpace(sessionCookie.Value))
                throw new InvalidOperationException($"石之家登录失败（HTTP {(int)loginResponse.StatusCode}），未获得登录 Cookie。");
        }

        private static Uri ResolveApiUri(string apiPath)
        {
            if (string.IsNullOrWhiteSpace(apiPath))
                throw new ArgumentException("API path cannot be empty.", nameof(apiPath));

            if (Uri.TryCreate(apiPath, UriKind.Absolute, out var absoluteUri))
            {
                if (!absoluteUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    || !IsSdoHost(absoluteUri.Host))
                {
                    throw new InvalidOperationException("不允许向非盛趣 HTTPS 地址发送石之家登录态。");
                }

                return absoluteUri;
            }

            return new Uri(new Uri(ApiBaseUrl), apiPath.TrimStart('/'));
        }

        private static bool IsSdoHost(string host)
        {
            return host.Equals("sdo.com", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".sdo.com", StringComparison.OrdinalIgnoreCase);
        }

        private static HttpMessageHandler CreateHttpHandler(CookieContainer cookies)
        {
            return new HttpClientHandler
            {
                UseCookies = true,
                CookieContainer = cookies,
                AllowAutoRedirect = false,
            };
        }

        private static HttpRequestMessage CreateLoginRequest(string url)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            request.Headers.TryAddWithoutValidation(
                "Accept",
                "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
            request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            request.Headers.TryAddWithoutValidation("Upgrade-Insecure-Requests", "1");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "none");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "navigate");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "document");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-User", "?1");
            return request;
        }

        private static HttpRequestMessage CreateApiRequest(HttpMethod method, Uri uri, HttpContent? content)
        {
            var request = new HttpRequestMessage(method, uri);
            request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            request.Headers.TryAddWithoutValidation("Origin", "https://ff14risingstones.web.sdo.com");
            request.Headers.TryAddWithoutValidation("Referer", ProfilePageUrl);
            request.Content = content;
            return request;
        }

        private static HttpRequestMessage CreateDownloadRequest(Uri uri, string? accept)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            request.Headers.TryAddWithoutValidation(
                "Accept",
                string.IsNullOrWhiteSpace(accept) ? "*/*" : accept);
            request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            request.Headers.TryAddWithoutValidation("Referer", ProfilePageUrl);
            return request;
        }
    }
}
