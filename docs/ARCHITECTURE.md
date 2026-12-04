# 구조

## 한눈에

```mermaid
flowchart LR
    subgraph App["VidPlay.App (Avalonia)"]
        MW["MainWindow<br/>화면 틀 · 설정 · 테마"]
        PL["MainWindow.Player<br/>재생 · 대기열 · 단축키 · 2배속"]
        GE["MainWindow.Gear<br/>톱니바퀴 메뉴"]
        OV["VideoView.Content<br/>(겹침 창: 컨트롤 바 · 자막 · 알림)"]
        UW["UpdateWindow"]
    end
    subgraph Core["VidPlay.Core (테스트 대상)"]
        MF["MediaFormats"]
        SP["SubtitleParser"]
        UC["UpdateChecker"]
    end
    VLC["LibVLC 3<br/>(libvlc\\win-x64 + plugins)"]
    GH["GitHub Releases API"]
    ST[("%APPDATA%\\VidPlay<br/>settings.json · error.log")]

    MW --> PL --> VLC
    PL --> OV
    PL --> SP
    PL --> MF
    GE --> PL
    MW --> UC --> GH
    MW --> UW
    MW --> ST
```

| 프로젝트 | 역할 |
|---|---|
| `src/VidPlay.Core` | UI·재생 엔진과 무관한 순수 로직. 파일 형식, 자막 파서, 업데이트 확인. **단위 테스트 대상** |
| `src/VidPlay.App` | Avalonia 데스크톱 앱. 화면, 재생 제어, 설정 |
| `tests/VidPlay.Tests` | xUnit. Core 의 동작을 검증 |

## App 파일

| 파일 | 내용 |
|---|---|
| `Program.cs` | 시작점. 처리 안 된 예외를 `error.log` 에 기록, `LibVLCSharp.Shared.Core.Initialize()` |
| `App.axaml` | 테마 색(Light/Dark `ThemeDictionaries`)과 공용 스타일 |
| `MainWindow.axaml` | 사이드바(재생/브라우저/설정/정보), 재생 화면, 설정 카드, 정보 화면 |
| `MainWindow.axaml.cs` | 페이지 전환, 테마 전환, 설정 읽기/저장, 단축키 표, 업데이트 확인 |
| `MainWindow.Player.cs` | LibVLC 준비, 대기열, 재생·탐색·볼륨·속도, 길게 눌러 배속, 자막, 스크린샷, 화면 모드, 키 처리 |
| `MainWindow.Gear.cs` | 톱니바퀴 메뉴(여러 쪽으로 된 팝업) |
| `AppSettings.cs` | 설정 모델과 저장 (`%APPDATA%\VidPlay\settings.json`) |
| `ScrubBar.cs` | 탐색 막대: 재생/버퍼 구간, 마우스 위치 시간·챕터 표시, 끌기 |
| `OutlinedText.cs` | 외곽선이 있는 글자 (자막). `FormattedText.BuildGeometry` 로 테두리를 그림 |
| `PhIcon.cs`, `PhosphorData.cs` | Phosphor 아이콘 (SVG 경로를 코드로 생성해 둔 것) |
| `PlayItem.cs` | 대기열 항목 |
| `UpdateWindow.axaml(.cs)` | 새 버전 안내, 내려받기 진행률, 설치 실행 |
| `BrowserWindow.axaml(.cs)` | 미니 브라우저 창: 주소창 · 뒤로/앞으로, 요청 걸러내기, 오른쪽 URL 리스트(끌어놓기 · 붙여넣기), 항상 위 |
| `WebView2Host.cs` | WebView2 를 Avalonia 안에 넣는 `NativeControlHost` (자식 창을 만들고 그 위에 WebView2 컨트롤러를 붙임) |

## 미니 브라우저

