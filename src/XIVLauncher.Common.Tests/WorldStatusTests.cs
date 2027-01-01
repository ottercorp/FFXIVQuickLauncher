#nullable enable

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common;
using XIVLauncher.Common.Game;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class WorldStatusTests
    {
        [TestMethod]
        public void ParseCnServerStatusJson_ValidPayload_ParsesAreasTiersFlagsAndSkipsPlaceholders()
        {
            const string json = @"{
              ""IsSuccess"": true,
              ""Data"": [
                {
                  ""AreaName"": ""陆行鸟"",
                  ""Group"": [
                    { ""name"": ""拉诺西亚"", ""runing"": true, ""isnew"": false, ""isint"": true, ""isout"": true, ""iscreate"": false, ""isupgrade"": false, ""isbusy"": false },
                    { ""name"": ""红玉海"", ""runing"": false, ""isnew"": false, ""isint"": false, ""isout"": true, ""iscreate"": false, ""isupgrade"": false, ""isbusy"": true },
                    { ""name"": ""占位"", ""iskong"": true }
                  ]
                },
                {
                  ""AreaName"": ""豆豆柴"",
                  ""Group"": [
                    { ""name"": ""水晶塔"", ""runing"": true, ""isnew"": true, ""isint"": true, ""isout"": true, ""iscreate"": true, ""isupgrade"": false, ""isbusy"": false },
                    { ""name"": ""静语庄园"", ""runing"": true, ""isnew"": false, ""isint"": true, ""isout"": false, ""iscreate"": true, ""isupgrade"": true, ""isbusy"": false }
                  ]
                }
              ],
              ""Errormsg"": """",
              ""Errorcode"": 200
            }";

            var now = new DateTimeOffset(2026, 12, 31, 15, 50, 0, TimeSpan.FromHours(8));
            var snapshot = WorldStatusClient.ParseCnServerStatusJson(json, now);

            Assert.AreEqual(WorldStatusSourceKind.CnOfficial, snapshot.SourceKind);
            Assert.AreEqual(WorldStatusClient.CnBrowserUrl, snapshot.BrowserUrl);
            Assert.IsTrue(snapshot.SupportsTransferFlags);
            Assert.AreEqual(2, snapshot.Groups.Count);
            Assert.AreEqual(4, snapshot.TotalWorldCount);
            Assert.AreEqual(3, snapshot.OnlineWorldCount);
            Assert.AreEqual(1, snapshot.OfflineWorldCount);
            Assert.AreEqual(2, snapshot.CreatableWorldCount);
            Assert.AreEqual(5, snapshot.Footnotes.Count);
            Assert.AreEqual(3, snapshot.PolicySections.Count);

            var chocobo = snapshot.Groups[0];
            Assert.AreEqual("陆行鸟", chocobo.Name);
            Assert.AreEqual(2, chocobo.Worlds.Count);
            Assert.AreEqual(WorldRunState.Online, chocobo.Worlds[0].State);
            Assert.AreEqual(WorldTier.Standard, chocobo.Worlds[0].Tier);
            Assert.AreEqual(false, chocobo.Worlds[0].CanCreateCharacter);
            Assert.AreEqual(true, chocobo.Worlds[0].CanTransferIn);
            Assert.AreEqual(true, chocobo.Worlds[0].CanTransferOut);

            Assert.AreEqual(WorldRunState.Offline, chocobo.Worlds[1].State);
            Assert.AreEqual(WorldTier.Congested, chocobo.Worlds[1].Tier);
            Assert.AreEqual(false, chocobo.Worlds[1].CanTransferIn);
            Assert.AreEqual(true, chocobo.Worlds[1].CanTransferOut);

            var shiba = snapshot.Groups[1];
            Assert.AreEqual(WorldTier.SpecialPreferred, shiba.Worlds[0].Tier);
            Assert.AreEqual(true, shiba.Worlds[0].CanCreateCharacter);
            Assert.AreEqual(WorldTier.Preferred, shiba.Worlds[1].Tier);
            Assert.AreEqual(false, shiba.Worlds[1].CanTransferOut);
        }

        [TestMethod]
        public void ParseCnOfficialDescriptionsFromChunkJs_ExtractsVerbatimFootnotesAndPolicyBoxes()
        {
            const string sampleChunk =
                @"c=[function(){return t(""div"",{staticClass:""tplis""},[n._v(""※""),t(""span"",{staticClass:""iconcreat""},[n._v(""可"")]),n._v(""创建角色的服务器将根据服务器承载状态动态开启/关闭新角色创建。"")])}," +
                @"function(){return t(""div"",{staticClass:""tplis act""},[n._v(""※ ""),t(""span"",{staticClass:""new""},[n._v(""特别优待"")]),n._v(""代表此服务器为特别优待服务器，享受下方特别优待服务器奖励。"")])}," +
                @"function(){return t(""div"",{staticClass:""tplis"",staticStyle:{""padding-top"":""8px !important""}},[n._v(""※ ""),t(""span"",{staticClass:""new""},[n._v(""优待"")]),n._v(""代表此服务器为优待服务器。\n      ""),t(""div"",{staticClass:""tplis act""},[n._v(""※ 每个正式账号最多可创建使用""),t(""span"",{staticClass:""new""},[n._v(""40"")]),n._v(""个角色。"")])])}," +
                @"function(){return t(""div"",{staticClass:""infobox""},[t(""div"",{staticClass:""title""},[t(""span"",{staticClass:""baCls""},[n._v(""转入特别优待服务器时的限时奖励"")])]),t(""p"",{staticClass:""pshu""},[n._v(""《使用转移服务时给与的奖励》"")]),t(""p"",[n._v(""赠送10枚黄金陆行鸟羽毛。"")]),t(""p"",{staticStyle:{color:""#f88407""}},[n._v(""※转服费用与该限时奖励政策无关，具体费用请以实际转服时为准。"")])])}],g={render:C}";

            var parsed = WorldStatusClient.ParseCnOfficialDescriptionsFromChunkJs(sampleChunk);

            Assert.IsNotNull(parsed);
            Assert.AreEqual(4, parsed.Footnotes.Count);
            Assert.AreEqual("※可创建角色的服务器将根据服务器承载状态动态开启/关闭新角色创建。", parsed.Footnotes[0]);
            Assert.AreEqual("※ 特别优待代表此服务器为特别优待服务器，享受下方特别优待服务器奖励。", parsed.Footnotes[1]);
            Assert.AreEqual("※ 优待代表此服务器为优待服务器。", parsed.Footnotes[2]);
            Assert.AreEqual("※ 每个正式账号最多可创建使用40个角色。", parsed.Footnotes[3]);

            Assert.AreEqual(1, parsed.PolicySections.Count);
            var section = parsed.PolicySections[0];
            Assert.AreEqual("转入特别优待服务器时的限时奖励", section.Title);
            Assert.AreEqual(3, section.Lines.Count);
            Assert.IsTrue(section.Lines[0].IsSubheading);
            Assert.AreEqual("《使用转移服务时给与的奖励》", section.Lines[0].Text);
            Assert.IsFalse(section.Lines[1].IsSubheading);
            Assert.IsTrue(section.Lines[2].IsHighlighted);
        }

        [TestMethod]
        public void ParseCnServerStatusJson_HtmlChallengeOrFailure_ThrowsFriendlyError()
        {
            Assert.ThrowsException<InvalidOperationException>(() =>
                WorldStatusClient.ParseCnServerStatusJson("<!DOCTYPE html><html>challenge</html>", DateTimeOffset.Now));

            Assert.ThrowsException<InvalidOperationException>(() =>
                WorldStatusClient.ParseCnServerStatusJson(@"{""IsSuccess"":false,""Errormsg"":""服务维护中""}", DateTimeOffset.Now));
        }

        [TestMethod]
        public void ParseXivUpStatusJson_ValidPayload_ParsesGlobalServicesRegionsAndWorlds()
        {
            const string json = @"{
              ""Header"": { ""PageGenerationTime"": 1798703219488 },
              ""Global"": { ""LoginServerStatus"": 4, ""GateServerStatus"": 2 },
              ""login_probe"": { ""available"": true, ""latency_ms"": 154.3 },
              ""NARegion"": {
                ""DCs"": [
                  {
                    ""Name"": ""Aether"",
                    ""LobbyPing"": 45,
                    ""ServersPing"": 44,
                    ""PacketLoss"": 0,
                    ""QueueDelay"": true,
                    ""QueueDelayReason"": ""High login volume"",
                    ""Servers"": [
                      { ""Name"": ""Adamantoise"", ""Status"": 4, ""creation_status"": 2, ""creation_category"": 2 },
                      { ""Name"": ""Cactuar"", ""Status"": 4, ""creation_status"": 1, ""creation_category"": 4 }
                    ]
                  }
                ]
              },
              ""JPRegion"": {
                ""DCs"": [
                  {
                    ""Name"": ""Elemental"",
                    ""LobbyPing"": 132,
                    ""ServersPing"": 133,
                    ""PacketLoss"": 2,
                    ""QueueDelay"": false,
                    ""Servers"": [
                      { ""Name"": ""Tonberry"", ""Status"": 1, ""creation_status"": 1, ""creation_category"": 3 }
                    ]
                  }
                ]
              },
              ""News"": {
                ""ShowNews"": true,
                ""News"": [""Scheduled maintenance upcoming""],
                ""ShowMessage"": false,
                ""Message"": null
              }
            }";

            var snapshot = WorldStatusClient.ParseXivUpStatusJson(json, DateTimeOffset.Now);

            Assert.AreEqual(WorldStatusSourceKind.XivUpGlobal, snapshot.SourceKind);
            Assert.AreEqual(WorldStatusClient.GlobalBrowserUrl, snapshot.BrowserUrl);
            Assert.IsFalse(snapshot.SupportsTransferFlags);
            Assert.AreEqual(3, snapshot.GlobalServices.Count);
            Assert.AreEqual(WorldRunState.Online, snapshot.GlobalServices[0].State);
            Assert.AreEqual(WorldRunState.Degraded, snapshot.GlobalServices[1].State);
            Assert.AreEqual("154ms", snapshot.GlobalServices[2].DetailText);
            Assert.AreEqual(1, snapshot.Announcements.Count);

            Assert.AreEqual(2, snapshot.Groups.Count);
            var aether = snapshot.Groups[0];
            Assert.AreEqual("Aether", aether.Name);
            Assert.AreEqual("North America", aether.RegionName);
            Assert.IsTrue(aether.HasQueueDelay);
            Assert.AreEqual("大厅 45ms · 节点 44ms", aether.MetricsText);
            Assert.AreEqual(WorldTier.Congested, aether.Worlds[0].Tier);
            Assert.AreEqual(false, aether.Worlds[0].CanCreateCharacter);
            Assert.AreEqual(WorldTier.Preferred, aether.Worlds[1].Tier);
            Assert.AreEqual(true, aether.Worlds[1].CanCreateCharacter);

            var elemental = snapshot.Groups[1];
            Assert.AreEqual("大厅 132ms · 节点 133ms · 丢包 2%", elemental.MetricsText);
            Assert.AreEqual(WorldRunState.Offline, elemental.Worlds[0].State);
            Assert.AreEqual(WorldTier.SpecialPreferred, elemental.Worlds[0].Tier);
        }

        [TestMethod]
        public void GetBrowserUrl_ReturnsCnOrGlobalUrlByLanguage()
        {
            Assert.AreEqual(WorldStatusClient.CnBrowserUrl, WorldStatusClient.GetBrowserUrl(ClientLanguage.ChineseSimplified));
            Assert.AreEqual(WorldStatusClient.GlobalBrowserUrl, WorldStatusClient.GetBrowserUrl(ClientLanguage.English));
            Assert.AreEqual(WorldStatusClient.GlobalBrowserUrl, WorldStatusClient.GetBrowserUrl(ClientLanguage.Japanese));
        }
    }
}
