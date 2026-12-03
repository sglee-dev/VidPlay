using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using VidPlay.Core.Online;

namespace VidPlay.App;

/// <summary>재생 대기열의 한 항목. 파일 경로 또는 유튜브 주소.</summary>
public sealed class PlayItem : INotifyPropertyChanged
{
    private bool _isCurrent;
    private string? _title;

    public PlayItem(string path, string? title = null)
    {
        Path = path;
        IsYouTube = YouTubeLink.IsYouTubeUrl(path);
        _title = title;
    }

    public string Path { get; }
    public bool IsYouTube { get; }

    /// <summary>yt-dlp 로 얻은 유튜브 영상 정보. 스트림 주소는 몇 시간 뒤 만료되므로 ResolvedAt 으로 판단한다.</summary>
    public YtVideo? Yt { get; set; }
    public DateTime ResolvedAt { get; set; }
    /// <summary>이 영상은 HLS 로 열리지 않았다 (따로 받는 방식으로 재생).</summary>
    public bool HlsFailed { get; set; }
    public bool YtFresh => Yt != null && DateTime.UtcNow - ResolvedAt < TimeSpan.FromHours(4);

    public string Title
    {
        get => _title ?? (IsYouTube ? "유튜브 영상" : System.IO.Path.GetFileNameWithoutExtension(Path));
        set { if (_title != value) { _title = value; OnChanged(); } }
    }

    public string Dir => IsYouTube ? (Yt?.Uploader is { Length: > 0 } u ? "YouTube · " + u : "YouTube") : System.IO.Path.GetDirectoryName(Path) ?? "";

    public bool IsCurrent
    {
        get => _isCurrent;
        set { if (_isCurrent != value) { _isCurrent = value; OnChanged(); OnChanged(nameof(NowIcon)); OnChanged(nameof(TitleWeight)); } }
    }

    public string NowIcon => IsCurrent ? "play-fill" : IsYouTube ? "monitor-play" : "film-strip";
    public FontWeight TitleWeight => IsCurrent ? FontWeight.Bold : FontWeight.Normal;

    public void NotifyInfoChanged() { OnChanged(nameof(Title)); OnChanged(nameof(Dir)); }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
