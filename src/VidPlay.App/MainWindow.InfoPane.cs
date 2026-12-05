using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using VidPlay.Core;
using VidPlay.Core.Online;

namespace VidPlay.App;

/// <summary>
/// 플레이리스트 아래 '영상 정보' 칸. 읽기 전용 글 상자라 마우스로 끌어 선택해 Ctrl+C 로 복사할 수 있고(고칠 수는 없음),
/// 오른쪽 위 버튼은 전체를 복사한다. 온라인 영상은 yt-dlp 가 이미 준 정보(조회수 · 올린 때 · 좋아요 · 설명)를 쓰므로
/// 더 받을 것이 없다. 설명 속 링크는 글자 그대로 둔다. 가운데 막대로 높이를 바꾸면 기억한다.
/// </summary>
public partial class MainWindow
{
    private const double InfoMin = 70, InfoMaxFrac = 0.8;

    private void InitInfoPane()
    {
        QueueSplit.RowDefinitions[2].Height = new GridLength(Math.Max(InfoMin, _settings.InfoPaneHeight));
        // 창을 줄이면 정보 칸이 플레이리스트를 밀어내지 않게 그때그때 줄인다 (기억한 높이는 그대로 — 창을 키우면 돌아옴)
        QueueSplit.SizeChanged += (_, _) => FitInfoPane();
        InfoSplitter.DragCompleted += (_, _) =>
        {
            double h = QueueSplit.RowDefinitions[2].ActualHeight;
            double max = InfoMax(QueueSplit.Bounds.Height);
            h = Math.Clamp(h, InfoMin, max);
            QueueSplit.RowDefinitions[2].Height = new GridLength(h);
            _settings.InfoPaneHeight = Math.Round(h);
            SaveSettings();
        };
        InfoCopyButton.Click += async (_, _) =>
        {
            // 제목 + 정보를 한 번에
            var all = string.Join(Environment.NewLine + Environment.NewLine,
                new[] { InfoTitle.IsVisible ? InfoTitle.Text : null, InfoText.Text }.Where(s => !string.IsNullOrEmpty(s)));
            if (all.Length == 0) return;
            try
            {
                if (Clipboard is { } cb) { await cb.SetTextAsync(all); ShowToast("clipboard-text","영상 정보를 복사했습니다", small: true); }
            }
            catch { }
        };
    }

    /// <summary>정보 칸의 최대 높이: 패널의 80% 까지, 그리고 플레이리스트 최소 높이(90) + 가운데 막대(11)는 늘 남긴다.</summary>
    private static double InfoMax(double total) => Math.Max(InfoMin, Math.Min(total * InfoMaxFrac, total - 90 - 11));

    private void FitInfoPane()
    {
        double total = QueueSplit.Bounds.Height;
        if (total <= 0) return;
        double max = InfoMax(total);
        double want = Math.Clamp(_settings.InfoPaneHeight, InfoMin, max);
        if (Math.Abs(QueueSplit.RowDefinitions[2].Height.Value - want) > 0.5)
            QueueSplit.RowDefinitions[2].Height = new GridLength(want);
    }

    /// <summary>
    /// 영상 정보 칸 맨 위의 영상 제목 (예전 위쪽 제목 줄을 없애고 여기로 옮김). 재생 중인 것이 없으면 숨긴다.
    /// </summary>
    private void SetInfoTitle(string? title)
    {
        bool has = !string.IsNullOrWhiteSpace(title);
        if (InfoTitle.Text != title) InfoTitle.Text = title;
        InfoTitle.IsVisible = has;
        InfoTitleSep.IsVisible = has;
    }

    /// <summary>영상 정보 칸에서 쓰는 키: Ctrl+C · Ctrl+A · Ctrl+Insert(복사 · 전체 선택), Shift+방향키 · Home · End(선택 넓히기).</summary>
    private static bool IsInfoSelectKey(Avalonia.Input.KeyEventArgs e)
    {
        var m = e.KeyModifiers;
        bool ctrl = m.HasFlag(Avalonia.Input.KeyModifiers.Control), shift = m.HasFlag(Avalonia.Input.KeyModifiers.Shift);
        if (ctrl && e.Key is Avalonia.Input.Key.C or Avalonia.Input.Key.A or Avalonia.Input.Key.Insert) return true;
        return shift && e.Key is Avalonia.Input.Key.Left or Avalonia.Input.Key.Right or Avalonia.Input.Key.Up or Avalonia.Input.Key.Down
            or Avalonia.Input.Key.Home or Avalonia.Input.Key.End;
    }

    /// <summary>정보 칸이 키보드 초점을 쥐고 있으면 놓아 준다 (새 영상을 틀 때 · 영상을 누를 때).</summary>
    private void ReleaseInfoFocus()
    {
        if (InfoText.IsFocused) { InfoText.ClearSelection(); TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus(); }
    }

