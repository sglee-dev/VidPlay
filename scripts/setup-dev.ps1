<#
  VidPlay 개발 환경 한 번에 준비하기 (새 윈도우 PC 용)

  하는 일
    1. winget 으로 필요한 도구 설치 (이미 있으면 건너뜀)
         - .NET 8 SDK          (필수: 빌드·실행·테스트)
         - Git                 (필수: 소스 받기·커밋)
         - GitHub CLI (gh)     (권장: 로그인·릴리스 확인)
         - Inno Setup 6        (선택: 설치 파일 만들 때만, -SkipInstaller 로 생략)
         - Visual Studio Code  (선택: -WithVSCode 를 줄 때만, C# Dev Kit·Avalonia 확장 포함)
    2. NuGet 패키지 복원 (LibVLC 코덱 포함, 처음엔 수백 MB 내려받음)
    3. 테스트 실행 후 앱 빌드

  사용법 (PowerShell, 저장소 폴더에서)
    Set-ExecutionPolicy -Scope Process Bypass -Force
    .\scripts\setup-dev.ps1
    .\scripts\setup-dev.ps1 -WithVSCode
    .\scripts\setup-dev.ps1 -SkipInstaller -SkipBuild
#>
param(
    [switch]$WithVSCode,
    [switch]$SkipInstaller,
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

function Write-Step($msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }

function Update-PathFromRegistry {
    $machine = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $user = [Environment]::GetEnvironmentVariable('Path', 'User')
    $env:Path = "$machine;$user"
}

function Install-WingetPackage([string]$Id, [string]$Name) {
    $listed = winget list --id $Id --exact --accept-source-agreements 2>$null | Out-String
    if ($listed -match [regex]::Escape($Id)) {
        Write-Host "  [있음] $Name"
        return
    }
    Write-Host "  [설치] $Name ($Id)"
    winget install --id $Id --exact --silent --accept-package-agreements --accept-source-agreements
    if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne -1978335189) {   # -1978335189 = 이미 설치됨
        throw "$Name 설치 실패 (winget 종료 코드 $LASTEXITCODE)"
    }
}

# ---------------------------------------------------------------- 1. 도구
Write-Step '필요한 도구 확인/설치 (winget)'
if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
    throw 'winget 이 없습니다. Microsoft Store 에서 "앱 설치 관리자(App Installer)" 를 설치한 뒤 다시 실행하세요.'
}
Install-WingetPackage 'Microsoft.DotNet.SDK.8' '.NET 8 SDK'
Install-WingetPackage 'Git.Git' 'Git'
Install-WingetPackage 'GitHub.cli' 'GitHub CLI'
if (-not $SkipInstaller) { Install-WingetPackage 'JRSoftware.InnoSetup' 'Inno Setup 6' }
if ($WithVSCode) { Install-WingetPackage 'Microsoft.VisualStudioCode' 'Visual Studio Code' }
Update-PathFromRegistry

if ($WithVSCode -and (Get-Command code -ErrorAction SilentlyContinue)) {
    Write-Step 'VS Code 확장 설치'
    foreach ($ext in 'ms-dotnettools.csdevkit', 'AvaloniaTeam.vscode-avalonia') {
        code --install-extension $ext --force | Out-Null
        Write-Host "  $ext"
    }
}

# ---------------------------------------------------------------- 2. 확인
Write-Step '도구 버전'
$sdks = dotnet --list-sdks 2>$null
if (-not ($sdks -match '^8\.')) {
    throw '.NET 8 SDK 를 찾지 못했습니다. 새 PowerShell 창을 열어 다시 실행해 보세요.'
}
Write-Host ("  .NET SDK : " + (($sdks | Where-Object { $_ -match '^8\.' }) -join ', '))
Write-Host ("  Git      : " + (git --version))
if (Get-Command gh -ErrorAction SilentlyContinue) { Write-Host ("  gh       : " + ((gh --version) | Select-Object -First 1)) }

$git = git config --global user.name
if (-not $git) {
    Write-Host '  ! git 사용자 이름이 없습니다. 커밋 전에 설정하세요:' -ForegroundColor Yellow
    Write-Host '      git config --global user.name  "이름"'
    Write-Host '      git config --global user.email "메일"'
}

# ---------------------------------------------------------------- 3. 복원·테스트·빌드
Write-Step 'NuGet 패키지 복원 (처음엔 LibVLC 코덱 때문에 몇 분 걸릴 수 있음)'
dotnet restore VidPlay.sln
if ($LASTEXITCODE) { throw 'restore 실패' }

if (-not $SkipBuild) {
    Write-Step '테스트'
    dotnet test tests\VidPlay.Tests --no-restore
    if ($LASTEXITCODE) { throw '테스트 실패' }

    Write-Step '빌드'
    dotnet build src\VidPlay.App --no-restore
    if ($LASTEXITCODE) { throw '빌드 실패' }
}

Write-Host "`n준비 완료!" -ForegroundColor Green
Write-Host '  실행        : dotnet run --project src\VidPlay.App'
Write-Host '  설치 파일    : .\scripts\make-installer.ps1'
Write-Host '  자세한 안내  : docs\DEV-SETUP.md'
