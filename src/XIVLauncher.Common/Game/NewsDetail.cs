#nullable enable

using System;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using XIVLauncher.Common.Serialization;

namespace XIVLauncher.Common.Game
{
    /// <summary>
    /// 盛趣新闻详情接口（cqnews.web.sdo.com/api/news/newsDetail）外层响应。
    /// </summary>
    public sealed class SdoNewsDetailResponse
    {
        [JsonPropertyName("Code")]
        public string? Code { get; set; }

        [JsonPropertyName("Message")]
        public string? Message { get; set; }

        [JsonPropertyName("Data")]
        public NewsDetailData? Data { get; set; }
    }

    /// <summary>
    /// 官网新闻详情正文实体。
    /// </summary>
    public sealed class NewsDetailData
    {
        [JsonPropertyName("Id")]
        public string? Id { get; set; }

        [JsonPropertyName("CategoryCode")]
        public string? CategoryCode { get; set; }

        [JsonPropertyName("Title")]
        public string? Title { get; set; }

        [JsonPropertyName("Summary")]
        public string? Summary { get; set; }

        [JsonPropertyName("Author")]
        public string? Author { get; set; }

        [JsonPropertyName("PublishDate")]
        [JsonConverter(typeof(LenientDateTimeOffsetConverter))]
        public DateTimeOffset PublishDate { get; set; }

        [JsonPropertyName("OutLink")]
        public string? OutLink { get; set; }

        [JsonPropertyName("HomeImagePath")]
        [JsonConverter(typeof(LenientUriConverter))]
        public Uri? HomeImagePath { get; set; }

        [JsonPropertyName("Content")]
        public string? Content { get; set; }

        /// <summary>
        /// 是否属于维护/重要系统公告分类（8324~8327）。
        /// </summary>
        public bool IsMaintenanceCategory =>
            TryParseCategoryCode(CategoryCode, out var code) && code is 8324 or 8325 or 8326 or 8327;

        /// <summary>
        /// 根据官网分类编码返回简洁易懂的中文标签名称。
        /// </summary>
        public static string GetCategoryDisplayName(string? categoryCode)
        {
            if (!TryParseCategoryCode(categoryCode, out var code))
                return "官方公告";

            return code switch
            {
                8324 or 8325 or 8326 or 8327 => "维护公告",
                5309 => "最新新闻",
                5310 => "热点资讯",
                5311 => "主题活动",
                5312 => "官方公告",
                5313 => "专题媒体",
                5203 => "精选活动",
                _ => "官方公告",
            };
        }

        private static bool TryParseCategoryCode(string? raw, out int code)
        {
            code = 0;
            return !string.IsNullOrWhiteSpace(raw)
                   && int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
        }
    }

    public partial class Headlines
    {
        private const string SdoNewsDetailUrlTemplate = "https://cqnews.web.sdo.com/api/news/newsDetail?gameCode=ff&id={0}";

        /// <summary>
        /// 从盛趣官网新闻详情接口拉取指定 ID 的新闻正文数据。
        /// </summary>
        public static async Task<NewsDetailData> GetNewsDetailAsync(
            Launcher game,
            string newsId,
            CancellationToken cancellationToken = default)
        {
            if (game == null)
                throw new ArgumentNullException(nameof(game));

            if (string.IsNullOrWhiteSpace(newsId))
                throw new ArgumentException("新闻 ID 不能为空。", nameof(newsId));

            var url = string.Format(CultureInfo.InvariantCulture, SdoNewsDetailUrlTemplate, Uri.EscapeDataString(newsId.Trim()));
            var rawBytes = await game.DownloadAsLauncher(url, ClientLanguage.ChineseSimplified, "*/*", cancellationToken)
                .ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            var json = Encoding.UTF8.GetString(rawBytes).TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(json) || json.TrimStart().StartsWith('<'))
                throw new InvalidOperationException("官网新闻接口返回了非 JSON 内容，请稍后重试或在浏览器打开。");

            var response = JsonSerializer.Deserialize(json, CommonJsonContext.Default.SdoNewsDetailResponse);
            if (response?.Data == null)
            {
                var detail = string.IsNullOrWhiteSpace(response?.Message) ? "未找到对应公告内容" : response!.Message;
                throw new InvalidOperationException($"读取公告详情失败：{detail}");
            }

            if (string.IsNullOrWhiteSpace(response.Data.Id))
                response.Data.Id = newsId.Trim();

            return response.Data;
        }
    }
}
