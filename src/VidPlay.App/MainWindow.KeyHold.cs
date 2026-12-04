using Avalonia.Input;
using Avalonia.Threading;

namespace VidPlay.App;

/// <summary>
/// 키보드 ← → 길게 누르기.
/// 짧게: 5초 앞뒤 이동(기존과 같음). 2초 넘게 누르고 있으면:
///   → : 마우스 길게 누르기처럼 배속 재생 (설정의 '길게 눌렀을 때 속도')
///   ← : 같은 속도로 되감기 (0.2초마다 조금씩 뒤로 옮겨 보여 준다. 되감는 동안 소리는 끔)
/// 손을 떼면 원래대로 재생한다.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan KeyHoldDelay = TimeSpan.FromSeconds(2);
    private Key? _arrowKey;              // 지금 누르고 있는 화살표
    private DateTime _arrowDownAt;
    private bool _keyHoldActive;         // 2초가 지나 배속/되감기 중
    private DispatcherTimer? _rewindTimer;
    private bool _rewindMuting, _wasPlayingBeforeRewind;

    /// <summary>← → 키가 눌렸다 (자동 반복 포함). true 를 돌려주면 처리한 것.</summary>
    private bool OnArrowDown(Key key, long stepMs)
    {
        if (!_hasMedia) return true;
        if (_arrowKey == key)
        {
            // 누르고 있는 동안 윈도우가 보내는 반복 입력: 이동은 하지 않고 2초가 지났는지만 본다.
            if (!_keyHoldActive && DateTime.UtcNow - _arrowDownAt >= KeyHoldDelay) BeginKeyHold(key);
            return true;
        }
        if (_arrowKey != null) EndKeyHold();   // 다른 화살표로 바꿈
        _arrowKey = key;
        _arrowDownAt = DateTime.UtcNow;
        SeekBy(key == Key.Left ? -stepMs : stepMs);   // 처음 누를 때는 평소처럼 5초 이동
        return true;
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == _arrowKey) EndKeyHold();
    }

    private void BeginKeyHold(Key key)
    {
        if (!_mp.IsPlaying) return;   // 멈춘 상태에서는 길게 눌러도 배속 · 되감기 하지 않음
        _keyHoldActive = true;
        float speed = _settings.HoldSpeed;
        if (key == Key.Right)
        {
            ChangeRate(speed);
            HoldText.Text = $"{speed:0.#}배속";
            HoldIcon.Kind = "fast-forward-fill";
        }
        else
        {
            // 되감기: libvlc 는 거꾸로 재생을 못 한다. 멈춘 채로 0.3초마다 (속도 × 0.3초) 만큼 뒤로 옮겨 그 장면을 보여 준다.
            // (재생하면서 옮기면 앞으로 흐르는 재생과 싸우고 버퍼를 계속 버려 화면이 안 나온다.
            //  유튜브는 중계기가 받은 데이터를 메모리에 두므로 뒤로 옮겨도 다시 받지 않는다.)
            _wasPlayingBeforeRewind = _mp.IsPlaying;
            _rewindMuting = true;   // 되감는 동안만 소리 끔 (설정의 음소거는 그대로)
            ApplyAudioState();
            if (_mp.IsPlaying) _mp.SetPause(true);
            HoldText.Text = $"{speed:0.#}배속 되감기";
            HoldIcon.Kind = "rewind-fill";
            long pos = _mp.Time;
            _rewindTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _rewindTimer.Tick += (_, _) =>
            {
                pos = Math.Max(0, pos - (long)(speed * 300));
                _mp.Time = pos;
                _lastVlcTime = -1;
                if (pos == 0) EndKeyHold();   // 처음까지 되감음
            };
            _rewindTimer.Start();
        }
        HoldPill.IsVisible = true;
    }

    private void EndKeyHold()
    {
        _arrowKey = null;
        if (!_keyHoldActive) return;
        _keyHoldActive = false;
        if (_rewindTimer != null)
        {
            _rewindTimer.Stop();
            _rewindTimer = null;
            _rewindMuting = false;
            ApplyAudioState();
            if (_wasPlayingBeforeRewind) _mp.SetPause(false);   // 되감기 전에 재생 중이었으면 그 자리부터 다시 재생
        }
        ChangeRate(_holdActive ? _settings.HoldSpeed : _rate);
        HoldPill.IsVisible = _holdActive;   // 마우스 길게 누르기 중이면 그대로
        HoldText.Text = $"{_settings.HoldSpeed:0.#}배속";
        HoldIcon.Kind = "fast-forward-fill";
    }

    /// <summary>창 밖으로 포커스가 나가 '뗌' 신호를 못 받았어도 배속 · 되감기가 계속되지 않게 (OnTick 에서 부른다).</summary>
    private void CheckArrowReleased()
    {
        if (_arrowKey == null) return;
        int vk = _arrowKey == Key.Left ? 0x25 : 0x27;
        if ((GetAsyncKeyState(vk) & 0x8000) == 0 && DateTime.UtcNow - _arrowDownAt > TimeSpan.FromMilliseconds(300)) EndKeyHold();
    }
}
