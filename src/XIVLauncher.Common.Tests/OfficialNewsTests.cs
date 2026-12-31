#nullable enable

using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Serialization;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class OfficialNewsTests
    {
        [TestMethod]
        [DataRow("https://ff.web.sdo.com/web8/index.html#/newstab/newscont/397200", "397200")]
        [DataRow("http://ff.web.sdo.com/web8/index.html#/newstab/newscont/395598", "395598")]
        [DataRow("https://ff.web.sdo.com/web8/index.html#/newstab/newscont/268832/", "268832")]
        [DataRow("https://ff.web.sdo.com/web8/index.html#/newstab/newscont/396260?from=launcher", "396260")]
        [DataRow("http://ff.sdo.com/web8/index.html#/newstab/newscont/268832", "268832")]
        [DataRow("https://ff.web.sdo.com/web7/news/news.html?id=397200", "397200")]
        [DataRow("https://ff.web.sdo.com/web7/news/news.html?ID=396412", "396412")]
        public void OfficialNewsUrl_SupportedFormats_ExtractNewsId(string url, string expectedId)
        {
            var matched = OfficialNewsUrl.TryExtractNewsId(url, out var newsId);

            Assert.IsTrue(matched);
            Assert.AreEqual(expectedId, newsId);
            Assert.AreEqual($"https://ff.web.sdo.com/web8/index.html#/newstab/newscont/{expectedId}", OfficialNewsUrl.BuildCanonicalUrl(newsId));
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("https://actff1.web.sdo.com/project/20261208Starlight_Celebration/dwzvq176l1ta/index.html")]
        [DataRow("https://actff1.web.sdo.com/20261030_ActivationCode/index.html#/index")]
        [DataRow("https://qu.sdo.com/product-detail/2133767888613572608")]
        [DataRow("https://ff.web.sdo.com/web8/index.html#/home")]
        [DataRow("https://ff.web.sdo.com/web8/index.html#/newstab/newscont/abc")]
        [DataRow("https://ff.web.sdo.com/web8/index.html#/newstab/newscont/0")]
        [DataRow("https://example.com/web8/index.html#/newstab/newscont/397200")]
        [DataRow("javascript:alert(1)")]
        public void OfficialNewsUrl_NonNewsOrInvalidUrls_ReturnFalse(string? url)
        {
            var matched = OfficialNewsUrl.TryExtractNewsId(url, out var newsId);

            Assert.IsFalse(matched);
            Assert.AreEqual(string.Empty, newsId);
        }

        [TestMethod]
        public void SdoNewsDetailResponse_DeserializesWithSourceGenContext()
        {
            const string json = @"{
              ""Code"": ""0"",
              ""Message"": """",
              ""Data"": {
                ""Id"": 397200,
                ""CategoryCode"": ""5310"",
                ""Title"": ""道具商城现已上架：往年降神节道具"",
                ""Summary"": ""最终幻想14道具商城现已上架"",
                ""Author"": """",
                ""PublishDate"": ""2026/12/28 16:10:00"",
                ""OutLink"": """",
                ""HomeImagePath"": ""https://fu5.web.sdo.com/10036/202612/17984413068840.jpg"",
                ""Content"": ""<p>亲爱的冒险者：</p>""
              }
            }";

            var response = JsonSerializer.Deserialize(json, CommonJsonContext.Default.SdoNewsDetailResponse);

            Assert.IsNotNull(response);
            Assert.IsNotNull(response.Data);
            Assert.AreEqual("397200", response.Data.Id);
            Assert.AreEqual("道具商城现已上架：往年降神节道具", response.Data.Title);
            Assert.AreEqual("热点资讯", NewsDetailData.GetCategoryDisplayName(response.Data.CategoryCode));
            Assert.IsFalse(response.Data.IsMaintenanceCategory);
            Assert.AreEqual(2026, response.Data.PublishDate.Year);
            Assert.AreEqual("<p>亲爱的冒险者：</p>", response.Data.Content);
        }

        [TestMethod]
        public void NewsHtmlParser_SdoAnnouncementSample_ParsesHeadingsImagesLinksAndAlignment()
        {
            const string html = @"
<p>亲爱的冒险者：</p>
<p>&nbsp; &nbsp; &nbsp; &nbsp;最终幻想14道具商城现已上架&ldquo;往年降神节道具&rdquo;。</p>
<p>&nbsp;</p>
<p>&nbsp;</p>
<p style=""text-align:center""><img alt=""a"" src=""https://fu5.web.sdo.com/10036/202612/17984394294680.jpg"" width=""600"" /></p>
<p style=""border-bottom:3px solid #75b324;margin-bottom: 5px;""><span style=""color:#6b993d;""><span style=""font-size:18px;"">新道具上架</span></span></p>
<p><img alt="""" height=""12"" src=""http://fu2.sdo.com/icon.png"" width=""12"" /><strong><span style=""color:#DAA520;"">L47D</span></strong></p>
<p><a href=""https://ff.web.sdo.com/web8/index.html#/newstab/newscont/395598"" target=""_blank""><strong><span style=""color:#FF8C00;"">前往阅读&gt;&gt;&gt;</span></strong></a></p>
<p><a href=""https://qu.sdo.com/personal-center?merchantId=1"" target=""_blank""><strong><span style=""color:#FF8C00;"">兑换入口&gt;&gt;&gt;</span></strong></a></p>
<p>・<a href=""https://qryai.crm.sdo.com/?gameid=100001900"" target=""_blank"">盛趣游戏彩虹客服专区&gt;&gt;&gt;</a></p>
<p style=""text-align: right;"">《最终幻想14》运营团队</p>
<script>alert('xss')</script>";

            var doc = NewsHtmlParser.Parse(html);

            // 空段落与 script 已被过滤
            Assert.IsFalse(doc.IsEmpty);
            Assert.AreEqual(9, doc.Blocks.Count);

            var intro = doc.Blocks[1] as NewsParagraphBlock;
            Assert.IsNotNull(intro);
            var introRun = intro.Inlines.OfType<NewsTextRun>().Single();
            Assert.AreEqual("最终幻想14道具商城现已上架“往年降神节道具”。", introRun.Text);

            var imageBlock = doc.Blocks[2] as NewsImageBlock;
            Assert.IsNotNull(imageBlock);
            Assert.AreEqual("https://fu5.web.sdo.com/10036/202612/17984394294680.jpg", imageBlock.SourceUrl);
            Assert.AreEqual(600, imageBlock.Width);
            Assert.AreEqual(NewsTextAlignment.Center, imageBlock.Alignment);

            var heading = doc.Blocks[3] as NewsHeadingBlock;
            Assert.IsNotNull(heading);
            Assert.IsTrue(heading.HasBottomBorder);
            Assert.AreEqual("#6b993d", heading.AccentColorHex);

            var inlineIconParagraph = doc.Blocks[4] as NewsParagraphBlock;
            Assert.IsNotNull(inlineIconParagraph);
            Assert.AreEqual(1, inlineIconParagraph.Inlines.OfType<NewsInlineImage>().Count());
            var codeRun = inlineIconParagraph.Inlines.OfType<NewsTextRun>().Single();
            Assert.AreEqual("L47D", codeRun.Text);
            Assert.IsTrue(codeRun.Bold);
            Assert.AreEqual("#DAA520", codeRun.ColorHex);

            var officialActionLink = doc.Blocks[5] as NewsActionLinkBlock;
            Assert.IsNotNull(officialActionLink);
            Assert.AreEqual("前往阅读", officialActionLink.Text);
            Assert.IsTrue(officialActionLink.IsOfficialNewsLink);
            Assert.AreEqual("395598", officialActionLink.OfficialNewsId);

            var externalActionLink = doc.Blocks[6] as NewsActionLinkBlock;
            Assert.IsNotNull(externalActionLink);
            Assert.AreEqual("兑换入口", externalActionLink.Text);
            Assert.IsFalse(externalActionLink.IsOfficialNewsLink);

            var inlineLinkParagraph = doc.Blocks[7] as NewsParagraphBlock;
            Assert.IsNotNull(inlineLinkParagraph);
            Assert.IsTrue(inlineLinkParagraph.Inlines.OfType<NewsTextRun>().Any(r => r.LinkUrl == "https://qryai.crm.sdo.com/?gameid=100001900"));

            var signature = doc.Blocks[8] as NewsParagraphBlock;
            Assert.IsNotNull(signature);
            Assert.AreEqual(NewsTextAlignment.Right, signature.Alignment);
        }

        [TestMethod]
        public void NewsHtmlParser_ListsTablesQuotesAndDividers_ParsesStructurally()
        {
            const string html = @"
<h2>维护详情</h2>
<ul><li>第一项</li><li>第二项</li></ul>
<table>
  <tr><th>服务器</th><th>状态</th></tr>
  <tr><td>陆行鸟</td><td>正常</td></tr>
</table>
<blockquote><p>请提前在安全区域下线。</p></blockquote>
<hr /><hr />
<p>结束</p>";

            var doc = NewsHtmlParser.Parse(html);

            Assert.AreEqual(6, doc.Blocks.Count);
            Assert.IsInstanceOfType(doc.Blocks[0], typeof(NewsHeadingBlock));

            var list = doc.Blocks[1] as NewsListBlock;
            Assert.IsNotNull(list);
            Assert.IsFalse(list.IsOrdered);
            Assert.AreEqual(2, list.Items.Count);

            var table = doc.Blocks[2] as NewsTableBlock;
            Assert.IsNotNull(table);
            Assert.AreEqual(2, table.Rows.Count);
            Assert.IsTrue(table.Rows[0].Cells[0].IsHeader);

            var quote = doc.Blocks[3] as NewsQuoteBlock;
            Assert.IsNotNull(quote);
            Assert.AreEqual(1, quote.Children.Count);

            Assert.IsInstanceOfType(doc.Blocks[4], typeof(NewsDividerBlock));
            Assert.IsInstanceOfType(doc.Blocks[5], typeof(NewsParagraphBlock));
        }
    }
}
