# 릴리스와 자동 업데이트

## 릴리스 절차

1. `Directory.Build.props` 의 `<VersionPrefix>` 가 이번에 낼 버전인지 확인합니다. (예: `0.1.1`, [SemVer](https://semver.org/lang/ko/))
   개발 중에는 이 번호 뒤에 빌드 번호가 붙어 `0.1.1-dev.20` 으로 빌드됩니다(아래 '빌드 번호').
2. `CHANGELOG.md` 의 `## [Unreleased]` 아래 내용을 `## [0.2.0] - YYYY-MM-DD` 로 옮깁니다.
   **이 항목이 그대로 GitHub Release 노트가 됩니다.**
3. 커밋하고 push 한 뒤 태그를 push 합니다.

   ```powershell
   git commit -am "v0.2.0"
   git push
   git tag v0.2.0
   git push origin v0.2.0
   ```

4. GitHub Actions(`.github/workflows/release.yml`) 가 자동으로
   - 태그와 `<VersionPrefix>` 가 같은지 확인하고 (다르면 실패)
   - 테스트 → 게시 → Inno Setup 으로 `VidPlay-Setup-0.2.0.exe` 를 만들고
   - Release `v0.2.0` 을 만들어 설치 파일을 붙입니다.
5. Actions 탭에서 성공했는지, Releases 에 설치 파일이 붙었는지 확인합니다.
6. **바로 `<VersionPrefix>` 를 다음 버전(예: `0.1.2`)으로 올려 커밋합니다.** 그대로 두면 이후 개발 빌드가 `0.1.1-dev.N` 이 되어 방금 낸 정식 0.1.1 을 '새 버전' 으로 잘못 알립니다.

> main 에 push 하거나 PR 을 열어도 같은 빌드가 돌고, 설치 파일은 Actions 의 *Artifacts* 에서 받을 수 있습니다. (Release 는 만들지 않음)

## 빌드 번호 (정식 릴리스 전 개발 빌드)

- 개발 중 빌드는 모두 `<VersionPrefix>-dev.<빌드 번호>` 입니다 (예: `0.1.1-dev.20`). 빌드 번호는 **git 커밋 수**라서 같은 커밋이면 어느 PC 에서 빌드해도 같은 번호가 나오고, 번호로 어느 소스인지 찾을 수 있습니다 (`git rev-list --count HEAD`).
- 앱 창 왼쪽 위 제목 옆과 설정의 업데이트 카드에 `Ver 0.1.1 · Build 20` 처럼 보입니다. 파일 버전(탐색기 속성)은 `0.1.1.20`.
- 지금 커밋에 `v<VersionPrefix>` 태그가 붙어 있으면 빌드 번호 없이 정식 버전(`0.1.1`)으로 빌드됩니다 — 태그 push 로 Actions 가 만드는 릴리스가 이것입니다.
- 개발 빌드는 같은 번호의 정식 버전이 나오면 그것을 업데이트로 받습니다 (`0.1.1-dev.20` → `0.1.1`).
- 정식 릴리스를 내고 나면 **바로** `<VersionPrefix>` 를 다음 버전(예: `0.1.2`)으로 올려 둡니다 (릴리스 절차 6).
- git 이 없는 곳에서 빌드하면 빌드 번호는 0 입니다.

### 로컬에서 설치 파일만 만들기

```powershell
.\scripts\make-installer.ps1     # artifacts\installer\VidPlay-Setup-<버전>.exe
```

## 자동 업데이트 동작

코드: [`src/VidPlay.Core/Update/UpdateChecker.cs`](../src/VidPlay.Core/Update/UpdateChecker.cs), `src/VidPlay.App/UpdateWindow.axaml.cs`

```mermaid
sequenceDiagram
    participant A as VidPlay
    participant G as GitHub API
    participant R as Release 파일
    A->>G: GET /repos/sglee-dev/VidPlay/releases/latest
    G-->>A: tag_name, body, assets[] (name, size, digest)
    A->>A: 태그 버전 > 현재 버전? 건너뛴 버전 아님?
    A->>A: 업데이트 창 (변경 내용 표시)
    A->>R: VidPlay-Setup-x.y.z.exe 내려받기 (%TEMP%)
    A->>A: 크기 · SHA-256 확인
    A->>A: 설치 파일 실행 /SILENT /RELAUNCH=1 후 종료
    Note over A: 설치가 끝나면 Inno Setup 이 VidPlay 를 다시 실행
```

| 규칙 | 내용 |
|---|---|
| 확인 시점 | 앱 시작 후 (설정 → 업데이트 → *시작할 때 확인* 을 끄면 안 함), 또는 설정에서 직접 확인 |
| 대상 | 최신 **정식** Release 만. draft · prerelease 는 무시 |
| 버전 | 태그 `v1.2.3` / `1.2` 형식을 읽어 현재 어셈블리 버전과 비교 |
| 설치 파일 | 이름이 `VidPlay-Setup-*.exe` 인 첫 번째 첨부 파일 |
| 내려받기 주소 | `https://github.com/sglee-dev/VidPlay/releases/download/...` 만 허용 (다른 주소면 거부) |
| 무결성 | 파일 크기 확인 + GitHub 가 주는 `digest`(sha256) 와 비교. 실패하면 파일을 지우고 중단 |
| 건너뛰기 | *이 버전 건너뛰기* → `SkippedVersion` 에 저장, 그보다 새 버전이 나오면 다시 알림 |

### 주의

- **저장소가 공개(public)여야** 로그인 없이 Release API 를 읽을 수 있습니다. 비공개 저장소면 업데이트 확인이 항상 "확인 실패" 가 됩니다.
- 저장소 이름이나 소유자를 바꾸면 `UpdateChecker.Owner`, `Repo` 를 함께 바꾸세요.
- GitHub API 는 로그인 없이 IP 당 시간당 60회까지라 일반 사용에는 충분합니다.
- 설치 파일 이름 규칙(`VidPlay-Setup-<버전>.exe`)을 바꾸면 `UpdateChecker.ParseRelease` 의 정규식도 바꿔야 합니다.

## 설치 파일 (Inno Setup)

[`installer/VidPlay.iss`](../installer/VidPlay.iss)

- 사용자 폴더 설치가 기본(관리자 권한 불필요), 설치 대화상자에서 모든 사용자용으로 바꿀 수 있음
- 이전 버전의 `{app}\libvlc` 를 지우고 새로 설치 (낡은 플러그인·캐시 제거)
- 선택 작업: 바탕 화면 아이콘, **'연결 프로그램' 등록**(mp4 · mkv · avi … 21개 확장자의 `OpenWithProgids`). 기본 프로그램은 바꾸지 않음
- `CloseApplications=yes` 로 실행 중인 VidPlay 를 닫고 설치
- `/RELAUNCH=1` 이 오면 설치 후 VidPlay 를 다시 실행
- `AppId` 는 업그레이드·제거 식별자이므로 **절대 바꾸지 않습니다.**

## 코드 서명

현재 설치 파일에는 코드 서명이 없어 처음 실행할 때 SmartScreen 경고가 뜹니다.
서명 인증서를 마련하면 `make-installer.ps1` 에서 `signtool sign` 으로 `VidPlay.exe` 와 설치 파일에 서명하고,
Inno Setup 의 `SignTool` 설정으로 제거 프로그램에도 서명하는 것을 권장합니다.
