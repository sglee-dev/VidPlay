<#
  VidPlay 빌드 스크립트: 복원 -> 테스트 -> 게시(폴더).
  libvlc 코덱 플러그인(수백 개 파일)이 함께 들어가야 하므로 단일 exe 가 아니라 폴더로 게시한다.
  사용법:  .\scripts\build.ps1            (Release)
           .\scripts\build.ps1 -SkipTests
  결과:    artifacts\publish\win-x64\VidPlay.exe  (+ libvlc\ 폴더)
#>
param(
    [string]$Configuration = 'Release',
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

$publishDir = Join-Path $root 'artifacts\publish\win-x64'
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

dotnet restore VidPlay.sln
if ($LASTEXITCODE) { throw 'restore 실패' }

if (-not $SkipTests) {
    dotnet test tests\VidPlay.Tests -c $Configuration
    if ($LASTEXITCODE) { throw '테스트 실패 - 게시 중단' }
}

dotnet publish src\VidPlay.App -c $Configuration -r win-x64 --self-contained true `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $publishDir
if ($LASTEXITCODE) { throw 'publish 실패' }

if (-not (Test-Path (Join-Path $publishDir 'libvlc\win-x64\libvlc.dll'))) { throw 'libvlc 가 게시 폴더에 없습니다.' }
$size = (Get-ChildItem $publishDir -Recurse | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("게시 완료: {0}\VidPlay.exe  (전체 {1:N0} MB)" -f $publishDir, $size)
