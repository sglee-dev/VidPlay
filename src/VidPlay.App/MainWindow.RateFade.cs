using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace VidPlay.App;

/// <summary>
/// 재생 속도 바꾸기 (길게 눌러 배속 · 키보드 배속 · 속도 메뉴).
///
/// libvlc 3 은 속도를 바꾸는 순간 '재생 지연(버퍼)' 길이에 비례해 소리 시각이 어긋나고,
/// 그 어긋남이 크면 소리를 버리거나(빨라질 때) 빈 소리를 넣어(느려질 때) 맞춘다 → '뚝' 끊김.
/// (libvlc 3 의 고정값이라 설정으로는 끌 수 없다. 측정: 2배속 시작 · 끝 — 유튜브 약 0.63초, 내 PC 파일 기본값 약 0.35초)
/// - 내 PC 파일: 재생 지연을 짧게(file-caching 30ms) 해 끊김을 약 0.2초로 줄인다.
/// - 그래도 남는 끊김은 바꾸기 직전에 소리를 짧게 줄이고, 끊긴 구간이 지나면 부드럽게 다시 키워 '뚝' 소리를 없앤다.
/// </summary>
public partial class MainWindow
{
    private const int LocalFileCachingMs = 30;
    private const double OnlinePtsDelayMs = 1280;   // 유튜브 HLS: 1초 + 시계 흔들림 여유 (측정값)
    private const double LocalPtsDelayMs = LocalFileCachingMs + 380;   // 내 PC 파일: 측정값 (지연값과 무관한 약 0.38초가 늘 더해진다)

    private double _rateGain = 1;                    // 볼륨에 곱하는 값 (속도 바꿀 때만 잠깐 0 쪽으로)
    private DispatcherTimer? _fadeTimer;
    private int _fadeGen;
    private DateTime _rateChangedAt;

    /// <summary>libvlc 속도를 바꾼다. 소리가 끊기는 경우엔 소리를 잠깐 줄였다 키운다.</summary>
    private void ChangeRate(float r)
    {
        float old;
        try { old = _mp.Rate; } catch { old = 1f; }
        if (Math.Abs(old - r) < 0.001f)
        {
            // 소리를 줄이는 도중 곧바로 원래 속도로 돌아온 경우(아주 짧게 누름): 속도는 그대로 두고 소리만 되돌린다
            if (_rateGain < 1 || _fadeTimer != null) { _fadeGen++; FadeGain(1, 120, null); }
            return;
        }
        _rateChangedAt = DateTime.UtcNow;

        bool online = CurrentItem?.IsOnline == true;
        if (_settings.Muted || _settings.Volume == 0 || _rewindMuting)
        {
            _fadeGen++;
            _fadeTimer?.Stop();
            _rateGain = 1;
            ApplyAudioState();
            _mp.SetRate(r);
            return;
        }

        // 끊기는 길이 ≈ 지연 × |1/새속도 − 1/옛속도|
        double delay = online ? OnlinePtsDelayMs : LocalPtsDelayMs;
        double gapMs = delay * Math.Abs(1.0 / r - 1.0 / old);
        int gen = ++_fadeGen;
        FadeGain(0, 50, () =>
        {
            if (gen != _fadeGen) return;
            _mp.SetRate(r);
            // 끊긴 구간(재생 시각 기준)이 지나갈 때쯤 다시 키운다. 실제 시간은 새 속도로 흐른다
            // (느려질 때 = 빈 소리 구간이 그대로 이어짐 → 길게, 빨라질 때 = 짧게). 조금 일찍 키워 소리가 작게 시작해 커지게.
            int waitMs = (int)Math.Clamp(gapMs / r * 0.85, 60, 900);
#if DEBUG
            System.Diagnostics.Trace.WriteLine($"[rate] {old:0.##} -> {r:0.##} soft (gap {gapMs:0}ms, fade in after {waitMs}ms)");
#endif
            DispatcherTimer.RunOnce(() => { if (gen == _fadeGen) FadeGain(1, 220, null); }, TimeSpan.FromMilliseconds(waitMs));
        });
    }

