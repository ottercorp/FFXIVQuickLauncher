#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace XIVLauncher.Common.Game
{
    public enum NewsTextAlignment
    {
        Left = 0,
        Center = 1,
        Right = 2,
    }

    /// <summary>
    /// 解析后的结构化官网新闻文档，供原生 UI 层直接构建可视化控件树。
    /// </summary>
    public sealed class NewsDocument
    {
        public NewsDocument(IReadOnlyList<NewsBlock> blocks)
        {
            Blocks = blocks;
        }

        public IReadOnlyList<NewsBlock> Blocks { get; }

        public bool IsEmpty => Blocks.Count == 0;
    }

    public abstract record NewsBlock;

    public sealed record NewsHeadingBlock(
        int Level,
        IReadOnlyList<NewsInline> Inlines,
        string? AccentColorHex,
        bool HasBottomBorder,
        NewsTextAlignment Alignment) : NewsBlock;

    public sealed record NewsParagraphBlock(
        IReadOnlyList<NewsInline> Inlines,
        NewsTextAlignment Alignment,
        int IndentLevel) : NewsBlock;

    public sealed record NewsImageBlock(
        string SourceUrl,
        string AltText,
        int? Width,
        int? Height,
        string? LinkUrl,
        NewsTextAlignment Alignment) : NewsBlock;

    public sealed record NewsActionLinkBlock(
        string Text,
        string Url,
        bool IsOfficialNewsLink,
        string? OfficialNewsId,
        string? ColorHex,
        NewsTextAlignment Alignment) : NewsBlock;

    public sealed record NewsListBlock(
        bool IsOrdered,
        IReadOnlyList<IReadOnlyList<NewsInline>> Items) : NewsBlock;

    public sealed record NewsTableCell(
        bool IsHeader,
        int ColSpan,
        IReadOnlyList<NewsInline> Inlines,
        NewsTextAlignment Alignment);

    public sealed record NewsTableRow(IReadOnlyList<NewsTableCell> Cells);

    public sealed record NewsTableBlock(IReadOnlyList<NewsTableRow> Rows) : NewsBlock;

    public sealed record NewsQuoteBlock(IReadOnlyList<NewsBlock> Children) : NewsBlock;

    public sealed record NewsDividerBlock() : NewsBlock;

    public abstract record NewsInline;

    public sealed record NewsTextRun(
        string Text,
        bool Bold,
        bool Italic,
        bool Underline,
        bool Strikethrough,
        string? ColorHex,
        double? FontSize,
        string? LinkUrl) : NewsInline;

    public sealed record NewsLineBreakInline() : NewsInline;

    public sealed record NewsInlineImage(
        string SourceUrl,
        string AltText,
        int? Width,
        int? Height,
        string? LinkUrl) : NewsInline;

    /// <summary>
    /// 面向盛趣官网 CKEditor 富文本公告的轻量、零依赖、容错 HTML 解析器。
    /// 将原始 HTML 清洗并转换为结构化块级/行内节点，避免 WebView 依赖并保证原生排版整洁。
    /// </summary>
    public static class NewsHtmlParser
    {
        private const int InlineIconMaxDimension = 28;
        private const double HeadingFontSizeThreshold = 17.0;

        private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "area", "base", "br", "col", "embed", "hr", "img", "input",
            "link", "meta", "param", "source", "track", "wbr"
        };

        private static readonly HashSet<string> IgnoredContainerTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "script", "style", "noscript", "head", "iframe", "object", "svg"
        };

        private static readonly Regex AttributeRegex = new(
            @"([a-zA-Z_:][-a-zA-Z0-9_:.]*)\s*(?:=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'=<>`]+)))?",
            RegexOptions.Compiled);

        private static readonly Regex TrailingArrowRegex = new(
            @"[\s]*(?:>{2,}|》{2,}|»+|→+)\s*$",
            RegexOptions.Compiled);

        private static readonly Regex FontSizePxRegex = new(
            @"(\d+(?:\.\d+)?)\s*(px|pt|em|rem)?",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private sealed class HtmlNode
        {
            public bool IsText { get; init; }
            public string Text { get; init; } = string.Empty;
            public string TagName { get; init; } = string.Empty;
            public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
            public List<HtmlNode> Children { get; } = new();
        }

        private readonly record struct InlineStyleState(
            bool Bold,
            bool Italic,
            bool Underline,
            bool Strikethrough,
            string? ColorHex,
            double? FontSize,
            string? LinkUrl);

        public static NewsDocument Parse(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
                return new NewsDocument(Array.Empty<NewsBlock>());

            var root = ParseHtmlTree(html);
            var blocks = new List<NewsBlock>();
            ConvertChildrenToBlocks(root.Children, blocks, default);
            var cleaned = PostProcessBlocks(blocks);
            return new NewsDocument(cleaned);
        }

        /// <summary>
        /// 容错词法扫描并构造轻量化 DOM 树，安全跳过注释与脚本样式块。
        /// </summary>
        private static HtmlNode ParseHtmlTree(string html)
        {
            var root = new HtmlNode { TagName = "#document" };
            var stack = new Stack<HtmlNode>();
            stack.Push(root);

            var index = 0;
            var length = html.Length;

            while (index < length)
            {
                var lt = html.IndexOf('<', index);
                if (lt < 0)
                {
                    AppendRawText(stack.Peek(), html[index..]);
                    break;
                }

                if (lt > index)
                {
                    AppendRawText(stack.Peek(), html[index..lt]);
                }

                // HTML 注释
                if (lt + 3 < length && html.AsSpan(lt, 4).Equals("<!--", StringComparison.Ordinal))
                {
                    var endComment = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                    index = endComment >= 0 ? endComment + 3 : length;
                    continue;
                }

                // DOCTYPE 或 XML 处理指令
                if (lt + 1 < length && (html[lt + 1] == '!' || html[lt + 1] == '?'))
                {
                    var gtMeta = html.IndexOf('>', lt + 2);
                    index = gtMeta >= 0 ? gtMeta + 1 : length;
                    continue;
                }

                var gt = FindTagEnd(html, lt + 1);
                if (gt < 0)
                {
                    AppendRawText(stack.Peek(), html[lt..]);
                    break;
                }

                var tagContent = html.Substring(lt + 1, gt - lt - 1).Trim();
                index = gt + 1;

                if (string.IsNullOrEmpty(tagContent))
                    continue;

                // 闭合标签
                if (tagContent[0] == '/')
                {
                    var closingName = ExtractTagName(tagContent.AsSpan(1));
                    if (!string.IsNullOrEmpty(closingName))
                        PopUntilTag(stack, closingName);
                    continue;
                }

                var selfClosing = tagContent.EndsWith('/');
                if (selfClosing)
                    tagContent = tagContent[..^1].TrimEnd();

                var tagName = ExtractTagName(tagContent.AsSpan());
                if (string.IsNullOrEmpty(tagName))
                    continue;

                // 忽略 script / style 等不可见容器，直接跳到对应闭合标签之后
                if (IgnoredContainerTags.Contains(tagName))
                {
                    if (!selfClosing)
                    {
                        var closeToken = "</" + tagName;
                        var closeIdx = html.IndexOf(closeToken, index, StringComparison.OrdinalIgnoreCase);
                        if (closeIdx >= 0)
                        {
                            var closeGt = html.IndexOf('>', closeIdx + closeToken.Length);
                            index = closeGt >= 0 ? closeGt + 1 : length;
                        }
                        else
                        {
                            index = length;
                        }
                    }

                    continue;
                }

                // 处理常见省略闭合标签的情况（如 <p>...<p> 或 <li>...<li>）
                AutoCloseImplicitTag(stack, tagName);

                var node = new HtmlNode { TagName = tagName.ToLowerInvariant() };
                if (tagContent.Length > tagName.Length)
                    ParseAttributes(tagContent.Substring(tagName.Length), node.Attributes);

                stack.Peek().Children.Add(node);

                if (!selfClosing && !VoidTags.Contains(node.TagName))
                    stack.Push(node);
            }

            return root;
        }

        private static int FindTagEnd(string html, int startIndex)
        {
            char quote = '\0';
            for (var i = startIndex; i < html.Length; i++)
            {
                var ch = html[i];
                if (quote != '\0')
                {
                    if (ch == quote)
                        quote = '\0';
                }
                else if (ch is '"' or '\'')
                {
                    quote = ch;
                }
                else if (ch == '>')
                {
                    return i;
                }
            }

            return -1;
        }

        private static string ExtractTagName(ReadOnlySpan<char> span)
        {
            span = span.TrimStart();
            var end = 0;
            while (end < span.Length && !char.IsWhiteSpace(span[end]) && span[end] != '/')
                end++;
            return end > 0 ? span[..end].ToString() : string.Empty;
        }

        private static void ParseAttributes(string attrText, Dictionary<string, string> target)
        {
            foreach (Match match in AttributeRegex.Matches(attrText))
            {
                var name = match.Groups[1].Value;
                if (string.IsNullOrEmpty(name))
                    continue;

                var value = match.Groups[2].Success ? match.Groups[2].Value
                    : match.Groups[3].Success ? match.Groups[3].Value
                    : match.Groups[4].Success ? match.Groups[4].Value
                    : string.Empty;

                target[name] = WebUtility.HtmlDecode(value);
            }
        }

        private static void PopUntilTag(Stack<HtmlNode> stack, string tagName)
        {
            if (stack.Count <= 1)
                return;

            var depth = 0;
            var found = false;
            foreach (var item in stack)
            {
                if (item.TagName == "#document")
                    break;
                depth++;
                if (string.Equals(item.TagName, tagName, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
                return;

            for (var i = 0; i < depth; i++)
                stack.Pop();
        }

        private static void AutoCloseImplicitTag(Stack<HtmlNode> stack, string incomingTag)
        {
            if (stack.Count <= 1)
                return;

            var top = stack.Peek().TagName;
            if (string.Equals(incomingTag, "p", StringComparison.OrdinalIgnoreCase) && top == "p")
            {
                stack.Pop();
            }
            else if (string.Equals(incomingTag, "li", StringComparison.OrdinalIgnoreCase) && top == "li")
            {
                stack.Pop();
            }
            else if ((string.Equals(incomingTag, "td", StringComparison.OrdinalIgnoreCase)
                      || string.Equals(incomingTag, "th", StringComparison.OrdinalIgnoreCase))
                     && top is "td" or "th")
            {
                stack.Pop();
            }
            else if (string.Equals(incomingTag, "tr", StringComparison.OrdinalIgnoreCase) && top is "td" or "th" or "tr")
            {
                while (stack.Count > 1 && stack.Peek().TagName is "td" or "th" or "tr")
                    stack.Pop();
            }
        }

        private static void AppendRawText(HtmlNode parent, string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return;

            parent.Children.Add(new HtmlNode { IsText = true, Text = raw });
        }

        private static void ConvertChildrenToBlocks(List<HtmlNode> children, List<NewsBlock> output, InlineStyleState inheritedStyle)
        {
            var pendingInlines = new List<NewsInline>();

            void FlushPendingInlines()
            {
                if (pendingInlines.Count == 0)
                    return;

                EmitFlowSegmentAsBlocks(pendingInlines, NewsTextAlignment.Left, null, hasBottomBorder: false, output);
                pendingInlines.Clear();
            }

            foreach (var child in children)
            {
                if (child.IsText)
                {
                    var text = DecodeTextNode(child.Text);
                    if (!string.IsNullOrEmpty(text))
                        pendingInlines.Add(CreateTextRun(text, inheritedStyle));
                    continue;
                }

                switch (child.TagName)
                {
                    case "h1":
                    case "h2":
                    case "h3":
                    case "h4":
                    case "h5":
                    case "h6":
                        FlushPendingInlines();
                        EmitHeadingNode(child, inheritedStyle, output);
                        break;

                    case "p":
                    case "section":
                    case "article":
                    case "header":
                    case "footer":
                    case "figure":
                        FlushPendingInlines();
                        EmitParagraphContainerNode(child, inheritedStyle, output);
                        break;

                    case "div":
                        FlushPendingInlines();
                        if (ContainsBlockDescendant(child))
                            ConvertChildrenToBlocks(child.Children, output, MergeStyle(child, inheritedStyle));
                        else
                            EmitParagraphContainerNode(child, inheritedStyle, output);
                        break;

                    case "ul":
                    case "ol":
                        FlushPendingInlines();
                        EmitListNode(child, inheritedStyle, output);
                        break;

                    case "table":
                        FlushPendingInlines();
                        EmitTableNode(child, inheritedStyle, output);
                        break;

                    case "blockquote":
                        FlushPendingInlines();
                        var quoteChildren = new List<NewsBlock>();
                        ConvertChildrenToBlocks(child.Children, quoteChildren, MergeStyle(child, inheritedStyle));
                        var cleanedQuote = PostProcessBlocks(quoteChildren);
                        if (cleanedQuote.Count > 0)
                            output.Add(new NewsQuoteBlock(cleanedQuote));
                        break;

                    case "hr":
                        FlushPendingInlines();
                        output.Add(new NewsDividerBlock());
                        break;

                    default:
                        CollectInlines(child, inheritedStyle, pendingInlines);
                        break;
                }
            }

            FlushPendingInlines();
        }

        private static bool ContainsBlockDescendant(HtmlNode node)
        {
            foreach (var child in node.Children)
            {
                if (child.IsText)
                    continue;

                if (child.TagName is "p" or "div" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
                    or "ul" or "ol" or "table" or "blockquote" or "hr" or "section" or "article")
                {
                    return true;
                }
            }

            return false;
        }

        private static void EmitHeadingNode(HtmlNode node, InlineStyleState inheritedStyle, List<NewsBlock> output)
        {
            var level = node.TagName[1] - '0';
            var style = MergeStyle(node, inheritedStyle);
            var alignment = ParseAlignment(node);
            var hasBottomBorder = HasBottomBorderStyle(node);
            var inlines = new List<NewsInline>();
            foreach (var child in node.Children)
                CollectInlines(child, style, inlines);

            var normalized = NormalizeInlines(inlines, trimLeadingFakeIndent: true, out _);
            if (normalized.Count == 0)
                return;

            var accent = FindDominantColor(normalized) ?? style.ColorHex;
            output.Add(new NewsHeadingBlock(level, normalized, accent, hasBottomBorder, alignment));
        }

        private static void EmitParagraphContainerNode(HtmlNode node, InlineStyleState inheritedStyle, List<NewsBlock> output)
        {
            var style = MergeStyle(node, inheritedStyle);
            var alignment = ParseAlignment(node);
            var hasBottomBorder = HasBottomBorderStyle(node);

            var rawInlines = new List<NewsInline>();
            foreach (var child in node.Children)
                CollectInlines(child, style, rawInlines);

            EmitFlowSegmentAsBlocks(rawInlines, alignment, style.ColorHex, hasBottomBorder, output);
        }

        private static void EmitFlowSegmentAsBlocks(
            List<NewsInline> rawInlines,
            NewsTextAlignment alignment,
            string? containerColor,
            bool hasBottomBorder,
            List<NewsBlock> output)
        {
            if (rawInlines.Count == 0)
                return;

            // 若段落里混排了大图（宽度/高度 > 28px 且非小图标），按大图为边界拆分为独立图片块与文本段
            var currentTextRunGroup = new List<NewsInline>();

            void FlushTextGroup()
            {
                if (currentTextRunGroup.Count == 0)
                    return;

                EmitNonImageParagraph(currentTextRunGroup, alignment, containerColor, hasBottomBorder, output);
                currentTextRunGroup.Clear();
            }

            var hasVisibleText = HasAnyNonWhitespaceText(rawInlines);

            foreach (var inline in rawInlines)
            {
                if (inline is NewsInlineImage img && ShouldPromoteToBlockImage(img, hasVisibleText))
                {
                    FlushTextGroup();
                    output.Add(new NewsImageBlock(img.SourceUrl, img.AltText, img.Width, img.Height, img.LinkUrl, alignment));
                }
                else
                {
                    currentTextRunGroup.Add(inline);
                }
            }

            FlushTextGroup();
        }

        private static bool ShouldPromoteToBlockImage(NewsInlineImage img, bool paragraphHasVisibleText)
        {
            // 明确尺寸小于等于 28px 的小装饰图标（如标题前小菱形/小徽标）始终保留为行内图标
            if ((img.Width.HasValue && img.Width.Value <= InlineIconMaxDimension)
                || (img.Height.HasValue && img.Height.Value <= InlineIconMaxDimension))
            {
                // 例外：极宽的细装饰分割条（如 890x21）单独成行时升级为块级图片
                if (!paragraphHasVisibleText && img.Width is >= 180)
                    return true;

                return false;
            }

            // 未声明尺寸但与文字同行时，若整段没有其他文字则作为块级图，否则也按块级图拆分避免行内撑爆行高
            return true;
        }

        private static void EmitNonImageParagraph(
            List<NewsInline> rawInlines,
            NewsTextAlignment alignment,
            string? containerColor,
            bool hasBottomBorder,
            List<NewsBlock> output)
        {
            var normalized = NormalizeInlines(rawInlines, trimLeadingFakeIndent: true, out var indentLevel);
            if (normalized.Count == 0)
                return;

            // 检测独立 CTA 链接段落（例如：<p><a href="...">兑换入口>>></a></p>）
            if (!hasBottomBorder && TryBuildStandaloneActionLink(normalized, alignment, out var actionLink))
            {
                output.Add(actionLink);
                return;
            }

            // 检测官网 CKEditor 用 <p style="border-bottom:..."> 或大字号 span 模拟的小节标题
            if (hasBottomBorder || IsHeadingLikeParagraph(normalized))
            {
                var accent = FindDominantColor(normalized) ?? containerColor;
                var level = hasBottomBorder ? 2 : 3;
                output.Add(new NewsHeadingBlock(level, normalized, accent, hasBottomBorder, alignment));
                return;
            }

            output.Add(new NewsParagraphBlock(normalized, alignment, indentLevel));
        }

        private static bool TryBuildStandaloneActionLink(
            IReadOnlyList<NewsInline> inlines,
            NewsTextAlignment alignment,
            out NewsActionLinkBlock actionLink)
        {
            actionLink = default!;
            string? linkUrl = null;
            string? colorHex = null;
            var labelBuilder = new StringBuilder();

            foreach (var inline in inlines)
            {
                if (inline is NewsLineBreakInline)
                    return false;

                if (inline is NewsInlineImage)
                    return false;

                if (inline is NewsTextRun run)
                {
                    if (string.IsNullOrWhiteSpace(run.Text))
                        continue;

                    if (string.IsNullOrEmpty(run.LinkUrl))
                        return false;

                    if (linkUrl == null)
                        linkUrl = run.LinkUrl;
                    else if (!string.Equals(linkUrl, run.LinkUrl, StringComparison.Ordinal))
                        return false;

                    colorHex ??= run.ColorHex;
                    labelBuilder.Append(run.Text);
                }
            }

            if (string.IsNullOrEmpty(linkUrl))
                return false;

            var rawLabel = labelBuilder.ToString().Trim();
            if (string.IsNullOrEmpty(rawLabel) || rawLabel.Length > 48)
                return false;

            var cleanedLabel = TrailingArrowRegex.Replace(rawLabel, string.Empty).Trim();
            if (string.IsNullOrEmpty(cleanedLabel))
                cleanedLabel = rawLabel;

            var isOfficial = OfficialNewsUrl.TryExtractNewsId(linkUrl, out var officialNewsId);
            actionLink = new NewsActionLinkBlock(
                cleanedLabel,
                linkUrl,
                isOfficial,
                isOfficial ? officialNewsId : null,
                colorHex,
                alignment);
            return true;
        }

        private static bool IsHeadingLikeParagraph(IReadOnlyList<NewsInline> inlines)
        {
            var hasText = false;
            var totalLength = 0;

            foreach (var inline in inlines)
            {
                if (inline is NewsLineBreakInline)
                    return false;

                if (inline is NewsTextRun run && !string.IsNullOrWhiteSpace(run.Text))
                {
                    if (!string.IsNullOrEmpty(run.LinkUrl))
                        return false;

                    hasText = true;
                    totalLength += run.Text.Trim().Length;
                    if (!run.FontSize.HasValue || run.FontSize.Value < HeadingFontSizeThreshold)
                        return false;
                }
            }

            return hasText && totalLength <= 42;
        }

        private static void EmitListNode(HtmlNode listNode, InlineStyleState inheritedStyle, List<NewsBlock> output)
        {
            var isOrdered = listNode.TagName == "ol";
            var items = new List<IReadOnlyList<NewsInline>>();
            var listStyle = MergeStyle(listNode, inheritedStyle);

            foreach (var child in listNode.Children)
            {
                if (child.IsText || child.TagName != "li")
                    continue;

                var itemStyle = MergeStyle(child, listStyle);
                var itemInlines = new List<NewsInline>();
                foreach (var grandChild in child.Children)
                    CollectInlines(grandChild, itemStyle, itemInlines);

                var normalized = NormalizeInlines(itemInlines, trimLeadingFakeIndent: true, out _);
                if (normalized.Count > 0)
                    items.Add(normalized);
            }

            if (items.Count > 0)
                output.Add(new NewsListBlock(isOrdered, items));
        }

        private static void EmitTableNode(HtmlNode tableNode, InlineStyleState inheritedStyle, List<NewsBlock> output)
        {
            var rows = new List<NewsTableRow>();
            CollectTableRows(tableNode, MergeStyle(tableNode, inheritedStyle), rows);
            if (rows.Count > 0)
                output.Add(new NewsTableBlock(rows));
        }

        private static void CollectTableRows(HtmlNode container, InlineStyleState inheritedStyle, List<NewsTableRow> rows)
        {
            foreach (var child in container.Children)
            {
                if (child.IsText)
                    continue;

                if (child.TagName is "thead" or "tbody" or "tfoot")
                {
                    CollectTableRows(child, MergeStyle(child, inheritedStyle), rows);
                    continue;
                }

                if (child.TagName != "tr")
                    continue;

                var rowStyle = MergeStyle(child, inheritedStyle);
                var cells = new List<NewsTableCell>();

                foreach (var cellNode in child.Children)
                {
                    if (cellNode.IsText || cellNode.TagName is not ("td" or "th"))
                        continue;

                    var isHeader = cellNode.TagName == "th";
                    var cellStyle = MergeStyle(cellNode, rowStyle);
                    if (isHeader)
                        cellStyle = cellStyle with { Bold = true };

                    var cellInlines = new List<NewsInline>();
                    foreach (var cellChild in cellNode.Children)
                        CollectInlines(cellChild, cellStyle, cellInlines);

                    var normalized = NormalizeInlines(cellInlines, trimLeadingFakeIndent: true, out _);
                    var colSpan = ParsePositiveInt(cellNode.Attributes.GetValueOrDefault("colspan")) ?? 1;
                    cells.Add(new NewsTableCell(isHeader, Math.Clamp(colSpan, 1, 12), normalized, ParseAlignment(cellNode)));
                }

                if (cells.Count > 0)
                    rows.Add(new NewsTableRow(cells));
            }
        }

        private static void CollectInlines(HtmlNode node, InlineStyleState inheritedStyle, List<NewsInline> output)
        {
            if (node.IsText)
            {
                var text = DecodeTextNode(node.Text);
                if (!string.IsNullOrEmpty(text))
                    output.Add(CreateTextRun(text, inheritedStyle));
                return;
            }

            switch (node.TagName)
            {
                case "br":
                    output.Add(new NewsLineBreakInline());
                    return;

                case "img":
                {
                    var rawSrc = node.Attributes.GetValueOrDefault("src");
                    var resolvedUrl = NormalizeUrl(rawSrc);
                    if (!string.IsNullOrEmpty(resolvedUrl))
                    {
                        var alt = node.Attributes.GetValueOrDefault("alt") ?? string.Empty;
                        var width = ParseDimension(node, "width");
                        var height = ParseDimension(node, "height");
                        output.Add(new NewsInlineImage(resolvedUrl, alt, width, height, inheritedStyle.LinkUrl));
                    }

                    return;
                }

                default:
                {
                    var merged = MergeStyle(node, inheritedStyle);
                    foreach (var child in node.Children)
                        CollectInlines(child, merged, output);
                    return;
                }
            }
        }

        private static InlineStyleState MergeStyle(HtmlNode node, InlineStyleState parent)
        {
            var bold = parent.Bold || node.TagName is "strong" or "b";
            var italic = parent.Italic || node.TagName is "em" or "i";
            var underline = parent.Underline || node.TagName == "u";
            var strikethrough = parent.Strikethrough || node.TagName is "s" or "del" or "strike";
            var color = parent.ColorHex;
            var fontSize = parent.FontSize;
            var linkUrl = parent.LinkUrl;

            if (node.TagName == "a")
            {
                var resolvedHref = NormalizeUrl(node.Attributes.GetValueOrDefault("href"));
                if (!string.IsNullOrEmpty(resolvedHref))
                    linkUrl = resolvedHref;
            }

            if (node.TagName == "font")
            {
                if (node.Attributes.TryGetValue("color", out var fontColor) && !string.IsNullOrWhiteSpace(fontColor))
                    color = fontColor.Trim();
            }

            if (node.Attributes.TryGetValue("style", out var styleAttr) && !string.IsNullOrWhiteSpace(styleAttr))
            {
                foreach (var declaration in styleAttr.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var colon = declaration.IndexOf(':');
                    if (colon <= 0)
                        continue;

                    var prop = declaration[..colon].Trim().ToLowerInvariant();
                    var val = declaration[(colon + 1)..].Trim();
                    if (string.IsNullOrEmpty(val))
                        continue;

                    switch (prop)
                    {
                        case "color":
                            color = val;
                            break;
                        case "font-weight":
                            if (val.Contains("bold", StringComparison.OrdinalIgnoreCase)
                                || (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var weight) && weight >= 600))
                            {
                                bold = true;
                            }
                            else if (val.Contains("normal", StringComparison.OrdinalIgnoreCase))
                            {
                                bold = false;
                            }
                            break;
                        case "font-style":
                            if (val.Contains("italic", StringComparison.OrdinalIgnoreCase)
                                || val.Contains("oblique", StringComparison.OrdinalIgnoreCase))
                            {
                                italic = true;
                            }
                            break;
                        case "text-decoration":
                            if (val.Contains("underline", StringComparison.OrdinalIgnoreCase))
                                underline = true;
                            if (val.Contains("line-through", StringComparison.OrdinalIgnoreCase))
                                strikethrough = true;
                            break;
                        case "font-size":
                            if (TryParseFontSizePx(val, out var parsedPx))
                                fontSize = parsedPx;
                            break;
                    }
                }
            }

            return new InlineStyleState(bold, italic, underline, strikethrough, color, fontSize, linkUrl);
        }

        private static bool TryParseFontSizePx(string value, out double px)
        {
            px = 0;
            var match = FontSizePxRegex.Match(value);
            if (!match.Success)
                return false;

            if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var numeric) || numeric <= 0)
                return false;

            var unit = match.Groups[2].Value.ToLowerInvariant();
            px = unit switch
            {
                "pt" => numeric * 1.3333,
                "em" or "rem" => numeric * 14.0,
                _ => numeric,
            };

            return px is >= 9.0 and <= 48.0;
        }

        private static NewsTextAlignment ParseAlignment(HtmlNode node)
        {
            if (node.Attributes.TryGetValue("align", out var alignAttr))
            {
                var parsed = ParseAlignmentValue(alignAttr);
                if (parsed.HasValue)
                    return parsed.Value;
            }

            if (node.Attributes.TryGetValue("style", out var styleAttr) && !string.IsNullOrWhiteSpace(styleAttr))
            {
                foreach (var declaration in styleAttr.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var colon = declaration.IndexOf(':');
                    if (colon <= 0)
                        continue;

                    if (string.Equals(declaration[..colon].Trim(), "text-align", StringComparison.OrdinalIgnoreCase))
                    {
                        var parsed = ParseAlignmentValue(declaration[(colon + 1)..]);
                        if (parsed.HasValue)
                            return parsed.Value;
                    }
                }
            }

            return NewsTextAlignment.Left;
        }

        private static NewsTextAlignment? ParseAlignmentValue(string value)
        {
            var normalized = value.Trim().ToLowerInvariant();
            return normalized switch
            {
                "center" => NewsTextAlignment.Center,
                "right" => NewsTextAlignment.Right,
                "left" => NewsTextAlignment.Left,
                _ => null,
            };
        }

        private static bool HasBottomBorderStyle(HtmlNode node)
        {
            if (!node.Attributes.TryGetValue("style", out var styleAttr) || string.IsNullOrWhiteSpace(styleAttr))
                return false;

            return styleAttr.Contains("border-bottom", StringComparison.OrdinalIgnoreCase)
                   && !styleAttr.Contains("border-bottom: none", StringComparison.OrdinalIgnoreCase)
                   && !styleAttr.Contains("border-bottom:none", StringComparison.OrdinalIgnoreCase)
                   && !styleAttr.Contains("border-bottom: 0", StringComparison.OrdinalIgnoreCase);
        }

        private static int? ParseDimension(HtmlNode node, string attributeName)
        {
            if (node.Attributes.TryGetValue(attributeName, out var raw))
            {
                var parsed = ParsePositiveInt(raw);
                if (parsed.HasValue)
                    return parsed;
            }

            if (node.Attributes.TryGetValue("style", out var styleAttr) && !string.IsNullOrWhiteSpace(styleAttr))
            {
                foreach (var declaration in styleAttr.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var colon = declaration.IndexOf(':');
                    if (colon <= 0)
                        continue;

                    if (string.Equals(declaration[..colon].Trim(), attributeName, StringComparison.OrdinalIgnoreCase))
                    {
                        var val = declaration[(colon + 1)..].Trim();
                        if (val.EndsWith("px", StringComparison.OrdinalIgnoreCase))
                            val = val[..^2].Trim();

                        var parsed = ParsePositiveInt(val);
                        if (parsed.HasValue)
                            return parsed;
                    }
                }
            }

            return null;
        }

        private static int? ParsePositiveInt(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var trimmed = raw.Trim();
            if (trimmed.EndsWith("px", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed[..^2].Trim();

            return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) && val > 0
                ? val
                : null;
        }

        private static string? NormalizeUrl(string? rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl))
                return null;

            var trimmed = rawUrl.Trim();
            if (trimmed.StartsWith('#'))
                return null;

            if (trimmed.StartsWith("//", StringComparison.Ordinal))
                trimmed = "https:" + trimmed;
            else if (trimmed.StartsWith('/'))
                trimmed = "https://ff.web.sdo.com" + trimmed;

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
                return null;

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return uri.AbsoluteUri;
        }

        private static string DecodeTextNode(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            // 先按 HTML 规范折叠源码中的换行/制表符为单个空格，同时保留显式 &nbsp; 供后续智能缩进识别
            var sb = new StringBuilder(raw.Length);
            var previousWasAsciiSpace = false;
            foreach (var ch in raw)
            {
                if (ch is '\r' or '\n' or '\t')
                {
                    if (!previousWasAsciiSpace)
                    {
                        sb.Append(' ');
                        previousWasAsciiSpace = true;
                    }
                }
                else
                {
                    sb.Append(ch);
                    previousWasAsciiSpace = ch == ' ';
                }
            }

            return WebUtility.HtmlDecode(sb.ToString());
        }

        private static NewsTextRun CreateTextRun(string text, InlineStyleState style) =>
            new(text, style.Bold, style.Italic, style.Underline, style.Strikethrough, style.ColorHex, style.FontSize, style.LinkUrl);

        private static IReadOnlyList<NewsInline> NormalizeInlines(
            List<NewsInline> rawInlines,
            bool trimLeadingFakeIndent,
            out int indentLevel)
        {
            indentLevel = 0;
            if (rawInlines.Count == 0)
                return Array.Empty<NewsInline>();

            // 合并相邻且样式完全一致的纯文本 Run，减少视觉树节点数量
            var merged = new List<NewsInline>(rawInlines.Count);
            foreach (var item in rawInlines)
            {
                if (item is NewsTextRun run)
                {
                    var normalizedText = run.Text.Replace('\u00A0', ' ');
                    if (string.IsNullOrEmpty(normalizedText))
                        continue;

                    if (merged.Count > 0 && merged[^1] is NewsTextRun prev && HasSameStyle(prev, run))
                    {
                        merged[^1] = prev with { Text = prev.Text + normalizedText };
                    }
                    else
                    {
                        merged.Add(run with { Text = normalizedText });
                    }
                }
                else
                {
                    merged.Add(item);
                }
            }

            // 清理段落首部的无效空格与 CKEditor 伪首行缩进（保留子项列表式深缩进）
            var leadingSpaces = 0;
            while (merged.Count > 0 && merged[0] is NewsLineBreakInline)
                merged.RemoveAt(0);

            while (merged.Count > 0 && merged[0] is NewsTextRun firstRun)
            {
                var trimmedStart = firstRun.Text.TrimStart(' ', '\u3000');
                leadingSpaces += firstRun.Text.Length - trimmedStart.Length;
                if (trimmedStart.Length == 0)
                {
                    merged.RemoveAt(0);
                }
                else
                {
                    merged[0] = firstRun with { Text = trimLeadingFakeIndent ? trimmedStart : firstRun.Text };
                    break;
                }
            }

            // 清理段尾空白与尾随 <br>
            while (merged.Count > 0)
            {
                if (merged[^1] is NewsLineBreakInline)
                {
                    merged.RemoveAt(merged.Count - 1);
                    continue;
                }

                if (merged[^1] is NewsTextRun lastRun)
                {
                    var trimmedEnd = lastRun.Text.TrimEnd(' ', '\u3000');
                    if (trimmedEnd.Length == 0)
                    {
                        merged.RemoveAt(merged.Count - 1);
                        continue;
                    }

                    merged[^1] = lastRun with { Text = trimmedEnd };
                }

                break;
            }

            // 超过 9 个前导空格通常代表公告里的二级子条缩进（如处罚细则中的嵌套要点）
            if (trimLeadingFakeIndent && leadingSpaces >= 9)
                indentLevel = 1;

            // 若整段只剩纯空格或换行则返回空，自动折叠无效空段
            var hasContent = false;
            foreach (var inline in merged)
            {
                if (inline is NewsInlineImage)
                {
                    hasContent = true;
                    break;
                }

                if (inline is NewsTextRun r && !string.IsNullOrWhiteSpace(r.Text))
                {
                    hasContent = true;
                    break;
                }
            }

            return hasContent ? merged : Array.Empty<NewsInline>();
        }

        private static bool HasSameStyle(NewsTextRun a, NewsTextRun b) =>
            a.Bold == b.Bold
            && a.Italic == b.Italic
            && a.Underline == b.Underline
            && a.Strikethrough == b.Strikethrough
            && string.Equals(a.ColorHex, b.ColorHex, StringComparison.OrdinalIgnoreCase)
            && Nullable.Equals(a.FontSize, b.FontSize)
            && string.Equals(a.LinkUrl, b.LinkUrl, StringComparison.Ordinal);

        private static bool HasAnyNonWhitespaceText(List<NewsInline> inlines)
        {
            foreach (var inline in inlines)
            {
                if (inline is NewsTextRun run && !string.IsNullOrWhiteSpace(run.Text.Replace('\u00A0', ' ')))
                    return true;
            }

            return false;
        }

        private static string? FindDominantColor(IReadOnlyList<NewsInline> inlines)
        {
            foreach (var inline in inlines)
            {
                if (inline is NewsTextRun run && !string.IsNullOrWhiteSpace(run.Text) && !string.IsNullOrWhiteSpace(run.ColorHex))
                    return run.ColorHex;
            }

            return null;
        }

        private static IReadOnlyList<NewsBlock> PostProcessBlocks(List<NewsBlock> blocks)
        {
            if (blocks.Count == 0)
                return Array.Empty<NewsBlock>();

            // 折叠连续分割线，避免首尾出现无意义的分割线
            var result = new List<NewsBlock>(blocks.Count);
            foreach (var block in blocks)
            {
                if (block is NewsDividerBlock)
                {
                    if (result.Count == 0 || result[^1] is NewsDividerBlock)
                        continue;
                }

                result.Add(block);
            }

            while (result.Count > 0 && result[^1] is NewsDividerBlock)
                result.RemoveAt(result.Count - 1);

            return result;
        }
    }
}
