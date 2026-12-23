#nullable enable

using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia.Controls;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 虚拟化公告页顶部精选活动网格的占位数据模型（索引 0 固定承载 6 格 Bento 网格）。
    /// </summary>
    public sealed class ModernNewsBentoHeader
    {
        public ModernNewsBentoHeader(NewsViewModel news)
        {
            News = news;
        }

        public NewsViewModel News { get; }
    }

    /// <summary>
    /// 现代模式“公告动态”全览子视图（首次打开时懒加载，内置 VirtualizingStackPanel 虚拟化长列表）。
    /// </summary>
    public partial class ModernNewsPageView : UserControl
    {
        private readonly ObservableCollection<object> _virtualEntries = new();
        private NewsViewModel? _boundNews;

        public ModernNewsPageView()
        {
            InitializeComponent();
            NewsVirtualListBox.ItemsSource = _virtualEntries;
            DataContextChanged += OnDataContextChanged;
            DetachedFromVisualTree += (_, _) => UnhookNewsCollection();
            AttachedToVisualTree += (_, _) => HookNewsCollection();
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            UnhookNewsCollection();
            _boundNews = (DataContext as MainWindowViewModel)?.News;
            HookNewsCollection();
            RebuildVirtualEntries();
        }

        private void HookNewsCollection()
        {
            if (_boundNews != null)
            {
                _boundNews.ModernNewsItems.CollectionChanged -= OnModernNewsItemsChanged;
                _boundNews.ModernNewsItems.CollectionChanged += OnModernNewsItemsChanged;
            }
        }

        private void UnhookNewsCollection()
        {
            if (_boundNews != null)
                _boundNews.ModernNewsItems.CollectionChanged -= OnModernNewsItemsChanged;
        }

        private void OnModernNewsItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (_boundNews == null)
                return;

            // 常规末尾追加时做增量插入，避免整表重建闪烁
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems != null && _virtualEntries.Count > 0)
            {
                var insertAt = e.NewStartingIndex >= 0 ? e.NewStartingIndex + 1 : _virtualEntries.Count;
                if (insertAt <= _virtualEntries.Count)
                {
                    foreach (var item in e.NewItems)
                    {
                        if (item != null)
                            _virtualEntries.Insert(insertAt++, item);
                    }
                    return;
                }
            }

            RebuildVirtualEntries();
        }

        private void RebuildVirtualEntries()
        {
            _virtualEntries.Clear();
            if (_boundNews == null)
                return;

            _virtualEntries.Add(new ModernNewsBentoHeader(_boundNews));
            foreach (var item in _boundNews.ModernNewsItems)
                _virtualEntries.Add(item);
        }
    }
}
