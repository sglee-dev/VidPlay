using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using LibVLCSharp.Shared;
using VidPlay.Core;

namespace VidPlay.App;

/// <summary>유튜브 톱니바퀴 메뉴: 속도 · 자막 · 자막 싱크 · 오디오 · 화면 비율 · 영상 보정 · 미디어 정보.</summary>
public partial class MainWindow
{
    private string _aspect = "";
    private readonly Dictionary<VideoAdjustOption, float> _adjust = new();

    private void CloseGear() => GearPanel.IsVisible = false;

    private void OpenGear(string page)
    {
        if (!_hasMedia) return;
        GearContent.Children.Clear();
        switch (page)
        {
            case "speed": BuildSpeedPage(); break;
            case "sub": BuildSubPage(); break;
            case "sync": BuildSyncPage(); break;
            case "audio": BuildAudioPage(); break;
            case "aspect": BuildAspectPage(); break;
            case "adjust": BuildAdjustPage(); break;
            case "info": BuildInfoPage(); break;
            case "quality": BuildYtQualityPage(); break;
            case "ytaudio": BuildYtAudioPage(); break;
            case "ytsub": BuildYtSubPage(); break;
            case "yttr": BuildYtTranslatePage(); break;
            default: BuildMainPage(); break;
        }
        GearPanel.IsVisible = true;
        ShowControls();
    }

    // ---------- 공통 줄 ----------
    private Button Row(string icon, string label, string? value, Action onClick, bool chevron = true, bool check = false)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        var ic = new PhIcon { Kind = check ? "play-fill" : icon, Width = 20, Height = 20, Margin = new Thickness(0, 0, 12, 0), Opacity = check || icon.Length > 0 ? 1 : 0 };
        if (check) ic.Foreground = (IBrush?)this.FindResource("AccentBrush");
        g.Children.Add(ic);
        var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (check) t.FontWeight = FontWeight.Bold;
        Grid.SetColumn(t, 1); g.Children.Add(t);
        if (value != null)
        {
            var v = new TextBlock { Text = value, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            Grid.SetColumn(v, 2); g.Children.Add(v);
        }
        if (chevron)
        {
            var c = new TextBlock { Text = "›", FontSize = 18, Opacity = 0.7, Margin = new Thickness(8, -2, 0, 0) };
            Grid.SetColumn(c, 3); g.Children.Add(c);
        }
        var b = new Button { Content = g };
        b.Classes.Add("gearitem");
        b.Click += (_, _) => onClick();
        return b;
    }

