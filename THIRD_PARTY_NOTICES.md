# 제3자 구성 요소 고지 (Third-Party Notices)

VidPlay 자체의 소스 코드는 [MIT License](LICENSE) 입니다.
VidPlay 배포본(설치 파일, 게시 폴더)에는 아래 구성 요소가 함께 들어 있으며, 각각 자신의 라이선스를 따릅니다.

## 재생 엔진 — LGPL

| 구성 요소 | 버전 | 라이선스 | 소스 |
|---|---|---|---|
| LibVLC / VLC media player (`VideoLAN.LibVLC.Windows`) | 3.0.21 | LGPL-2.1-or-later ¹ | https://code.videolan.org/videolan/vlc |
| LibVLCSharp | 3.9.7.1 | LGPL-2.1-or-later | https://code.videolan.org/videolan/LibVLCSharp |
| LibVLCSharp.Avalonia | 3.9.7.1 | LGPL-2.1-or-later | https://code.videolan.org/videolan/LibVLCSharp |

전문: [licenses/LGPL-2.1.txt](licenses/LGPL-2.1.txt)

**LGPL 준수 방법**

- 위 구성 요소는 수정하지 않고 그대로 사용합니다.
- 모두 **별도의 동적 라이브러리(DLL)** 로 배포됩니다. LibVLC 는 앱 폴더의 `libvlc\win-x64\` 아래에, LibVLCSharp 는 `LibVLCSharp.dll`, `LibVLCSharp.Avalonia.dll` 로 들어 있어
  사용자가 호환되는 다른 버전으로 바꿔 끼울 수 있습니다.
- 소스 코드는 위 주소에서 받을 수 있습니다. 배포본과 같은 버전의 소스가 필요하면 Issues 로 요청해 주세요.

¹ LibVLC 핵심은 LGPL-2.1-or-later 이며, 함께 배포되는 일부 플러그인은 GPL 등 다른 라이선스일 수 있습니다.
각 플러그인의 라이선스는 VLC 소스의 `modules/` 와 `COPYING` 을 참고하세요.

## UI · 그래픽 — MIT / BSD

| 구성 요소 | 버전 | 라이선스 | 소스 |
|---|---|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Skia, Avalonia.Win32 등 | 11.3.13 | MIT | https://github.com/AvaloniaUI/Avalonia |
| Avalonia.Angle.Windows.Natives | 2.1.25547 | BSD-3-Clause (ANGLE) | https://github.com/AvaloniaUI/angle |
| SkiaSharp (+ NativeAssets) | 2.88.9 | MIT (Skia: BSD-3-Clause) | https://github.com/mono/SkiaSharp |
| HarfBuzzSharp (+ NativeAssets) | 8.3.1.1 | MIT (HarfBuzz: Old MIT) | https://github.com/mono/SkiaSharp |
| MicroCom.Runtime | 0.11.0 | MIT | https://github.com/kekekeks/MicroCom |
| Tmds.DBus.Protocol | 0.21.2 | MIT | https://github.com/tmds/Tmds.DBus |
| System.IO.Pipelines | 8.0.0 | MIT | https://github.com/dotnet/runtime |
| .NET 8 런타임 (self-contained 로 포함) | 8.0 | MIT | https://github.com/dotnet/runtime |
| Phosphor Icons (`@phosphor-icons/core`, 아이콘 경로를 코드로 포함) | 2.1.1 | MIT | https://github.com/phosphor-icons/core |
| Codicons (`@vscode/codicons`, 일부 아이콘 경로를 코드로 포함, 접기 · 펴기 삼각형은 이를 본떠 새로 그림) | 0.0.36 | CC BY 4.0 (© Microsoft Corporation) | https://github.com/microsoft/vscode-codicons |

빌드에만 쓰이고 배포본에 들어가지 않는 것: Avalonia.BuildServices, xUnit 등 테스트 패키지, Inno Setup.

## 미니 브라우저

| 구성 요소 | 버전 | 라이선스 | 소스 |
|---|---|---|---|
| Microsoft.Web.WebView2 SDK (`Microsoft.Web.WebView2.Core.dll`, `WebView2Loader.dll`) | 1.0.4370.26 | BSD-3-Clause | https://www.nuget.org/packages/Microsoft.Web.WebView2 |

- 웹 화면은 윈도우에 설치된 **Microsoft Edge WebView2 런타임**이 그립니다. 런타임은 VidPlay 배포본에 들어 있지 않으며 Microsoft 의 라이선스를 따릅니다.
- **uBlock Origin Lite** (GPL-3.0, https://github.com/uBlockOrigin/uBOL-home) 는 배포본에 **들어 있지 않습니다.**
  미니 브라우저를 처음 열 때 사용자가 동의하면 위 저장소의 공식 Release 에서 원본 그대로 받아
  `%LOCALAPPDATA%\VidPlay\tools\ubol\` 에 두고 WebView2 확장 기능으로 불러옵니다(하루 한 번 새 버전 확인).
  VidPlay 는 이 확장 기능을 수정하지 않으며, 별도의 프로그램으로 실행됩니다.

## 문서의 영상

README 와 `docs/images/` 의 스크린샷에 나오는 영상은 **Big Buck Bunny** 입니다.
© 2008 Blender Foundation | www.bigbuckbunny.org — [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)
영상 파일 자체는 저장소에 들어 있지 않습니다.

## 특허 · 상표

- VLC 에 들어 있는 일부 코덱(H.264, HEVC, AAC 등)은 나라에 따라 특허 사용료 대상일 수 있습니다. 상업적으로 배포하려면 따로 확인이 필요합니다.
- VLC, VideoLAN 은 VideoLAN 의 상표이고, YouTube 는 Google LLC 의 상표입니다. VidPlay 는 이들과 관계없는 독립 프로젝트입니다.

---

## MIT License 전문 (위 MIT 구성 요소 공통)

```
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

각 구성 요소의 저작권 표시는 위 소스 주소의 LICENSE 파일에 있습니다.
