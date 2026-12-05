# VidPlay — 작업 안내 (Claude Code / 개발자용)

윈도우 전용 동영상 플레이어. C# · .NET 8 · Avalonia 11 · LibVLC 3.
UI 구조(사이드바, 카드형 설정, 테마, 업데이트 창)는 같은 저자의 BOM2Excel 앱에서 가져왔다.

## 명령

```powershell
.\scripts\setup-dev.ps1                       # 새 PC: 도구 설치 + 복원 + 테스트 + 빌드
dotnet run --project src\VidPlay.App          # 실행
dotnet test tests\VidPlay.Tests               # 단위 테스트 (Core 만 대상)
.\scripts\build.ps1                           # artifacts\publish\win-x64 (폴더 게시)
.\scripts\make-installer.ps1                  # artifacts\installer\VidPlay-Setup-<버전>.exe
```

## 다른 PC 에서 곧장 이어 하기 (2026-12-05 기준 — 여기부터 읽을 것)

1. **새로 받기**: 2026-12-05 에 저장소 기록을 고쳐 써서(대외비 정리) 예전에 받아 둔 복사본은 그냥 `git pull` 이 안 된다.
   새 PC 는 `git clone https://github.com/sglee-dev/VidPlay.git`, 예전 복사본이 있으면 `git fetch --all --tags --force` → `git reset --hard origin/main`
   (또는 지우고 다시 clone). 그 뒤 `.\scripts\setup-dev.ps1 -SkipInstaller` (도구 설치 · 복원 · 테스트 295개 · 빌드).
2. 실행: `dotnet run --project src\VidPlay.App`. 개발 빌드는 설치판과 설정 · 기록을 따로 쓴다 — `%APPDATA%\VidPlay-Dev`(settings.json · trace.log · error.log),
   `%LOCALAPPDATA%\VidPlay-Dev\browser`. 처음 켤 때 설치판 settings.json 을 한 번 복사.
3. 모든 작업은 `main`. 마지막 정식 버전 **v0.1.15**(Release 에 설치 파일 + `VidPlay-Manual-0.1.15.pdf`), 지금 개발 버전 **0.1.16**.
   0.1.16 에 들어갈 것(아직 릴리스 안 함): 내 PC 파일 진행 막대 그림 미리보기 — 아래 '다음에 할 일 C-결과'. 다음은 4K · HEVC 같은 다른 파일로 시험 → 사용자가 정하면 릴리스(사용설명서 · 그림 06 도 같이).
   **VidPlay 와 VideoPlay 는 별개 프로젝트**(2026-12-05 사용자 결정) — 한쪽 변경을 다른 쪽에 옮기지 않는다. 버전 · 앱 이름 · 설정 폴더 · 설치 ID 도 따로.