    private void Header(string title)
    {
        var b = Row("", "‹  " + title, null, () => OpenGear("main"), chevron: false);
        ((TextBlock)((Grid)b.Content!).Children[1]).FontWeight = FontWeight.SemiBold;
        GearContent.Children.Add(b);
        GearContent.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), Margin = new Thickness(0, 4) });
    }

    // ---------- 페이지 ----------
    private void BuildMainPage()
    {
        if (CurrentYt != null)
        {
            // 유튜브: 유튜브 플레이어와 같은 순서 (화질 · 자막 · 속도 · 오디오)
            GearContent.Children.Add(Row("sliders-horizontal", "화질", YtQualityLabel(), () => OpenGear("quality")));
            GearContent.Children.Add(Row("closed-captioning", "자막", YtSubLabel(), () => OpenGear("ytsub")));
            GearContent.Children.Add(Row("fast-forward", "재생 속도", MediaFormats.FormatSpeed(_rate), () => OpenGear("speed")));
            GearContent.Children.Add(Row("music-notes", "오디오 트랙", YtAudioLabel(), () => OpenGear("ytaudio")));
            GearContent.Children.Add(Row("subtitles", "자막 싱크", FormatDelay(_subDelayMs).Split(' ')[0], () => OpenGear("sync")));
            GearContent.Children.Add(Row("rectangle", "화면 비율", AspectLabel(), () => OpenGear("aspect")));
            GearContent.Children.Add(Row("sliders-horizontal", "영상 보정", _adjust.Count == 0 ? "기본" : "조정됨", () => OpenGear("adjust")));
            GearContent.Children.Add(Row("info", "영상 정보", null, () => OpenGear("info")));
            return;
        }
        GearContent.Children.Add(Row("fast-forward", "재생 속도", MediaFormats.FormatSpeed(_rate), () => OpenGear("speed")));
        GearContent.Children.Add(Row("closed-captioning", "자막", CurrentSubName(), () => OpenGear("sub")));
        GearContent.Children.Add(Row("subtitles", "자막 싱크", FormatDelay(_subDelayMs).Split(' ')[0], () => OpenGear("sync")));
        GearContent.Children.Add(Row("music-notes", "오디오 트랙", CurrentAudioName(), () => OpenGear("audio")));
        GearContent.Children.Add(Row("rectangle", "화면 비율", AspectLabel(), () => OpenGear("aspect")));
        GearContent.Children.Add(Row("sliders-horizontal", "영상 보정", _adjust.Count == 0 ? "기본" : "조정됨", () => OpenGear("adjust")));
        GearContent.Children.Add(Row("info", "미디어 정보", null, () => OpenGear("info")));
    }

    private void BuildSpeedPage()
    {
        Header("재생 속도");
        foreach (var s in Speeds)
        {
            var sp = s;
            GearContent.Children.Add(Row("", MediaFormats.FormatSpeed(sp), null, () => { SetRate(sp); OpenGear("main"); },
                chevron: false, check: Math.Abs(_rate - sp) < 0.001f));
        }
    }

    private string CurrentSubName()
    {
        if (_extSub != null) return _extSub.Name;
        int id = _mp.Spu;
        if (id < 0) return "사용 안함";
        return _mp.SpuDescription.FirstOrDefault(d => d.Id == id).Name ?? "켜짐";
    }

    private void BuildSubPage()
    {
        Header("자막");
        bool off = _extSub == null && _mp.Spu < 0;
        GearContent.Children.Add(Row("", "사용 안함", null, () => { _extSub = null; SubText.Text = ""; _mp.SetSpu(-1); UpdateSubButton(); OpenGear("main"); }, false, off));
        foreach (var t in _extSubs)
        {
            var track = t;
            GearContent.Children.Add(Row("", track.Name + "  (파일)", null, () =>
            { _extSub = track; _mp.SetSpu(-1); UpdateSubButton(); OpenGear("main"); }, false, _extSub == track));
        }
        foreach (var d in _mp.SpuDescription.Where(d => d.Id >= 0))
        {
            int id = d.Id;
            GearContent.Children.Add(Row("", (d.Name ?? $"트랙 {id}") + "  (내장)", null, () =>
            { _extSub = null; SubText.Text = ""; _mp.SetSpu(id); UpdateSubButton(); OpenGear("main"); }, false, _extSub == null && _mp.Spu == id));
        }
        GearContent.Children.Add(Row("folder-open", "자막 파일 불러오기…", null, () => { CloseGear(); _ = PickSubtitleFileAsync(); }, chevron: false));
        GearContent.Children.Add(Row("sliders-horizontal", "글자색 · 크기 설정", null, () => { CloseGear(); if (_fullscreen) SetFullscreen(false); Navigate(NavSettings); }, chevron: true));
    }

    private void BuildSyncPage()
    {
        Header("자막 싱크");
        var value = new TextBlock
        {
            Text = FormatDelay(_subDelayMs), FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 10),
        };
        GearContent.Children.Add(value);
        var row = new UniformGrid { Columns = 4, Margin = new Thickness(4, 0, 4, 6) };
        foreach (var (label, d) in new[] { ("−0.5", -500L), ("−0.1", -100L), ("+0.1", 100L), ("+0.5", 500L) })
        {
            var b = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(3) };
            b.Classes.Add("gearitem");
            var delta = d;
            b.Click += (_, _) => { AdjustSubDelay(delta); value.Text = FormatDelay(_subDelayMs); };
            row.Children.Add(b);
        }
        GearContent.Children.Add(row);
        GearContent.Children.Add(Row("arrow-counter-clockwise", "0초로 되돌리기", null, () => { AdjustSubDelay(0); value.Text = FormatDelay(0); }, chevron: false));
        GearContent.Children.Add(new TextBlock
        {
            Text = "자막이 말보다 빠르면 +, 늦으면 − 를 누르세요.\n단축키  [  /  ]  (0.1초),  \\  (초기화)",
            Foreground = Brushes.White, Opacity = 0.65, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 6, 14, 8),
        });
    }

    private string CurrentAudioName()
    {
        int id = _mp.AudioTrack;
        if (id < 0) return "없음";
        return _mp.AudioTrackDescription.FirstOrDefault(d => d.Id == id).Name ?? "기본";
    }

    private void BuildAudioPage()
    {
        Header("오디오 트랙");
        var list = _mp.AudioTrackDescription.Where(d => d.Id >= 0).ToList();
        if (list.Count == 0) GearContent.Children.Add(Row("", "오디오 트랙이 없습니다", null, () => { }, false));
        foreach (var d in list)
        {
            int id = d.Id;
            GearContent.Children.Add(Row("", d.Name ?? $"트랙 {id}", null, () => { _mp.SetAudioTrack(id); OpenGear("main"); }, false, _mp.AudioTrack == id));
        }
    }

    private void BuildAspectPage()
    {
        Header("화면 비율");
        // 자동: 검은 여백이 조금이면 살짝 확대해 꽉 채운다 / 원본: 여백이 있어도 그림을 자르지 않는다
        foreach (var (label, value) in new[] { ("자동 (검은 여백 없이)", ""), ("원본 비율 (여백 그대로)", "keep"), ("16:9", "16:9"), ("4:3", "4:3"), ("21:9", "21:9"), ("16:10", "16:10"), ("1:1", "1:1"), ("2.35:1", "2.35:1") })
        {
            var v = value;
            GearContent.Children.Add(Row("", label, null, () =>
            {
                _aspect = v;
                _mp.AspectRatio = v is "" or "keep" ? null : v;
                UpdateFill();
                ApplySubtitleStyle();
                OpenGear("main");
            }, false, _aspect == v));
        }
    }

    private void BuildAdjustPage()
    {
        Header("영상 보정");
        void Slider(string label, VideoAdjustOption opt, double min, double max, double def)
        {
            var current = _adjust.TryGetValue(opt, out var cv) ? cv : def;
            var t = new TextBlock { Text = $"{label}  {current:0.00}", Foreground = Brushes.White, Margin = new Thickness(14, 6, 14, 0) };
            var s = new Slider { Minimum = min, Maximum = max, Value = current, Margin = new Thickness(14, 0) };
            s.ValueChanged += (_, _) =>
            {
                _adjust[opt] = (float)s.Value;
                t.Text = $"{label}  {s.Value:0.00}";
                ApplyAdjust();
            };
            GearContent.Children.Add(t);
            GearContent.Children.Add(s);
        }
        Slider("밝기", VideoAdjustOption.Brightness, 0, 2, 1);
        Slider("대비", VideoAdjustOption.Contrast, 0, 2, 1);
        Slider("채도", VideoAdjustOption.Saturation, 0, 3, 1);
        Slider("감마", VideoAdjustOption.Gamma, 0.3, 3, 1);
        Slider("색조", VideoAdjustOption.Hue, -180, 180, 0);
        GearContent.Children.Add(Row("arrow-counter-clockwise", "모두 되돌리기", null, () =>
        {
            _adjust.Clear();
            _mp.SetAdjustInt(VideoAdjustOption.Enable, 0);
            OpenGear("adjust");
        }, chevron: false));
    }

    private void ApplyAdjust()
    {
        _mp.SetAdjustInt(VideoAdjustOption.Enable, 1);
        foreach (var (k, v) in _adjust) _mp.SetAdjustFloat(k, v);
    }

    private void BuildInfoPage()
    {
        Header("미디어 정보");
        var lines = new List<string>();
        if (CurrentYt != null) AddYtInfoLines(lines);
        else if (_index >= 0 && _index < _queue.Count)
        {
            var p = _queue[_index].Path;
            lines.Add(Path.GetFileName(p));
            try { lines.Add($"크기  {new FileInfo(p).Length / 1024.0 / 1024.0:0.0} MB"); } catch { }
        }
        lines.Add($"길이  {MediaFormats.FormatTime(_mp.Length)}");
        try
        {
            uint w = 0, h = 0;
            if (_mp.Size(0, ref w, ref h)) lines.Add($"해상도  {w} × {h}");
            lines.Add($"초당 프레임  {_mp.Fps:0.##}");
            using var media = _mp.Media;   // libvlc 참조 하나 늘어남 → 다 쓰면 놓아 준다
            if (media != null)
                foreach (var tr in media.Tracks)
                {
                    var codec = media.CodecDescription(tr.TrackType, tr.Codec);
                    var kind = tr.TrackType switch { TrackType.Video => "영상", TrackType.Audio => "오디오", TrackType.Text => "자막", _ => "기타" };
                    var extra = tr.TrackType == TrackType.Audio ? $" · {tr.Data.Audio.Channels}ch · {tr.Data.Audio.Rate}Hz" : "";
                    lines.Add($"{kind}  {codec}{extra}" + (string.IsNullOrEmpty(tr.Language) ? "" : $" ({tr.Language})"));
                }
        }
        catch { /* 정보를 못 얻어도 무시 */ }
        foreach (var l in lines)
            GearContent.Children.Add(new TextBlock { Text = l, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 4) });
    }
}
