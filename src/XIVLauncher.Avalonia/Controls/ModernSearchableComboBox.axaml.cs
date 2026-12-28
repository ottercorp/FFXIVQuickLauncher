#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Settings;

namespace XIVLauncher.Avalonia.Controls
{
    /// <summary>
    /// 现代模式可关键字筛选下拉选择框：
    /// 复用毛玻璃弹层与虚拟化列表，支持展开后直接输入关键字实时过滤、上下键切换及回车确认，
    /// 筛选过程中不污染已确认选中项，按 Esc 或点击外部可安全取消。
    /// </summary>
    public partial class ModernSearchableComboBox : UserControl
    {
        public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
            AvaloniaProperty.Register<ModernSearchableComboBox, IEnumerable?>(nameof(ItemsSource));

        public static readonly StyledProperty<object?> SelectedItemProperty =
            AvaloniaProperty.Register<ModernSearchableComboBox, object?>(
                nameof(SelectedItem),
                defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<string> PlaceholderTextProperty =
            AvaloniaProperty.Register<ModernSearchableComboBox, string>(nameof(PlaceholderText), "请选择...");

        public static readonly StyledProperty<string> SearchPlaceholderTextProperty =
            AvaloniaProperty.Register<ModernSearchableComboBox, string>(nameof(SearchPlaceholderText), "输入关键字筛选...");

        public static readonly StyledProperty<string> EmptyTextProperty =
            AvaloniaProperty.Register<ModernSearchableComboBox, string>(nameof(EmptyText), "未找到匹配的选项");

        public static readonly StyledProperty<double> MaxDropDownHeightProperty =
            AvaloniaProperty.Register<ModernSearchableComboBox, double>(nameof(MaxDropDownHeight), 220.0);

        public static readonly StyledProperty<bool> IsDropDownOpenProperty =
            AvaloniaProperty.Register<ModernSearchableComboBox, bool>(
                nameof(IsDropDownOpen),
                defaultBindingMode: BindingMode.TwoWay);

        private readonly ObservableCollection<SearchableComboBoxRow> _filteredRows = new();
        private INotifyCollectionChanged? _subscribedCollection;
        private int _highlightedIndex = -1;
        private bool _isUpdatingSearchText;
        private long _lastPopupClosedTick;

        public IEnumerable? ItemsSource
        {
            get => GetValue(ItemsSourceProperty);
            set => SetValue(ItemsSourceProperty, value);
        }

        public object? SelectedItem
        {
            get => GetValue(SelectedItemProperty);
            set => SetValue(SelectedItemProperty, value);
        }

        public string PlaceholderText
        {
            get => GetValue(PlaceholderTextProperty);
            set => SetValue(PlaceholderTextProperty, value);
        }

        public string SearchPlaceholderText
        {
            get => GetValue(SearchPlaceholderTextProperty);
            set => SetValue(SearchPlaceholderTextProperty, value);
        }

        public string EmptyText
        {
            get => GetValue(EmptyTextProperty);
            set => SetValue(EmptyTextProperty, value);
        }

        public double MaxDropDownHeight
        {
            get => GetValue(MaxDropDownHeightProperty);
            set => SetValue(MaxDropDownHeightProperty, value);
        }

        public bool IsDropDownOpen
        {
            get => GetValue(IsDropDownOpenProperty);
            set => SetValue(IsDropDownOpenProperty, value);
        }

        public ModernSearchableComboBox()
        {
            InitializeComponent();

            OptionsListBox.ItemsSource = _filteredRows;
            SearchTextBox.AddHandler(KeyDownEvent, SearchTextBox_OnPreviewKeyDown, RoutingStrategies.Tunnel);

            UpdateSelectedDisplay();
            SyncStaticTexts();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            DetachItemsSourceSubscription();
            if (IsDropDownOpen)
                IsDropDownOpen = false;
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            AttachItemsSourceSubscription(ItemsSource);
            UpdateSelectedDisplay();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == ItemsSourceProperty)
            {
                AttachItemsSourceSubscription(change.NewValue as IEnumerable);
                if (IsDropDownOpen)
                    RebuildFilteredRows(SearchTextBox.Text);
                UpdateSelectedDisplay();
            }
            else if (change.Property == SelectedItemProperty)
            {
                UpdateSelectedDisplay();
                SyncRowSelectionFlags();
            }
            else if (change.Property == PlaceholderTextProperty
                || change.Property == SearchPlaceholderTextProperty
                || change.Property == EmptyTextProperty
                || change.Property == MaxDropDownHeightProperty)
            {
                SyncStaticTexts();
                UpdateSelectedDisplay();
            }
            else if (change.Property == IsDropDownOpenProperty)
            {
                var isOpen = change.GetNewValue<bool>();
                if (DropdownPopup.IsOpen != isOpen)
                    DropdownPopup.IsOpen = isOpen;
                UpdateOpenVisualState(isOpen);
            }
        }

