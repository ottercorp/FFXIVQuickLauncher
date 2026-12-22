using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common.Game;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class RisingStonesAvatarClientTests
    {
        private static readonly byte[] ImageBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02, 0x03 };

        private string _cacheDirectory = null!;

        [TestInitialize]
        public void Setup()
        {
            _cacheDirectory = Path.Combine(Path.GetTempPath(), "xl-rs-avatar-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_cacheDirectory);
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_cacheDirectory))
                Directory.Delete(_cacheDirectory, recursive: true);
        }

        [TestMethod]
        public async Task RefreshAvatarWithTicketAsync_DownloadsAndCachesAvatar()
        {
            FakeHandler? handler = null;
            var client = new RisingStonesAvatarClient(
                _cacheDirectory,
                cookies => handler = new FakeHandler(
                    cookies,
                    _ => JsonResponse(
                        @"{""code"":10000,""msg"":""操作成功"",""data"":{""avatar"":""https://ff14risingstones.gcloud.com.cn/avatar/test.png""}}")));
            Assert.IsNull(client.LoadCachedAvatar("snda-avatar-1"));

            var result = await client.RefreshAvatarWithTicketAsync("ticket-123", "snda-avatar-1");

            CollectionAssert.AreEqual(ImageBytes, result);
            CollectionAssert.AreEqual(ImageBytes, client.LoadCachedAvatar("snda-avatar-1"));
            Assert.IsNotNull(handler);
            Assert.AreEqual(3, handler.Requests.Count);

            StringAssert.Contains(handler.Requests[0].AbsoluteUri, "GHome/login");
            StringAssert.Contains(handler.Requests[0].AbsoluteUri, "ticket=ticket-123");
            StringAssert.Contains(handler.Requests[1].AbsoluteUri, "getCharacterBindInfo?platform=2");
            StringAssert.Contains(handler.Requests[1].AbsoluteUri, "tempsuid=");
            Assert.IsTrue(handler.Headers[1].Keys.Any(k => k.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)));
        }

        [TestMethod]
        public async Task RefreshAvatarWithTicketAsync_WhenApiRejectsSession_PreservesOldCache()
        {
            var client = new RisingStonesAvatarClient(_cacheDirectory);
            var cachePath = client.GetCachePath("snda-avatar-2");
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            var oldBytes = new byte[] { 9, 8, 7 };
            await File.WriteAllBytesAsync(cachePath, oldBytes);

            var subject = new RisingStonesAvatarClient(
                _cacheDirectory,
                cookies => new FakeHandler(
                    cookies,
                    _ => JsonResponse(@"{""code"":10105,""msg"":""请重新登录"",""data"":[]}")));

            await Assert.ThrowsExceptionAsync<InvalidOperationException>(
                () => subject.RefreshAvatarWithTicketAsync("ticket-456", "snda-avatar-2"));

            CollectionAssert.AreEqual(oldBytes, subject.LoadCachedAvatar("snda-avatar-2"));
            CollectionAssert.AreEqual(oldBytes, await File.ReadAllBytesAsync(cachePath));
        }

        [TestMethod]
        public async Task RefreshAvatarWithTicketAsync_RejectsUntrustedAvatarHost()
        {
            var client = new RisingStonesAvatarClient(
                _cacheDirectory,
                cookies => new FakeHandler(
                    cookies,
                    _ => JsonResponse(
                        @"{""code"":10000,""msg"":""操作成功"",""data"":{""avatar"":""https://evil.example/avatar.png""}}")));

            await Assert.ThrowsExceptionAsync<InvalidOperationException>(
                () => client.RefreshAvatarWithTicketAsync("ticket-789", "snda-avatar-3"));

            Assert.IsNull(client.LoadCachedAvatar("snda-avatar-3"));
        }

        [TestMethod]
        public async Task RisingStonesClient_ReusesAuthenticatedSessionForGenericApiCall()
        {
            FakeHandler? handler = null;
            using var client = await RisingStonesClient.LoginWithTicketAsync(
                "ticket-generic",
                cookies => handler = new FakeHandler(
                    cookies,
                    _ => JsonResponse(@"{""code"":10000,""data"":{""character_name"":""测试""}}")));

            var body = await client.GetApiStringAsync("test/info?foo=bar");

            StringAssert.Contains(body, "测试");
            Assert.IsNotNull(handler);
            Assert.AreEqual(2, handler.Requests.Count);
            StringAssert.Contains(handler.Requests[0].AbsoluteUri, "GHome/login");
            Assert.AreEqual("https://apiff14risingstones.web.sdo.com/api/test/info?foo=bar", handler.Requests[1].AbsoluteUri);
            Assert.IsTrue(handler.Headers[1].Keys.Any(k => k.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)));
        }

        [TestMethod]
        public void CachePath_IsStableAndSeparatedByAccount()
        {
            var client = new RisingStonesAvatarClient(_cacheDirectory);

            Assert.AreEqual(client.GetCachePath("snda-1"), client.GetCachePath("snda-1"));
            Assert.AreNotEqual(client.GetCachePath("snda-1"), client.GetCachePath("snda-2"));
            Assert.AreEqual("snda-1", RisingStonesAvatarClient.GetAccountKey("account-id", "snda-1"));
            Assert.AreEqual("account-id", RisingStonesAvatarClient.GetAccountKey("account-id", " "));
        }

        private static HttpResponseMessage JsonResponse(string json)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            };
        }

        private static HttpResponseMessage ImageResponse()
        {
            var content = new ByteArrayContent(ImageBytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly CookieContainer _cookies;
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _apiResponder;
            private readonly List<Uri> _requests = new List<Uri>();
            private readonly List<Dictionary<string, string>> _headers = new List<Dictionary<string, string>>();

            public FakeHandler(CookieContainer cookies, Func<HttpRequestMessage, HttpResponseMessage> apiResponder)
            {
                _cookies = cookies;
                _apiResponder = apiResponder;
            }

            public IReadOnlyList<Uri> Requests => _requests;
            public IReadOnlyList<Dictionary<string, string>> Headers => _headers;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!;
                _requests.Add(uri);
                _headers.Add(request.Headers.ToDictionary(h => h.Key, h => string.Join(", ", h.Value)));

                if (uri.Host == "apiff14risingstones.web.sdo.com"
                    && uri.AbsolutePath.EndsWith("/GHome/login", StringComparison.Ordinal))
                {
                    _cookies.Add(
                        new Uri("https://apiff14risingstones.web.sdo.com/"),
                        new Cookie("ff14risingstones", "session-token", "/", ".sdo.com"));
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found));
                }

                if (uri.Host == "apiff14risingstones.web.sdo.com")
                {
                    if (_cookies.GetCookies(uri)["ff14risingstones"] == null)
                        throw new InvalidOperationException("Missing session cookie for API request: " + uri);
                    return Task.FromResult(_apiResponder(request));
                }

                if (uri.Host == "ff14risingstones.gcloud.com.cn")
                    return Task.FromResult(ImageResponse());

                throw new InvalidOperationException("Unexpected request: " + uri);
            }
        }
    }
}
