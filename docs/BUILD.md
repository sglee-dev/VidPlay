# 빌드 · 릴리스

## 준비
새 PC 라면 [DEV-SETUP.md](DEV-SETUP.md) 의 `scripts\setup-dev.ps1` 한 번으로 아래 도구가 모두 설치됩니다.
- .NET 8 SDK
- Inno Setup 6 (설치 파일을 만들 때만): `winget install JRSoftware.InnoSetup`

## 개발 실행
```powershell
dotnet run --project src\VidPlay.App
```
처음 실행할 때는 libvlc 가 코덱 플러그인 목록을 만드느라 창이 뜨기까지 몇 초 더 걸립니다.

## 테스트
```powershell
dotnet test tests\VidPlay.Tests
```

## 게시 / 설치 파일
```powershell
.\scripts\build.ps1            # artifacts\publish\win-x64\ (폴더)
.\scripts\make-installer.ps1   # artifacts\installer\VidPlay-Setup-<버전>.exe
```
libvlc 플러그인이 수백 개 파일이라 **단일 exe 가 아니라 폴더로 게시**하고, 설치 파일이 그 폴더를 통째로 설치합니다.

## 아이콘 바꾸기
```powershell
.\scripts\make-icon.ps1 -PreviewOut docs\icon-candidates.png   # 후보 비교 그림
.\scripts\make-icon.ps1 -Style aurora                          # aurora | orbit | neon 중 하나로 app.ico, logo.png 생성
```

## 릴리스 (자동 업데이트)
자세한 내용은 [RELEASING.md](RELEASING.md).

1. `Directory.Build.props` 의 `<Version>` 을 올리고 `CHANGELOG.md` 에 항목을 적는다.
2. GitHub 저장소 `sglee-dev/VidPlay` 에 push 한 뒤 `v<버전>` 태그를 push 한다.
3. GitHub Actions 가 설치 파일을 만들어 Release 에 올린다.
4. 사용자의 앱은 시작할 때 최신 Release 를 확인해 업데이트 창을 띄우고, 설치 파일을 내려받아(SHA-256 확인) 조용히 설치한 뒤 다시 시작한다.

저장소 이름을 바꾸면 `src/VidPlay.Core/Update/UpdateChecker.cs` 의 `Owner`, `Repo` 도 바꿔야 합니다.

## 문제 해결
- 오류 기록: `%APPDATA%\VidPlay\error.log`
- 설정 초기화: `%APPDATA%\VidPlay\settings.json` 삭제