- 사이드바의 **브라우저** 버튼 → `BrowserWindow` (별도 창, 하나만). 웹 화면은 윈도우의 Edge **WebView2 런타임**을 쓴다. 사용자 데이터는 `%LOCALAPPDATA%\VidPlay\browser`.
- 주소창 입력은 `Core/Browser/BrowserAddress.Resolve` 가 해석: 주소처럼 보이면 `https://`, 아니면 Google 검색. `javascript:` · `file:` · `data:` 는 열지 않는다.
- **요청 걸러내기** (방패 버튼)
  1. **uBlock Origin Lite** (`Core/Browser/UBlockLite.cs`): 처음 열 때 묻고, 동의하면 GitHub `uBlockOrigin/uBOL-home` 공식 Release 의 `*.edge.zip` 을 받아 크기 · SHA-256 확인 뒤 `%LOCALAPPDATA%\VidPlay\tools\ubol\<버전>\` 에 풀고 `Profile.AddBrowserExtensionAsync` 로 등록. 하루 한 번 새 버전 확인. 배포본에는 넣지 않는다.
  2. uBOL 이 없거나 받지 않으면 **기본 목록**: `WebResourceRequested` 에서 `BasicBlocklist`(알려진 도메인 목록)를 403 으로 막는다.
  3. 새 창(`NewWindowRequested`)은 사용자가 누른 같은 사이트 링크만 지금 창에서 열고, 나머지는 막은 뒤 알림 줄에 '이 창에서 열기 / URL 리스트에 추가' 를 보인다. 알림 권한은 거절.
- **URL 리스트**: 주소를 끌어다 놓거나 `Ctrl+V` 로 붙이면 `ExtractUrls` 로 주소를 모두 꺼내 추가. 파일 · 폴더를 끌어놓으면 `UrlFileReader` 가 내용을 읽는다(글 파일은 인코딩 판별, HTML 표기 풀기, docx · xlsx · pptx 는 zip 속 xml, pdf 는 링크 주석, 그 밖은 글처럼 보일 때만). 제목이 없는 항목은 `PageTitle.FetchAsync` 로 페이지 `<title>` 을 뒤에서 받아 채운다(동시에 4개, 항목마다 한 번). 저장 · 불러오기는 `UrlListFile`: txt(`# 제목` 줄 + 주소 줄) · xlsx(직접 만든 OpenXML, A 제목 · B 링크) · Netscape 즐겨찾기 HTML · CSV(BOM, 수식 방지 `'`) · JSON. 불러올 때 xlsx 는 sharedStrings · 칸 링크 · HYPERLINK 수식까지, 옛 xls · doc · ppt 는 UTF-16 · 1바이트로 훑어 주소만. 누르면 그 주소로 이동. `settings.json` 의 `BrowserUrls` 에 저장.
- WebView2 도 자식 창이라 그 위에 Avalonia 컨트롤을 겹칠 수 없다 → 알림 줄 · 오류 안내는 웹 화면 위쪽 · 옆에 따로 둔다. 크기는 컨트롤의 배치 크기 × 화면 배율로 `controller.Bounds` 를 맞춘다(자식 창이 늦게 바뀌어도 맞도록).
- **플레이리스트 파일** (`MainWindow.Playlist.cs`, Core `Online/VideoLinks.cs`): `UrlListFile` 로 읽은 주소 중 유튜브 동영상 ID 가 있는 것만 표준 주소로 바꿔 받는다. oEmbed 200 = 있음(제목 · 채널), 404/400 = 없어짐, 401/403 = 영상 페이지의 playabilityStatus 로 판단(동시 2개), 429 = 즉시 멈추고 나머지는 확인 없이 넣음. 저장은 유튜브 링크만.
- 문구 규칙: 사용설명서 · README · 릴리스 노트 같은 문서에는 팝업 · 광고 차단, 유튜브 광고 차단 같은 문구나 뉘앙스를 쓰지 않는다.

## 재생 흐름

```mermaid
sequenceDiagram
    participant U as 사용자
    participant W as MainWindow.Player
    participant C as VidPlay.Core
    participant V as LibVLC MediaPlayer

    U->>W: 파일 끌어놓기 / Ctrl+O / 명령줄 인수
    W->>C: IsPlayable, EnumeratePlayableInFolder (같은 폴더 자동 추가)
    W->>W: 대기열 구성, PlayIndex
    W->>W: WhenVideoReady (창 핸들 준비 확인)
    W->>V: Media 열기 + Play, 이어보기 위치로 이동
    W->>C: FindSidecars → Load (같은 이름 자막)
    loop 80ms 타이머
        W->>V: Time / Length 읽기
        W->>W: 탐색 막대·시간 갱신, SubtitleTrack.TextAt(시간 + 싱크) 표시
    end
    V-->>W: EndReached
    W->>W: 반복 / 다음 영상 / 멈춤
```

