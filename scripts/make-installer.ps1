<#
  설치 파일 생성: build.ps1 실행 후 Inno Setup으로 설치 exe를 만든다.
  사용법:  .\scripts\make-installer.ps1
  결과:    artifacts\installer\VidPlay-Setup-<버전>.exe
  버전은 Directory.Build.props 의 <Version> 에서 읽는다.
#>
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

# 1) 게시
if ($SkipTests) { & "$PSScriptRoot\build.ps1" -SkipTests } else { & "$PSScriptRoot\build.ps1" }

# 2) 버전 읽기
$version = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version
if (-not $version) { throw 'Directory.Build.props 에서 Version 을 찾을 수 없습니다.' }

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
