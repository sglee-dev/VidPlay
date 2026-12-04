using System.Net.Http;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VidPlay.Core;
using VidPlay.Core.Browser;
using VidPlay.Core.Online;
using VidPlay.Core.Subtitles;

namespace VidPlay.App;

/// <summary>
/// 플레이리스트 파일: txt · 엑셀 · 즐겨찾기 HTML · CSV · JSON 등에서 <b>동영상 링크만</b> 꺼내
/// 아직 볼 수 있는 영상만 플레이리스트에 넣고, 플레이리스트를 같은 형식으로 저장한다.
/// </summary>
public partial class MainWindow
{
    private bool _importing;

    private ListAutoSave? _playlistFile;
    /// <summary>불러온 플레이리스트 파일에 자동 저장 (유튜브 링크만 — '파일로 저장' 과 같은 규칙).</summary>
    private ListAutoSave PlaylistFile => _playlistFile ??= CreatePlaylistAutoSave();

    private ListAutoSave CreatePlaylistAutoSave()
    {
        var a = new ListAutoSave(
            () => _queue.Count,
            () => _queue.Where(q => q.IsYouTube).Select(q => new VideoLink(q.Path, q.Title)).ToList(),
            (path, data) => VideoLinks.Save(path, (List<VideoLink>)data),
            (msg, error) => ShowToast(error ? "x" : "queue", msg));
        _queue.CollectionChanged += (_, _) => a.Changed();   // 추가 · 지우기 · 끌어 옮기기 · 비우기
        return a;
    }

    /// <summary>끌어놓은 파일이 플레이리스트(링크 목록) 파일인지: 영상 · 음악 · 자막 파일은 아니다.</summary>
    private static bool IsPlaylistFile(string path) =>
        File.Exists(path) && VideoLinks.IsListFile(path)
        && !MediaFormats.IsPlayable(path) && !MediaFormats.IsSubtitle(path)
        && !SubtitleParser.TextExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>파일에서 동영상 링크만 꺼내 확인한 뒤, 없어진 영상은 빼고 플레이리스트 뒤에 붙인다.</summary>
    private async Task ImportVideoLinksAsync(IReadOnlyList<string> files)
    {
        if (_importing) { ShowToast("x", "이미 플레이리스트 파일을 읽고 있습니다"); return; }
        _importing = true;
        try
        {
            ShowToast("queue", "파일에서 동영상 링크를 찾는 중…");
            List<VideoLink> links;
            try { links = await Task.Run(() => VideoLinks.Load(files)); }
            catch (Exception ex) { Program.Log("[playlist] load " + ex.Message); ShowToast("x", "파일을 읽지 못했습니다"); return; }
            if (links.Count == 0) { ShowToast("x", "파일에 동영상 링크가 없습니다"); return; }

            // 이미 플레이리스트에 있는 영상은 다시 넣지 않는다.
            // 비교는 VideoSites.Key 로(유튜브는 영상 ID, 다른 사이트는 주소) — 유튜브 ID 가 없는 링크를 '이미 있음'으로 세지 않게.
            var have = new HashSet<string>(StringComparer.Ordinal);
            foreach (var q in _queue)
                if (q.IsOnline) have.Add(VideoSites.Key(q.Path));
            var fresh = new List<VideoLink>(links.Count);
            int dup = 0;
            foreach (var l in links)
            {
                if (have.Add(VideoSites.Key(l.Url))) fresh.Add(l);
                else dup++;
            }
            if (fresh.Count == 0) { ShowToast("queue", $"동영상 {links.Count}개가 모두 이미 플레이리스트에 있습니다"); return; }

            // 살아 있는지 확인 (동시에 4개). 확인하지 못한 것(연결 실패 등)은 없어졌다고 단정하지 않고 넣는다.
            // 유튜브가 '요청이 너무 많다(429)'고 하면 바로 멈춘다 — 계속 물으면 영상 재생까지 한동안 막힌다.
            var results = new (VideoState State, string? Title, string? Author)[fresh.Count];
            int done = 0;
            bool finished = false;
            using var stop = new CancellationTokenSource();
            using (var gate = new SemaphoreSlim(4))
            {
                var tasks = fresh.Select(async (l, i) =>
                {
                    await gate.WaitAsync();
                    try
                    {
                        if (stop.IsCancellationRequested) { results[i] = (VideoState.Unknown, null, null); return; }
                        results[i] = await VideoLinks.CheckAsync(BrowserWindow.TitleHttp, l.Url, stop.Token);
                        if (results[i].State == VideoState.Throttled) stop.Cancel();
                    }
                    catch { results[i] = (VideoState.Unknown, null, null); }
                    finally
                    {
                        gate.Release();
                        int n = Interlocked.Increment(ref done);
                        if (n % 10 == 0 || n == fresh.Count)
                            Dispatcher.UIThread.Post(() =>
                            {
                                if (!finished) ShowToast("queue", $"동영상 {fresh.Count}개 확인 중… {n}/{fresh.Count}");
                            });
                    }
                }).ToList();
                await Task.WhenAll(tasks);
            }
            finished = true;

            bool idle = !_hasMedia;
            int first = _queue.Count, gone = 0, unknown = 0;
            var add = new List<PlayItem>(fresh.Count);
            for (int i = 0; i < fresh.Count; i++)
            {
                var (state, title, author) = results[i];
                if (state == VideoState.Gone) { gone++; continue; }
                if (state is VideoState.Unknown or VideoState.Throttled) unknown++;
                var t = !string.IsNullOrWhiteSpace(title) ? title : fresh[i].Title;
                add.Add(new PlayItem(fresh[i].Url, string.IsNullOrWhiteSpace(t) ? null : t) { Author = author });
            }
            int added = add.Count;
            using (PlaylistFile.Suspend()) AddToQueue(add);
            string link = PlaylistFile.LinkLoaded(files);   // 파일 하나를 불러왔으면 그 파일에 자동 저장
            Program.Log($"[playlist] import links={links.Count} dup={dup} added={added} gone={gone} unknown={unknown} throttled={stop.IsCancellationRequested}");

            var skipped = new List<string>();
            if (gone > 0) skipped.Add($"없어진 영상 {gone}개");
            if (dup > 0) skipped.Add($"이미 있는 {dup}개");
            var tail = skipped.Count > 0 ? $" ({string.Join(", ", skipped)}는 넣지 않음)" : "";
            if (stop.IsCancellationRequested) tail += " · 유튜브가 확인 요청을 잠시 막아 나머지는 확인하지 않고 넣었습니다";
            ShowToast(added > 0 ? "queue" : "x", added > 0 ? $"플레이리스트에 동영상 {added}개 추가{tail}{link}" : $"넣을 동영상이 없습니다{tail}{link}");
            if (added > 0 && idle) PlayIndex(first);
        }
        finally { _importing = false; }
    }

