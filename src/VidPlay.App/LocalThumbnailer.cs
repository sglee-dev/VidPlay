using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace VidPlay.App;

/// <summary>
/// 내 PC 파일의 진행 막대 미리보기 그림을 만든다.
/// 화면에 보이지 않는 작은 재생기(소리 · 자막 없음)를 하나 더 두고, 그 시각으로 이동해 나온 장면을
/// 미리보기 칸 크기(가로 192 또는 세로 144)로 줄여 메모리로 받는다.
/// 가볍게: 처음 막대에 올릴 때 만들고, 한동안 안 쓰거나 다른 영상으로 바뀌면 정리한다.
/// 요청이 몰리면 마지막 하나만 기억한다(찾는 중이면 끝난 뒤 가장 최근 시각만).
/// 모든 공개 메서드는 UI 스레드에서 부른다.
/// </summary>
public sealed class LocalThumbnailer
{
    private const int BoxW = 192, BoxH = 144;
    private const int FrameWaitMs = 700;      // 멈춘 채 이동했는데 이만큼 그림이 안 오면 잠깐 재생해서 받는다
    private const int IdleReleaseMs = 15000;  // 이만큼 안 쓰면 재생기를 정리한다
    private const int MinGapMs = 100;         // 이동과 이동 사이 최소 간격 (초당 10번까지)
    private bool _gapPending;

    private readonly LibVLC _lib;
    private readonly bool _hw;
    private MediaPlayer? _mp;
    private string? _path;

    // vout 스레드와 함께 쓰는 것
    private readonly object _bufLock = new();
    private IntPtr _buf;
    private int _w, _h;
    private int _gen;                 // 이동 요청 번호 (지금 받는 그림이 어느 요청 것인지)

    // UI 스레드에서만 쓰는 것
    private long _want = -1;          // 다음에 보여 줄 시각 (없으면 -1)
    private long _seekingMs = -1;     // 지금 찾는 중인 시각 (없으면 -1)
    private bool _playUntilFrame;     // 재생해서 첫 그림이 오면 멈춘다
    private bool _ready;              // 재생기가 멈춰 있어 이동할 수 있다 (Paused 를 받음)
    private bool _pausedSeekWorks = true;   // 멈춘 채 이동해도 새 그림이 오는가 (안 오면 다음부터 재생해서 받음)
    private DateTime _seekStarted, _lastUse;
    private readonly DispatcherTimer _timer;
    private readonly WriteableBitmap?[] _bmps = new WriteableBitmap?[2];
    private int _bmpNext;

    // libvlc 가 부르는 콜백 — GC 가 거두지 않게 붙잡아 둔다
    private readonly MediaPlayer.LibVLCVideoFormatCb _formatCb;
    private readonly MediaPlayer.LibVLCVideoCleanupCb _cleanupCb;
    private readonly MediaPlayer.LibVLCVideoLockCb _lockCb;
    private readonly MediaPlayer.LibVLCVideoUnlockCb _unlockCb;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _displayCb;

    /// <summary>그림이 나왔다 (파일 경로, 시각, 그림). UI 스레드에서 불린다.</summary>
    public event Action<string, long, Bitmap>? FrameReady;

    public LocalThumbnailer(LibVLC lib, bool hardwareDecoding)
    {
        _lib = lib;
        _hw = hardwareDecoding;
        _formatCb = OnFormat;
        _cleanupCb = OnCleanup;
        _lockCb = OnLock;
        _unlockCb = OnUnlock;
        _displayCb = OnDisplay;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => OnTimer();
    }

    /// <summary>이 파일의 ms 위치 그림을 부탁한다. 나오면 FrameReady.</summary>
    public void Request(string path, long ms)
    {
        _lastUse = DateTime.UtcNow;
        if (path != _path) Release();
        _path = path;
        _want = Math.Max(0, ms);
        if (!_timer.IsEnabled) _timer.Start();
        Pump();
    }

    /// <summary>재생기를 정리한다 (다른 영상으로 바뀔 때 · 한동안 안 쓸 때).</summary>
    public void Release()
    {
        _want = -1;
        _seekingMs = -1;
        _playUntilFrame = false;
        _ready = false;
        _timer.Stop();
        Interlocked.Increment(ref _gen);
        var mp = _mp;
        _mp = null;
        _path = null;
        if (mp == null) return;
        // Stop 은 디코더 · 그리기 스레드가 끝나기를 기다려 UI 를 막을 수 있으므로 백그라운드에서.
        // 버퍼는 멈춘 뒤에 놓아 준다(그리는 중에 놓으면 해제된 메모리에 쓴다).
        Task.Run(() =>
        {
            try { mp.Stop(); } catch (Exception ex) { Trace.WriteLine($"[localthumb] stop: {ex.Message}"); }
            try { mp.Dispose(); } catch { }
            FreeBuffer();
        });
    }

