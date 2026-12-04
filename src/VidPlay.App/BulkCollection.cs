using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace VidPlay.App;

/// <summary>
/// 여러 줄을 한 번에 넣을 때 화면을 한 번만 다시 그리는 목록.
/// (보통 목록은 한 줄 넣을 때마다 리스트 · 머리글을 다시 그려 수백 줄이면 화면이 멈칫한다.)
/// </summary>
public sealed class BulkCollection<T> : ObservableCollection<T>
{
    private bool _quiet;

    /// <summary>끝에 여러 개를 붙이고 바뀜 알림은 한 번만 보낸다. 리스트의 고른 줄은 호출한 쪽에서 다시 정한다.</summary>
    public void AddRange(IEnumerable<T> items)
    {
        var list = items as IList<T> ?? items.ToList();
        if (list.Count == 0) return;
        if (list.Count == 1) { Add(list[0]); return; }
        _quiet = true;
        try { foreach (var it in list) Items.Add(it); }
        finally { _quiet = false; }
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (!_quiet) base.OnCollectionChanged(e);
    }
}
