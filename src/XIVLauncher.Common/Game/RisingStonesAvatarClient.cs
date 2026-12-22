#nullable enable

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Game
{
    /// <summary>
    /// 使用盛趣通行证凭证换取石之家登录态，读取当前角色头像并缓存到本地。
    /// </summary>
    public sealed class RisingStonesAvatarClient
    {
        private const string CharacterBindInfoPath = "home/groupAndRole/getCharacterBindInfo?platform=2";
        private const int MaxAvatarBytes = 5 * 1024 * 1024;

        private readonly string? _cacheDirectory;
        private readonly Func<CookieContainer, HttpMessageHandler>? _handlerFactory;

        public RisingStonesAvatarClient(string? cacheDirectory = null, Func<CookieContainer, HttpMessageHandler>? handlerFactory = null)
        {
            _cacheDirectory = cacheDirectory;
            _handlerFactory = handlerFactory;
        }

        private string CacheDirectory => string.IsNullOrWhiteSpace(_cacheDirectory)
            ? Path.Combine(Paths.RoamingPath, "profilePictures")
            : _cacheDirectory!;

        public static string GetAccountKey(string? accountId, string? sndaId)
        {
            if (!string.IsNullOrWhiteSpace(sndaId))
                return sndaId!.Trim();
            return accountId?.Trim() ?? string.Empty;
        }

        public string GetCachePath(string accountKey)
        {
            var normalized = string.IsNullOrWhiteSpace(accountKey) ? "default" : accountKey.Trim();
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
            return Path.Combine(CacheDirectory, $"risingstones-{hash[..16]}.png");
        }

        public byte[]? LoadCachedAvatar(string accountKey)
        {
            if (string.IsNullOrWhiteSpace(accountKey))
                return null;

            try
            {
                var path = GetCachePath(accountKey);
                if (!File.Exists(path))
                    return null;

                var bytes = File.ReadAllBytes(path);
                return bytes.Length > 0 && bytes.Length <= MaxAvatarBytes ? bytes : null;
            }
            catch
            {
                return null;
            }
        }

        public async Task<byte[]?> RefreshAvatarAsync(
            SdoAuthClient sdoAuth,
            string tgt,
            string guid,
            string accountKey,
            CancellationToken cancellationToken = default)
        {
            if (sdoAuth == null)
                throw new ArgumentNullException(nameof(sdoAuth));

            if (string.IsNullOrWhiteSpace(tgt) || string.IsNullOrWhiteSpace(guid) || string.IsNullOrWhiteSpace(accountKey))
                return null;

            using var client = await RisingStonesClient
                .LoginAsync(sdoAuth, tgt, guid, _handlerFactory, cancellationToken)
                .ConfigureAwait(false);
            return await RefreshAvatarAsync(client, accountKey, cancellationToken).ConfigureAwait(false);
        }

        public async Task<byte[]?> RefreshAvatarWithTicketAsync(
            string ticket,
            string accountKey,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(ticket))
                throw new ArgumentException("Ticket cannot be empty.", nameof(ticket));
            if (string.IsNullOrWhiteSpace(accountKey))
                return null;

            using var client = await RisingStonesClient
                .LoginWithTicketAsync(ticket, _handlerFactory, cancellationToken)
                .ConfigureAwait(false);
            return await RefreshAvatarAsync(client, accountKey, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 复用已登录的石之家会话刷新头像，适合与其他石之家 API 共用一次登录。
        /// </summary>
        public async Task<byte[]?> RefreshAvatarAsync(
            RisingStonesClient client,
            string accountKey,
            CancellationToken cancellationToken = default)
        {
            if (client == null)
                throw new ArgumentNullException(nameof(client));
            if (string.IsNullOrWhiteSpace(accountKey))
                return null;

            var apiUrl = $"{CharacterBindInfoPath}&tempsuid={Guid.NewGuid()}";
            var body = await client.GetApiStringAsync(apiUrl, cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var code = root.TryGetProperty("code", out var codeElement) && codeElement.TryGetInt32(out var parsedCode)
                ? parsedCode
                : -1;
            if (code != 10000)
            {
                var message = root.TryGetProperty("msg", out var msgElement) ? msgElement.GetString() : null;
                throw new InvalidOperationException($"石之家头像接口返回错误 {code}: {message}");
            }

            var avatarUrl = root.TryGetProperty("data", out var dataElement)
                && dataElement.ValueKind == JsonValueKind.Object
                && dataElement.TryGetProperty("avatar", out var avatarElement)
                && avatarElement.ValueKind == JsonValueKind.String
                ? avatarElement.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(avatarUrl))
                return null;

            if (!Uri.TryCreate(avatarUrl, UriKind.Absolute, out var avatarUri)
                || !avatarUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || !IsAllowedAvatarHost(avatarUri.Host))
            {
                throw new InvalidOperationException("石之家返回的头像地址不受信任。");
            }

            var imageBytes = await client
                .DownloadBytesAsync(
                    avatarUri.AbsoluteUri,
                    requiredContentTypePrefix: "image/",
                    maxBytes: MaxAvatarBytes,
                    accept: RisingStonesClient.ImageAcceptHeader,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await SaveCachedAvatarAsync(accountKey, imageBytes, cancellationToken).ConfigureAwait(false);
            return imageBytes;
        }

        private static bool IsAllowedAvatarHost(string host)
        {
            return host.Equals("ff14risingstones.gcloud.com.cn", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".gcloud.com.cn", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".sdo.com", StringComparison.OrdinalIgnoreCase);
        }

        private async Task SaveCachedAvatarAsync(string accountKey, byte[] bytes, CancellationToken cancellationToken)
        {
            var cachePath = GetCachePath(accountKey);
            var directory = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var tempPath = $"{cachePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(tempPath, cachePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                    }
                }
            }
        }
    }
}