        private void AttachItemsSourceSubscription(IEnumerable? source)
        {
            DetachItemsSourceSubscription();

            if (source is INotifyCollectionChanged notifyCollection)
            {
                _subscribedCollection = notifyCollection;
                _subscribedCollection.CollectionChanged += OnItemsSourceCollectionChanged;
            }
        }

        private void DetachItemsSourceSubscription()
        {
            if (_subscribedCollection != null)
            {
                _subscribedCollection.CollectionChanged -= OnItemsSourceCollectionChanged;
                _subscribedCollection = null;
            }
        }

        private void OnItemsSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (IsDropDownOpen)
                RebuildFilteredRows(SearchTextBox.Text);
            UpdateSelectedDisplay();
        }

        private void SyncStaticTexts()
        {
            SearchTextBox.PlaceholderText = SearchPlaceholderText;
            EmptyStateText.Text = EmptyText;
            OptionsListBox.MaxHeight = MaxDropDownHeight;
        }

        private void UpdateSelectedDisplay()
        {
            var displayText = GetDisplayText(SelectedItem);
            if (string.IsNullOrEmpty(displayText))
            {
                SelectedDisplayText.Text = PlaceholderText;
                SelectedDisplayText.Opacity = 0.65;
                ToolTip.SetTip(TriggerButton, null);
            }
            else
            {
                SelectedDisplayText.Text = displayText;
                SelectedDisplayText.Opacity = 1.0;
                ToolTip.SetTip(TriggerButton, displayText);
            }
        }

        private void UpdateOpenVisualState(bool isOpen)
        {
            TriggerHost.Classes.Set("open", isOpen);
        }

        private void TriggerButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (IsDropDownOpen)
            {
                IsDropDownOpen = false;
                return;
            }

            // 防止 LightDismiss 刚关闭弹层时，同一点击事件在释放阶段又立刻重新展开
            if (Environment.TickCount64 - _lastPopupClosedTick < 180)
                return;