4. **저장소에 없는 것 — 이 PC 에서 USB 등으로 옮길 것**: `samples/private/` 통째로(.gitignore)
   - `test-notes.md` 시험 링크 · 목록(대외비), `tools/` 시험 도구(loopcap · avsync · 스크립트 · 설명서 그림 찍기 · 대화 PDF 만들기, 사용법은 tools/README.md),
     `claude-memory/` Claude 작업 규칙 메모(새 PC 의 `%USERPROFILE%\.claude\projects\<프로젝트 폴더>\memory\` 에 복사), 설명서 그림 원본, 샘플 영상.
   - 바탕화면의 대화 기록 PDF(대외비), 예전 기록 백업 `D:\dev\VidPlay-backup-20261205.git`(대외비 포함 — 옮기지 말고 이 PC 에만).
5. 바로 할 일 → 아래 '다음에 할 일'.

**작업 규칙 (Claude 메모리에 있던 것 — 새 PC 에도 그대로 지킬 것)**
- **대외비**: 사용자가 주는 파일(파일 이름 포함) · 링크 · 링크 제목 · 플레이리스트 · URL 리스트 · 접속 기록, 우리의 시험 목록 · 시험 링크 · 그 제목. 저장소 파일 · 커밋 메시지 · 릴리스 노트 · 설명서 · 외부 업로드에 넣지 않는다(로컬 samples/private 에만). 예외: 설명서에 쓰는 라이선스 문제없는 영상(Big Buck Bunny, CC BY) 링크.
- "최종 적용" = 소스 + 사용설명서(HTML · PDF · Release 첨부) + CHANGELOG + 문서까지 모두 반영한 뒤 릴리스.
- 플레이어 우선순위: 끊김 없이 · 영상/소리 싱크 정확 · 가볍게. 고쳤다고 하기 전에 측정(loopcap · avsync).
- 설명서 그림은 Big Buck Bunny(CC BY)를 흐림 없이 + 출처 표시, 다른 영상 · 사이트가 보이면 흐리게. 원본은 samples/private/screenshots.
- 가끔 "설정 › 재생 파일 연결 기능을 추가할지" 물어본다(미룸, 답 없이 만들지 않음). 진행 막대 미리보기는 더 좋은 방법을 찾으면 제안.
- 사용자에게 보이는 모든 글(중간 안내 · 요약 포함)은 **항상 한국어**. 쉬운 말로.
- 문서 · 릴리스 노트 · 앱 문구에 '팝업 · 광고 차단', '유튜브 광고 차단/없이' 같은 문구 · 뉘앙스 금지.
- 대화 기록 저장 파일은 대외비 — GitHub 에 절대 올리지 않는다. 사용자가 저장을 부탁하면 바탕화면에 저장한다(파일 이름 · 번호는 samples/private/test-notes.md — 대외비).
- 커밋 · 푸시는 사용자가 부탁할 때만. 작성자 `-c user.name=Sglee -c user.email=363780423+sglee-dev@users.noreply.github.com`, 메시지 끝에 Co-Authored-By 줄.
- 유튜브 시험은 무작위 `ytsearch` 로만, 쿠키 · 봇 확인 우회 금지. 화면을 찍으면 앱 창만, 사용자 URL 리스트 같은 개인 내용이 찍히면 바로 지운다.
- 시험 스크립트는 `settings.json` 을 원래대로 되돌린다. 실제 미니 브라우저 기록 폴더(`%LOCALAPPDATA%\VidPlay\browser`)는 건드리지 않는다 — 시험은 Debug 빌드 + `VIDPLAY_BROWSER_DIR` 로 임시 폴더.
- 작업이 끝나면 앱을 다시 빌드해 실행해 둔다.
- 사용설명서를 고치면 PDF 를 다시 만들고(아래 명령), 쪽마다 그림으로 바꿔 깨진 곳이 없는지 본 뒤 Release 에 영문 이름으로 다시 올린다:
  `msedge --headless=new --disable-gpu --no-pdf-header-footer --print-to-pdf="<저장소>\docs\VidPlay-사용설명서.pdf" file:///<저장소 경로, / 로>/docs/manual/manual.html`
  → `gh release upload v<버전> "<복사본>\VidPlay-Manual-<버전>.pdf#VidPlay 사용설명서 <버전> (PDF)" --clobber`
  (PDF 그림 확인: poppler 가 없으면 `net8.0-windows10.0.19041.0` 콘솔에서 `Windows.Data.Pdf` 로 쪽을 PNG 로 렌더)

## 구조

- `src/VidPlay.Core` — UI·libvlc 와 무관한 로직: `MediaFormats`, `Online/YouTube.cs`(링크 인식, yt-dlp JSON 해석, 화질·원음·자막 고르기, yt-dlp 실행·내려받기), `Online/ChunkedRelay.cs`(유튜브 스트림 2MB 구간 중계 · 미리 받기 · 메모리 캐시), `Online/SponsorBlock.cs`(영상 속 광고 구간), `Subtitles/Subtitle.cs`(srt·smi·vtt·ass 파서, 인코딩 판별, 같은 이름 자막 찾기), `Update/UpdateChecker.cs`. 여기 코드는 반드시 테스트를 붙인다.
- `src/VidPlay.App` — Avalonia 앱
  - `MainWindow.axaml(.cs)` 화면 틀: 사이드바, 페이지 전환, 테마, 설정 화면, 업데이트 확인
  - `MainWindow.Player.cs` 재생: 대기열, 탐색, 볼륨·속도, **길게 눌러 2배속**, 자막 표시, 전체 화면/극장/미니, 단축키(`OnKey`)
  - `MainWindow.Gear.cs` 톱니바퀴 메뉴
  - `MainWindow.YouTube.cs` 유튜브 링크 재생(끌어놓기 · Ctrl+V), yt-dlp 준비, 화질 · 오디오 · 자막/자동 번역 메뉴
  - `MainWindow.Layout.cs` 세로/가로 영상에 맞춘 창 배치, 좁은 화면 버튼 숨김, 제목 글자 크기 맞춤
  - `BrowserWindow.axaml(.cs)` 미니 브라우저(WebView2 · URL 리스트 접기/펴기), `WebView2Host.cs`(WebView2 를 넣는 NativeControlHost). Core: `Browser/BrowserAddress.cs` · `BasicBlocklist.cs` · `UBlockLite.cs`(uBOL 받기 · 검증 · 하루 한 번 확인)
  - `MainWindow.Playlist.cs` 플레이리스트 파일: 링크 목록 파일에서 동영상 링크만 불러오기(살아 있는지 확인, 429 면 멈춤) · 저장. Core: `Online/VideoLinks.cs`
  - `MainWindow.KeyHold.cs` 키보드 ← → 길게 누르기(배속 · 되감기)
  - `ScrubBar`, `OutlinedText`(외곽선 자막), `PhIcon`/`PhosphorData`(아이콘, 생성 파일), `UpdateWindow`
  - `AppSettings.cs` → `%APPDATA%\VidPlay\settings.json`
- 자세한 설명: `docs/ARCHITECTURE.md`, `docs/SUBTITLES.md`, `docs/RELEASING.md`
- 사용설명서: `docs/manual/manual.html`(그림은 `docs/manual/images/`, 영상 · 제목 · 채널 정보는 블러) → Edge 로 PDF 출력 → `docs/VidPlay-사용설명서.pdf`. 내용을 바꾸면 PDF 를 다시 만들고 Release 에도 다시 올린다:
  `msedge --headless=new --disable-gpu --no-pdf-header-footer --print-to-pdf="docs\VidPlay-사용설명서.pdf" file:///D:/dev/VidPlay/docs/manual/manual.html`

## 꼭 알아야 할 함정

- **VideoView 는 NativeControlHost** 라 Avalonia 컨트롤이 그 위에 그려지지 않는다. 영상 위 UI(컨트롤 바, 자막, 2배속 표시 등)는 전부 `VideoView.Content` 안에 넣는다 → LibVLCSharp 가 별도 투명 창으로 띄운다.
  - 다른 페이지로 갈 때 `Video.IsVisible = PagePlayer.IsVisible` 로 그 창도 숨겨야 한다.
  - 창 핸들이 늦게 생겨 `_mp.Hwnd == 0` 이면 영상이 별도 "Direct3D11 output" 창에 뜬다 → `WhenVideoReady` 가 `Video.MediaPlayer` 를 다시 붙이고 기다린 뒤 재생한다.
- 테마 브러시는 창이 뜨기 전에 `FindResource` 하면 `UnsetValue` 로 터진다 → `GetResourceObservable` 바인딩 사용.
- libvlc 키·마우스 입력은 끈다(`EnableKeyInput/MouseInput = false`). 단축키는 전부 `OnKey` 에서 처리.
- 외부 자막은 libvlc 가 아니라 **앱이 직접 그린다** (`--no-sub-autodetect-file`). 그래야 색·크기를 재시작 없이 바꾼다. 내장 자막만 libvlc SPU 사용. 싱크는 둘 다 맞춘다(`AdjustSubDelay`).
- `.ps1` 에 한글이 있으면 **UTF-8 with BOM** 으로 저장 (Windows PowerShell 5.1).
- libvlc 플러그인이 수백 개라 단일 exe 불가 → 폴더 게시 + Inno Setup. 설치 시 `{app}\libvlc` 를 지우고 새로 깐다(플러그인 캐시 갱신).
- 처음 실행은 플러그인 캐시를 만드느라 몇 초 느리다 (정상).
- Inno Setup `AppId` 는 절대 바꾸지 않는다.
- 유튜브: yt-dlp 는 설치 파일에 넣지 않는다. 처음 쓸 때 묻고 `%LOCALAPPDATA%\VidPlay\tools\yt-dlp.exe` 로 받으며 하루 한 번 `-U`. 영상·소리는 따로 받아 `:input-slave=` 로 합친다. 스트림 주소는 몇 시간 뒤 만료 → 4시간 지나면 다시 받고, 재생 오류 시 한 번 자동 재시도.
- 유튜브 자동 번역 자막은 유튜브가 429 로 막는 일이 잦다. 우회하지 말고 안내 문구만 보인다.
- 테스트 중 찍은 화면을 문서에 넣을 때는 영상 화면과 영상 제목을 모자이크한 사본만 넣는다. 원본은 `samples/private/screenshots/`(git 무시).

## 규칙

- UI 문구·주석은 한국어. 쉬운 말로.
- 버전은 `Directory.Build.props` 의 `<VersionPrefix>` 한 곳. 정식 릴리스 전 개발 빌드는 `0.1.1-dev.<빌드 번호>`(빌드 번호 = git 커밋 수, 제목 줄에 `Ver 0.1.1 · Build N`), 태그가 붙은 커밋만 정식 번호(docs/RELEASING.md). 릴리스 = 버전 확인 + `CHANGELOG.md` + `v<버전>` 태그 push (GitHub Actions 가 설치 파일을 Release 에 올림).
- 자동 업데이트는 `UpdateChecker.Owner/Repo` (`sglee-dev/VidPlay`) 의 **공개** Release 를 본다. 저장소가 비공개면 업데이트 확인이 동작하지 않는다.

## 현재 상태 (2026-12-05 기준)

- **v0.1.15 (2026-12-05) — 시작 페이드 뺌 (사용자 요청)**: `MainWindow.RateFade.cs` — 0.25초 `FadeGain(1, 250)` 대신 재생이 흐르면 바로 볼륨(`CheckStartSound`). 이름 정리: BeginStartFade→`BeginStartHold`, HoldSilentUntilFade→`HoldSilentUntilStart`, CheckStartFade→`CheckStartSound`. 붙잡기 반복과 겹쳐 0 으로 되돌아가지 않게 `_silenceGen` 먼저 올리고 40ms 뒤 한 번 더 적용. 로그 표시는 `[audio] start sound on`(예전 `start fade-in done` — 시험 스크립트 대기 조건도 바꿀 것). 측정: 시작 3초 잡음 0 · 끊김 0, 3회. 사용설명서 0.1.15. 릴리스 뒤 VersionPrefix 0.1.16.

- **v0.1.14 (2026-12-05)**: 다시 돌아온 유튜브 영상에서 소리가 안 나던 것 — 미리 준비 · 이미 본 영상의 소리 목록(HLS clean)이 가리키는 중계 주소를 다른 영상 재생 때 `Relay.Clear` 가 지움 → `ChunkedRelay.Has` 로 확인해 지워졌으면 목록을 새로 만듦(`MainWindow.YouTube.cs`). 증상: `adaptive: Failed to create demuxer … Unknown` 뒤 볼륨 -1(소리 출력 없음). 알 수 없는 것: cmd 에서 켠 개발판이 기록 · 설정을 못 쓰던 일(원인 미확인). 사용설명서 0.1.14. 릴리스 뒤 VersionPrefix 0.1.15.

- **v0.1.13 (2026-12-05)**: 마우스 휠 볼륨을 `_settings.Volume` 기준으로(예전 `_mp.Volume` 은 소리 출력 전 -1 → 4% 로 떨어져 멈춤). 사용설명서 0.1.13(18쪽). 릴리스 뒤 VersionPrefix 0.1.14.

- **v0.1.12 (2026-12-05)**: 위쪽 제목 줄 없앰(TopBar 늘 숨김, 제목은 영상 정보 칸 맨 위 `InfoTitle`, 설정 · 정보 화면은 첫 줄에 페이지 이름, 새 버전 배지는 왼쪽 메뉴 아래쪽), 영상 정보 칸, 왼쪽 메뉴 68px, 접기 상태 저장, .bak 없앰, uBlock 프로필 사본, 개발판 설정 분리, 점검 수정들. 사용설명서 0.1.12(18쪽, 그림 01 · 02 · 04 · 05 새로 찍음 — scratchpad manual\capture2.ps1, 개발판만 다룸). 릴리스 뒤 VersionPrefix 0.1.13.

- **[0.1.12 에 들어감] 영상 정보 칸 (2026-12-05)**: `MainWindow.InfoPane.cs` — 플레이리스트 패널을 `QueueSplit`(행: 목록 * / `InfoSplitter` / 정보 칸, 높이 `AppSettings.InfoPaneHeight` 기본 220) 로 나눔. `InfoText` 는 읽기 전용 TextBox(캐럿 투명). 온라인: `YtDetails`(yt-dlp view_count · like_count · comment_count · channel_follower_count · timestamp/upload_date · description) → `VideoInfoText.Build`(2.2만 · 2,363만 · 1.2억, N시간/일/개월/년 전). 내 PC 파일: `RefreshLocalInfo`(파일 · 폴더 · 크기 · 날짜 + OnLength · ApplyVideoShape 때 길이 · 해상도 · fps · 트랙 코덱). `OnKey` 는 정보 칸에서 복사 · 선택 키(`IsInfoSelectKey`)만 글 상자에 두고 나머지는 플레이어로. 하이프 포인트는 yt-dlp 가 주지 않아 없음. 점검(2026-12-05): 미리보기 시트는 byte[] 로 캐시 · 풀어 둔 Bitmap 은 최근 3장(`_decoded`), 정보 칸 트랙은 재생 시작 이벤트 뒤에만(`_tracksReady`, ESAdded 포함), 파일 크기 · 날짜는 Task.Run(`LoadFileStat`), `using var media = _mp.Media`(참조 누수), `InfoText` IsTabStop=False, 정보 칸 최대 높이 = min(80%, 전체-101), `_beforePortrait.Queue` 로 세로→가로 창 폭 보정, `AppSettings.Save` 는 프로세스별 tmp + Move(재시도). **uBlock 확장(2026-12-05)**: WebView2 는 AddBrowserExtensionAsync 때 확장 폴더 안에 `_metadata\generated_indexed_rulesets` 를 쓴다 → 공용 `tools\ubol\<ver>` 를 여러 프로필이 쓰면 색인이 지워져 E_FAIL. 이제 `UBlockLite.EnsureProfileCopy(<브라우저 데이터>\ubol)` 사본에서 등록(`BrowserUBlockRegistered` = "<ver>|profile-copy"), 실패하면 새 사본으로 한 번 더. 프로필에는 기본 확장(Microsoft Clipboard · PDF Viewer)도 있으니 모두 지우면 안 됨(`IsUBlock`). 진단: 개발 빌드 `VIDPLAY_WEBVIEW_ARGS`(엔진 인수). **개발판 설정 분리(2026-12-05)**: 개발 빌드(`AppSettings.IsDevBuild` = Debug 또는 버전에 -dev)는 `%APPDATA%\VidPlay-Dev`(settings.json · trace.log · error.log)와 `%LOCALAPPDATA%\VidPlay-Dev\browser` 를 쓴다. 처음 켤 때 설치본 settings.json 을 한 번 복사. tools(yt-dlp · ubol)는 `%LOCALAPPDATA%\VidPlay\tools` 를 같이 씀. 시험 스크립트의 trace 경로도 VidPlay-Dev. 왼쪽 메뉴(Rail) 폭 96 → 68px(navicon 40, 아이콘 21). 사용설명서는 다음 릴리스 때 반영 — 그림(01-home · 02-settings · 04-player · 05-gear · 06-seekpreview)이 예전 96px 메뉴 · 정보 칸 없는 화면이라 다시 찍어야 함(Big Buck Bunny).

- **v0.1.10 (2026-12-05)**: 진행 막대 미리보기 — 내 PC 파일은 끄는 동안 화면이 따라옴(0.15초 간격 + 건너뛴 마지막 자리는 잠시 뒤 한 번 더, 끄는 동안 소리 끔), 유튜브는 storyboard 그림(`YtStoryboard` · `MainWindow.SeekPreview.cs`, 칸 넓이로 고름, 칸을 영상 모양에 맞춤, 재생 3초 뒤 미리 받아 둠). 사용설명서 0.1.10(18쪽, 그림 06-seekpreview.png — Big Buck Bunny). 릴리스 뒤 VersionPrefix 0.1.11. 릴리스 직후 창 크기 시험(작은 창 736×519 · 보통 · 최대화 · 전체 화면 · 극장 · 미니)에서 미리보기는 모두 영상 안에 맞게 뜸. 그때 찾은 것: 마지막 storyboard 그림은 남은 칸만큼 작게 옴(예: 960×540 대신 640×180) → `YtStoryboard.CellRect` 로 칸 크기로 자르게 고침 → **v0.1.11 (2026-12-05)** 로 바로 냄(사용설명서 0.1.11, 18쪽). 릴리스 뒤 VersionPrefix 0.1.12. 시험 스크립트 주의: PowerShell 변수는 대소문자를 안 가림($h 와 $H, $b 와 $B 가 같은 변수).

- **v0.1.9 (2026-12-05)**: 설치 후 바탕화면 바로 가기 질문(iss `CurStepChanged`, 조용한 설치 · 업데이트는 묻지 않음) · 제거 때 삭제, 연결 프로그램 작업 기본 해제(`Flags: unchecked`), 플레이어 하나만(`SingleInstance` Mutex + 파이프, 설정 `AllowMultipleInstances` 기본 false, 개발 빌드는 이름이 달라 설치본과 안 엮임), 이어보기 설정 기본 끔(`ResumePlayback` false, 끄면 위치 저장도 안 함). 이어보기 · 화질 바꾸기 시작은 `:start-time` + `:input-fast-seek`(키프레임, 뭉개짐 방지), `WatchStart` 는 '위치가 움직이는지'로 판단, 시작 페이드는 1초 안의 작은 전진만 시작으로 보고 페이드 전 소리 보정이 있으면 한 번 다시 맞춤. m4a 앞부분 받기 실패 시 재시도 → 직접 받기. 사용설명서 0.1.9 — 그림은 Big Buck Bunny(Blender 공식 채널 `aqz-KE-bpKQ`, CC BY 3.0 — 설명서용 라이선스 문제없는 영상이라 공개 가능) 흐림 없이 + 출처 표시. 싱크 측정 도구(scratchpad `avsync`, 화면 밝기/빨강 + 앱 소리 같은 시계): 처음 · 이어보기 · 이동 모두 +79~82ms 로 같음(시험 링크는 samples/private/test-notes.md — 대외비), 소리 속도 정확. 릴리스 뒤 VersionPrefix 0.1.10.

- **v0.1.8 (2026-12-04 밤, DESKTOP-7RGI27M)**: 유튜브 소리 — HLS 소리(packed AAC)를 libvlc 3 이 첫 → 둘째 조각에서 0.12~0.14초 어긋나게 맞춰 끊김 · 잡음 → master 의 소리 트랙을 m4a 의 fMP4 HLS 목록(Core `FragmentedAudioHls` · `Mp4Index`, sidx → 바이트 구간)으로 바꾸고 m4a 는 중계기로(앞 2MB `WarmAsync`, `Clear(keep)`), 시작 페이드(`BeginStartFade` · 첫 재생은 소리 장치가 늦게 생겨 2ms 마다 볼륨 0 유지), 중간 시작은 `:start-time`. 다음 영상 미리 준비(`PrefetchNextIfReady`), 이어보기 30초(`MinResumeMs`), 끌어서 순서(`ListReorder`), 불러온 파일 자동 저장(`ListAutoSave`, .bak), 업데이트 진행 창(설치 `--warmup` · 한국어 · `UsePreviousLanguage=no`). 시험 도구: 앱 소리만 녹음(process loopback, scratchpad `loopcap`) — 남은 튐은 예전 방식에도 같은 자리 = 영상 내용. **알려진 문제**: 앱을 켜고 첫 재생에서 가끔 소리 앞 0.3~0.6초가 버려짐(페이드 전 무음 구간이라 끊김으로는 안 들림, 재현 불규칙). 개발 빌드 시험 스위치: VIDPLAY_PACKEDAUDIO · VLCLOGALL · VLCOPTS · LIBVLCOPTS · NETCACHE · RAWHLS. 릴리스 뒤 VersionPrefix 0.1.9.

- **v0.1.7 (2026-12-04 밤, DESKTOP-7RGI27M 에서 냄)**: 닫을 때 강제 종료(AccessViolation) 고침 — `ShutdownPlayer` 는 libvlc 를 Stop 만 하고 Dispose 하지 않음 + `s_playerClosed` 뒤 UI() 로 미룬 작업 건너뜀(이벤트 로그 2주간 8번 모두 같은 원인: `UpdatePlayIcon` · `EndHold→SetRate`). 다음 할 일 A 4가지(협찬 문구, URL 리스트 붙여 넣기 · 끌어놓기도 동영상 링크 빼기, 플레이리스트 '이미 있는 N개', 설정 · 정보 화면 Esc). 사용설명서 0.1.7(18쪽). 릴리스 뒤 VersionPrefix 는 0.1.8. 이 PC 의 설치본은 그대로(로컬 시험은 게시본 artifacts\publish 로만).

- **v0.1.6 (2026-12-04 밤)**: 미니 브라우저 시크릿 모드(`WebView2Host.SetInPrivate` — 프로필은 컨트롤러 만들 때 정해지므로 닫고 새로 만듦, 설정 `BrowserPrivate`), 기록 지우기(설정 > 종료, Core `BrowserData`; WebView2 는 프로세스가 끝날 때까지 파일을 쥐므로 종료 뒤 `VidPlay.exe --clear-browser-data <pid>` 도우미가 지움, 제거 시 browser 폴더 삭제), 사이트별 새 창 허용(Core `PopupAllowList`, `BrowserPopupWindow`), 전체 화면 위 · 아래 띠에 마우스 → 정보 다시 보임(`InRevealZone`), 띠 밖에서만 길게 눌러 배속, 캡처 알림은 오른쪽 아래 작게, 사용설명서 새 디자인(17쪽, 문장을 실제 동작과 하나씩 대조해 고침). 시험용 브라우저 폴더는 Debug 의 `VIDPLAY_BROWSER_DIR`(실제 프로필은 건드리지 않음). 릴리스 뒤 VersionPrefix 는 0.1.7.
- **v0.1.5 (2026-12-04 저녁)**: 배속 전환 끊김 줄임(`MainWindow.RateFade.cs` `ChangeRate`) — libvlc 3 은 속도를 바꾸면 소리 시각이 '지연 × |1/새속도 − 1/옛속도|' 만큼 어긋나 소리를 버리거나 빈 소리를 넣는다(고정값, 설정으로 못 끔. 유튜브 HLS 지연 ≈1.28초 → 2배속 약 0.62초, 내 PC 파일 ≈ file-caching + 0.38초). 그래서 바꾸기 직전 소리를 50ms 에 줄이고 끊긴 구간(새 속도 기준) 뒤 220ms 에 걸쳐 다시 키운다. 내 PC 파일은 `:file-caching=30`(공유 폴더 제외). 속도 바꾼 뒤 3초는 `CheckAudioDrops` 다시 맞춤 안 함. 정보 받는 중 플레이리스트를 비우면 '정보를 가져오는 중…' 이 남던 것 고침(`ResetToIdle`). 릴리스(설치 파일 59.8MB, Actions 성공) 뒤 VersionPrefix 는 0.1.6.
- **설치 · 업데이트 · 제거 시험 완료 (2026-12-04 오후)**: Release 의 0.1.3 설치(/VERYSILENT /CURRENTUSER, 648개 파일 215MB, 시작 메뉴 · .mp4 연결 프로그램) → 실행하자 업데이트 창 자동 표시 → '지금 업데이트' → 0.1.4 받기(SHA-256 확인) · 설치 · 자동 재시작까지 약 31초 → 제거 시 폴더 · 레지스트리 · 바로 가기 · 연결 프로그램 모두 지워짐(설정 파일은 남김). 받은 설치 파일이 %TEMP%\VidPlay-update 에 남던 것은 시작할 때 지우도록 고침.
- **v0.1.4 세 번째 공개 (2026-12-04 오후)**: 세로 영상 창 배치 고침을 더해 v0.1.4 를 다시 지우고 냄 — 세로 영상 최대화는 `WM_SYSCOMMAND SC_MAXIMIZE` 를 `Win32Properties.AddWndProcHookCallback` 으로 먼저 받아 바로 세로 최대화(화면 가득 깜빡임 없음), 세로 최대화 중 가로 영상이 오면 보통 창(`_portraitMaxFromMaximized` 일 때만 다시 최대화), 창 맞춤은 영상 비율이 3% 넘게 바뀔 때만(`_fitRatio`, HLS 해상도 변화로 창 떨림), 좁은 창(<520)에서 버퍼링 · 알림은 막대를 위로 · 글자 줄임.
- **v0.1.4 (2026-12-04 오후, 사용자 요청으로 지우고 다시 냄)**: 전체 화면 오른쪽 위 hover 때 나오던 큰 '기본 화면' 버튼(ExitFullButton)을 없앰. 대신 영상이 없어 컨트롤 막대가 없는 전체 화면 · 극장 · 미니(그리고 설정 · 정보 화면, 미니 브라우저 페이지 전체 화면)에서는 오른쪽 위(원래 전체 화면 버튼 자리)에 작은 '기본 화면으로' 아이콘(`ExitModeButton` · `ExitPageButton` · 브라우저 `ShowExitChip`)을 늘 보인다 — 영상이 있을 때의 원래 버튼 자리는 그대로. 시작 화면의 파일 열기 · 폴더 열기 버튼 없앰. 처음 낸 0.1.4 를 설치한 PC 는 같은 번호라 이 0.1.4 를 자동 업데이트로 받지 못한다. 릴리스 뒤 VersionPrefix 는 0.1.5.
- **v0.1.3 (2026-12-04 오후, 유튜브 버퍼링 고침)**: libvlc 3 은 유튜브 HLS 에 자막 트랙 · 더빙 음성 여러 개가 있으면 열자마자 끝내고, 그러면 '따로 받기'(input-slave)로 넘어가는데 이 방식은 이어보기 · 이동 때 멈춤(buffer deadlock) → 화질이 계속 내려갔음. 그래서 유튜브 HLS 목록을 앱이 받아 `HlsOneAudio.Clean` 으로 고친 파일(%TEMP%\VidPlay\hls-*.m3u8)로 연다: 자막 트랙 빼기 · 음성 하나 · 같은 해상도는 H.264. '자동' 화질은 모니터 짧은 변에 맞춤(4K HLS 는 시작 15초). HLS 는 앞 이동이 끝나기 전 다시 이동하면 거절 → 온라인 이동은 0.3초 모아 한 번(`QueueOnlineSeek`). 중계기 403 은 화질을 낮추지 않고 HLS · 새 주소로(`RecoverFromRefusal`). 시험은 사용자 시험 파일의 링크(내용 유출 금지)와 무작위 검색으로.
- **v0.1.2 릴리스 (2026-12-04 오후)**: 미니 브라우저 · 다른 동영상 사이트 · 플레이리스트 파일 · 화질 표시 · 전체 화면 '기본 화면' 버튼 · 보통 창 자동 숨김 없앰 · 최적화(설치본 ReadyToRun) 를 모아 냄. 0.1.1 은 정식으로 내지 않고 건너뜀. 사용설명서 그림 4장을 0.1.2 화면으로 다시 찍음(영상 · 제목 · 채널 블러, 원본은 `samples/private/screenshots/`). 릴리스 뒤 VersionPrefix 는 0.1.3.

- **미니 브라우저 (2026-12-04 오후, v0.1.2 에 포함)**: 만들고 실행해 확인함 — 주소 · 검색, uBOL 받기 · 등록, Ctrl+V 로 URL 추가, 리스트 누르면 이동 · 고른 줄 강조, 페이지 제목 받아 오기(Core `PageTitle`), 파일 끌어놓기(Core `UrlFileReader`, 실제 끌어놓기 확인: 시험 파일에서 226개 모두), 파일 저장 · 불러오기(Core `UrlListFile`, ⋮ 메뉴 · Ctrl+S · Ctrl+O). 시험용 URL 파일은 사용자 PC 에만 있고 저장소에 넣지 않는다(유출 금지), 항상 위, 목록 접기/펴기(웹 화면 넓이 맞춤). 아직: 실제 브라우저에서 끌어놓기, 팝업 막힘 알림 줄, 첫 실행 동의 창(시험 PC 는 settings 의 `BrowserUBlockChoice=1`). 창 제목은 '영상플레이어', 화면 '대기열' → '플레이리스트'.
- **플레이리스트 파일 (2026-12-04, v0.1.2 에 포함)**: 접기 · 펴기(좁은 띠), ⋮ 저장 · 불러오기(동영상 링크만), 재생 중 강조, 목록 파일 끌어놓기 → 동영상 링크만 확인 후 추가. 시험 파일로 확인: 링크 1079개 → 없어진 183개 빼고 896개 추가. 시험용 링크 파일은 사용자 PC 에만 있고 저장소에 넣지 않는다(유출 금지). 대화 기록 저장 파일은 대외비 — 절대 GitHub 에 올리지 않는다(.gitignore).
- **다른 PC 에서 이어 하기**: `git switch main` → `git pull` → `.\scripts\setup-dev.ps1 -SkipInstaller`. 모든 작업이 main 에 있다(열린 브랜치 없음).
- **사용설명서 완료 (2026-12-04)**: `docs/VidPlay-사용설명서.pdf`(12쪽, 원본 `docs/manual/manual.html`), v0.1.0 Release 에 `VidPlay-Manual-0.1.0.pdf` 로도 올림(GitHub 는 첨부 파일 이름의 한글을 지우므로 영문 이름 + 한글 표시 이름). 문서 사진은 영상 · 제목 · 채널/경로를 블러.
- **문구 규칙**: 사용자 요청으로 '유튜브처럼 / 유튜브식 / 유튜브와 같은' 같은 비유 문구와 '(유튜브) 광고 없이' 및 같은 뉘앙스의 문구(광고 차단 · 광고 제거 · ad-free 등)는 앞으로도 문서 · 앱 · 저장소 소개 · 릴리스 노트에 쓰지 않는다. **사용설명서 같은 문서에는 팝업 · 광고 차단, 유튜브 광고 차단 같은 문구 · 뉘앙스도 쓰지 않는다** (2026-12-04, SponsorBlock 은 협찬 · 홍보 구간으로). (앱 정보 화면 문구 변경은 다음 릴리스에 반영)

- 저장소: https://github.com/sglee-dev/VidPlay (**공개**, main). 커밋 작성자는 GitHub noreply 주소.
- **v0.1.0 다시 공개 (2026-12-04)**: 버전을 0.1.0 부터 다시 시작하기로 해 2026-12-03 의 v0.1.0 릴리스 · 태그를 지우고, 유튜브 재생 등을 합친 main 으로 v0.1.0 을 새로 냈다. (예전 0.1.0 설치본은 같은 번호라 자동 업데이트로 받지 못함 — 다시 설치 필요)
  다음 릴리스는 0.1.1 또는 0.2.0.
- 문서 완료: README(스크린샷 `docs/images/`), docs/DEV-SETUP·ARCHITECTURE·SUBTITLES·RELEASING·BUILD, CONTRIBUTING, THIRD_PARTY_NOTICES, licenses/LGPL-2.1.txt.
- 두 번째 PC(DESKTOP-7RGI27M)에서 `setup-dev.ps1` 끝까지 성공: 테스트 32개 통과, 빌드, 설치 파일 생성.
- 64비트 libvlc 만 넣도록 바꿈(`VlcWindowsX86Enabled=false`) → 설치 파일 약 55MB. 게시본을 실행해 libvlc 로드까지 확인함. 실제 재생은 아직(이 PC 에 테스트 영상 없음).
- **유튜브 재생 · 화면 개선**: 브랜치 `youtube-playback` 에서 만들어 2026-12-04 main 에 합침. 다른 PC 에서 이어 하려면 `git pull` (main):
  `git switch main` → `git pull` → `.\scripts\setup-dev.ps1 -SkipInstaller`
  - 자동 시험으로 확인함 (세로 · 가로 · 4:3 영상 여러 개 — 목록은 대외비): 전체 화면 · Esc · 최대화(세로는 세로 최대화) · 대기열 · 설정 화면 넓힘 · 미니(I) · 극장(T) · ← → 이동 · 캡처 버튼에서 검은 여백 0, 화면 바뀔 때 영상 · 소리 계속 재생, 앱 오류 0.
  - 원본 영상에 구워진 검은 띠는 **그대로 보여 준다** (사용자 결정 — 자동 제거 기능은 만들었다가 뺐다).
  - '자동' 화질 = 최고(4K 포함). 8초 동안 재생이 안 흐르면 한 단계 낮춤(`WatchStart`).
  - 유튜브는 한 번에 받는 요청을 느리게 보낸다 → `ChunkedRelay` 가 2MB 블록 6개 미리 받기 + 256MB 메모리 캐시. 버퍼 `network-caching=3000`.
  - **진행 중이던 문제(마지막 작업)**: 4K 에서 소리 조각이 계속 '늦어서 버려지는'(buffer too late) 현상 → 소리 안 남. 미리 받기 3→6, 버퍼 1.5→3초, 소리 감시(`CheckAudioDrops`: 2초에 20개 넘게 버려지면 같은 자리로 다시 이동해 맞춤) 넣음. 결과는 아래 '다음에 할 일 1'.
  - 개발 빌드(Debug)만 `%APPDATA%\VidPlay\trace.log` 에 `[play]`(2초마다 시각) · `[vlc ...]` · `[relay]` · `[yt]` · `[audio]` · `[fit]` 를 남긴다 → 끊김 · 소리 문제 추적용.
  - 아직 실제 입력으로 확인 못 함: 마우스 · 키보드 길게 눌러 배속(소리도 빠르게) · ← 되감기, 더빙 음성 바꾸기, 자동 번역 자막(유튜브가 429 로 자주 막음 → 원래 언어 자막으로 대신), 브라우저에서 끌어놓기, Ctrl+V.
  - 자동 시험 도구(PowerShell, UI Automation · PostMessage)는 저장소에 없다. 키는 **본창 하나에만** 보내야 한다(두 창에 보내면 두 번 처리됨). 영상을 클릭하는 시험은 정보가 보일 때 일시정지를 일으킨다.
- 실제 실행으로 확인함: 앱 안 재생, 같은 이름 자막 자동 표시, 길게 눌러 2배속, 톱니바퀴 메뉴, 단축키, 다크 모드, 설정 화면, 전체 화면, 미니 플레이어, Release 게시 빌드.
- 아직 확인 못 함:
  - 설치 파일로 실제 설치 / 제거, '연결 프로그램' 등록
  - 자동 업데이트 끝까지 (0.1.0 설치 → 0.1.1 릴리스 → 업데이트 창 → 설치 → 재시작)
  - H.264 mp4 외 형식(mkv/HEVC/AV1/avi 등), 오디오 트랙 전환(테스트 영상에 오디오 없음)
  - `scripts/setup-dev.ps1` 의 winget 설치 단계 (두 번째 PC 에서는 도구가 이미 다 있어서 건너뜀)

## 다음에 할 일 (추천 순서)

**C-결과. [2026-12-05 밤 — 만들고 시험함, 아직 릴리스 안 함 (CHANGELOG [Unreleased])]** `LocalThumbnailer.cs` + `MainWindow.SeekPreview.cs`(`ShowLocalThumb` · `OnLocalThumb`), 끌 때 `ShutdownPlayer` 에서 `Shutdown()`.
- 아래 설계에서 바뀐 것: **`:start-time` 으로 열지 않는다** — 그러면 libvlc 가 시작 자리로 가기 전에 맨 앞 장면을 한 장 먼저 그려 첫 미리보기가 00:00 장면이었다. 지금은 맨 앞부터 Play → 첫 그림이 오면 Pause(그 그림은 버림) → `Paused` 이벤트(`_ready`) 뒤에 `Time` 이동. 멈춘 채 이동해도 libvlc 3 은 새 그림을 준다(확인함, 대신 받기 길은 남겨 둠). 이동 사이 최소 100ms(`MinGapMs`).
- 측정(이 PC, 12스레드, 시험 영상은 앱 밖 도구로 만든 시각이 찍힌 MPEG-4 720p 2분 · 세로 720×1280 1분 — samples/private 에 둠, 키프레임 2초): 그림이 나오기까지 3~5ms, 맞는 장면(키프레임) 확인 — 가로 0:11→00:10.0, 0:59→00:58.0, 1:47→01:46.0, 세로 0:11→00:10.0, 0:47→00:46.0. 막대를 4초 동안 쭉 훑을 때 CPU 약 +0.7~0.9초(코어 하나의 약 20%), 메모리 쓰는 동안 +15~20MB, 15초 뒤 재생기 정리(로그 `[localthumb] idle -> release`). 본 영상 재생은 끊기지 않음.
- 아직 못 해 본 것: 4K · HEVC · AV1 파일(이 PC 엔 샘플 없음 — 키프레임 간격이 긴 영상은 그림이 꽤 앞 장면일 수 있음), 회전 정보가 있는 휴대폰 영상, 공유 폴더 파일, 하드웨어 디코딩을 끈 설정.
- 시험 도구(저장소에 없음 — `samples/private/tools/localthumb/` 에 둠): `hovertest.ps1`(개발판으로 파일 열기 → **플레이어 창을 잠시 맨 위로**(다른 창이 덮으면 그 창이 찍힘) → 실제 커서로 막대 여러 자리 → 앱 창만 찍기 · CPU/메모리), `mkvideo`(시각이 찍힌 시험 영상 만들기 — 이 libvlc 에는 x264 가 없어 MPEG-4(mp4v)로).

**C. [2026-12-05 밤 — 설계 메모] 내 PC 파일 진행 막대 그림 미리보기 (사용자가 만들기로 정함)**
- 할 일: 내 PC 파일도 막대에 마우스를 올리면 유튜브처럼 작은 장면 그림(SeekThumbBox, 가로 192 / 세로 높이 144)을 보인다. 지금은 시간 글자만.
- 설계(정해 둔 것):
  - 새 파일 `src/VidPlay.App/LocalThumbnailer.cs` — 같은 `_libVLC` 로 **보이지 않는 두 번째 MediaPlayer** 를 만들고 `SetVideoFormatCallbacks`(RV32, 칸 크기로 줄여 받음 — 192×h 또는 w×144, 짝수) + `SetVideoCallbacks`(lock/unlock/display, 버퍼는 AllocHGlobal) 로 그림을 메모리에 받는다. 미디어 옵션 `:no-audio` `:no-spu` `:input-fast-seek`(키프레임으로 빠르게) `:file-caching=30`(공유 폴더 제외).
  - 순서: 처음 요청 → `:start-time` 으로 Play → 첫 그림이 오면 Pause. 다음 요청부터 멈춘 채 `Time` 만 바꿔 그림을 받음(libvlc 3 은 멈춘 채 이동해도 새 그림을 그린다 — **확인 필요**, 0.7초 안에 안 오면 Play→첫 그림에 Pause 로 대신). 요청은 마지막 것 하나만 기억(찾는 중이면 끝난 뒤 최신 것만).
  - 콜백(vout 스레드) 안에서 libvlc 함수를 부르지 말 것(교착) — Pause 등은 UI 로 Post. 대리자(delegate)는 필드에 붙잡아 둔다(GC). 그림은 `WriteableBitmap(Bgra8888, AlphaFormat.Opaque)` 두 장을 번갈아 써서 `SeekThumb.Source` 를 바꾼다.
  - 가볍게: 처음 막대에 올릴 때만 만들고, 15초 안 쓰면 · 다른 영상으로 바뀌면(`ClearSeekThumbs`) Stop+Dispose(백그라운드, 끝난 뒤 버퍼 해제). 앱을 끌 때는 Stop 만(ShutdownPlayer 와 같은 이유). 막대를 끄는 동안(`Seek.IsScrubbing`)은 큰 화면이 따라오므로 작은 그림은 그리지 않음. 소리만 있는 파일(`_videoW == 0`)은 그림 없음.
  - `MainWindow.SeekPreview.cs` 의 `ShowSeekThumb` 에 내 PC 파일 갈래 추가(`SizeThumbBox(_videoW, _videoH)`), 그림이 오면 `_hoverFrac != null && SeekTip.IsVisible` 일 때만 `SeekThumb.Source` 교체.
- 만든 뒤: 메모리 · CPU 측정(4K · HEVC 포함, 샘플은 samples/private) → 쓸지 사용자와 정함. 회전 메타데이터가 있는 휴대폰 영상의 방향도 확인.

**B. [2026-12-05 — 진행 막대 미리보기 시험]** 확인함: ① 내 PC 파일(samples/private 의 샘플) — 끄는 동안 화면이 따라옴, 소리는 누른 순간부터 놓을 때까지 정확히 꺼짐(loopcap), 멈추고 누르고만 있어도 마지막 자리가 보임(건너뛴 자리를 잠시 뒤 한 번 더 이동). ② 유튜브 — 여러 위치에서 맞는 장면, 막대 양 끝에서도 영상 안에 머묾, 눌러 이동 정확. ③ 세로 영상 — 미리보기 칸을 영상 모양에 맞춤(가로 192 / 세로 높이 144), 그림 크기는 칸 넓이로 고름(세로 영상은 50×90 과 48×27 이 함께 옴) → 장면 전체가 보임. ④ 미리보기 없는 영상(내 PC 파일 위에 올리기) — 시간 글자만. 실제 커서가 벗어나면 미리보기가 사라짐. 시험 요령: 막대는 영상 위 겹침 창(본 창 말고 두 번째 Avalonia 창; 막대 y = 창 높이-61, x = 19..폭-19)에 있다. 마우스 올리기는 PostMessage 로 안 됨(바로 벗어남이 와서 미리보기가 꺼짐) → 실제 커서를 옮겨야 함(끝나면 제자리로). 누르기 · 끌기는 PostMessage 로 됨. 스크립트: scratchpad hover3.ps1, scrubtest.ps1. ⑤ 그림 미리 받아 두기(PrefetchSheetsAsync) — 재생이 3초 넘게 흐른 뒤 한 장씩 0.15초 사이를 두고 최대 MaxSheets 장, 영상 바뀌면 멈춤. 시험 영상에서 15장 3.5초, 그 뒤 소리 빠짐 0, 처음 올린 자리도 0.2초 안에 그림. **남은 제안(답 기다림):** 내 PC 파일용 작은 그림 미리보기(따로 작은 재생기 — 메모리 · CPU 재 보고 판단).

**A. [완료 2026-12-04 밤, DESKTOP-7RGI27M — 0.1.7-dev, 아직 릴리스 안 함]** 사용설명서를 코드와 대조하다 찾은 앱 쪽 문제 4가지를 고침 (CHANGELOG [Unreleased]):
   1. 협찬 구간 알림 라벨 '광고' → '협찬'(`SkipSegment.Label`, 기본값 '협찬 · 홍보').
   2. 미니 브라우저 URL 리스트: Ctrl+V · 링크 글자 끌어놓기도 파일 불러오기와 같은 규칙(사용자 결정) — 동영상 링크는 빼고 개수 안내(`AddTextUrlsAsync`).
   3. 플레이리스트 파일 불러오기의 '이미 있는 N개' 를 `VideoSites.Key` 로 셈(유튜브 ID 만 보던 것).
   4. 설정 · 정보 화면에서 Esc → 전체 화면 · 미니 · 극장 해제(`OnKey` 앞부분). 실행 확인: 설정 화면에서 Esc 로 전체 화면 1920x1080 · 미니 480x270 → 보통 창 1180x760.
   - 테스트 262개 통과, 빌드 경고 0. 릴리스는 사용자가 부탁할 때.

0. **[2026-12-04 설치 파일 시험 — 이어서 할 것]** `make-installer.ps1` 로 VidPlay-Setup-0.1.0.exe(54.9MB) 생성, 테스트 89개 통과. `/VERYSILENT /CURRENTUSER` 설치 확인: `%LOCALAPPDATA%ProgramsVidPlay`(200MB, libvlc 64비트만 322개), 시작 메뉴, 제거 항목, 연결 프로그램(.mp4 OpenWithProgids) 정상. **이 PC 에는 지금 설치된 상태**(제거 시험은 아직).
   - [해결됨] 설치된 앱에서 무작위 세로 영상이 0:00 에서 멈추던 문제: 더빙 음성이 여러 개인 영상의 HLS 를 libvlc 3 이 열지 못하고 바로 끝남 → 더빙이 여러 개면 처음부터 따로 받는 방식, HLS 가 15초 안에 0:00 에서 끝나면 자동으로 따로 받는 방식으로 다시 재생(`RetryWithoutHlsIfInstantEnd`). 개발 빌드 · 설치본 모두 재생 확인.
   - 할 일: 제거 시험(`unins000.exe /VERYSILENT` 뒤 폴더 · 레지스트리 · 시작 메뉴가 지워지는지), 로컬 파일 재생 시험(샘플 영상은 `samples/private/` — 새로 받을 때는 사용자에게 먼저 물어볼 것).
   - **시험 규칙**: 유튜브 시험은 사용자가 준 링크를 쓰지 말고, 매번 검색(`yt-dlp "ytsearch8:<무작위 검색어>" --print "%(id)s|%(width)s|%(height)s|%(duration)s|%(is_live)s"`)으로 세로 1개 · 가로 1개를 무작위로 골라 쓴다.
1. **[해결됨] 유튜브 소리**: 영상 · 소리를 따로 받던 방식(input-slave)은 4K 에서 소리가 늦게 와 버려졌다 → 유튜브 HLS(m3u8, 영상 · 소리 한 묶음)가 있으면 그걸로 재생하도록 바꿈(`UseHls`). 측정: 드라마 · BBB 20초 동안 버려진 소리 0. HLS 는 최대 1080p(영상에 따라 VP9 4K 가능)이고 더빙 음성을 고르면 예전 방식으로 돌아감 —  음소거 버튼이 거꾸로 되던 문제도 고침(설정을 기준으로 재생 시작마다 다시 적용). 2026-12-03 밤 확인: 드라마 자동(HLS) · BBB 4K 직접 선택(HLS, adaptive-maxheight=2160) · 한국어 더빙이 있는 영상(따로 받는 방식) 모두 소리 켜짐 · 20초 동안 20초 진행 · 버려진 소리 0 · 오류 0.
2. [해결됨] 드라마 재생이 느리게 진행되던 것: HLS 로 바꾼 뒤 20초 동안 20초 진행 확인 (2026-12-03 밤)
3. 실제 마우스 · 키보드로 길게 눌러 2/3배속(소리 포함) · ← 되감기 확인
4. [완료] main 에 합치고 v0.1.0 으로 다시 릴리스 (2026-12-04)
5. 설치 파일로 설치 → 여러 형식 영상(mkv, HEVC, 오디오 여러 개, 내장 자막) 재생 점검
6. 이후 후보: 코드 서명, 영어 UI, 재생 목록 저장, 자막 검색

## 테스트용 영상

저장소에는 영상이 없다. 저작권 문제 없는 샘플 영상(목록은 samples/private/test-notes.md — 대외비)을 받아
`samples/private/` (git 무시 폴더) 에 두고, 같은 이름의 `.srt` 를 만들어 자막 자동 표시를 확인한다.

## 이번 작업 기록

개발 과정 대화 기록은 작성자 PC 바탕화면에만 있다 (파일 이름은 대외비, 저장소에는 넣지 않음).
두 번째(2026-12-03 ~ 12-04, 유튜브 재생 · 화면 개선 · 소리 문제 · v0.1.0 재출시 · 사용설명서) 대화 기록도 바탕화면에만 있다 (저장소에는 넣지 않음).
