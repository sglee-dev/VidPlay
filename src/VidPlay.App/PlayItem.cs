using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;

namespace VidPlay.App;

/// <summary>재생 대기열의 한 항목.</summary>
public sealed class PlayItem : INotifyPropertyChanged
{
    private bool _isCurrent;

    public PlayItem(string path) => Path = path;

    public string Path { get; }
    public string Title => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Dir => System.IO.Path.GetDirectoryName(Path) ?? "";

    public bool IsCurrent
    {
        get => _isCurrent;
        set { if (_isCurrent != value) { _isCurrent = value; OnChanged(); OnChanged(nameof(NowIcon)); OnChanged(nameof(TitleWeight)); } }
    }

    public string NowIcon => IsCurrent ? "play-fill" : "film-strip";
    public FontWeight TitleWeight => IsCurrent ? FontWeight.Bold : FontWeight.Normal;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