    /// <summary>볼륨 배율을 목표값까지 ms 동안 바꾼다.</summary>
    private void FadeGain(double target, int ms, Action? done)
    {
        _fadeTimer?.Stop();
        double from = _rateGain;
        var start = DateTime.UtcNow;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        _fadeTimer = t;
        t.Tick += (_, _) =>
        {
            double k = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / ms);
            _rateGain = from + (target - from) * k;
            ApplyAudioState();
            if (k < 1) return;
            t.Stop();
            if (_fadeTimer == t) _fadeTimer = null;
            done?.Invoke();
        };
        t.Start();
    }

    // ---------- 시작할 때 소리 ----------
    private volatile bool _startHoldPending;
    private long _startFrom;

    /// <summary>
    /// 재생을 시작하기 직전: 소리를 0 으로 붙잡아 두고, 재생이 실제로 흐르기 시작하면(OnTick → CheckStartSound) 바로 원래 볼륨으로 돌린다.
    /// 소리가 나오는 순간 장치가 큰 소리로 시작했다가 볼륨이 적용되거나, 앞 영상의 남은 소리가 새면 '칙' 하고 튀었다.
    /// (예전에는 0.25초에 걸쳐 키웠으나 2026-12-05 사용자 요청으로 뺌 — 붙잡아 두기와 시작 싱크 맞추기는 그대로)
    /// </summary>
    private int _audioCorrections;      // libvlc 소리 시각 보정 횟수 (Log 이벤트에서 셈)
    private int _correctionsAtStart;
    private bool _startResynced;

    private void BeginStartHold()
    {
        _correctionsAtStart = Volatile.Read(ref _audioCorrections);
        _startResynced = false;
        _fadeGen++;
        _fadeTimer?.Stop();
        _fadeTimer = null;
        _rateGain = 0;
        _startHoldPending = true;
        _startFrom = -1;
        ApplyAudioState();
        HoldSilentUntilStart();
    }

    private int _silenceGen;

    /// <summary>
    /// 처음 재생(앱을 켠 뒤 첫 영상)에는 libvlc 의 소리 출력 장치가 아직 없어 볼륨 0 이 먹지 않는다(get_volume = -1).
    /// 장치는 재생이 시작될 때 기본 볼륨으로 만들어져 처음 몇 ms 가 크게 나왔다가 0 으로 떨어지고 → '칙' 잡음.
    /// 그래서 재생이 흐르기 시작할 때까지(최대 8초) 뒤에서 2ms 마다 볼륨을 0 으로 맞춰, 장치가 생기자마자 조용하게 한다.
    /// </summary>
    private void HoldSilentUntilStart()
    {
        int gen = ++_silenceGen;
        var mp = _mp;
        _ = Task.Run(async () =>
        {
            var until = DateTime.UtcNow.AddSeconds(8);
            while (gen == Volatile.Read(ref _silenceGen) && _startHoldPending && DateTime.UtcNow < until && !s_playerClosed)
            {
                try { if (mp.Volume != 0) mp.Volume = 0; } catch { return; }
                await Task.Delay(2);
            }
        });
    }

    /// <summary>OnTick 에서: 재생 위치가 처음 움직이면 소리를 원래 볼륨으로. 멈춘 채 끝났으면(오류 등) 바로 원래대로.</summary>
    private void CheckStartSound()
    {
        if (!_startHoldPending) return;
        var st = _mp.State;
        if (st is VLCState.Stopped or VLCState.Ended or VLCState.Error || !_hasMedia)
        {
            _startHoldPending = false;
            if (_fadeTimer == null) { _rateGain = 1; ApplyAudioState(); }
            return;
        }
        if (st != VLCState.Playing) return;
        long t = _mp.Time;
        if (_startFrom < 0) { _startFrom = t; return; }   // 처음 본 위치에서 한 번 더 움직이면
        // 실제로 흐르기 시작한 것만 '시작'으로 본다: 조금씩(1초 안) 앞으로 갈 때.
        // 이어보기(키프레임에서 시작)는 처음에 0 → 58.7초처럼 위치가 '건너뛰는데', 그걸 시작으로 보면 소리가 나오기도 전에
        // 소리를 켜 그 뒤의 소리 보정(버림 · 늘이기)이 그대로 들렸다. 건너뛰면 기준만 새로 잡는다.
        if (t <= _startFrom || t - _startFrom > 1000) { _startFrom = t; return; }
        // 소리가 아직 0 인 동안 libvlc 가 소리 시각을 보정했다면(소리 장치가 영상보다 늦게 시작 → 버리거나 빠르게 늘여 따라잡음)
        // 그 보정이 소리를 켠 뒤까지 이어져 '잡음'으로 들린다 → 그 자리로 한 번 다시 이동해(소리 장치는 이미 켜져 있음) 처음부터 맞춘다.
        if (!_startResynced && Volatile.Read(ref _audioCorrections) > _correctionsAtStart)
        {
            _startResynced = true;
            long at = Math.Max(0, _startFrom);
            System.Diagnostics.Trace.WriteLine($"[audio] start corrections {Volatile.Read(ref _audioCorrections) - _correctionsAtStart} -> resync at {at}");
            _mp.Time = at;
            _startFrom = -1;
            _correctionsAtStart = Volatile.Read(ref _audioCorrections);
            return;
        }
        _startHoldPending = false;
        Interlocked.Increment(ref _silenceGen);   // 볼륨 0 붙잡기(뒤 2ms 반복)를 먼저 멈춘다
        if (_fadeTimer == null)   // 배속 페이드가 진행 중이면 그쪽이 볼륨을 되돌린다
        {
            _rateGain = 1;
            ApplyAudioState();
            // 붙잡기 반복이 마침 한 바퀴를 도는 중이었다면 방금 켠 볼륨을 다시 0 으로 만들 수 있다 → 잠깐 뒤 한 번 더 맞춘다
            DispatcherTimer.RunOnce(() => { if (!_startHoldPending && _fadeTimer == null && _hasMedia) ApplyAudioState(); }, TimeSpan.FromMilliseconds(40));
            System.Diagnostics.Trace.WriteLine($"[audio] start sound on at t={_mp.Time}");
        }
    }

    /// <summary>속도를 바꾼 직후 3초 동안은 버려진 소리를 '소리 밀림'으로 보지 않는다 (속도 전환 때 생기는 정상 현상).</summary>
    private bool RecentlyChangedRate => DateTime.UtcNow - _rateChangedAt < TimeSpan.FromSeconds(3);
}
