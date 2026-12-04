using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace VidPlay.App;

/// <summary>
/// 리스트(플레이리스트 · URL 리스트)의 줄을 마우스 왼쪽 버튼으로 끌어 순서를 바꾼다.
/// - 줄을 누르고 6px 넘게 움직이면 끌기 시작: 끄는 줄은 흐려지고, 놓일 자리에 색 선이 보인다.
/// - 리스트 위 · 아래 끝 가까이 가면 저절로 스크롤된다. 놓으면 그 자리로 옮긴다. Esc · 포인터를 놓치면 취소.
/// - 그냥 누르기(클릭)는 그대로 동작하고, 줄 안의 버튼(x 등)에서 시작한 누르기는 끌지 않는다.
/// 파일 끌어놓기(DragDrop)와 섞이지 않게 운영체제 끌어놓기가 아니라 포인터 잡기(capture)로 처리한다.
/// </summary>
public sealed class ListReorder<T>
{
    private const double StartDistance = 6;
    private const double EdgeZone = 28;

    private readonly ListBox _list;
    private readonly ObservableCollection<T> _items;
    private readonly Action<int, int> _moved;
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Rectangle _line;
    private readonly DispatcherTimer _scrollTimer;

    private IPointer? _pointer;
    private Point _start;
    private int _from = -1;
    private bool _dragging;
    private Control? _fromContainer;
    private double _lastY;
    private int _target = -1;
    private DateTime _droppedAt;

    /// <param name="moved">옮긴 뒤 불림 (옛 위치, 새 위치) — 재생 중인 줄 번호 고치기 · 저장 등.</param>
    public ListReorder(ListBox list, ObservableCollection<T> items, Action<int, int> moved)
    {
        _list = list;
        _items = items;
        _moved = moved;
        _line = new Rectangle { Height = 2, RadiusX = 1, RadiusY = 1, IsVisible = false };
        _line.Bind(Shape.FillProperty, list.GetResourceObservable("AccentBrush"));
        _overlay.Children.Add(_line);
        _scrollTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Input, (_, _) => AutoScroll());