    /// <summary>앱을 끌 때: 멈추기만 한다 (메인 재생기와 같은 이유로 해제하지 않음 — ShutdownPlayer).</summary>
    public void Shutdown()
    {
        _timer.Stop();
        Interlocked.Increment(ref _gen);
        var mp = _mp;
        _mp = null;
        if (mp != null) Task.Run(() => { try { mp.Stop(); } catch { } }).Wait(500);
    }

    private void Pump()
    {
        if (_want < 0 || _path == null) return;
        if (_mp == null)
        {
            // 처음: 맨 앞부터 재생해 첫 그림이 오면 멈춘다(OnFrame). 멈춘 것이 확인되면(Paused → _ready) 원하는 자리로 이동.
            // (:start-time 으로 열면 libvlc 가 시작 자리로 가기 전에 맨 앞 장면을 한 장 먼저 그려, 엉뚱한 그림이 나왔다)
            _mp = CreatePlayer();
            using var media = new Media(_lib, _path, FromType.FromPath);
            media.AddOption(":no-audio");
            media.AddOption(":no-spu");
            media.AddOption(":input-fast-seek");   // 키프레임(온전한 화면)으로 바로 — 빠르고 가볍다
            if (!_path.StartsWith(@"\\", StringComparison.Ordinal)) media.AddOption(":file-caching=30");
            if (!_hw) media.AddOption(":avcodec-hw=none");
            _ready = false;
            _playUntilFrame = true;
            _seekStarted = DateTime.UtcNow;
            Interlocked.Increment(ref _gen);
            _mp.Play(media);
            return;
        }
        if (!_ready) return;            // 아직 멈추지 않음 — Paused 가 오면 다시
        if (_seekingMs >= 0) return;   // 앞 요청을 찾는 중 — 끝나면(OnFrame · OnTimer) 다시
        // 막대를 빠르게 훑을 때 너무 자주 찾지 않는다 (가볍게) — 잠시 모았다가 가장 최근 자리만
        double since = (DateTime.UtcNow - _seekStarted).TotalMilliseconds;
        if (since < MinGapMs)
        {
            if (!_gapPending)
            {
                _gapPending = true;
                DispatcherTimer.RunOnce(() => { _gapPending = false; Pump(); }, TimeSpan.FromMilliseconds(MinGapMs - since));
            }
            return;
        }
        long ms = _want;
        _want = -1;
        _seekingMs = ms;
        _seekStarted = DateTime.UtcNow;
        Interlocked.Increment(ref _gen);
        _mp.Time = ms;   // 이동하면 libvlc 가 앞에 남은 그림을 버리므로 다음에 오는 그림이 이 자리 것
        if (!_pausedSeekWorks) { _playUntilFrame = true; _ready = false; _mp.SetPause(false); }
    }

    private MediaPlayer CreatePlayer()
    {
        var mp = new MediaPlayer(_lib) { EnableHardwareDecoding = _hw, EnableKeyInput = false, EnableMouseInput = false, Mute = true };
        mp.SetVideoFormatCallbacks(_formatCb, _cleanupCb);
        mp.SetVideoCallbacks(_lockCb, _unlockCb, _displayCb);
        // 끝에 닿은 재생기는 더 이동하지 못하므로 정리한다 (마우스가 다시 움직이면 새로 만든다)
        mp.EndReached += (_, _) => Dispatcher.UIThread.Post(() => { if (_mp == mp) Release(); });
        mp.Paused += (_, _) => Dispatcher.UIThread.Post(() => { if (_mp == mp) { _ready = true; Pump(); } });
        mp.EncounteredError += (_, _) => Dispatcher.UIThread.Post(() => { if (_mp == mp) { Trace.WriteLine("[localthumb] error"); Release(); } });
        return mp;
    }

