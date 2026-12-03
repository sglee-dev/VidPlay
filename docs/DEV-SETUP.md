# 새 PC 에서 개발 시작하기

개발 도구가 하나도 없는 윈도우 PC 에서 **10분 안에** 빌드·실행까지 가는 방법입니다.

## 1. 준비물

| 항목 | 비고 |
|---|---|
| Windows 10 (21H2 이상) / 11, 64비트 | |
| **winget** (앱 설치 관리자) | Windows 11 에는 기본 포함. 없으면 Microsoft Store 에서 *앱 설치 관리자* 설치 |
| 인터넷 | 처음 복원할 때 LibVLC 코덱 패키지(약 200 MB)를 받습니다 |

## 2. 소스 받기

Git 이 아직 없으면 먼저 설치합니다. (PowerShell)

```powershell
winget install --id Git.Git --exact
```

새 PowerShell 창을 열고:

```powershell
cd D:\               # 원하는 위치
git clone https://github.com/sglee-dev/VidPlay.git
cd VidPlay
```

> 저장소가 **비공개(private)** 이면 먼저 GitHub 로그인이 필요합니다.
> `winget install --id GitHub.cli --exact` 후 새 창에서 `gh auth login` → `gh repo clone sglee-dev/VidPlay`

## 3. 개발 환경 한 번에 설치

```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
.\scripts\setup-dev.ps1 -WithVSCode
```

[`scripts/setup-dev.ps1`](../scripts/setup-dev.ps1) 이 하는 일:

1. winget 으로 **.NET 8 SDK, Git, GitHub CLI, Inno Setup 6** (+ `-WithVSCode` 면 VS Code 와 C# Dev Kit · Avalonia 확장) 설치 — 이미 있으면 건너뜀
2. `dotnet restore` (NuGet 패키지, LibVLC 코덱 포함)
3. 단위 테스트 실행 → 앱 빌드

| 옵션 | 의미 |
|---|---|
| `-WithVSCode` | VS Code 와 확장까지 설치 |
| `-SkipInstaller` | Inno Setup 설치 생략 (설치 파일을 만들 일이 없을 때) |
| `-SkipBuild` | 도구 설치와 복원만 하고 테스트·빌드는 생략 |

> 도구를 방금 설치해서 `dotnet` 을 못 찾는다는 오류가 나면, **새 PowerShell 창**에서 한 번 더 실행하세요.

## 4. 실행

```powershell
dotnet run --project src\VidPlay.App
```

처음 실행할 때는 libvlc 가 코덱 플러그인 목록을 만드느라 창이 뜨기까지 몇 초 더 걸립니다.

## 5. 편집기

| 편집기 | 준비 |
|---|---|
| **Visual Studio Code** | `setup-dev.ps1 -WithVSCode` 가 C# Dev Kit, Avalonia for VS Code 확장까지 설치. `code .` 로 폴더 열기 |
| **Visual Studio 2022** | `winget install Microsoft.VisualStudio.2022.Community` → *.NET 데스크톱 개발* 워크로드 → 확장 *Avalonia for Visual Studio*. `VidPlay.sln` 열기 |
| **JetBrains Rider** | Avalonia 플러그인(*AvaloniaRider*) 설치 후 `VidPlay.sln` 열기 |

## 6. 다른 PC 와 작업 이어가기

```powershell
git pull                      # 시작 전에 최신 코드 받기
# ... 작업 ...
git add -A
git commit -m "무엇을 바꿨는지"
git push                      # 끝나면 올리기
```

PC 를 옮겨 다닐 때는 **시작할 때 pull, 끝날 때 push** 만 지키면 됩니다.

### 저장소에 들어 있지 않은 것

| 항목 | 위치 | 새 PC 에서 |
|---|---|---|
| 빌드 결과 | `bin/` `obj/` `artifacts/` | 빌드하면 다시 생김 |
| NuGet 패키지 | `%USERPROFILE%\.nuget\packages` | `dotnet restore` 가 다시 받음 |
| 앱 설정 · 이어보기 위치 | `%APPDATA%\VidPlay\settings.json` | 기본값으로 시작 (필요하면 파일 복사) |
| 오류 기록 | `%APPDATA%\VidPlay\error.log` | — |
| 개인 테스트 영상 | `samples/private/` (무시 목록) | 직접 복사 |

테스트용 영상은 [Big Buck Bunny](https://peach.blender.org/download/) (CC BY 3.0) 같은 공개 영상을 받아 쓰면 됩니다.
같은 이름의 `.srt` 를 옆에 두면 자막 자동 표시도 확인할 수 있습니다.

## 7. 자주 하는 작업

| 작업 | 명령 |
|---|---|
| 실행 | `dotnet run --project src\VidPlay.App` |
| 테스트 | `dotnet test tests\VidPlay.Tests` |
| 게시(폴더) | `.\scripts\build.ps1` |
| 설치 파일 | `.\scripts\make-installer.ps1` |
| 릴리스 | [RELEASING.md](RELEASING.md) |

## 문제 해결

| 증상 | 해결 |
|---|---|
| `스크립트를 실행할 수 없습니다` (실행 정책) | `Set-ExecutionPolicy -Scope Process Bypass -Force` 후 다시 실행 |
| 스크립트 한글이 깨지거나 구문 오류 | `.ps1` 은 **UTF-8 (BOM 포함)** 으로 저장해야 Windows PowerShell 5.1 이 읽습니다. 편집기에서 인코딩 확인 |
| `NETSDK1045` / SDK 를 못 찾음 | `dotnet --list-sdks` 에 8.x 가 있는지 확인. 없으면 `winget install Microsoft.DotNet.SDK.8` |
| 실행하면 영상이 별도 창에 뜨거나 검은 화면 | 대부분 libvlc 플러그인 캐시 문제. `bin\...\libvlc\win-x64\plugins\plugins.dat` 삭제 후 다시 실행 |
| 창이 바로 꺼짐 | `%APPDATA%\VidPlay\error.log` 확인 |
| `ISCC.exe` 를 찾지 못함 | `winget install JRSoftware.InnoSetup` |