- **시간 보간**: LibVLC 의 `Time` 은 수백 ms 단위로만 바뀌어서, 마지막 값 이후 흐른 시간 × 배속을 더해 부드럽게 보이게 한다.
- **이어보기**: 영상을 닫거나 바꿀 때 위치를 `ResumePositions` 에 저장(앞뒤 몇 초·거의 끝은 제외).

## 길게 눌러 2배속

1. 영상 위 `PointerPressed` → 380 ms 타이머 시작 (그 전에 떼면 일반 클릭 = 재생/정지)
2. 타이머가 끝나면 현재 속도를 기억하고 `SetRate(HoldSpeed)`, 위쪽에 **2배속 ▶▶** 표시
3. `PointerReleased` / 포인터 잃음 → 기억한 속도로 되돌림
4. 더블클릭(`ClickCount == 2`)은 전체 화면

## 화면 겹침(airspace) 처리

`VideoView` 는 Win32 자식 창(`NativeControlHost`)이라 그 위에 Avalonia 컨트롤을 그릴 수 없다.

- 영상 위 UI(컨트롤 바, 자막, 2배속 표시, 알림, 톱니바퀴 메뉴, 첫 화면)는 모두 `VideoView.Content` 에 둔다.
  LibVLCSharp.Avalonia 가 이것을 **영상 위에 겹친 투명 창**으로 띄운다.
- 설정·정보 페이지로 가면 `Video.IsVisible = false` 로 그 겹침 창도 숨긴다.
- 창이 아직 화면에 붙기 전에 재생하면 `MediaPlayer.Hwnd` 가 0 이라 LibVLC 가 자기 창을 따로 띄운다.
  `WhenVideoReady` 가 `Video.MediaPlayer` 를 다시 붙여 핸들을 받은 뒤(최대 5초 대기) 재생한다.
- 미니 플레이어는 창 크기·위치·항상 위를 바꾸는 방식이고, 전체 화면에서 바로 넘어갈 때는 창 상태가 바뀐 뒤 한 번 더 배치한다.

## LibVLC 설정

| 옵션 | 이유 |
|---|---|
| `--no-video-title-show` | 영상 시작 때 파일 이름이 화면에 찍히지 않게 |
| `--no-snapshot-preview` | 스크린샷 미리보기 표시 끔 (앱이 알림을 띄움) |
| `--no-sub-autodetect-file` | 외부 자막은 앱이 직접 그림 (중복 표시 방지) |
| `--avcodec-hw=none` | 설정에서 하드웨어 디코딩을 끈 경우에만 |

`EnableKeyInput`, `EnableMouseInput` 은 꺼 두고 모든 입력을 앱이 처리한다.

## 설정 저장

`%APPDATA%\VidPlay\settings.json` (JSON). 주요 항목: 테마, 볼륨, 건너뛰기 간격, 반복/셔플, 자막 모양(색·크기·외곽선·배경·위치·인코딩), 길게 누르기 속도, 하드웨어 디코딩, 스크린샷 폴더, 최근 재생, 이어보기 위치, 업데이트 확인 여부, 건너뛴 버전.
파일을 지우면 기본값으로 돌아간다.

## 배포 구성

```
VidPlay.exe              .NET 8 self-contained (런타임 포함)
*.dll                    Avalonia, SkiaSharp, LibVLCSharp ...
libvlc\win-x64\          libvlc.dll, libvlccore.dll
libvlc\win-x64\plugins\  코덱·디먹서·출력 플러그인 (수백 개)
LICENSE, THIRD_PARTY_NOTICES.md, licenses\
```

플러그인 파일이 많아 단일 exe 로 묶지 않고 폴더째 게시하며, Inno Setup 이 이 폴더를 설치한다. 자세한 것은 [BUILD.md](BUILD.md), [RELEASING.md](RELEASING.md).
