# 기여 안내

VidPlay 에 관심 가져 주셔서 고맙습니다.

## 버그 신고 · 제안

[Issues](https://github.com/sglee-dev/VidPlay/issues) 에 남겨 주세요. 버그라면 이 내용이 있으면 빨리 고칠 수 있습니다.

- VidPlay 버전 (정보 화면) 과 Windows 버전
- 무엇을 했고, 무엇을 기대했고, 실제로 어떻게 됐는지
- 영상 형식 (톱니바퀴 → *미디어 정보* 화면 캡처면 충분)
- 앱이 꺼졌다면 `%APPDATA%\VidPlay\error.log` 내용

> 저작권이 있는 영상이나 개인 파일 경로가 드러난 화면은 올리지 마세요.

## 개발 환경

[docs/DEV-SETUP.md](docs/DEV-SETUP.md) 를 따르면 새 PC 에서도 스크립트 하나로 준비됩니다.

```powershell
.\scripts\setup-dev.ps1
dotnet run --project src\VidPlay.App
```

구조는 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) 를 먼저 읽어 주세요. 특히 *화면 겹침(airspace) 처리* 부분.

## 변경 보내기 (Pull Request)

1. 저장소를 fork 하고 `feature/짧은-설명` 같은 브랜치를 만듭니다.
2. 바꾸고, 테스트를 통과시킵니다.

   ```powershell
   dotnet test tests\VidPlay.Tests
   ```

3. 화면이 바뀌었다면 **라이트 · 다크 테마 둘 다** 확인하고, PR 에 전후 화면을 붙여 주세요.
4. 사용자에게 보이는 변경이면 `CHANGELOG.md` 의 `## [Unreleased]` 아래에 한 줄 적습니다.
5. PR 을 엽니다. GitHub Actions 가 테스트와 설치 파일 빌드를 확인합니다.

## 코드 규칙

- **재생 엔진과 무관한 로직은 `VidPlay.Core` 에** 두고 테스트를 붙입니다. (자막 파서, 파일 형식, 버전 비교 등)
- UI 문구와 주석은 **한국어**, 쉬운 말로 씁니다.
- 색은 하드코딩하지 말고 `App.axaml` 의 테마 리소스(`DynamicResource`)를 씁니다. 코드에서는 `GetResourceObservable` 로 바인딩합니다.
- 영상 위에 보일 UI 는 `VideoView.Content` 안에 넣습니다.
- 아이콘은 Phosphor (`PhIcon Kind="..."`). 새 아이콘이 필요하면 `PhosphorData.cs` 에 경로를 추가합니다.
- `.ps1` 파일은 **UTF-8 (BOM 포함)** 으로 저장합니다.
- 들여쓰기 4칸, 파일 끝 줄바꿈, nullable 활성화 상태 유지.

## 라이선스

보내 주신 기여는 이 프로젝트의 [MIT License](LICENSE) 로 배포되는 데 동의한 것으로 봅니다.
GPL 등 MIT 와 맞지 않는 라이선스의 코드는 넣을 수 없습니다. 새 외부 패키지를 추가하면 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 에도 적어 주세요.
