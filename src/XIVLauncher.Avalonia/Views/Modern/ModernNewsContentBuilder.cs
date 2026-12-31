#nullable enable

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Material.Icons;
using Material.Icons.Avalonia;
using XIVLauncher.Avalonia.Controls;
using XIVLauncher.Avalonia.Converters;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Common.Game;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 将解析后的 <see cref="NewsDocument"/> 渲染为原生 Avalonia 控件树：
    /// 1. 所有文本及行内超链接均采用原生 Run 渲染，保证同一行内文字与链接基线完全对齐、行高零膨胀；
    /// 2. 收集全部 SelectableTextBlock 元数据（纯文本与行内链接字符区间）交给选区控制器，支持整篇跨行/跨段选字复制；
    /// 3. 独立操作链接渲染为克制的胶囊按钮，图片按需异步加载并支持点击大图预览。
    /// </summary>
    internal sealed class ModernNewsContentBuilder
    {
        private const double MaxReadingImageWidth = 700.0;

        private readonly bool _isDarkTheme;
        private readonly Func<string, CancellationToken, Task<byte[]?>> _imageDownloader;
        private readonly Action<string> _onLinkActivated;
        private readonly CancellationToken _cancellationToken;
        private readonly List<NewsSelectableBlockEntry> _selectableEntries = new();

        public ModernNewsContentBuilder(
            bool isDarkTheme,
            Func<string, CancellationToken, Task<byte[]?>> imageDownloader,
            Action<string> onLinkActivated,
            CancellationToken cancellationToken)
        {
            _isDarkTheme = isDarkTheme;
            _imageDownloader = imageDownloader;
            _onLinkActivated = onLinkActivated;
            _cancellationToken = cancellationToken;
        }

        public (Control Content, IReadOnlyList<NewsSelectableBlockEntry> SelectableBlocks) BuildDocument(NewsDocument document)
        {
            _selectableEntries.Clear();

            var stack = new StackPanel
            {
                Spacing = 12,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };

            for (var i = 0; i < document.Blocks.Count; i++)
            {
                var block = document.Blocks[i];
                var control = BuildBlock(block, isFirstBlock: i == 0);
                if (control != null)
                    stack.Children.Add(control);
            }

            return (stack, _selectableEntries.ToArray());
        }

        private Control? BuildBlock(NewsBlock block, bool isFirstBlock)
        {
            return block switch
            {
                NewsHeadingBlock heading => BuildHeading(heading, isFirstBlock),
                NewsParagraphBlock paragraph => BuildParagraph(paragraph),
                NewsImageBlock image => BuildImageBlock(image),
                NewsActionLinkBlock actionLink => BuildActionLinkBlock(actionLink),
                NewsListBlock list => BuildListBlock(list),
                NewsTableBlock table => BuildTableBlock(table),
                NewsQuoteBlock quote => BuildQuoteBlock(quote),
                NewsDividerBlock => BuildDivider(),
                _ => null,
            };
        }

        private Control BuildHeading(NewsHeadingBlock heading, bool isFirstBlock)
        {
            var fontSize = heading.Level switch
            {
                <= 1 => 20.0,
                2 => 17.5,
                3 => 15.5,
                _ => 14.5,
            };

            var textBlock = CreateSelectableTextBlock(
                heading.Inlines,
                baseFontSize: fontSize,
                lineHeight: fontSize * 1.48,
                alignment: heading.Alignment,
                forceBold: true,
                defaultForegroundKey: "ModernTextPrimaryBrush");

            var container = new StackPanel
            {
                Spacing = 8,
                Margin = new Thickness(0, isFirstBlock ? 2 : 14, 0, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            container.Children.Add(textBlock);

            if (heading.HasBottomBorder)
            {
                var lineBrush = NewsColorContrastHelper.TryCreateAdaptedBrush(heading.AccentColorHex, _isDarkTheme);
                var divider = new Border
                {
                    Height = 1.5,
                    Opacity = lineBrush != null ? 0.55 : 1.0,
                    CornerRadius = new CornerRadius(1),
                };

                if (lineBrush != null)
                    divider.Background = lineBrush;
                else
                    divider[!Border.BackgroundProperty] = new DynamicResourceExtension("ModernSeparatorBrush");

                container.Children.Add(divider);
            }

            return container;
        }

        private Control BuildParagraph(NewsParagraphBlock paragraph)
        {
            var textBlock = CreateSelectableTextBlock(
                paragraph.Inlines,
                baseFontSize: 14.0,
                lineHeight: 24.5,
                alignment: paragraph.Alignment,
                forceBold: false,
                defaultForegroundKey: "ModernTextSecondaryBrush");

            if (paragraph.IndentLevel > 0)
            {
                textBlock.Margin = new Thickness(paragraph.IndentLevel * 18.0, 0, 0, 0);
            }

            return textBlock;
        }

        private Control BuildActionLinkBlock(NewsActionLinkBlock link)
        {
            var iconKind = link.IsOfficialNewsLink ? MaterialIconKind.ArrowRight : MaterialIconKind.OpenInNew;
            var icon = new MaterialIcon
            {
                Kind = iconKind,
                Width = 14,
                Height = 14,
                VerticalAlignment = VerticalAlignment.Center,
            };
            icon[!MaterialIcon.ForegroundProperty] = new DynamicResourceExtension("ModernAccentLinkBrush");

            var label = new TextBlock
            {
                Text = link.Text,
                FontSize = 13.5,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            label[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("ModernAccentLinkBrush");

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
            };
            row.Children.Add(label);
            row.Children.Add(icon);

            var button = new Button
            {
                Content = row,
                HorizontalAlignment = ToHorizontalAlignment(link.Alignment),
                Margin = new Thickness(0, 2, 0, 4),
            };
            button.Classes.Add("modern-news-cta-link");
            ToolTip.SetTip(button, link.IsOfficialNewsLink ? $"在客户端内阅读：{link.Text}" : link.Url);
            button.Click += (_, _) => _onLinkActivated(link.Url);

            return button;
        }

        private Control BuildImageBlock(NewsImageBlock imageBlock)
        {
            var isThinDecorativeBar = imageBlock.Width.HasValue
                && imageBlock.Height.HasValue
                && imageBlock.Height.Value <= 32
                && imageBlock.Width.Value >= imageBlock.Height.Value * 6;

            var maxWidth = imageBlock.Width.HasValue
                ? Math.Min(imageBlock.Width.Value, MaxReadingImageWidth)
                : MaxReadingImageWidth;

            var imageControl = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.0,
                MaxWidth = maxWidth,
            };
            if (isThinDecorativeBar)
                imageControl.MaxHeight = 32.0;

            RenderOptions.SetBitmapInterpolationMode(imageControl, BitmapInterpolationMode.MediumQuality);

            var placeholderHeight = isThinDecorativeBar
                ? Math.Clamp(imageBlock.Height ?? 20, 12, 28)
                : EstimatePlaceholderHeight(imageBlock.Width, imageBlock.Height, maxWidth);

            var placeholderPanel = new Border
            {
                MinHeight = placeholderHeight,
                MinWidth = isThinDecorativeBar ? Math.Min(maxWidth, 420) : Math.Min(maxWidth, 320),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                CornerRadius = new CornerRadius(isThinDecorativeBar ? 3 : 6),
            };
            placeholderPanel[!Border.BackgroundProperty] = new DynamicResourceExtension("ModernSettingsInputBgBrush");

            var loadingSpinner = new ModernSpinner
            {
                Width = 20,
                Height = 20,
                StrokeThickness = 2.0,
                IsActive = !isThinDecorativeBar,
                IsVisible = !isThinDecorativeBar,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            loadingSpinner[!ModernSpinner.ForegroundProperty] = new DynamicResourceExtension("ModernAccentBrush");
            placeholderPanel.Child = loadingSpinner;

            var contentHost = new Panel();
            contentHost.Children.Add(placeholderPanel);
            contentHost.Children.Add(imageControl);

            var hasLink = !string.IsNullOrEmpty(imageBlock.LinkUrl);
            var imageContext = new NewsBlockImageContext(
                imageBlock.SourceUrl,
                () => imageControl.Source as Bitmap,
                hasLink);

            Control visualElement;
            if (isThinDecorativeBar)
            {
                visualElement = new Border
                {
                    Tag = imageContext,
                    Margin = new Thickness(0, 2, 0, 2),
                    HorizontalAlignment = ToHorizontalAlignment(imageBlock.Alignment),
                    MaxWidth = maxWidth,
                    Child = contentHost,
                };
            }
            else
            {
                var frame = new Border
                {
                    Tag = imageContext,
                    Margin = new Thickness(0, 4, 0, 4),
                    HorizontalAlignment = ToHorizontalAlignment(imageBlock.Alignment),
                    MaxWidth = maxWidth,
                    CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1),
                    ClipToBounds = true,
                    Child = new RoundedClipPanel
                    {
                        CornerRadius = new CornerRadius(5),
                        Children = { contentHost },
                    },
                };
                frame[!Border.BorderBrushProperty] = new DynamicResourceExtension("ModernSettingsInputBorderBrush");

                if (hasLink)
                {
                    frame.Cursor = new Cursor(StandardCursorType.Hand);
                    ToolTip.SetTip(frame, imageBlock.LinkUrl);
                    frame.PointerPressed += (_, e) =>
                    {
                        if (!e.GetCurrentPoint(frame).Properties.IsLeftButtonPressed)
                            return;

                        _onLinkActivated(imageBlock.LinkUrl!);
                        e.Handled = true;
                    };
                }

                visualElement = frame;
            }

            _ = LoadBlockImageAsync(imageBlock, imageControl, placeholderPanel, loadingSpinner, isThinDecorativeBar);
            return visualElement;
        }

        private async Task LoadBlockImageAsync(
            NewsImageBlock imageBlock,
            Image targetImage,
            Border placeholder,
            ModernSpinner spinner,
            bool isThinDecorativeBar)
        {
            var bytes = await _imageDownloader(imageBlock.SourceUrl, _cancellationToken).ConfigureAwait(false);
            if (_cancellationToken.IsCancellationRequested)
                return;

            var decodeWidth = isThinDecorativeBar
                ? 900
                : (imageBlock.Width is > 1080 ? 1080 : 0);
            var bitmap = bytes is { Length: > 0 }
                ? await Task.Run(() => CachedRawByteArrayToBitmapConverter.DecodeCached(bytes, decodeWidth), _cancellationToken).ConfigureAwait(false)
                : null;

            if (_cancellationToken.IsCancellationRequested)
                return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_cancellationToken.IsCancellationRequested)
                    return;

                spinner.IsActive = false;

                if (bitmap != null)
                {
                    targetImage.Source = bitmap;
                    placeholder.IsVisible = false;

                    if (ModernMotion.IsReducedMotion || !ModernMotion.IsVisualHostVisible(targetImage))
                    {
                        targetImage.Opacity = 1.0;
                    }
                    else
                    {
                        ModernMotion.AnimateTo(
                            targetImage,
                            targetOpacity: 1.0,
                            duration: ModernMotion.MicroDuration,
                            easing: ModernEasingKind.MicroEase);
                    }
                }
                else
                {
                    if (isThinDecorativeBar)
                    {
                        placeholder.IsVisible = false;
                        return;
                    }

                    placeholder.MinHeight = 64;
                    var fallbackPanel = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(16, 12),
                    };

                    var brokenIcon = new MaterialIcon
                    {
                        Kind = MaterialIconKind.ImageBrokenVariant,
                        Width = 16,
                        Height = 16,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    brokenIcon[!MaterialIcon.ForegroundProperty] = new DynamicResourceExtension("ModernTextMutedBrush");

                    var fallbackText = new TextBlock
                    {
                        Text = "图片加载失败，可点击右上角在浏览器查看完整内容",
                        FontSize = 12,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    fallbackText[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("ModernTextMutedBrush");

                    fallbackPanel.Children.Add(brokenIcon);
                    fallbackPanel.Children.Add(fallbackText);
                    placeholder.Child = fallbackPanel;
                }
            });
        }

        private Control BuildListBlock(NewsListBlock listBlock)
        {
            var container = new StackPanel
            {
                Spacing = 8,
                Margin = new Thickness(4, 2, 0, 2),
            };

            for (var i = 0; i < listBlock.Items.Count; i++)
            {
                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                    ColumnSpacing = 10,
                };

                Control marker;
                if (listBlock.IsOrdered)
                {
                    var numberText = new TextBlock
                    {
                        Text = $"{i + 1}.",
                        FontSize = 13.5,
                        FontWeight = FontWeight.SemiBold,
                        LineHeight = 24.5,
                        MinWidth = 20,
                        TextAlignment = TextAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                    };
                    numberText[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("ModernAccentLinkBrush");
                    marker = numberText;
                }
                else
                {
                    var dot = new Border
                    {
                        Width = 5,
                        Height = 5,
                        CornerRadius = new CornerRadius(2.5),
                        Margin = new Thickness(6, 10, 0, 0),
                        VerticalAlignment = VerticalAlignment.Top,
                    };
                    dot[!Border.BackgroundProperty] = new DynamicResourceExtension("ModernAccentBrush");
                    marker = dot;
                }

                var itemText = CreateSelectableTextBlock(
                    listBlock.Items[i],
                    baseFontSize: 14.0,
                    lineHeight: 24.5,
                    alignment: NewsTextAlignment.Left,
                    forceBold: false,
                    defaultForegroundKey: "ModernTextSecondaryBrush");

                Grid.SetColumn(marker, 0);
                Grid.SetColumn(itemText, 1);
                row.Children.Add(marker);
                row.Children.Add(itemText);
                container.Children.Add(row);
            }

            return container;
        }

        private Control BuildTableBlock(NewsTableBlock tableBlock)
        {
            var columnCount = 0;
            foreach (var row in tableBlock.Rows)
            {
                var count = 0;
                foreach (var cell in row.Cells)
                    count += cell.ColSpan;
                if (count > columnCount)
                    columnCount = count;
            }

            if (columnCount <= 0)
                return new Panel();

            var grid = new Grid();
            for (var c = 0; c < columnCount; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star) { MinWidth = 96 });

            for (var r = 0; r < tableBlock.Rows.Count; r++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var rowData = tableBlock.Rows[r];
                var colCursor = 0;

                foreach (var cell in rowData.Cells)
                {
                    if (colCursor >= columnCount)
                        break;

                    var span = Math.Min(cell.ColSpan, columnCount - colCursor);
                    var cellBorder = new Border
                    {
                        Padding = new Thickness(12, 9),
                        BorderThickness = new Thickness(0, r == 0 ? 0 : 1, 0, 0),
                    };
                    cellBorder[!Border.BorderBrushProperty] = new DynamicResourceExtension("ModernSeparatorBrush");

                    if (cell.IsHeader || r == 0)
                        cellBorder[!Border.BackgroundProperty] = new DynamicResourceExtension("ModernSettingsInputBgBrush");

                    var cellContent = CreateSelectableTextBlock(
                        cell.Inlines,
                        baseFontSize: 13.0,
                        lineHeight: 20.5,
                        alignment: cell.Alignment,
                        forceBold: cell.IsHeader,
                        defaultForegroundKey: cell.IsHeader ? "ModernTextPrimaryBrush" : "ModernTextSecondaryBrush");

                    cellBorder.Child = cellContent;
                    Grid.SetRow(cellBorder, r);
                    Grid.SetColumn(cellBorder, colCursor);
                    if (span > 1)
                        Grid.SetColumnSpan(cellBorder, span);

                    grid.Children.Add(cellBorder);
                    colCursor += span;
                }
            }

            var tableShell = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Margin = new Thickness(0, 4, 0, 4),
                Child = new ScrollViewer
                {
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = grid,
                },
            };
            tableShell[!Border.BorderBrushProperty] = new DynamicResourceExtension("ModernSettingsInputBorderBrush");

            return tableShell;
        }

        private Control BuildQuoteBlock(NewsQuoteBlock quote)
        {
            var innerStack = new StackPanel
            {
                Spacing = 8,
            };

            for (var i = 0; i < quote.Children.Count; i++)
            {
                var child = BuildBlock(quote.Children[i], isFirstBlock: i == 0);
                if (child != null)
                    innerStack.Children.Add(child);
            }

            var surface = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 12),
                Margin = new Thickness(0, 2, 0, 2),
                Child = innerStack,
            };
            surface[!Border.BackgroundProperty] = new DynamicResourceExtension("ModernSettingsInputBgBrush");
            surface[!Border.BorderBrushProperty] = new DynamicResourceExtension("ModernSettingsInputBorderBrush");

            return surface;
        }

        private static Control BuildDivider()
        {
            var border = new Border
            {
                Height = 1,
                Margin = new Thickness(0, 8, 0, 8),
            };
            border[!Border.BackgroundProperty] = new DynamicResourceExtension("ModernSeparatorBrush");
            return border;
        }

        private SelectableTextBlock CreateSelectableTextBlock(
            IReadOnlyList<NewsInline> inlines,
            double baseFontSize,
            double lineHeight,
            NewsTextAlignment alignment,
            bool forceBold,
            string defaultForegroundKey)
        {
            var textBlock = new SelectableTextBlock
            {
                FontSize = baseFontSize,
                LineHeight = lineHeight,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = ToTextAlignment(alignment),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            textBlock[!TextBlock.ForegroundProperty] = new DynamicResourceExtension(defaultForegroundKey);
            textBlock[!SelectableTextBlock.SelectionBrushProperty] = new DynamicResourceExtension("ModernSelectedBgBrush");

            var inlineCollection = textBlock.Inlines;
            var plainTextBuilder = new StringBuilder();
            var linkRanges = new List<NewsInlineLinkRange>();

            if (inlineCollection != null)
            {
                for (var i = 0; i < inlines.Count; i++)
                {
                    var inline = inlines[i];
                    switch (inline)
                    {
                        case NewsLineBreakInline:
                            inlineCollection.Add(new LineBreak());
                            plainTextBuilder.Append(Environment.NewLine);
                            break;

                        case NewsInlineImage inlineImage:
                            inlineCollection.Add(BuildInlineImageContainer(inlineImage));
                            plainTextBuilder.Append('\uFFFC');
                            break;

                        case NewsTextRun run when !string.IsNullOrEmpty(run.LinkUrl):
                        {
                            // 将连续指向同一地址的片段合并为原生 Run，既与同行正文严丝合缝对齐又支持跨段选字
                            var combinedText = run.Text;
                            var isBold = forceBold || run.Bold;
                            var isItalic = run.Italic;
                            var linkUrl = run.LinkUrl!;
                            while (i + 1 < inlines.Count
                                   && inlines[i + 1] is NewsTextRun nextRun
                                   && string.Equals(nextRun.LinkUrl, linkUrl, StringComparison.Ordinal))
                            {
                                combinedText += nextRun.Text;
                                isBold |= nextRun.Bold;
                                isItalic |= nextRun.Italic;
                                i++;
                            }

                            var leadingTrimmed = combinedText.TrimStart(' ');
                            var leadingSpaces = combinedText.Length - leadingTrimmed.Length;
                            if (leadingSpaces > 0)
                            {
                                var spaceStr = combinedText[..leadingSpaces];
                                inlineCollection.Add(new Run(spaceStr));
                                plainTextBuilder.Append(spaceStr);
                            }

                            var coreLinkText = leadingTrimmed.TrimEnd(' ');
                            var trailingSpaces = leadingTrimmed.Length - coreLinkText.Length;

                            if (!string.IsNullOrEmpty(coreLinkText))
                            {
                                var linkStart = plainTextBuilder.Length;
                                var linkRun = new Run(coreLinkText)
                                {
                                    FontWeight = isBold ? FontWeight.SemiBold : FontWeight.Medium,
                                    FontStyle = isItalic ? FontStyle.Italic : FontStyle.Normal,
                                    TextDecorations = TextDecorations.Underline,
                                };
                                linkRun[!TextElement.ForegroundProperty] = new DynamicResourceExtension("ModernAccentLinkBrush");

                                inlineCollection.Add(linkRun);
                                plainTextBuilder.Append(coreLinkText);
                                linkRanges.Add(new NewsInlineLinkRange(linkStart, coreLinkText.Length, linkUrl, coreLinkText));
                            }

                            if (trailingSpaces > 0 && i + 1 < inlines.Count)
                            {
                                var tailSpaceStr = leadingTrimmed[^trailingSpaces..];
                                inlineCollection.Add(new Run(tailSpaceStr));
                                plainTextBuilder.Append(tailSpaceStr);
                            }

                            break;
                        }

                        case NewsTextRun run:
                        {
                            var avaloniaRun = new Run(run.Text);

                            if (forceBold || run.Bold)
                                avaloniaRun.FontWeight = FontWeight.SemiBold;
                            if (run.Italic)
                                avaloniaRun.FontStyle = FontStyle.Italic;

                            var decorations = BuildTextDecorations(run.Underline, run.Strikethrough);
                            if (decorations != null)
                                avaloniaRun.TextDecorations = decorations;

                            if (run.FontSize.HasValue && Math.Abs(run.FontSize.Value - baseFontSize) >= 1.5)
                            {
                                avaloniaRun.FontSize = Math.Clamp(run.FontSize.Value, 12.0, 22.0);
                            }

                            if (!string.IsNullOrWhiteSpace(run.ColorHex))
                            {
                                var adapted = NewsColorContrastHelper.TryCreateAdaptedBrush(run.ColorHex, _isDarkTheme);
                                if (adapted != null)
                                    avaloniaRun.Foreground = adapted;
                            }
                            else if (run.Bold && !forceBold)
                            {
                                avaloniaRun[!TextElement.ForegroundProperty] = new DynamicResourceExtension("ModernTextPrimaryBrush");
                            }

                            inlineCollection.Add(avaloniaRun);
                            plainTextBuilder.Append(run.Text);
                            break;
                        }
                    }
                }
            }

            _selectableEntries.Add(new NewsSelectableBlockEntry(textBlock, plainTextBuilder.ToString(), linkRanges));
            return textBlock;
        }

        private InlineUIContainer BuildInlineImageContainer(NewsInlineImage inlineImage)
        {
            var targetHeight = Math.Clamp(inlineImage.Height ?? inlineImage.Width ?? 14, 10, 20);
            var targetWidth = inlineImage.Width.HasValue && inlineImage.Height.HasValue && inlineImage.Height.Value > 0
                ? Math.Clamp((int)Math.Round(targetHeight * (double)inlineImage.Width.Value / inlineImage.Height.Value), 10, 120)
                : Math.Clamp(inlineImage.Width ?? targetHeight, 10, 24);

            var img = new Image
            {
                Width = targetWidth,
                Height = targetHeight,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.0,
            };
            RenderOptions.SetBitmapInterpolationMode(img, BitmapInterpolationMode.MediumQuality);

            _ = LoadInlineIconAsync(inlineImage.SourceUrl, img, targetWidth * 2);

            return new InlineUIContainer
            {
                Child = img,
                BaselineAlignment = BaselineAlignment.Center,
            };
        }

        private async Task LoadInlineIconAsync(string url, Image target, int decodeWidth)
        {
            var bytes = await _imageDownloader(url, _cancellationToken).ConfigureAwait(false);
            if (_cancellationToken.IsCancellationRequested || bytes is not { Length: > 0 })
                return;

            var bitmap = await Task.Run(() => CachedRawByteArrayToBitmapConverter.DecodeCached(bytes, decodeWidth), _cancellationToken).ConfigureAwait(false);
            if (_cancellationToken.IsCancellationRequested || bitmap == null)
                return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_cancellationToken.IsCancellationRequested)
                    return;

                target.Source = bitmap;
                target.Opacity = 1.0;
            });
        }

        private static TextDecorationCollection? BuildTextDecorations(bool underline, bool strikethrough)
        {
            if (!underline && !strikethrough)
                return null;

            var collection = new TextDecorationCollection();
            if (underline)
            {
                foreach (var item in TextDecorations.Underline)
                    collection.Add(item);
            }

            if (strikethrough)
            {
                foreach (var item in TextDecorations.Strikethrough)
                    collection.Add(item);
            }

            return collection;
        }

        private static double EstimatePlaceholderHeight(int? width, int? height, double maxWidth)
        {
            if (width is > 0 && height is > 0)
            {
                var scale = Math.Min(1.0, maxWidth / width.Value);
                return Math.Clamp(height.Value * scale, 120.0, 360.0);
            }

            return 220.0;
        }

        private static TextAlignment ToTextAlignment(NewsTextAlignment alignment) => alignment switch
        {
            NewsTextAlignment.Center => TextAlignment.Center,
            NewsTextAlignment.Right => TextAlignment.Right,
            _ => TextAlignment.Left,
        };

        private static HorizontalAlignment ToHorizontalAlignment(NewsTextAlignment alignment) => alignment switch
        {
            NewsTextAlignment.Center => HorizontalAlignment.Center,
            NewsTextAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left,
        };
    }
}
