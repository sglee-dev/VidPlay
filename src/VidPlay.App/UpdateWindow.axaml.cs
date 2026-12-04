using System.Diagnostics;
using System.Net.Http;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using VidPlay.Core.Update;

namespace VidPlay.App;

/// <summary>새 버전을 알리고, 설치 파일을 내려받아 업데이트를 시작하는 창.</summary>
public partial class UpdateWindow : Window
{
    private readonly ReleaseInfo? _release;
    private readonly HttpClient? _http;
    private CancellationTokenSource? _cts;
    private bool _busy;

    /// <summary>"이 버전 건너뛰기"를 눌렀는지.</summary>
    public bool Skipped { get; private set; }

    public UpdateWindow() => InitializeComponent();

    public UpdateWindow(ReleaseInfo release, Version current, HttpClient http, bool offerSkip) : this()
    {
        _release = release;
        _http = http;

        TitleText.Text = $"새 버전 {release.Tag} 이(가) 있습니다";
        SubText.Text = $"현재 {AppVersion.Label}";
        NotesText.Text = CleanNotes(release.Notes);
        SkipButton.IsVisible = offerSkip;
        if (release.AssetUrl == null)
        {
            InstallButton.Content = "릴리스 페이지 열기";
            StatusText.Text = "설치 파일을 찾을 수 없습니다. 릴리스 페이지에서 직접 받아 주세요.";
        }

        InstallButton.Click += async (_, _) => await InstallAsync();
        LaterButton.Click += (_, _) => { if (_busy) _cts?.Cancel(); else Close(); };
        SkipButton.Click += (_, _) => { Skipped = true; Close(); };
    }

    /// <summary>릴리스 노트의 마크다운 기호를 가볍게 걷어낸다.</summary>
    private static string CleanNotes(string notes)
    {
        var t = Regex.Replace(notes ?? "", @"(?m)^#{1,6}\s*", "");
        t = t.Replace("**", "").Replace("`", "");
        t = Regex.Replace(t, @"\[([^\]]+)\]\([^)]+\)", "$1");
        t = t.Trim();
        return t.Length == 0 ? "(변경 내용이 적혀 있지 않습니다.)" : t;
    }

    private async Task InstallAsync()
    {
        if (_release == null || _http == null || _busy) return;
        if (_release.AssetUrl == null || _release.AssetName == null) { OpenReleasePage(); return; }

        _busy = true;
        _cts = new CancellationTokenSource();
        InstallButton.IsEnabled = false;
        SkipButton.IsEnabled = false;
        LaterButton.Content = "취소";
        Progress.Value = 0;
        Progress.IsVisible = true;
        StatusText.Text = "다운로드 중… 0%";
        try
        {
            var dest = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "VidPlay-update", _release.AssetName);
            var progress = new Progress<double>(p =>
            {
                Progress.Value = p * 100;
                StatusText.Text = p >= 1 ? "1/3 받기 끝 · 받은 파일이 맞는지 확인하는 중…" : $"1/3 새 버전 받는 중… {p:P0}";
            });
            await UpdateChecker.DownloadAsync(_http, _release, dest, progress, _cts.Token);

            // 2/3: 설치 프로그램을 띄우고, 그 진행 창이 화면에 뜰 때까지 이 창을 남겨 둔다.
            // (예전엔 0.8초 뒤 바로 꺼서 설치 창이 뜨기 전 1~2초 동안 아무 창도 없었다)
            StatusText.Text = "2/3 설치 프로그램을 여는 중… 잠시 뒤 이 창이 닫히고 '업데이트 중' 창에서 진행 상황이 보입니다.";
            Progress.IsIndeterminate = true;
            LaterButton.IsEnabled = false;
            using (var setup = Process.Start(new ProcessStartInfo(dest, "/SILENT /SUPPRESSMSGBOXES /RELAUNCH=1") { UseShellExecute = true }))
            {
                var waitUntil = DateTime.UtcNow.AddSeconds(15);
                while (DateTime.UtcNow < waitUntil && !InstallerWindowShown(setup)) await Task.Delay(200);
            }
            StatusText.Text = "3/3 설치하는 동안 프로그램을 닫습니다. 끝나면 자동으로 다시 시작합니다…";
            await Task.Delay(300);
            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "다운로드를 취소했습니다.";
            ResetButtons();
        }
        catch (Exception ex)
        {
            StatusText.Text = "업데이트에 실패했습니다: " + ex.Message;
            ResetButtons();
        }
    }

    /// <summary>
    /// 설치 프로그램(Inno Setup)의 창이 화면에 떴는지. 설치 파일(VidPlay-Setup-*.exe)은 임시 폴더에
    /// VidPlay-Setup-*.tmp 를 풀어 그 프로세스가 창을 띄운다. 설치 파일이 먼저 끝나 버렸으면(오류 등) 더 기다리지 않는다.
    /// </summary>
    private static bool InstallerWindowShown(Process? setup)
    {
        try
        {
            if (setup == null || setup.HasExited) return true;
            var stem = System.IO.Path.GetFileNameWithoutExtension(setup.MainModule?.FileName ?? "");
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (p.Id != setup.Id && !p.ProcessName.Equals(stem + ".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    if (p.MainWindowHandle != IntPtr.Zero && IsWindowVisible(p.MainWindowHandle)) return true;
                }
            }
        }
        catch { return true; }   // 확인할 수 없으면 기다리지 않는다
        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    private void ResetButtons()
    {
        _busy = false;
        Progress.IsIndeterminate = false;
        Progress.IsVisible = false;
        InstallButton.IsEnabled = true;
        InstallButton.Content = "다시 시도";
        SkipButton.IsEnabled = true;
        LaterButton.IsEnabled = true;
        LaterButton.Content = "닫기";
    }

    private void OpenReleasePage()
    {
        var url = _release?.PageUrl;
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)
            || u.Scheme != Uri.UriSchemeHttps || !u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* 브라우저 실행 실패는 무시 */ }
    }
}
