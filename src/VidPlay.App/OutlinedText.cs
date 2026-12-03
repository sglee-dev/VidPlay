using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace VidPlay.App;

/// <summary>검은 외곽선(또는 반투명 상자)이 있는 자막 글자. 색·크기를 바로 바꿀 수 있다.</summary>
public sealed class OutlinedText : Control
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<OutlinedText, string>(nameof(Text), "");
    public static readonly StyledProperty<double> FontSizeProperty =
        AvaloniaProperty.Register<OutlinedText, double>(nameof(FontSize), 32);
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<OutlinedText, IBrush?>(nameof(Fill), Brushes.White);
    public static readonly StyledProperty<bool> OutlineProperty =
        AvaloniaProperty.Register<OutlinedText, bool>(nameof(Outline), true);
    public static readonly StyledProperty<bool> BoxProperty =
        AvaloniaProperty.Register<OutlinedText, bool>(nameof(Box), false);

    private static readonly Typeface Face = new("Malgun Gothic, Segoe UI", FontStyle.Normal, FontWeight.Bold);

    static OutlinedText()
    {
        AffectsMeasure<OutlinedText>(TextProperty, FontSizeProperty);
        AffectsRender<OutlinedText>(TextProperty, FontSizeProperty, FillProperty, OutlineProperty, BoxProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<OutlinedText>(false);
    }

    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double FontSize { get => GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public bool Outline { get => GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }
    public bool Box { get => GetValue(BoxProperty); set => SetValue(BoxProperty, value); }

    private FormattedText Make(double maxWidth)
    {
        var ft = new FormattedText(Text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face,
            Math.Max(6, FontSize), Fill ?? Brushes.White)
        { TextAlignment = TextAlignment.Center };
        if (maxWidth > 0 && !double.IsInfinity(maxWidth)) ft.MaxTextWidth = maxWidth;
        return ft;
    }

    protected override Size MeasureOverride(Size available)
    {
        if (string.IsNullOrEmpty(Text)) return default;
        var ft = Make(available.Width - 40);
        return new Size(Math.Min(available.Width, ft.WidthIncludingTrailingWhitespace + 40), ft.Height + 16);
    }

    public override void Render(DrawingContext ctx)
    {
        if (string.IsNullOrEmpty(Text)) return;
        var ft = Make(Bounds.Width - 40);
        var origin = new Point(20, 8);
        // 가운데 정렬이 MaxTextWidth 안에서 이루어지도록 폭을 맞춘다.
        if (ft.MaxTextWidth <= 0) origin = new Point((Bounds.Width - ft.Width) / 2, 8);

        if (Box)
        {
            var w = ft.WidthIncludingTrailingWhitespace;
            var left = ft.MaxTextWidth > 0 ? origin.X + (ft.MaxTextWidth - w) / 2 : origin.X;
            ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), null,
                new RoundedRect(new Rect(left - 12, origin.Y - 4, w + 24, ft.Height + 8), 6));
        }
        var geo = ft.BuildGeometry(origin);
        if (geo == null) { ctx.DrawText(ft, origin); return; }
        if (Outline)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(235, 0, 0, 0)), Math.Max(2, FontSize * 0.12), lineJoin: PenLineJoin.Round);
            ctx.DrawGeometry(null, pen, geo);
        }
        ctx.DrawGeometry(Fill ?? Brushes.White, null, geo);
    }
}
