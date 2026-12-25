using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common.Game;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class ActivityFeedAndUrlTests
    {
        [TestMethod]
        public void ParseAndClassify_StandardPayload_GroupsAndSortsCorrectly()
        {
            const string json = @"{
              ""version"": 1,
              ""endingSoonDays"": 3,
              ""events"": [
                {
                  ""title"": ""已结束活动"",
                  ""url"": ""https://actff1.web.sdo.com/ended"",
                  ""startTime"": ""2026-05-01T14:00:00+08:00"",
                  ""endTime"": ""2026-05-09T23:59:59+08:00""
                },
                {
                  ""title"": ""即将结束-较晚"",
                  ""url"": ""https://actff1.web.sdo.com/soon-late"",
                  ""startTime"": ""2026-05-01T00:00:00+08:00"",
                  ""endTime"": ""2026-05-12T20:00:00+08:00""
                },
                {
                  ""title"": ""即将结束-最急"",
                  ""url"": ""https://actff1.web.sdo.com/soon-urgent"",
                  ""startTime"": ""2026-05-01T00:00:00+08:00"",
                  ""endTime"": ""2026-05-10T20:00:00+08:00""
                },
                {
                  ""title"": ""长期进行中"",
                  ""url"": ""https://actff1.web.sdo.com/permanent"",
                  ""startTime"": ""2026-01-01 00:00:00""
                },
                {
                  ""title"": ""普通进行中-较晚"",
                  ""url"": ""https://actff1.web.sdo.com/ongoing-late"",
                  ""startTime"": ""2026-05-01T00:00:00+08:00"",
                  ""endTime"": ""2026-05-25T23:59:59+08:00""
                },
                {
                  ""title"": ""普通进行中-较早"",
                  ""url"": ""https://actff1.web.sdo.com/ongoing-early"",
                  ""startTime"": ""2026-05-02T00:00:00+08:00"",
                  ""endTime"": ""2026-05-18T12:00:00+08:00""
                },
                {
                  ""title"": ""即将开始-较晚"",
                  ""url"": ""https://actff1.web.sdo.com/up-late"",
                  ""startTime"": ""2026-05-20T14:00:00+08:00"",
                  ""endTime"": ""2026-06-01T23:59:59+08:00""
                },
                {
                  ""title"": ""即将开始-较早"",
                  ""url"": ""https://actff1.web.sdo.com/up-early"",
                  ""startTime"": ""2026-05-15T14:00:00+08:00"",
                  ""endTime"": ""2026-05-30T23:59:59+08:00""
                },
                {
                  ""title"": ""非法链接应被忽略"",
                  ""url"": ""javascript:alert(1)"",
                  ""startTime"": ""2026-05-01T00:00:00+08:00""
                }
              ]
            }";

            // 基准时间：北京时间 2026-05-10 12:00:00
            var nowUtc = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
            var snapshot = ActivityFeedClassifier.ParseAndClassify(json, nowUtc);

            Assert.AreEqual(7, snapshot.TotalCount);

            Assert.AreEqual(2, snapshot.EndingSoon.Count);
            Assert.AreEqual("即将结束-最急", snapshot.EndingSoon[0].Title);
            Assert.AreEqual("剩余 8 小时", snapshot.EndingSoon[0].TimeHintText);
            Assert.AreEqual("即将结束-较晚", snapshot.EndingSoon[1].Title);
            Assert.AreEqual("剩余 3 天", snapshot.EndingSoon[1].TimeHintText);

            Assert.AreEqual(3, snapshot.Ongoing.Count);
            Assert.AreEqual("普通进行中-较早", snapshot.Ongoing[0].Title);
            Assert.AreEqual("剩余 8 天", snapshot.Ongoing[0].TimeHintText);
            Assert.AreEqual("普通进行中-较晚", snapshot.Ongoing[1].Title);
            Assert.AreEqual("剩余 16 天", snapshot.Ongoing[1].TimeHintText);
            Assert.AreEqual("长期进行中", snapshot.Ongoing[2].Title);
            Assert.AreEqual("长期进行", snapshot.Ongoing[2].TimeHintText);

            Assert.AreEqual(2, snapshot.Upcoming.Count);
            Assert.AreEqual("即将开始-较早", snapshot.Upcoming[0].Title);
            Assert.AreEqual("6 天后", snapshot.Upcoming[0].TimeHintText);
            Assert.AreEqual("即将开始-较晚", snapshot.Upcoming[1].Title);
            Assert.AreEqual("11 天后", snapshot.Upcoming[1].TimeHintText);
        }

        [TestMethod]
        public void ParseAndClassify_BareArrayFormat_IsAlsoSupported()
        {
            const string json = @"[
              {
                ""title"": ""测试数组活动"",
                ""url"": ""https://ff.web.sdo.com/event"",
                ""startTime"": ""2026-05-01T00:00:00+08:00"",
                ""endTime"": ""2026-05-30T00:00:00+08:00""
              }
            ]";

            var nowUtc = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
            var snapshot = ActivityFeedClassifier.ParseAndClassify(json, nowUtc);

            Assert.AreEqual(1, snapshot.Ongoing.Count);
            Assert.AreEqual("测试数组活动", snapshot.Ongoing[0].Title);
        }

        [TestMethod]
        public void ParseAndClassify_DeployedPayloadWithUtf8BomAndNullEndTime_ParsesCorrectly()
        {
            const string json = "\uFEFF" + @"{
              ""version"": 1,
              ""endingSoonDays"": 3,
              ""events"": [
                {
                  ""title"": ""金碟游乐场庆典 2026"",
                  ""url"": ""https://actff1.web.sdo.com/20260501_goldsaucer/"",
                  ""startTime"": ""2026-05-01T14:00:00+08:00"",
                  ""endTime"": ""2026-05-18T23:59:59+08:00""
                },
                {
                  ""title"": ""萌新招待常驻活动"",
                  ""url"": ""https://actff1.web.sdo.com/recruit/"",
                  ""startTime"": ""2026-01-01T00:00:00+08:00"",
                  ""endTime"": null
                }
              ]
            }";

            var nowUtc = new DateTimeOffset(2026, 5, 17, 12, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
            var snapshot = ActivityFeedClassifier.ParseAndClassify(json, nowUtc);

            Assert.AreEqual(2, snapshot.TotalCount);
            Assert.AreEqual(1, snapshot.EndingSoon.Count);
            Assert.AreEqual("金碟游乐场庆典 2026", snapshot.EndingSoon[0].Title);
            Assert.AreEqual(1, snapshot.Ongoing.Count);
            Assert.AreEqual("萌新招待常驻活动", snapshot.Ongoing[0].Title);
            Assert.AreEqual("长期进行", snapshot.Ongoing[0].TimeHintText);
        }

        [TestMethod]
        public void SdoWebUrlHelper_ShouldAttachSdoTicket_MatchesOnlyHttpsSdoHosts()
        {
            Assert.IsTrue(SdoWebUrlHelper.ShouldAttachSdoTicket("https://pay.sdo.com/item/GWPAY-100001900"));
            Assert.IsTrue(SdoWebUrlHelper.ShouldAttachSdoTicket("https://qu.sdo.com/tools-shop?merchantId=1"));
            Assert.IsTrue(SdoWebUrlHelper.ShouldAttachSdoTicket("https://actff1.web.sdo.com/2026/"));
            Assert.IsTrue(SdoWebUrlHelper.ShouldAttachSdoTicket("https://ff14risingstones.web.sdo.com/pc/"));
            Assert.IsTrue(SdoWebUrlHelper.ShouldAttachSdoTicket("https://sdo.com/login"));

            Assert.IsFalse(SdoWebUrlHelper.ShouldAttachSdoTicket("http://actff1.web.sdo.com/event/"));
            Assert.IsFalse(SdoWebUrlHelper.ShouldAttachSdoTicket("http://pay.sdo.com/item/GWPAY-100001900"));
            Assert.IsFalse(SdoWebUrlHelper.ShouldAttachSdoTicket("http://sdo.com/login"));
            Assert.IsFalse(SdoWebUrlHelper.ShouldAttachSdoTicket("https://evil-sdo.com/phish"));
            Assert.IsFalse(SdoWebUrlHelper.ShouldAttachSdoTicket("https://example.com/item"));
            Assert.IsFalse(SdoWebUrlHelper.ShouldAttachSdoTicket("not-a-url"));
        }

        [TestMethod]
        public void SdoWebUrlHelper_AppendTicketQueryParam_HandlesExistingQueryAndFragment()
        {
            Assert.AreEqual(
                "https://pay.sdo.com/item/GWPAY-100001900?ticket=abc",
                SdoWebUrlHelper.AppendTicketQueryParam("https://pay.sdo.com/item/GWPAY-100001900", "abc"));

            Assert.AreEqual(
                "https://qu.sdo.com/tools-shop?merchantId=1&ticket=abc",
                SdoWebUrlHelper.AppendTicketQueryParam("https://qu.sdo.com/tools-shop?merchantId=1", "abc"));

            Assert.AreEqual(
                "https://qu.sdo.com/tools-shop?merchantId=1&ticket=newTicket#top",
                SdoWebUrlHelper.AppendTicketQueryParam("https://qu.sdo.com/tools-shop?merchantId=1&ticket=old#top", "newTicket"));

            Assert.AreEqual(
                "https://apiff14risingstones.web.sdo.com/api/home/GHome/login?redirectUrl=https%3A%2F%2Fff14risingstones.web.sdo.com%2Fpc%2F%23%2Fpost&ticket=abc",
                SdoWebUrlHelper.AppendTicketQueryParam("https://ff14risingstones.web.sdo.com/pc/#/post", "abc"));
        }

        [TestMethod]
        public void SdoWebUrlHelper_ResolveWebAppId_MatchesExpectedServiceAppIds()
        {
            Assert.AreEqual(SdoWebUrlHelper.PaymentAppId, SdoWebUrlHelper.ResolveWebAppId("https://pay.sdo.com/item/GWPAY-100001900"));
            Assert.AreEqual(SdoWebUrlHelper.PaymentAppId, SdoWebUrlHelper.ResolveWebAppId("https://ffpay.sdo.com/pc/giftsStation/index.html#/index"));
            Assert.AreEqual(SdoWebUrlHelper.ShoppingAppId, SdoWebUrlHelper.ResolveWebAppId("https://qu.sdo.com/tools-shop?merchantId=1"));
            Assert.AreEqual(SdoWebUrlHelper.RisingStonesAppId, SdoWebUrlHelper.ResolveWebAppId("https://ff14risingstones.web.sdo.com/pc/#/post"));
            Assert.AreEqual(SdoWebUrlHelper.GameAppId, SdoWebUrlHelper.ResolveWebAppId("https://actff1.web.sdo.com/project/141028dgf/index.html"));
            Assert.AreEqual(9999, SdoWebUrlHelper.ResolveWebAppId("https://pay.sdo.com/item/GWPAY-100001900", explicitAppId: 9999));
        }

        [TestMethod]
        public void ParsePayload_CachesStructuredItemsForRepeatedClassification()
        {
            const string json = @"{
              ""version"": 1,
              ""endingSoonDays"": 2,
              ""events"": [
                {
                  ""title"": ""限时活动"",
                  ""url"": ""https://actff1.web.sdo.com/limited"",
                  ""startTime"": ""2026-05-01T00:00:00+08:00"",
                  ""endTime"": ""2026-05-15T12:00:00+08:00""
                }
              ]
            }";

            var (items, window) = ActivityFeedClassifier.ParsePayload(json);
            Assert.IsNotNull(items);
            Assert.AreEqual(TimeSpan.FromDays(2), window);

            var early = ActivityFeedClassifier.Classify(items, new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime(), window);
            Assert.AreEqual(1, early.Ongoing.Count);
            Assert.AreEqual(0, early.EndingSoon.Count);

            var late = ActivityFeedClassifier.Classify(items, new DateTimeOffset(2026, 5, 14, 12, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime(), window);
            Assert.AreEqual(0, late.Ongoing.Count);
            Assert.AreEqual(1, late.EndingSoon.Count);
        }
    }
}