    /// <summary>새 영상을 틀 때: 내 PC 파일은 파일 정보, 온라인 영상은 이미 받은 정보가 있으면 그것, 없으면 받는 동안 비워 둔다.</summary>
    private void ShowItemInfo(PlayItem item)
    {
        ReleaseInfoFocus();
        _statPath = null; _stat = null; _tracksReady = false;   // 새 파일: 앞 파일의 크기 · 트랙을 쓰지 않는다
        if (item.IsOnline)
        {
            if (item.Yt is { } v && item.YtFresh) ShowOnlineInfo(item, v);
            else InfoText.Text = "";
            return;
        }
        RefreshLocalInfo();
    }

    private void ShowOnlineInfo(PlayItem item, YtVideo v)
    {
        if (CurrentItem != item) return;
        var text = VideoInfoText.Build(v.Details, DateTimeOffset.Now);
        InfoText.Text = text.Length > 0 ? text : $"{item.Site} 에서 받은 정보가 없습니다";
        InfoText.CaretIndex = 0;
    }

    // 파일 크기 · 날짜는 파일마다 한 번, 화면 스레드 밖에서 읽는다 (공유 폴더 · 느린 드라이브에서 화면이 멈추지 않게)
    private string? _statPath;
    private (long Size, DateTime Modified)? _stat;
    // 지금 파일의 재생이 시작되어(길이 · 화면 · 트랙 이벤트) 트랙 정보를 믿을 수 있는지 — 시작 전에는 앞 파일 것이 남아 있다
    private bool _tracksReady;

    private void LoadFileStat(string path)
    {
        _statPath = path; _stat = null;
        _ = Task.Run(() =>
        {
            try { var fi = new FileInfo(path); return fi.Exists ? (fi.Length, fi.LastWriteTime) : ((long, DateTime)?)null; }
            catch { return null; }
        }).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (_statPath != path) return;   // 그사이 다른 파일로 바뀜
            _stat = t.Result;
            RefreshLocalInfo();
        }), TaskScheduler.Default);
    }

    /// <summary>재생이 시작된 뒤의 이벤트(길이 · 화면 · 트랙 추가)에서 부른다: 이제 트랙 정보가 지금 파일 것이다.</summary>
    private void RefreshLocalInfoTracks()
    {
        _tracksReady = true;
        RefreshLocalInfo();
    }

    /// <summary>
    /// 내 PC 파일: 재생하는 파일의 정보 — 이름 · 폴더 · 크기 · 수정한 날짜, 그리고 재생이 시작되어 알게 되면
    /// 길이 · 해상도 · 초당 프레임 · 영상/오디오/자막 트랙(코덱 · 채널 · 샘플레이트 · 언어). 길이 · 화면 · 트랙을 알게 될 때 다시 채운다.
    /// </summary>
    private void RefreshLocalInfo()
    {
        if (CurrentItem is not { IsOnline: false } it) return;
        if (_statPath != it.Path) { _tracksReady = false; LoadFileStat(it.Path); }
        var lines = new List<string>
        {
            "파일  " + Path.GetFileName(it.Path),
            "폴더  " + (Path.GetDirectoryName(it.Path) ?? ""),
        };
        if (_stat is { } st)
        {
            lines.Add("크기  " + Size(st.Size));
            lines.Add("수정한 날짜  " + st.Modified.ToString("yyyy. M. d. HH:mm", CultureInfo.InvariantCulture));
        }
        if (!_tracksReady) { SetInfo(lines); return; }
        if (_length > 0) lines.Add("길이  " + MediaFormats.FormatTime(_length));
        if (_videoW > 0 && _videoH > 0)
        {
            float fps = 0;
            try { fps = _mp.Fps; } catch { }
            lines.Add($"해상도  {_videoW} × {_videoH}" + (fps > 0 ? $" · {fps:0.##}fps" : ""));
        }
        try
        {
            // Media 를 꺼내면 libvlc 참조가 하나 늘어난다 → 다 쓰면 놓아 준다 (안 놓으면 파일마다 조금씩 샌다)
            using var media = _mp.Media;
            if (media != null)
                foreach (var tr in media.Tracks)
                {
                    var kind = tr.TrackType switch { TrackType.Video => "영상", TrackType.Audio => "오디오", TrackType.Text => "자막", _ => null };
                    if (kind == null) continue;
                    var codec = media.CodecDescription(tr.TrackType, tr.Codec);
                    var extra = tr.TrackType == TrackType.Audio ? $" · {tr.Data.Audio.Channels}ch · {tr.Data.Audio.Rate}Hz" : "";
                    var lang = string.IsNullOrEmpty(tr.Language) ? "" : $" ({tr.Language})";
                    lines.Add($"{kind}  {codec}{extra}{lang}");
                }
        }
        catch { /* 트랙 정보를 아직 모르면 길이 · 화면 · 트랙을 알게 될 때 다시 채운다 */ }
        SetInfo(lines);
    }

    private void SetInfo(List<string> lines)
    {
        var text = string.Join(Environment.NewLine, lines);
        if (InfoText.Text != text) InfoText.Text = text;
    }

    private static string Size(long b) =>
        b >= 1L << 30 ? $"{b / (double)(1L << 30):0.##} GB" : b >= 1L << 20 ? $"{b / (double)(1L << 20):0.#} MB" : $"{Math.Max(1, b / 1024)} KB";
}
