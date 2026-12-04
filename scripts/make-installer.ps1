<#
  설치 파일 생성: build.ps1 실행 후 Inno Setup으로 설치 exe를 만든다.
  사용법:  .\scripts\make-installer.ps1
  결과:    artifacts\installer\VidPlay-Setup-<버전>.exe
  버전은 게시한 VidPlay.exe 에서 읽는다 (Directory.Build.props 의 <VersionPrefix> + 빌드 번호).
#>
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

# 1) 게시
if ($SkipTests) { & "$PSScriptRoot\build.ps1" -SkipTests } else { & "$PSScriptRoot\build.ps1" }

# 2) 버전 읽기: 방금 게시한 exe 의 버전 (개발 빌드면 0.1.1-dev.20 처럼 빌드 번호까지, 정식이면 0.1.1)
$exe = Join-Path $root 'artifacts\publish\win-x64\VidPlay.exe'
$version = (Get-Item $exe).VersionInfo.ProductVersion
if ($version) { $version = $version.Split('+')[0] }
if (-not $version) { throw 'VidPlay.exe 에서 버전을 읽을 수 없습니다.' }

# 3) ISCC 찾기
$candidates = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe)를 찾을 수 없습니다. docs\BUILD.md 의 설치 방법 참고.' }

# 4) 컴파일
& $iscc "/DMyAppVersion=$version" "$root\installer\VidPlay.iss"
if ($LASTEXITCODE) { throw 'Inno Setup 컴파일 실패' }

Write-Host "설치 파일 생성 완료: $root\artifacts\installer\VidPlay-Setup-$version.exe"
