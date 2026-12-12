using System.Collections.Generic;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Serialization;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class CommonJsonContextTests
    {
        [TestMethod]
        public void DeserializeSdoNews_NumericId_ReadsAsString()
        {
            const string json = @"{
  ""Data"": [
    {
      ""Id"": 12345,
      ""Title"": ""Test"",
      ""Summary"": ""Sum"",
      ""PublishDate"": ""2026-12-10 12:00:00"",
      ""CategoryCode"": 8324
    }
  ]
}";

            var result = JsonSerializer.Deserialize(json, CommonJsonContext.Default.SdoNews);

            Assert.IsNotNull(result);
            Assert.IsNotNull(result.Data);
            Assert.AreEqual(1, result.Data.Length);
            Assert.AreEqual("12345", result.Data[0].Id);
            Assert.AreEqual("Test", result.Data[0].Title);
        }

        [TestMethod]
        public void DeserializeGateStatus_NumericStatus_ReadsAsBool()
        {
            const string json = @"{""status"":1,""message"":[""ok""]}";

            var result = JsonSerializer.Deserialize(json, CommonJsonContext.Default.GateStatus);

            Assert.IsNotNull(result);
            Assert.IsTrue(result.Status);
            CollectionAssert.AreEqual(new[] { "ok" }, result.Message);
        }

        [TestMethod]
        public void DeserializeSdoBanner_EmptyOrderPriority_ReadsAsNull()
        {
            const string json = @"{
  ""Data"": [
    {
      ""Title"": ""Banner"",
      ""order_priority"": """",
      ""fix_order"": ""5""
    }
  ]
}";

            var result = JsonSerializer.Deserialize(json, CommonJsonContext.Default.SdoBanner);

            Assert.IsNotNull(result);
            Assert.IsNotNull(result.Data);
            Assert.AreEqual(1, result.Data.Length);
            Assert.IsNull(result.Data[0].OrderPriority);
            Assert.AreEqual(5, result.Data[0].FixOrder);
        }

        [TestMethod]
        public void RoundTripDictionaryStringString_WorksWithLenientStringConverter()
        {
            var dict = new Dictionary<string, string>
            {
                ["alpha"] = "1",
                ["beta"] = "two",
            };

            var json = JsonSerializer.Serialize(dict, CommonJsonContext.Default.DictionaryStringString);
            var roundTripped = JsonSerializer.Deserialize(json, CommonJsonContext.Default.DictionaryStringString);

            Assert.IsNotNull(roundTripped);
            Assert.AreEqual("1", roundTripped["alpha"]);
            Assert.AreEqual("two", roundTripped["beta"]);
        }

        [TestMethod]
        public void DeserializeSdoNews_NonStringHomeImagePath_SkipsInvalidToken()
        {
            const string json = @"{
  ""Data"": [
    {
      ""Id"": ""101"",
      ""Title"": ""NewsWithNumberImage"",
      ""HomeImagePath"": 0,
      ""PublishDate"": ""2026-12-10 12:00:00"",
      ""CategoryCode"": 8324
    },
    {
      ""Id"": ""102"",
      ""Title"": ""NewsWithObjectImage"",
      ""HomeImagePath"": { ""url"": ""ignored"" },
      ""PublishDate"": ""2026-12-10 12:00:00"",
      ""CategoryCode"": 8324
    },
    {
      ""Id"": ""103"",
      ""Title"": ""NewsWithArrayImage"",
      ""HomeImagePath"": [""a"", ""b""],
      ""PublishDate"": ""2026-12-10 12:00:00"",
      ""CategoryCode"": 8324
    },
    {
      ""Id"": ""104"",
      ""Title"": ""NewsWithValidImage"",
      ""HomeImagePath"": ""https://example.com/cover.png"",
      ""PublishDate"": ""2026-12-10 12:00:00"",
      ""CategoryCode"": 8324
    }
  ]
}";

            var result = JsonSerializer.Deserialize(json, CommonJsonContext.Default.SdoNews);

            Assert.IsNotNull(result);
            Assert.IsNotNull(result.Data);
            Assert.AreEqual(4, result.Data.Length);
            Assert.IsNull(result.Data[0].HomeImagePath);
            Assert.IsNull(result.Data[1].HomeImagePath);
            Assert.IsNull(result.Data[2].HomeImagePath);
            Assert.AreEqual("https://example.com/cover.png", result.Data[3].HomeImagePath?.OriginalString);
        }
    }
}
