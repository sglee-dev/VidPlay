using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace VidPlay.App;

/// <summary>Phosphor Duotone 아이콘. 배경 레이어는 Foreground 의 20% 불투명도로 그린다.</summary>
public sealed class PhIcon : Control
{
    public static readonly StyledProperty<string> KindProperty =
        AvaloniaProperty.Register<PhIcon, string>(nameof(Kind), "");

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<PhIcon, IBrush?>(nameof(Foreground), Brushes.Gray);

    private static readonly Dictionary<string, (Geometry? Bg, Geometry? Fg)> Cache = new();

    static PhIcon()
    {
        AffectsRender<PhIcon>(KindProperty, ForegroundProperty);
        AffectsMeasure<PhIcon>(KindProperty);
    }

    public string Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsNaN(Width) ? 24 : Width;
        double h = double.IsNaN(Height) ? 24 : Height;
        return new Size(w, h);
    }

    public override void Render(DrawingContext context)
    {
        var geo = Resolve(Kind);
        var brush = Foreground;
        if (brush == null) return;

        double scale = Math.Min(Bounds.Width, Bounds.Height) / 256.0;
        if (scale <= 0) return;
        double ox = (Bounds.Width - 256 * scale) / 2, oy = (Bounds.Height - 256 * scale) / 2;

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(ox, oy)))
        {
            if (geo.Bg != null)
                using (context.PushOpacity(0.2)) context.DrawGeometry(brush, null, geo.Bg);
            if (geo.Fg != null)
                context.DrawGeometry(brush, null, geo.Fg);
        }
    }

    private static (Geometry? Bg, Geometry? Fg) Resolve(string kind)
    {
        if (string.IsNullOrEmpty(kind)) return (null, null);
        if (Cache.TryGetValue(kind, out var g)) return g;
        if (!PhosphorData.Icons.TryGetValue(kind, out var p)) return Cache[kind] = (null, null);
        return Cache[kind] = (
            p.Bg.Length > 0 ? Geometry.Parse(p.Bg) : null,
            p.Fg.Length > 0 ? Geometry.Parse(p.Fg) : null);
    }
}
