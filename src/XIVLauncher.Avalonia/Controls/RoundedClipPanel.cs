#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace XIVLauncher.Avalonia.Controls
{
    /// <summary>
    /// Panel that clips its children to a rounded rectangle.
    /// Composition rendering treats <see cref="Visual.ClipToBounds"/> as a plain rectangular clip
    /// and ignores CornerRadius, so rounded image cards need an explicit geometry clip.
    /// </summary>
    public sealed class RoundedClipPanel : Panel
    {
        public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
            Border.CornerRadiusProperty.AddOwner<RoundedClipPanel>();

        private Size _lastClipSize;
        private CornerRadius _lastClipRadius;

        public CornerRadius CornerRadius
        {
            get => GetValue(CornerRadiusProperty);
            set => SetValue(CornerRadiusProperty, value);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == CornerRadiusProperty)
                UpdateRoundedClip(Bounds.Size);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var arranged = base.ArrangeOverride(finalSize);
            UpdateRoundedClip(arranged);
            return arranged;
        }

        private void UpdateRoundedClip(Size size)
        {
            if (size == _lastClipSize && CornerRadius == _lastClipRadius)
                return;

            _lastClipSize = size;
            _lastClipRadius = CornerRadius;

            var radius = Math.Max(
                Math.Max(CornerRadius.TopLeft, CornerRadius.TopRight),
                Math.Max(CornerRadius.BottomLeft, CornerRadius.BottomRight));

            if (size.Width <= 0 || size.Height <= 0 || radius <= 0)
            {
                Clip = null;
                return;
            }

            Clip = new RectangleGeometry
            {
                Rect = new Rect(size),
                RadiusX = radius,
                RadiusY = radius,
            };
        }
    }
}