    /// <summary>
    /// 미니 브라우저에서 누른 동영상 링크: 플레이리스트에 넣고(이미 있으면 그 줄을 쓰고) 바로 재생한다.
    /// </summary>
    private void PlayFromBrowser(string url)
    {
        if (!VideoSites.IsOnlineUrl(url)) return;
        var key = VideoSites.Key(url);
        int at = -1;
        for (int i = 0; i < _queue.Count; i++)
            if (_queue[i].IsOnline && VideoSites.Key(_queue[i].Path) == key) { at = i; break; }
        if (at < 0)
        {
            _queue.Add(new PlayItem(url, _settings.OnlineTitles.GetValueOrDefault(url)));
            at = _queue.Count - 1;
        }
        if (WindowState == Avalonia.Controls.WindowState.Minimized) WindowState = Avalonia.Controls.WindowState.Normal;
        PlayIndex(at, allowResume: false);
        ShowToast("queue", "브라우저에서 고른 영상을 재생합니다", small: true);
    }

    /// <summary>플레이리스트 끝에 여러 줄을 한 번에 붙인다 (화면은 한 번만 다시 그리고, 고른 줄은 그대로 둔다).</summary>
    private void AddToQueue(IReadOnlyCollection<PlayItem> items)
    {
        int sel = QueueList.SelectedIndex;
        _queue.AddRange(items);
        if (sel >= 0 && sel < _queue.Count) QueueList.SelectedIndex = sel;
    }

