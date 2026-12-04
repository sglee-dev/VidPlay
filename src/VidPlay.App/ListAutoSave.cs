using Avalonia.Threading;
using VidPlay.Core.Browser;

namespace VidPlay.App;

/// <summary>
/// 리스트(플레이리스트 · URL 리스트)를 불러온 파일에 연결해, 리스트가 바뀌면 그 파일에 자동으로 저장한다.
/// - 연결: 파일 하나를 불러오거나 '파일로 저장' 했을 때. 저장할 수 있는 형식(txt · html · csv · json · xlsx)만.
/// - 저장: 바뀐 뒤 1초 모아서 한 번 (줄을 끌어 옮기거나 여러 개 지울 때 매번 쓰지 않게).
/// - 처음 덮어쓰기 전에 원래 파일을 '이름.bak' 으로 남긴다 (리스트에는 동영상 · 웹 주소만 들어가므로 파일 속 다른 내용을 잃지 않게).
/// - 리스트를 모두 비우면 연결만 끊고 파일은 그대로 둔다.
/// </summary>
public sealed class ListAutoSave
{
    private static readonly string[] Savable = { ".txt", ".html", ".htm", ".csv", ".json", ".xlsx" };

    private readonly Func<int> _count;
    private readonly Func<object> _snapshot;          // UI 스레드에서 리스트를 떠 둔다
    private readonly Action<string, object> _write;   // 뒤에서 파일로 쓴다
    private readonly Action<string, bool> _notify;    // (안내 문구, 오류인지)
    private readonly DispatcherTimer _timer;
    private bool _backedUp;
    private bool _suspended;

    public ListAutoSave(Func<int> count, Func<object> snapshot, Action<string, object> write, Action<string, bool> notify)
    {
        _count = count; _snapshot = snapshot; _write = write; _notify = notify;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => { _timer!.Stop(); _ = SaveNowAsync(); });
    }

    /// <summary>연결된 파일 (없으면 null).</summary>
    public string? FilePath { get; private set; }

    public static bool CanLink(IReadOnlyList<string> paths) =>
        paths.Count == 1 && File.Exists(paths[0]) && Savable.Contains(Path.GetExtension(paths[0]), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 불러온 파일에 연결한다 (불러오기가 끝난 뒤 부른다). 연결할 수 없는 경우(폴더 · 여러 파일 · pdf 등)는 연결을 끊는다.
    /// 연결했으면 안내 문구 끝에 붙일 말을 돌려준다 (없으면 빈 글).
    /// </summary>
    public string LinkLoaded(IReadOnlyList<string> paths)
    {
        if (!CanLink(paths)) { Unlink(); return ""; }
        Link(paths[0], alreadySaved: false);
        return $" · 바꾸면 '{Path.GetFileName(FilePath)}' 에 자동 저장 (원본은 .bak 로 남김)";
    }

    /// <summary>'파일로 저장' 한 파일에 연결한다 (방금 이 리스트로 썼으므로 백업하지 않는다).</summary>
    public void LinkSaved(string path)
    {
        if (!Savable.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) { Unlink(); return; }
        Link(path, alreadySaved: true);
    }

    private void Link(string path, bool alreadySaved)
    {
        _timer.Stop();
        FilePath = path;
        _backedUp = alreadySaved;
    }

    public void Unlink()
    {
        _timer.Stop();
        FilePath = null;
    }

    /// <summary>리스트를 채우는 동안(불러오기 등) 바뀜을 무시한다.</summary>
    public IDisposable Suspend()
    {
        _suspended = true;
        return new Resume(this);
    }

    private sealed class Resume(ListAutoSave o) : IDisposable { public void Dispose() => o._suspended = false; }

    /// <summary>리스트가 바뀌었을 때 부른다. 1초 뒤 저장.</summary>
    public void Changed()
    {
        if (FilePath == null || _suspended) return;
        if (_count() == 0)
        {
            var name = Path.GetFileName(FilePath);
            Unlink();
            _notify($"리스트를 비워 '{name}' 과의 연결을 끊었습니다 (파일은 그대로)", false);
            return;
        }
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>기다리는 저장이 있으면 바로 한다 (앱을 끌 때).</summary>
    public void Flush()
    {
        if (!_timer.IsEnabled || FilePath == null) return;
        _timer.Stop();
        try { BackupOnce(FilePath); _write(FilePath, _snapshot()); } catch { }
    }

    private async Task SaveNowAsync()
    {
        var path = FilePath;
        if (path == null || _count() == 0) return;
        var data = _snapshot();
        try
        {
            await Task.Run(() => { BackupOnce(path); _write(path, data); });
        }
        catch (Exception ex)
        {
            Unlink();
            _notify($"'{Path.GetFileName(path)}' 에 자동 저장하지 못해 연결을 끊었습니다: {ex.Message}", true);
        }
    }

    private void BackupOnce(string path)
    {
        if (_backedUp) return;
        if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
        _backedUp = true;
    }
}
