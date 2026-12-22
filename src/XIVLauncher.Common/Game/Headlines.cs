using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Web;
using Serilog;
using XIVLauncher.Common.Serialization;
using XIVLauncher.Common.Util;

namespace XIVLauncher.Common.Game
{
    public partial class Headlines
    {
        [JsonPropertyName("news")]
        public News[] News { get; set; }

        [JsonPropertyName("topics")]
        public News[] Topics { get; set; }

        [JsonPropertyName("pinned")]
        public News[] Pinned { get; set; }

        [JsonPropertyName("banner")]
        public Banner[] Banner { get; set; }
    }

    public class Banner
    {
        [JsonPropertyName("Title")]
        public string Title { get; set; }

        [JsonPropertyName("HomeImagePath")]
        [JsonConverter(typeof(LenientUriConverter))]
        public Uri LsbBanner { get; set; }

        [JsonPropertyName("OutLink")]
        [JsonConverter(typeof(LenientUriConverter))]
        public Uri Link { get; set; }

        [JsonPropertyName("order_priority")]
        public int? OrderPriority { get; set; }

        [JsonPropertyName("fix_order")]
        public int? FixOrder { get; set; }

        public int? NewsId
        {
            get
            {
                if (this.Link == null)
                    return null;

                var queryParams = HttpUtility.ParseQueryString(this.Link.Query);
                return int.TryParse(queryParams["id"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var newsId) ? newsId : null;
            }
        }
    }

    public class BannerRoot
    {
        [JsonPropertyName("banner")]
        public List<Banner> Banner { get; set; }
    }

    public class News
    {
        [JsonPropertyName("PublishDate")]
        [JsonConverter(typeof(LenientDateTimeOffsetConverter))]
        public DateTimeOffset Date { get; set; }

        [JsonPropertyName("Title")]
        public string Title { get; set; }

        [JsonPropertyName("Summary")]
        public string Summary { get; set; }

        [JsonPropertyName("HomeImagePath")]
        [JsonConverter(typeof(LenientUriConverter))]
        public Uri HomeImagePath { get; set; }

        [JsonPropertyName("Id")]
        public string Id { get; set; }

        [JsonPropertyName("CategoryCode")]
        public int CategoryCode { get; set; }

        public bool IsAnnouncement => this.CategoryCode is 8324 or 8325 or 8326 or 8327;

        public string Url => $"https://ff.web.sdo.com/web8/index.html#/newstab/newscont/{Id}";

        public string ShortDateText => Date != default ? Date.ToString("MM-dd", CultureInfo.InvariantCulture) : "--";

        public bool IsFollowUpNotice => string.Equals(this.Tag, "Follow-up", StringComparison.Ordinal);

        public bool IsImportantNotice => string.Equals(this.Tag, "Important", StringComparison.Ordinal);

        private string tag;

        public string Tag { get => this.tag ?? (this.IsAnnouncement ? "Follow-up" : ""); set => this.tag = value; }
    }

    public class SdoBanner {
        public Banner[] Data { get; set; }
    }

    public class SdoNews
    {
        public News[] Data { get; set; }
    }

    public partial class Headlines
    {
        public static async Task<Headlines> GetNews(Launcher game, ClientLanguage language, bool forceNa = false)
        {
            var headlines = new Headlines();
            headlines.Banner = await GetBanner(game);

            var banners = headlines.Banner ?? Array.Empty<Banner>();
            var bannerTitles = new HashSet<string>(banners
                .Where(banner => !string.IsNullOrWhiteSpace(banner.Title))
                .Select(banner => banner.Title), StringComparer.Ordinal);
            var bannerNewsIds = new HashSet<int>(banners
                .Select(banner => banner.NewsId)
                .Where(newsId => newsId.HasValue)
                .Select(newsId => newsId.Value));

            headlines.News = (await GetNews(game))?
                .Where(news => !IsBannerNews(news, bannerTitles, bannerNewsIds))
                .ToArray();
            return headlines;
        }

        private static bool IsBannerNews(News news, HashSet<string> bannerTitles, HashSet<int> bannerNewsIds)
        {
            return bannerTitles.Contains(news.Title) ||
                   int.TryParse(news.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var newsId) && bannerNewsIds.Contains(newsId);
        }

        private static async Task<Banner[]> GetBanner(Launcher game) {
            var json = Encoding.UTF8.GetString(await game.DownloadAsLauncher("https://cqnews.web.sdo.com/api/news/newsList?gameCode=ff&CategoryCode=5203&pageIndex=0&pageSize=8", ClientLanguage.ChineseSimplified, "*/*").ConfigureAwait(false));
            var sdoBanner = JsonSerializer.Deserialize(json, CommonJsonContext.Default.SdoBanner);
            return sdoBanner.Data;
        }

        private static async Task<News[]> GetNews(Launcher game)
        {
            var json = Encoding.UTF8.GetString(await game.DownloadAsLauncher("https://cqnews.web.sdo.com/api/news/newsList?gameCode=ff&CategoryCode=8324,8325,8326,8327,5309,5310,5311,5312,5313&pageIndex=0&pageSize=16", ClientLanguage.ChineseSimplified, "*/*").ConfigureAwait(false));
            var sdoNews = JsonSerializer.Deserialize(json, CommonJsonContext.Default.SdoNews);
            return sdoNews.Data;
        }
    }
}