    private void OnTimer()
    {
        double waited = (DateTime.UtcNow - _seekStarted).TotalMilliseconds;
        // 열었는데 첫 그림 · 멈춤이 오래 안 오면(영상이 없는 파일 등) 정리한다
        if (_mp != null && !_ready && _seekingMs < 0 && waited > FrameWaitMs * 5)
        {
            Trace.WriteLine("[localthumb] no first frame -> release");
            Release();
            return;
        }
        // 그림이 오래 안 오면: 멈춘 채 이동은 그림을 안 주는 것 → 잠깐 재생해서 받는다
        if (_seekingMs >= 0 && _mp != null && waited > FrameWaitMs)
        {
            if (!_playUntilFrame)
            {
                Trace.WriteLine("[localthumb] paused seek gave no frame -> play until frame");
                _pausedSeekWorks = false;
                _playUntilFrame = true;
                _ready = false;
                _seekStarted = DateTime.UtcNow;
                _mp.SetPause(false);
            }
            else if ((DateTime.UtcNow - _seekStarted).TotalMilliseconds > FrameWaitMs * 4)
            {
                _seekingMs = -1;   // 포기하고 다음 요청으로
                Pump();
            }
        }
        if ((DateTime.UtcNow - _lastUse).TotalMilliseconds > IdleReleaseMs && _seekingMs < 0)
        {
            Trace.WriteLine("[localthumb] idle -> release");
            Release();
        }
    }

    // ---------------------------------------------------------------- libvlc 콜백 (vout 스레드)
    // 여기서는 libvlc 함수를 부르지 않는다 (교착). 필요한 일은 UI 스레드로 넘긴다.

    private uint OnFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        int sw = (int)width, sh = (int)height;
        if (sw <= 0 || sh <= 0) { sw = 16; sh = 9; }
        int w, h;
        if (sw >= sh) { w = BoxW; h = (int)Math.Round(BoxW * (double)sh / sw); }
        else { h = BoxH; w = (int)Math.Round(BoxH * (double)sw / sh); }
        w = Math.Max(16, w & ~1);
        h = Math.Max(16, h & ~1);
        Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);   // BGRA 32비트
        width = (uint)w; height = (uint)h;
        pitches = (uint)(w * 4);
        lines = (uint)h;
        lock (_bufLock)
        {
            if (_buf != IntPtr.Zero) Marshal.FreeHGlobal(_buf);
            _buf = Marshal.AllocHGlobal(w * 4 * h);
            _w = w; _h = h;
        }
        return 1;
    }

    private void OnCleanup(ref IntPtr opaque) { }

    // lock ~ unlock 사이에 libvlc 가 버퍼에 그림을 쓴다 → 그동안 버퍼를 붙잡아 둔다
    private IntPtr OnLock(IntPtr opaque, IntPtr planes)
    {
        Monitor.Enter(_bufLock);
        Marshal.WriteIntPtr(planes, _buf);
        return IntPtr.Zero;
    }

    private void OnUnlock(IntPtr opaque, IntPtr picture, IntPtr planes) => Monitor.Exit(_bufLock);

    private void OnDisplay(IntPtr opaque, IntPtr picture)
    {
        byte[] px;
        int w, h;
        lock (_bufLock)
        {
            w = _w; h = _h;
            if (_buf == IntPtr.Zero || w <= 0 || h <= 0) return;
            px = new byte[w * h * 4];
            Marshal.Copy(_buf, px, 0, px.Length);
        }
        int gen = Volatile.Read(ref _gen);
        Dispatcher.UIThread.Post(() => OnFrame(gen, px, w, h));
    }

    private void FreeBuffer()
    {
        lock (_bufLock)
        {
            if (_buf != IntPtr.Zero) Marshal.FreeHGlobal(_buf);
            _buf = IntPtr.Zero;
            _w = _h = 0;
        }
    }

    // ---------------------------------------------------------------- UI 스레드

    private void OnFrame(int gen, byte[] px, int w, int h)
    {
        if (_mp == null || _path == null) return;
        if (_playUntilFrame) { _playUntilFrame = false; _mp.SetPause(true); }
        if (gen != Volatile.Read(ref _gen) || _seekingMs < 0) return;   // 앞 요청의 늦은 그림
        long ms = _seekingMs;
        _seekingMs = -1;
        Trace.WriteLine($"[localthumb] {ms} ms -> frame {w}x{h} in {(DateTime.UtcNow - _seekStarted).TotalMilliseconds:0} ms");

        // 두 장을 번갈아 써서 그림 객체가 바뀌게 한다(같은 객체면 Image 가 다시 그리지 않음)
        var bmp = _bmps[_bmpNext];
        if (bmp == null || bmp.PixelSize.Width != w || bmp.PixelSize.Height != h)
            _bmps[_bmpNext] = bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        _bmpNext ^= 1;
        using (var fb = bmp.Lock())
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(px, y * w * 4, fb.Address + y * fb.RowBytes, w * 4);
        }
        FrameReady?.Invoke(_path, ms, bmp);
        Pump();   // 그사이 새 요청이 왔으면
    }
}
