using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using VidPlay.Core.Browser;
using VidPlay.Core.Online;

namespace VidPlay.App;

/// <summary>재생 대기열의 한 항목. 파일 경로 또는 온라인 동영상 주소(유튜브 · 다른 동영상 사이트).</summary>
public sealed class PlayItem : INotifyPropertyChanged
{
    private bool _isCurrent;
    private string? _title;

    public PlayItem(string path, string? title = null)
    {
        Path = path;
        IsYouTube = YouTubeLink.IsYouTubeUrl(path);
        IsOnline = VideoSites.IsOnlineUrl(path);
        Site = IsOnline ? VideoSites.SiteName(path) : "";
        _title = title;
    }

    public string Path { get; }
    public bool IsYouTube { get; }
    /// <summary>온라인 동영상(유튜브 포함). yt-dlp 로 재생한다.</summary>
    public bool IsOnline { get; }
    /// <summary>사이트 이름 (유튜브 · 비메오 …). 내 PC 파일이면 빈 글.</summary>
    public string Site { get; }

    /// <summary>yt-dlp 로 얻은 유튜브 영상 정보. 스트림 주소는 몇 시간 뒤 만료되므로 ResolvedAt 으로 판단한다.</summary>
    public YtVideo? Yt { get; set; }
    public DateTime ResolvedAt { get; set; }
    /// <summary>이 영상은 HLS 로 열리지 않았다 (따로 받는 방식으로 재생).</summary>
    public bool HlsFailed { get; set; }
    /// <summary>유튜브가 이 영상의 '따로 받는' 주소를 거절했다(403) → HLS 가 있으면 화질 · 음성 선택과 상관없이 HLS 로.</summary>
    public bool SeparateRefused { get; set; }
    /// <summary>음성이 여러 개인 HLS 를 음성 하나로 고친 목록 파일과 그 기준(영상 ID|언어).</summary>
    public string? OneAudioHls { get; set; }
    public string? OneAudioKey { get; set; }
    public bool YtFresh => Yt != null && DateTime.UtcNow - ResolvedAt < TimeSpan.FromHours(4);
    /// <summary>이 영상의 소리(m4a)를 넘겨주는 중계기 주소. 이 영상을 틀 때 중계기를 비워도 이 주소와 캐시는 남긴다.</summary>
    public string? AudioRelayUrl { get; set; }
    /// <summary>이어진 소리 파일(m4a)을 유튜브가 거절했다 → 이 영상은 HLS 소리로.</summary>
    public bool ContinuousAudioFailed { get; set; }
    /// <summary>앞 영상을 보는 동안 미리 받고 있는 정보(yt-dlp · HLS 목록). 끝나면 null.</summary>
    public Task? Prefetch { get; set; }

    public string Title
    {
        get => _title ?? (IsYouTube ? "유튜브 영상" : IsOnline ? OnlineDefaultTitle : System.IO.Path.GetFileNameWithoutExtension(Path));
        set { if (_title != value) { _title = value; OnChanged(); } }
    }

    /// <summary>채널 이름 (플레이리스트 파일에서 불러올 때 확인해 얻은 것, yt-dlp 정보가 오면 그쪽이 우선).</summary>
    public string? Author { get; set; }

    public string Dir => IsOnline ? ((Yt?.Uploader is { Length: > 0 } u ? u : Author) is { Length: > 0 } a ? SiteLabel + " · " + a : SiteLabel) : System.IO.Path.GetDirectoryName(Path) ?? "";

    public bool IsCurrent
    {
        get => _isCurrent;
        set { if (_isCurrent != value) { _isCurrent = value; OnChanged(); OnChanged(nameof(NowIcon)); OnChanged(nameof(TitleWeight)); } }
    }

    public string NowIcon => IsCurrent ? "play-fill" : IsOnline ? "monitor-play" : "film-strip";

    /// <summary>목록 둘째 줄에 쓰는 사이트 이름 (유튜브는 예전처럼 YouTube).</summary>
    private string SiteLabel => IsYouTube ? "YouTube" : Site;

    /// <summary>제목을 아직 모를 때: 동영상 파일 주소는 파일 이름, 사이트 영상은 "비메오 영상" 처럼.</summary>
    private string OnlineDefaultTitle =>
        Uri.TryCreate(Path, UriKind.Absolute, out var u) && System.IO.Path.GetExtension(u.AbsolutePath).Length > 0 && Site == "동영상 파일"
            ? Uri.UnescapeDataString(System.IO.Path.GetFileNameWithoutExtension(u.AbsolutePath))
            : Site + " 영상";
    public FontWeight TitleWeight => IsCurrent ? FontWeight.Bold : FontWeight.Normal;

    public void NotifyInfoChanged() { OnChanged(nameof(Title)); OnChanged(nameof(Dir)); }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
