<div align="center">

<img src="src/VidPlay.App/assets/logo.png" width="112" alt="VidPlay 로고">

# VidPlay

**윈도우 전용 동영상 플레이어**

코덱 팩 없이 거의 모든 영상을 재생하고, 같은 이름의 자막을 자동으로 띄워 줍니다.
영상을 **꾹 누르고 있으면 2배속**, 손을 떼면 원래 속도로 돌아옵니다.

[![Release](https://img.shields.io/github/v/release/sglee-dev/VidPlay?label=%EB%8B%A4%EC%9A%B4%EB%A1%9C%EB%93%9C)](https://github.com/sglee-dev/VidPlay/releases/latest)
[![Build](https://github.com/sglee-dev/VidPlay/actions/workflows/release.yml/badge.svg)](https://github.com/sglee-dev/VidPlay/actions/workflows/release.yml)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-0078D4)
[![License](https://img.shields.io/badge/license-MIT-green)](LICENSE)

</div>

<p align="center">
  <img src="docs/images/02-player-light.png" width="49%" alt="재생 화면 (라이트)">
  <img src="docs/images/03-gear-dark.png" width="49%" alt="톱니바퀴 메뉴 (다크)">
</p>

---

## 목차

- [주요 기능](#주요-기능)
- [설치](#설치)
- [사용법](#사용법)
- [단축키](#단축키)
- [자막](#자막)
- [업데이트](#업데이트)
- [지원 형식](#지원-형식)
- [소스에서 빌드](#소스에서-빌드)
- [문서](#문서)
- [라이선스](#라이선스)

## 주요 기능

| 구분 | 기능 |
|---|---|
| **재생** | 재생/일시정지, 5·10초 건너뛰기, 탐색 막대(마우스를 올리면 시간·챕터 표시, 유튜브는 장면 미리보기 · 내 PC 파일은 끄는 대로 화면이 따라옴), 볼륨·음소거, 0.25 ~ 4배속 |
| **마우스 조작** | **영상을 길게 누르면 2배속**(1.5 / 2 / 3배속 선택 가능), 클릭으로 재생/정지, 더블클릭 전체 화면, 휠로 볼륨, 전체 화면 · 극장 · 미니 모드에서 컨트롤 자동 숨김 |
| **유튜브** | 링크를 **끌어다 놓거나 `Ctrl+V`** 로 붙여 넣으면 바로 재생. 기본 **모니터에 맞춘 최고 화질 · 원음**, 톱니바퀴 메뉴에서 화질 · 오디오 트랙(원음/더빙) · 자막 · **자동 번역** 선택 |
| **다른 동영상 사이트** | 비메오 · 데일리모션 · 네이버TV · 치지직 · 카카오TV · 트위치 · 빌리빌리 · SOOP 등의 영상 링크와 동영상 파일 주소(.mp4 · .m3u8 등)도 같은 방법으로 재생 (기본 재생만 · 로그인이 필요한 영상은 '지원하지 않는 형식입니다' 안내) |
| **화면 모드** | 전체 화면, 극장 모드, 미니 플레이어(항상 위), **세로 영상이면 창을 세로로** 자동 조절 |
| **플레이리스트** | 파일·폴더 끌어놓기, 같은 폴더 영상 자동 추가(이름 속 숫자 순서), 셔플, 반복, 다음 영상 자동 재생, 지금 재생 중인 영상 강조, 오른쪽으로 접기 · 펴기(다음 실행에도 그대로), 아래 **영상 정보 칸**(제목 · 조회수 · 올린 날짜 · 설명 / 내 PC 파일은 크기 · 해상도 · 코덱, 끌어서 복사), 링크 목록 파일(txt · 엑셀 등)에서 **동영상 링크만** 불러오기(없어진 영상은 빼고), ⋮ 메뉴로 파일 저장 · 불러오기 |
| **자막** | 영상과 **이름이 같은 자막 자동 표시**(srt · smi · vtt · ass), **글자색 · 크기 · 위치 · 외곽선 · 배경** 즉시 변경, **싱크 조절**(`[` `]` 0.1초 단위), mkv 내장 자막 선택, 한글 인코딩(CP949/UTF-8) 자동 판별 |
| **톱니바퀴 메뉴** | 재생 속도, 자막, 자막 싱크, 오디오 트랙, 화면 비율, 영상 보정(밝기·대비·채도·감마·색조), 미디어 정보 |
| **편의** | 보던 위치 이어보기(설정에서 켬), 최근 재생 목록, 스크린샷, 한 프레임씩 이동 |
| **미니 브라우저** | 사이드바 *브라우저* 버튼으로 여는 별도 창(항상 위 켜고 끄기). 주소 · 검색창, 오른쪽 **URL 리스트**(접기 · 펴기)에 주소를 끌어다 놓거나 `Ctrl+V` 로 추가 |
| **앱** | 라이트 / 다크 / 시스템 테마, 새 버전 자동 확인·설치, 설치 시 '연결 프로그램' 등록 |

<p align="center">
  <img src="docs/images/04-hold-2x-dark.png" width="70%" alt="길게 눌러 2배속 재생 중">
  <br><sub>영상을 누르고 있는 동안 위쪽에 <b>2배속 ▶▶</b> 표시가 나타납니다.</sub>
</p>

## 설치

1. [Releases](https://github.com/sglee-dev/VidPlay/releases/latest) 에서 `VidPlay-Setup-<버전>.exe` 를 받습니다.
2. 실행해서 설치합니다. 관리자 권한은 필요 없습니다. (사용자 폴더에 설치)
3. 설치 중 **"동영상 · 음악 파일의 '연결 프로그램' 목록에 VidPlay 추가"** 를 체크하면 탐색기의 **연결 프로그램** 목록에 VidPlay 가 추가됩니다.
   기본 프로그램을 강제로 바꾸지는 않습니다.

> [!NOTE]
> 설치 파일에 코드 서명이 없어서 처음 실행할 때 **"Windows의 PC 보호"** 창이 뜰 수 있습니다.
> **추가 정보 → 실행** 을 누르면 됩니다. PowerShell 로 미리 차단을 풀 수도 있습니다.
>
> ```powershell
> Unblock-File .\VidPlay-Setup-0.1.4.exe
> ```

**요구 사항:** Windows 10 / 11 (64비트). .NET 이나 코덱을 따로 설치할 필요가 없습니다.
처음 실행할 때는 코덱 플러그인 목록을 만드느라 창이 뜨기까지 몇 초 더 걸립니다.

## 사용법

<p align="center"><img src="docs/images/01-home-light.png" width="70%" alt="시작 화면"></p>

- **열기** — 영상 파일이나 폴더를 창에 끌어다 놓거나, `Ctrl+O`, 또는 탐색기에서 *연결 프로그램 → VidPlay*.
- **유튜브** — 브라우저 주소창이나 링크를 창에 끌어다 놓거나, 링크를 복사한 뒤 `Ctrl+V`. 비메오 · 데일리모션 등 다른 동영상 사이트 링크도 같은 방법으로 재생합니다(화질 · 자막 정도만, 협찬 · 홍보 구간 건너뛰기와 더빙 음성은 유튜브만). 처음 한 번은 영상 주소를 얻는 공개 프로그램 [yt-dlp](https://github.com/yt-dlp/yt-dlp) 를 받을지 묻습니다(약 20MB, `%LOCALAPPDATA%\VidPlay\tools`). 기본값(화질 · 음성 · 자막)은 **설정 → 유튜브** 에서 바꿉니다.
- **2배속** — 재생 중인 영상 위에서 왼쪽 마우스 버튼을 **누르고 있으면** 빨라지고, 떼면 원래 속도로 돌아옵니다.
- **리스트 유지** — 설정 › 종료에서 '종료 시 플레이리스트 저장' · '종료 시 URL 리스트 저장' 을 각각 켜면 다음에 실행할 때 리스트가 그대로 남습니다(기본은 꺼짐: 끌 때 비움).
- **플레이리스트** — 파일을 하나 열면 같은 폴더의 다른 영상이 이름 순서대로 플레이리스트에 들어갑니다. (설정에서 끌 수 있음) 유튜브 링크가 적힌 파일(txt · 엑셀 · CSV · JSON · 즐겨찾기 HTML · 오피스 문서 · pdf)을 끌어다 놓거나 ⋮ 메뉴 › *파일에서 불러오기* 를 누르면, 파일 속 **동영상 링크만** 꺼내 아직 볼 수 있는지 확인한 뒤 없어진 영상은 빼고 플레이리스트 뒤에 붙입니다. ⋮ 메뉴 › *파일로 저장* 은 플레이리스트의 동영상 링크를 같은 형식으로 저장합니다(유튜브 링크만 저장, 내 PC 파일 · 다른 사이트 영상은 저장하지 않음). 지금 재생 중인 영상은 강조색으로 표시되고, 머리글 오른쪽의 ▷ 로 플레이리스트를 접으면 오른쪽에 좁은 띠만 남습니다(◁ 또는 `Q` 로 다시 펼침). 줄을 한 번 누르면 그 영상이 바로 재생됩니다.
- **미니 브라우저** — 왼쪽 사이드바의 *브라우저* 를 누르면 작은 브라우저 창이 뜹니다. 주소나 검색어를 입력하고(`Ctrl+L`), 오른쪽 URL 리스트에 주소나 파일(txt · html 즐겨찾기 · 오피스 문서 · pdf 등, 폴더도 가능)을 끌어다 놓거나 `Ctrl+V` 로 모아 둘 수 있습니다. 파일 안의 주소를 모두 꺼내 넣고, 각 줄에는 페이지 제목과 사이트 이름이 보이고, 줄을 누르면 그 주소로 이동합니다(동영상 링크면 영상플레이어에서 재생). ⋮ 메뉴(또는 `Ctrl+S` · `Ctrl+O`)로 리스트를 텍스트 · 엑셀 · 즐겨찾기 HTML · CSV · JSON 파일로 저장하고 다시 불러올 수 있습니다(리스트는 오른쪽으로 접었다 펼 수 있음). 페이지에서 동영상 링크(유튜브 · 비메오 · 데일리모션 등)를 누르면 영상플레이어의 플레이리스트에 들어가 바로 재생되고, 재생할 수 없는 영상(로그인이 필요한 영상 등)이면 '지원하지 않는 형식입니다' 안내가 뜹니다. 윈도우의 Edge WebView2 런타임을 씁니다.
- **설정** — 왼쪽 사이드바의 *설정* 에서 테마, 자막 모양, 건너뛰기 간격, 길게 누르기 속도, 하드웨어 디코딩, 스크린샷 폴더, 업데이트 확인을 바꿀 수 있습니다.

## 단축키

앱의 **정보** 화면에서도 볼 수 있습니다.

| 키 | 동작 | 키 | 동작 |
|---|---|---|---|
| `Space` / `K` | 재생 / 일시정지 | `F` | 전체 화면 |
| `J` / `L` | 10초 뒤로 / 앞으로 | `T` | 극장 모드 |
| `←` / `→` | 5초 뒤로 / 앞으로 (2초 넘게 누르면 되감기 / 배속) | `I` | 미니 플레이어 |
| `↑` / `↓` | 볼륨 크게 / 작게 | `M` | 음소거 |
| `0` ~ `9` | 영상의 0% ~ 90% 위치로 | `C` | 자막 켜기 / 끄기 |
| `,` / `.` | 일시정지 후 한 프레임 뒤 / 앞 | `[` / `]` | 자막 0.1초 빠르게 / 느리게 |
| `Shift` + `<` / `>` | 재생 속도 내리기 / 올리기 | `\` | 자막 싱크 초기화 |
| `Shift` + `P` / `N` | 이전 / 다음 영상 | `Ctrl` + `O` | 파일 열기 |
| `P` | 스크린샷 | `Q` | 플레이리스트 열기 / 닫기 |
| `Home` / `End` | 처음 / 끝으로 | `Esc` | 전체 화면 · 미니 플레이어 나가기 |
| `Ctrl` + `V` | 동영상 링크 재생 | `Ctrl` + `Shift` + `V` | 동영상 링크 플레이리스트에 추가 |

**마우스:** 클릭 = 재생/정지, 더블클릭 = 전체 화면, **누르고 있기 = 2배속**, 휠 = 볼륨

## 자막

영상과 **이름이 같은 자막 파일**을 자동으로 찾아 표시합니다.

```
영화.mkv
영화.srt          ← 자동 표시
영화.ko.smi       ← 언어 표시가 붙은 파일도 찾음 (한국어 우선)
영화.en.vtt
```

- 지원 형식: **SRT, SMI(SAMI), WebVTT, ASS/SSA** — 그리고 mkv · mp4 에 들어 있는 내장 자막
- 인코딩: BOM → UTF-8 → CP949(EUC-KR) 순서로 자동 판별. 설정에서 직접 고를 수도 있습니다.
- 모양: 글자색, 크기, 화면 아래쪽 위치, 외곽선, 반투명 배경 상자를 **설정 → 자막** 에서 미리 보며 바로 바꿀 수 있습니다.
- 싱크: `[` `]` 키나 톱니바퀴 메뉴의 *자막 싱크* 에서 0.1초 단위로 맞춥니다.

자세한 동작은 [docs/SUBTITLES.md](docs/SUBTITLES.md) 를 보세요.

## 업데이트

앱이 시작할 때(설정에서 끌 수 있음) 이 저장소의 **최신 Release** 를 확인합니다.
새 버전이 있으면 변경 내용과 함께 업데이트 창이 뜨고, 설치를 누르면

1. 설치 파일을 내려받고 (이 저장소의 `releases/download/` 주소만 허용)
2. 크기와 **SHA-256** 을 확인한 뒤
3. 앱을 닫고 조용히 설치하고, 다시 실행합니다.

*이 버전 건너뛰기* 를 누르면 그 버전은 다시 묻지 않습니다. **설정 → 업데이트** 에서 직접 확인할 수도 있습니다.
동작 방식과 릴리스 절차는 [docs/RELEASING.md](docs/RELEASING.md) 에 있습니다.

## 지원 형식

재생 엔진으로 [LibVLC](https://www.videolan.org/vlc/libvlc.html)(VLC 의 엔진)를 쓰고, 코덱이 앱 안에 함께 들어 있습니다.

| 종류 | 확장자 |
|---|---|
| 영상 | mp4, mkv, avi, mov, wmv, flv, webm, m4v, ts, m2ts, mts, mpg, mpeg, 3gp, asf, rm, rmvb, vob, ogv, divx, f4v 등 |
| 음악 | mp3, flac, m4a, aac, wav, ogg, opus, wma 등 |
| 코덱 | H.264, H.265/HEVC, VP8/VP9, AV1, MPEG-1/2/4, DivX/Xvid, WMV, AAC, AC-3, DTS, FLAC, Opus, Vorbis 등 |

하드웨어 디코딩(DXVA2 / D3D11)을 기본으로 쓰며, 화면이 깨지면 **설정 → 영상 엔진** 에서 끌 수 있습니다.

## 소스에서 빌드

```powershell
git clone https://github.com/sglee-dev/VidPlay.git
cd VidPlay
dotnet run --project src\VidPlay.App
```

필요한 것: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). 설치 파일까지 만들려면 [Inno Setup 6](https://jrsoftware.org/isinfo.php) 도 필요합니다.
테스트, 게시, 설치 파일 만들기는 [docs/BUILD.md](docs/BUILD.md) 를 보세요.

### 기술 구성

| 영역 | 사용 기술 |
|---|---|
| 언어 / 런타임 | C# 12, .NET 8 (self-contained 게시) |
| UI | [Avalonia UI](https://avaloniaui.net) 11.3 (Fluent 테마, 라이트/다크) |
| 미니 브라우저 | Microsoft Edge WebView2 + uBlock Origin Lite (처음 쓸 때 받음) |
| 재생 엔진 | [LibVLC](https://www.videolan.org/vlc/libvlc.html) 3.0.21 + [LibVLCSharp](https://code.videolan.org/videolan/LibVLCSharp) 3.9 |
| 자막 | 자체 파서·렌더러 (`VidPlay.Core/Subtitles`) |
| 아이콘 | [Phosphor Icons](https://phosphoricons.com) (Duotone / Fill) |
| 설치 / 배포 | Inno Setup 6, GitHub Actions, GitHub Releases |

```
src/VidPlay.Core     재생과 무관한 로직 (자막 파서, 파일 형식, 업데이트 확인) — 단위 테스트 대상
src/VidPlay.App      Avalonia 앱 (MainWindow: 화면 틀 / .Player: 재생 / .Gear: 톱니바퀴 메뉴)
tests/VidPlay.Tests  xUnit 테스트
scripts/             build.ps1 · make-installer.ps1 · make-icon.ps1
installer/           Inno Setup 스크립트
docs/                기술 문서, 스크린샷
```

## 문서

| 문서 | 내용 |
|---|---|
| [VidPlay-사용설명서.pdf](docs/VidPlay-사용설명서.pdf) | **사용설명서 (PDF)** — 설치, 유튜브, 조작, 단축키, 설정, 자주 묻는 질문 |
| [docs/DEV-SETUP.md](docs/DEV-SETUP.md) | **새 PC 에서 개발 환경 한 번에 만들기** |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | 프로그램 구조, 재생 흐름, 화면 겹침(airspace) 처리 |
| [docs/SUBTITLES.md](docs/SUBTITLES.md) | 자막 파일 찾기, 형식별 해석, 인코딩, 싱크 |
| [docs/BUILD.md](docs/BUILD.md) | 개발 환경, 빌드, 테스트, 설치 파일 |
| [docs/RELEASING.md](docs/RELEASING.md) | 버전 올리기, 릴리스, 자동 업데이트 동작 |
| [CONTRIBUTING.md](CONTRIBUTING.md) | 버그 신고, 기여 방법, 코드 규칙 |
| [CHANGELOG.md](CHANGELOG.md) | 변경 이력 |

## 라이선스

VidPlay 의 소스 코드는 [MIT License](LICENSE) 로 배포됩니다.

함께 배포되는 재생 엔진 **LibVLC** 와 **LibVLCSharp** 는 [LGPL-2.1-or-later](licenses/LGPL-2.1.txt) 입니다.
LibVLC 는 앱 폴더의 `libvlc\` 아래에 별도 DLL 로 들어 있어 사용자가 교체할 수 있습니다.
사용한 모든 외부 구성 요소와 라이선스는 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 에 정리되어 있습니다.

스크린샷의 영상은 [Big Buck Bunny](https://peach.blender.org/) — © Blender Foundation, [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/) 입니다.

VLC 와 VideoLAN 은 VideoLAN 의 상표이며, VidPlay 는 VideoLAN 이나 YouTube 와 관계가 없는 독립 프로젝트입니다.
