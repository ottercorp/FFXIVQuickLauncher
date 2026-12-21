#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;

namespace XIVLauncher.Avalonia.Controls
{
    /// <summary>
    /// ColorSpectrum 在 HueValue / ValueHue 模式下只给隐藏的矩形叠加层设置了填充，
    /// 漏掉了圆环叠加层的 Fill，导致圆环始终只显示饱和度为 0 的灰阶底图。
    /// 这里复用矩形叠加层已生成的图像画刷，让圆环按当前饱和度正确着色。
    /// </summary>
    public sealed class HueValueRingSpectrum : ColorSpectrum
    {
        private Ellipse? _overlayEllipse;
        private Rectangle? _overlayRectangle;

        protected override Type StyleKeyOverride => typeof(ColorSpectrum);

        protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
        {
            if (_overlayRectangle != null)
                _overlayRectangle.PropertyChanged -= OverlayRectangle_OnPropertyChanged;

            base.OnApplyTemplate(e);

            _overlayEllipse = e.NameScope.Find<Ellipse>("PART_SpectrumOverlayEllipse");
            _overlayRectangle = e.NameScope.Find<Rectangle>("PART_SpectrumOverlayRectangle");

            if (_overlayRectangle != null)
                _overlayRectangle.PropertyChanged += OverlayRectangle_OnPropertyChanged;

            SyncOverlayFill();
        }

        private void OverlayRectangle_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == global::Avalonia.Controls.Shapes.Shape.FillProperty)
                SyncOverlayFill();
        }

        private void SyncOverlayFill()
        {
            if (_overlayEllipse == null || _overlayRectangle?.Fill == null)
                return;

            _overlayEllipse.Fill = _overlayRectangle.Fill;
        }
    }
}