            IsDropDownOpen = true;
        }

        private void TriggerButton_OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key is Key.Down or Key.Enter or Key.Space)
            {
                IsDropDownOpen = true;
                e.Handled = true;
            }
        }

        private void DropdownPopup_OnOpened(object? sender, EventArgs e)
        {
            if (!IsDropDownOpen)
                IsDropDownOpen = true;

            _isUpdatingSearchText = true;
            try
            {
                SearchTextBox.Text = string.Empty;
                ClearSearchButton.IsVisible = false;
            }
            finally
            {
                _isUpdatingSearchText = false;
            }

            RebuildFilteredRows(string.Empty);
            UpdateOpenVisualState(true);

            var selectedRow = _highlightedIndex >= 0 && _highlightedIndex < _filteredRows.Count
                ? _filteredRows[_highlightedIndex]
                : null;

            // 等待弹层完成布局且此前待执行的 DisableImm 队列消化后再聚焦搜索框，避免 IME 状态竞态
            Dispatcher.UIThread.Post(() =>
            {
                if (!DropdownPopup.IsOpen)
                    return;

                if (selectedRow != null)
                    OptionsListBox.ScrollIntoView(selectedRow);

                Win32ImeHelper.EnsureDefaultInputContext(SearchTextBox);

                if (SearchTextBox.IsFocused)
                {
                    SearchTextBox.RaiseEvent(new TextInputMethodClientRequeryRequestedEventArgs
                    {
                        RoutedEvent = InputMethod.TextInputMethodClientRequeryRequestedEvent,
                    });
                }
                else
                {
                    SearchTextBox.Focus();
                }
            }, DispatcherPriority.Loaded);
        }

        private void DropdownPopup_OnClosed(object? sender, EventArgs e)
        {
            _lastPopupClosedTick = Environment.TickCount64;
            if (SearchTextBox.IsFocused)
                TriggerButton.Focus();
            if (IsDropDownOpen)
                IsDropDownOpen = false;
            UpdateOpenVisualState(false);
        }

        private void SearchTextBox_OnTextChanged(object? sender, TextChangedEventArgs e)
        {
            if (_isUpdatingSearchText)
                return;

            var query = SearchTextBox.Text ?? string.Empty;
            ClearSearchButton.IsVisible = !string.IsNullOrEmpty(query);
            RebuildFilteredRows(query);
        }

        private void ClearSearchButton_OnClick(object? sender, RoutedEventArgs e)
        {
            SearchTextBox.Text = string.Empty;
            SearchTextBox.Focus();
        }

        private void SearchTextBox_OnPreviewKeyDown(object? sender, KeyEventArgs e)
        {
            // 输入法正在组词时（如微软拼音输入候选字期间），放行上下键/回车/Esc 给输入法本身处理
            if (IsSearchBoxImeComposing())
                return;

            switch (e.Key)
            {
                case Key.Down:
                    MoveHighlight(1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    MoveHighlight(-1);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    CommitHighlightedOrFirst();
                    e.Handled = true;
                    break;
                case Key.Escape:
                    TriggerButton.Focus();
                    IsDropDownOpen = false;
                    e.Handled = true;
                    break;
            }
        }

        private bool IsSearchBoxImeComposing()
        {
            var presenter = SearchTextBox.FindDescendantOfType<TextPresenter>();
            return presenter != null && !string.IsNullOrEmpty(presenter.PreeditText);
        }

        private void OptionButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: SearchableComboBoxRow row })
                CommitSelection(row.Item);
        }

        private void CommitHighlightedOrFirst()
        {
            if (_filteredRows.Count == 0)
                return;

            var index = _highlightedIndex >= 0 && _highlightedIndex < _filteredRows.Count ? _highlightedIndex : 0;
            CommitSelection(_filteredRows[index].Item);
        }

        private void CommitSelection(object item)
        {
            SelectedItem = item;
            // 先将焦点平滑移回触发按钮，确保 SearchTextBox 在脱离视觉树前正常触发 LostFocus 与 IME 清理
            TriggerButton.Focus();
            IsDropDownOpen = false;
        }

        private void MoveHighlight(int delta)
        {
            if (_filteredRows.Count == 0)
            {
                _highlightedIndex = -1;
                return;
            }

            var nextIndex = _highlightedIndex < 0
                ? (delta > 0 ? 0 : _filteredRows.Count - 1)
                : Math.Clamp(_highlightedIndex + delta, 0, _filteredRows.Count - 1);

            SetHighlightedIndex(nextIndex, scrollIntoView: true);
        }

        private void SetHighlightedIndex(int index, bool scrollIntoView)
        {
            if (_highlightedIndex >= 0 && _highlightedIndex < _filteredRows.Count)
                _filteredRows[_highlightedIndex].IsHighlighted = false;

            _highlightedIndex = index;

            if (_highlightedIndex >= 0 && _highlightedIndex < _filteredRows.Count)
            {
                var row = _filteredRows[_highlightedIndex];
                row.IsHighlighted = true;
                if (scrollIntoView)
                    OptionsListBox.ScrollIntoView(row);
            }
        }

        private void RebuildFilteredRows(string? keyword)
        {
            _filteredRows.Clear();
            _highlightedIndex = -1;

            var source = ItemsSource;
            if (source != null)
            {
                var selectedItem = SelectedItem;
                var selectedRowIndex = -1;

                foreach (var item in source)
                {
                    if (item == null || !MatchesKeyword(item, keyword))
                        continue;

                    var isSelected = EqualityComparer<object>.Default.Equals(item, selectedItem);
                    var row = new SearchableComboBoxRow(item, GetDisplayText(item), isSelected);
                    if (isSelected && selectedRowIndex < 0)
                        selectedRowIndex = _filteredRows.Count;

                    _filteredRows.Add(row);
                }

                if (selectedRowIndex >= 0)
                {
                    SetHighlightedIndex(selectedRowIndex, scrollIntoView: false);
                }
                else if (_filteredRows.Count > 0)
                {
                    SetHighlightedIndex(0, scrollIntoView: false);
                }
            }

            var isEmpty = _filteredRows.Count == 0;
            EmptyStateText.IsVisible = isEmpty;
            OptionsListBox.IsVisible = !isEmpty;
        }

        private void SyncRowSelectionFlags()
        {
            var selectedItem = SelectedItem;
            foreach (var row in _filteredRows)
                row.IsSelected = EqualityComparer<object>.Default.Equals(row.Item, selectedItem);
        }

        private static string GetDisplayText(object? item) => item switch
        {
            null => string.Empty,
            FontOption fontOption => fontOption.DisplayName,
            _ => item.ToString() ?? string.Empty,
        };

        private static bool MatchesKeyword(object item, string? keyword)
        {
            if (string.IsNullOrWhiteSpace(keyword))
                return true;

            if (item is FontOption fontOption)
                return fontOption.MatchesKeyword(keyword);

            var text = item.ToString();
            return !string.IsNullOrEmpty(text)
                && text.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 筛选下拉列表的单行展示模型。
    /// </summary>
    public sealed class SearchableComboBoxRow : INotifyPropertyChanged
    {
        private bool _isSelected;
        private bool _isHighlighted;

        public SearchableComboBoxRow(object item, string displayName, bool isSelected)
        {
            Item = item;
            DisplayName = displayName;
            _isSelected = isSelected;
        }

        public object Item { get; }
        public string DisplayName { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public bool IsHighlighted
        {
            get => _isHighlighted;
            set
            {
                if (_isHighlighted == value)
                    return;
                _isHighlighted = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsHighlighted)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