        // 리스트가 누르기를 '처리됨'으로 바꿔도(줄 고르기) 받도록 handledEventsToo
        list.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        list.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        list.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        // 누른 줄이 포인터를 저절로 잡고 있다(implicit capture) → 끄는 동안 리스트 밖으로 나가도 움직임 · 손 떼기가 온다.
        // 그 잡기를 잃으면(창 전환 등) 끌기를 취소한다.
        list.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => { if (_dragging) Cancel(); }, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
        list.AddHandler(InputElement.KeyDownEvent, (_, e) => { if (_dragging && e.Key == Key.Escape) { e.Handled = true; Cancel(); } }, RoutingStrategies.Tunnel);
    }

    /// <summary>방금 끌어서 옮겼는지 — 끌기를 마친 손 떼기가 '줄 누르기(재생 · 이동)'로 처리되지 않게 Tapped 처리기에서 본다.</summary>
    public bool JustDropped => (DateTime.UtcNow - _droppedAt).TotalMilliseconds < 400;

    /// <summary>지금 끄는 중인지.</summary>
    public bool IsDragging => _dragging;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_pointer != null) return;
        if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed) return;
        var src = e.Source as Visual;
        if (src?.FindAncestorOfType<Button>(includeSelf: true) != null) return;     // x 버튼
        if (src?.FindAncestorOfType<ScrollBar>(includeSelf: true) != null) return;  // 스크롤 막대
        var container = src?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (container == null) return;
        int i = _list.IndexFromContainer(container);
        if (i < 0 || i >= _items.Count) return;
        _pointer = e.Pointer;
        _start = e.GetPosition(_list);
        _from = i;
        _fromContainer = container;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pointer == null || e.Pointer != _pointer) return;
        var p = e.GetPosition(_list);
        if (!_dragging)
        {
            if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed) { Reset(); return; }
            if (Math.Abs(p.Y - _start.Y) < StartDistance && Math.Abs(p.X - _start.X) < StartDistance) return;
            if (_items.Count < 2) { Reset(); return; }
            BeginDrag(e);
        }
        _lastY = p.Y;
        UpdateTarget();
        e.Handled = true;
    }

    private void BeginDrag(PointerEventArgs e)
    {
        _dragging = true;
        if (_fromContainer != null) _fromContainer.Opacity = 0.45;
        AdornerLayer.SetAdorner(_list, _overlay);
        _line.IsVisible = true;
        _list.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        _scrollTimer.Start();
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pointer == null || e.Pointer != _pointer) return;
        if (!_dragging) { Reset(); return; }
        e.Handled = true;
        _lastY = e.GetPosition(_list).Y;
        UpdateTarget();
        int from = _from, target = _target;
        Finish();
        if (from < 0 || target < 0 || from >= _items.Count) return;
        int to = target > from ? target - 1 : target;   // 꺼낸 뒤의 자리
        to = Math.Clamp(to, 0, _items.Count - 1);
        _droppedAt = DateTime.UtcNow;
        if (to == from) return;
        var keepSel = _list.SelectedItem;
        // ObservableCollection.Move 는 데이터는 옮기지만 Avalonia 리스트(가상화)가 화면을 제대로 다시 그리지 않아
        // 예전 순서가 남아 보였다 → 빼고 다시 넣기로 (화면이 확실히 따라온다)
        var item = _items[from];
        _items.RemoveAt(from);
        _items.Insert(to, item);
        if (keepSel != null) _list.SelectedItem = keepSel;
        _moved(from, to);
    }

    /// <summary>
    /// 포인터 높이로 놓일 자리(0 ~ 개수)를 정하고 색 선을 그 사이에 둔다.
    /// 화면에 만들어진 줄만 보고 정한다(긴 리스트는 보이는 줄만 만들어짐 — 끝 가까이 가면 저절로 스크롤).
    /// </summary>
    private void UpdateTarget()
    {
        int best = -1; double lineY = 0;
        double lastBottom = double.NegativeInfinity; int lastIndex = -1;
        foreach (var c in _list.GetRealizedContainers())
        {
            int i = _list.IndexFromContainer(c);
            if (i < 0 || !c.IsVisible) continue;
            var top = c.TranslatePoint(new Point(0, 0), _list);
            if (top == null) continue;
            double y0 = top.Value.Y, y1 = y0 + c.Bounds.Height;
            if (y1 > lastBottom) { lastBottom = y1; lastIndex = i; }
            if (_lastY < (y0 + y1) / 2 && (best < 0 || i < best)) { best = i; lineY = y0; }
        }
        if (best < 0) { best = lastIndex + 1; lineY = lastBottom; }   // 마지막 줄 아래
        if (best < 0) return;
        _target = best;
        double h = _list.Bounds.Height;
        lineY = Math.Clamp(lineY, 1, Math.Max(1, h - 2));
        _line.Width = Math.Max(0, _list.Bounds.Width - 16);
        Canvas.SetLeft(_line, 8);
        Canvas.SetTop(_line, lineY - 1);
    }

    private void AutoScroll()
    {
        if (!_dragging) return;
        var sv = _list.FindDescendantOfType<ScrollViewer>();
        if (sv == null) return;
        double h = _list.Bounds.Height, dy = 0;
        if (_lastY < EdgeZone) dy = -Math.Max(4, (EdgeZone - _lastY) * 0.8);
        else if (_lastY > h - EdgeZone) dy = Math.Max(4, (_lastY - (h - EdgeZone)) * 0.8);
        if (dy == 0) return;
        double max = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
        var y = Math.Clamp(sv.Offset.Y + dy, 0, max);
        if (Math.Abs(y - sv.Offset.Y) < 0.5) return;
        sv.Offset = new Vector(sv.Offset.X, y);
        Dispatcher.UIThread.Post(UpdateTarget, DispatcherPriority.Render);   // 스크롤 뒤 새로 보인 줄 기준으로
    }

    private void Cancel()
    {
        if (_dragging) Finish(); else Reset();
    }

    private void Finish()
    {
        _scrollTimer.Stop();
        _line.IsVisible = false;
        AdornerLayer.SetAdorner(_list, null);
        // 줄 칸은 스크롤하며 다른 항목에 다시 쓰일 수 있어 보이는 칸을 모두 원래대로
        foreach (var c in _list.GetRealizedContainers()) c.Opacity = 1;
        _list.Cursor = null;
        Reset();
    }

    private void Reset()
    {
        _dragging = false;
        _pointer = null;
        _from = -1;
        _target = -1;
        _fromContainer = null;
    }
}