    /// <summary>
    /// 끝낼 때: '종료 시 플레이리스트 저장' 이 켜져 있으면 플레이리스트를 설정에 남기고, 아니면 비운다.
    /// URL 리스트는 미니 브라우저가 이미 설정에 넣어 두었으므로 저장하지 않기로 했으면 여기서 비운다.
    /// </summary>
    private void SaveListsOnExit()
    {
        _playlistFile?.Flush();   // 1초 기다리던 자동 저장이 있으면 바로
        if (_settings.KeepPlaylist)
        {
            _settings.SavedPlaylist = _queue.Select(q => new SavedPlayItem
            {
                Path = q.Path,
                Title = q.IsOnline || q.Title != Path.GetFileNameWithoutExtension(q.Path) ? q.Title : null,
                Author = q.Yt?.Uploader is { Length: > 0 } u ? u : q.Author,
            }).ToList();
            _settings.SavedPlaylistIndex = _index >= 0 ? _index : QueueList.SelectedIndex;   // 재생 전이면 골라 둔 줄
        }
        else
        {
            _settings.SavedPlaylist.Clear();
            _settings.SavedPlaylistIndex = -1;
        }
        if (!_settings.KeepUrlList) { _settings.BrowserUrls.Clear(); _settings.BrowserLastUrl = ""; }   // 마지막 주소도 남기지 않음
        Program.Log($"[lists] exit keepPlaylist={_settings.KeepPlaylist} saved={_settings.SavedPlaylist.Count} keepUrl={_settings.KeepUrlList} urls={_settings.BrowserUrls.Count}");
    }

    /// <summary>시작할 때 저장해 둔 플레이리스트를 다시 채운다 (재생은 하지 않고, 마지막에 보던 줄만 골라 둔다).</summary>
    private void RestorePlaylist()
    {
        if (!_settings.KeepPlaylist || _settings.SavedPlaylist.Count == 0) return;
        int at = -1;
        var add = new List<PlayItem>(_settings.SavedPlaylist.Count);
        for (int i = 0; i < _settings.SavedPlaylist.Count; i++)
        {
            var s = _settings.SavedPlaylist[i];
            // 그사이 지워진 내 PC 파일은 넣지 않는다
            if (string.IsNullOrWhiteSpace(s.Path) || (!VideoSites.IsOnlineUrl(s.Path) && !File.Exists(s.Path))) continue;
            if (i == _settings.SavedPlaylistIndex) at = add.Count;
            var title = s.Title ?? (VideoSites.IsOnlineUrl(s.Path) ? _settings.OnlineTitles.GetValueOrDefault(s.Path) : null);
            add.Add(new PlayItem(s.Path, string.IsNullOrWhiteSpace(title) ? null : title) { Author = s.Author });
        }
        int n = add.Count;
        if (n == 0) return;
        _queue.AddRange(add);
        QueueList.SelectedIndex = Math.Max(0, at);
        QueueList.ScrollIntoView(Math.Max(0, at));
        Program.Log($"[lists] restored playlist={n} selected={at}");
        ShowToast("queue", $"지난번 플레이리스트 {n}개를 불러왔습니다");
    }

    /// <summary>플레이리스트를 파일로 저장한다. 유튜브 링크만 저장한다(불러올 때 유튜브에 살아 있는지 확인하므로). 내 PC 파일 · 다른 사이트 영상은 뺀다.</summary>
    private async Task SavePlaylistAsync()
    {
        var links = _queue.Where(q => q.IsYouTube).Select(q => new VideoLink(q.Path, q.Title)).ToList();
        int local = _queue.Count - links.Count;
        if (links.Count == 0)
        {
            ShowToast("x", local > 0 ? "저장할 유튜브 링크가 없습니다 (플레이리스트 파일에는 유튜브 링크만 저장)" : "저장할 동영상 링크가 없습니다");
            return;
        }
        var path = await ListFilePicker.PickSaveAsync(StorageProvider, "플레이리스트 저장 (동영상 링크만)", "플레이리스트");
        if (path == null) return;
        try
        {
            await Task.Run(() => VideoLinks.Save(path, links));
            PlaylistFile.LinkSaved(path);   // 이제부터 바꾸면 이 파일에 자동 저장
            ShowToast("queue", $"동영상 링크 {links.Count}개 저장" + (local > 0 ? $" (유튜브 링크가 아닌 {local}개는 뺌)" : "") + " · 바꾸면 이 파일에 자동 저장");
        }
        catch (Exception ex) { ShowToast("x", "저장하지 못했습니다: " + ex.Message); }
    }

    /// <summary>파일에서 동영상 링크를 불러와 지금 플레이리스트 뒤에 붙인다.</summary>
    private async Task OpenPlaylistFileAsync()
    {
        var paths = await ListFilePicker.PickOpenAsync(StorageProvider, "플레이리스트 불러오기 (동영상 링크만, 지금 목록 뒤에 추가)");
        if (paths.Count > 0) await ImportVideoLinksAsync(paths);
    }
}
