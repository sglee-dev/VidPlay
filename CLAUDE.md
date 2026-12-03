# VidPlay — 작업 안내 (Claude Code / 개발자용)

유튜브 플레이어처럼 동작하는 윈도우 전용 동영상 플레이어. C# · .NET 8 · Avalonia 11 · LibVLC 3.
UI 구조(사이드바, 카드형 설정, 테마, 업데이트 창)는 같은 저자의 BOM2Excel 앱에서 가져왔다.

## 명령

```powershell
.\scripts\setup-dev.ps1                       # 새 PC: 도구 설치 + 복원 + 테스트 + 빌드
dotnet run --project src\VidPlay.App          # 실행
dotnet test tests\VidPlay.Tests               # 단위 테스트 (Core 만 대상)
.\scripts\build.ps1                           # artifacts\publish\win-x64 (폴더 게시)
.\scripts\make-installer.ps1                  # artifacts\installer\VidPlay-Setup-<버전>.exe
```

## 구조

- `src/VidPlay.Core` — UI·libvlc 와 무관한 로직: `MediaFormats`, `Online/YouTube.cs`(링크 인식, yt-dlp JSON 해석, 화질·원음·자막 고르기, yt-dlp 실행·내려받기), `Online/ChunkedRelay.cs`(유튜브 스트림 2MB 구간 중계 · 미리 받기 · 메모리 캐시), `Online/SponsorBlock.cs`(영상 속 광고 구간), `Subtitles/Subtitle.cs`(srt·smi·vtt·ass 파서, 인코딩 판별, 같은 이름 자막 찾기), `Update/UpdateChecker.cs`. 여기 코드는 반드시 테스트를 붙인다.
- `src/VidPlay.App` — Avalonia 앱
  - `MainWindow.axaml(.cs)` 화면 틀: 사이드바, 페이지 전환, 테마, 설정 화면, 업데이트 확인
  - `MainWindow.Player.cs` 재생: 대기열, 탐색, 볼륨·속도, **길게 눌러 2배속**, 자막 표시, 전체 화면/극장/미니, 단축키(`OnKey`)
  - `MainWindow.Gear.cs` 톱니바퀴 메뉴
  - `MainWindow.YouTube.cs` 유튜브 링크 재생(끌어놓기 · Ctrl+V), yt-dlp 준비, 화질 · 오디오 · 자막/자동 번역 메뉴
  - `MainWindow.Layout.cs` 세로/가로 영상에 맞춘 창 배치, 좁은 화면 버튼 숨김, 제목 글자 크기 맞춤
  - `MainWindow.KeyHold.cs` 키보드 ← → 길게 누르기(배속 · 되감기)
  - `ScrubBar`, `OutlinedText`(외곽선 자막), `PhIcon`/`PhosphorData`(아이콘, 생성 파일), `UpdateWindow`
  - `AppSettings.cs` → `%APPDATA%\VidPlay\settings.json`
- 자세한 설명: `docs/ARCHITECTURE.md`, `docs/SUBTITLES.md`, `docs/RELEASING.md`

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
- 버전은 `Directory.Build.props` 한 곳. 릴리스 = 버전 올리기 + `CHANGELOG.md` + `v<버전>` 태그 push (GitHub Actions 가 설치 파일을 Release 에 올림).
- 자동 업데이트는 `UpdateChecker.Owner/Repo` (`sglee-dev/VidPlay`) 의 **공개** Release 를 본다. 저장소가 비공개면 업데이트 확인이 동작하지 않는다.

## 현재 상태 (2026-12-03 기준)

- 저장소: https://github.com/sglee-dev/VidPlay (**공개**, main). 커밋 작성자는 GitHub noreply 주소.
- **v0.1.0 릴리스 공개됨**: `VidPlay-Setup-0.1.0.exe` (74,860,979 바이트, sha256 `fd6c4df3…9e1f`). GitHub Actions 빌드 성공(main, 태그 둘 다).
  앱이 보는 `releases/latest` API 에서 로그인 없이 읽히는 것까지 확인함.
- 문서 완료: README(스크린샷 `docs/images/`), docs/DEV-SETUP·ARCHITECTURE·SUBTITLES·RELEASING·BUILD, CONTRIBUTING, THIRD_PARTY_NOTICES, licenses/LGPL-2.1.txt.
- 두 번째 PC(DESKTOP-7RGI27M)에서 `setup-dev.ps1` 끝까지 성공: 테스트 32개 통과, 빌드, 설치 파일 생성.
- 64비트 libvlc 만 넣도록 바꿈(`VlcWindowsX86Enabled=false`) → 설치 파일 약 55MB. 게시본을 실행해 libvlc 로드까지 확인함. 실제 재생은 아직(이 PC 에 테스트 영상 없음).
- 유튜브 재생 추가(브랜치 youtube-playback, 2026-12-03 커밋): 자동 시험(세로 2 · 가로 1 영상, 전체 화면 · 최대화 · 대기열 · 설정 · 이동)으로 검은 여백 0, 재생 끊김 없음, 오류 0 확인. 처음 확인 — yt-dlp 첫 내려받기 창, 세로 드라마 1080p 재생, 세로 창 맞춤, 제목 전체 표시, 새 컨트롤 막대, 오른쪽 위 전체 화면 버튼 → Esc 로 복귀, 화면 가운데 시작, 3초 뒤 영상만 보이기 → 마우스로 다시 보이기.
  아직 확인 못 함: 실제 마우스 · 키보드로 길게 눌러 배속 · 되감기, 더빙 음성 바꾸기, 자막 · 자동 번역, 브라우저에서 끌어놓기, Ctrl+V. 4K 60fps 는 이 PC 에서 검은 화면 → 자동은 1440p 까지 + 8초 감시로 낮춤.
- 실제 실행으로 확인함: 앱 안 재생, 같은 이름 자막 자동 표시, 길게 눌러 2배속, 톱니바퀴 메뉴, 단축키, 다크 모드, 설정 화면, 전체 화면, 미니 플레이어, Release 게시 빌드.
- 아직 확인 못 함:
  - 설치 파일로 실제 설치 / 제거, '연결 프로그램' 등록
  - 자동 업데이트 끝까지 (0.1.0 설치 → 0.1.1 릴리스 → 업데이트 창 → 설치 → 재시작)
  - H.264 mp4 외 형식(mkv/HEVC/AV1/avi 등), 오디오 트랙 전환(테스트 영상에 오디오 없음)
  - `scripts/setup-dev.ps1` 의 winget 설치 단계 (두 번째 PC 에서는 도구가 이미 다 있어서 건너뜀)

## 다음에 할 일 (추천 순서)

1. 설치 파일로 설치 → 여러 형식 영상(mkv, HEVC, 오디오 여러 개, 내장 자막) 재생 점검
2. 버전 0.1.1 로 올려 자동 업데이트 전체 흐름 확인 (`docs/RELEASING.md`) — 32비트 libvlc 제거도 여기 함께 실림
3. 이후 후보: 코드 서명, 영어 UI, 재생 목록 저장, 자막 검색

## 테스트용 영상

저장소에는 영상이 없다. Big Buck Bunny (CC BY 3.0, https://peach.blender.org/download/) 를 받아
`samples/private/` (git 무시 폴더) 에 두고, 같은 이름의 `.srt` 를 만들어 자막 자동 표시를 확인한다.

## 이번 작업 기록

첫 개발 과정 대화 기록은 작성자 PC 바탕화면의 `AI 비디오 플레이어 만들기#1.pdf` 에 있다 (저장소에는 넣지 않음).
