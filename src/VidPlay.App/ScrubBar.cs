using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace VidPlay.App;

/// <summary>유튜브 스타일 탐색/볼륨 막대. 값은 0~1. 가운데 얇은 막대가 마우스를 올리면 두꺼워지고 손잡이가 나타난다.</summary>
public sealed class ScrubBar : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ScrubBar, double>(nameof(Value));
    public static readonly StyledProperty<double> BufferedProperty =
        AvaloniaProperty.Register<ScrubBar, double>(nameof(Buffered));
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<ScrubBar, IBrush?>(nameof(Fill), Brushes.White);
    public static readonly StyledProperty<IBrush?> TrackProperty =
        AvaloniaProperty.Register<ScrubBar, IBrush?>(nameof(Track), new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)));
    public static readonly StyledProperty<IBrush?> BufferBrushProperty =
        AvaloniaProperty.Register<ScrubBar, IBrush?>(nameof(BufferBrush), new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)));

    private bool _hot, _drag;
    private IReadOnlyList<double> _markers = Array.Empty<double>();

    static ScrubBar()
    {
        AffectsRender<ScrubBar>(ValueProperty, BufferedProperty, FillProperty, TrackProperty, BufferBrushProperty);
        FocusableProperty.OverrideDefaultValue<ScrubBar>(false);
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, Math.Clamp(value, 0, 1)); }
    public double Buffered { get => GetValue(BufferedProperty); set => SetValue(BufferedProperty, Math.Clamp(value, 0, 1)); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public IBrush? BufferBrush { get => GetValue(BufferBrushProperty); set => SetValue(BufferBrushProperty, value); }

    /// <summary>챕터 경계 위치(0~1). 막대에 작은 틈으로 표시된다.</summary>
    public IReadOnlyList<double> Markers { get => _markers; set { _markers = value; InvalidateVisual(); } }

    /// <summary>드래그 중(final=false)이거나 놓았을 때(final=true) 사용자가 지정한 값.</summary>
    public event Action<double, bool>? UserValueChanged;
    /// <summary>마우스가 막대 위에서 움직일 때 (비율, x 좌표). 벗어나면 null.</summary>
    public event Action<double?, double>? Hover;

    public bool IsScrubbing => _drag;

    private const double Pad = 7;

    private double FractionAt(Point p) =>
        Bounds.Width <= Pad * 2 ? 0 : Math.Clamp((p.X - Pad) / (Bounds.Width - Pad * 2), 0, 1);

    protected override void OnPointerEntered(PointerEventArgs e) { _hot = true; InvalidateVisual(); base.OnPointerEntered(e); }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        _hot = false; InvalidateVisual();
        if (!_drag) Hover?.Invoke(null, 0);
        base.OnPointerExited(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _drag = true;
        e.Pointer.Capture(this);
        var v = FractionAt(e.GetPosition(this));
        Value = v;
        UserValueChanged?.Invoke(v, false);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        var v = FractionAt(p);
        Hover?.Invoke(v, p.X);
        if (_drag)
        {
            Value = v;
            UserValueChanged?.Invoke(v, false);
        }
        base.OnPointerMoved(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (!_drag) return;
        _drag = false;
        e.Pointer.Capture(null);
        var v = FractionAt(e.GetPosition(this));
        Value = v;
        UserValueChanged?.Invoke(v, true);
        if (!IsPointerOver) Hover?.Invoke(null, 0);
        InvalidateVisual();
        e.Handled = true;
    }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= Pad * 2) return;
        bool big = _hot || _drag;
        double th = big ? 6 : 4;
        double y = (h - th) / 2;
        double x0 = Pad, x1 = w - Pad, len = x1 - x0;
        double r = th / 2;

        ctx.DrawRectangle(Track, null, new RoundedRect(new Rect(x0, y, len, th), r));
        if (Buffered > 0)
            ctx.DrawRectangle(BufferBrush, null, new RoundedRect(new Rect(x0, y, len * Buffered, th), r));
        if (Value > 0)
            ctx.DrawRectangle(Fill, null, new RoundedRect(new Rect(x0, y, Math.Max(th, len * Value), th), r));

        // 챕터 틈
        var gap = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0));
        foreach (var m in _markers)
            if (m > 0.005 && m < 0.995)
                ctx.DrawRectangle(gap, null, new Rect(x0 + len * m - 1, y, 2, th));

        if (big)
        {
            double cx = x0 + len * Value;
            ctx.DrawEllipse(Brushes.White, null, new Point(cx, h / 2), 7, 7);
        }
    }
}
