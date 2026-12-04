; VidPlay 설치 스크립트 (Inno Setup 6)
; 직접 컴파일하지 말고 scripts\make-installer.ps1 로 실행한다. (버전은 /DMyAppVersion 으로 전달)

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#define MyAppName "VidPlay"
#define MyAppExe  "VidPlay.exe"
#define ProgId    "VidPlay.Media"

[Setup]
; AppId 는 한 번 정하면 절대 바꾸지 않는다 (업그레이드/제거 식별자).
AppId={{3F7C2A91-8B4E-4D6A-9E15-6C0B7D2E8A43}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=VidPlay
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=VidPlay-Setup-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
WizardStyle=modern
UninstallDisplayIcon={app}\{#MyAppExe}
SetupIconFile=..\src\VidPlay.App\assets\app.ico
ChangesAssociations=yes
; 업데이트 설치 중 실행 중인 VidPlay 를 닫는다
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "assoc"; Description: "Add VidPlay to 'Open with' for video/audio files"; GroupDescription: "File types:"

[Files]
; 앱 + libvlc(코덱 플러그인 포함) 전체
Source: "..\artifacts\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; 이전 버전의 오래된 플러그인과 libvlc 플러그인 캐시를 지운다 (새 플러그인 목록을 다시 만들게)
Type: filesandordirs; Name: "{app}\libvlc"

[UninstallDelete]
; 미니 브라우저 기록(쿠키 · 방문 기록 · 캐시 · 사이트 저장 정보) — 프로그램을 지우면 함께 지운다 (설정 파일은 남김)
Type: filesandordirs; Name: "{localappdata}\VidPlay\browser"

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Registry]
; '연결 프로그램' 목록에 등록 (기본 프로그램을 강제로 바꾸지는 않는다)
Root: HKA; Subkey: "Software\Classes\{#ProgId}"; ValueType: string; ValueName: ""; ValueData: "VidPlay Media"; Flags: uninsdeletekey; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\{#ProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExe},0"; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\{#ProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExe}"" ""%1"""; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExe}"" ""%1"""; Flags: uninsdeletekey; Tasks: assoc
#define Ext(e) 'Root: HKA; Subkey: "Software\Classes\' + e + '\OpenWithProgids"; ValueType: string; ValueName: "' + ProgId + '"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assoc'
#emit Ext(".mp4")
#emit Ext(".mkv")
#emit Ext(".avi")
#emit Ext(".mov")
#emit Ext(".wmv")
#emit Ext(".flv")
#emit Ext(".webm")
#emit Ext(".m4v")
#emit Ext(".ts")
#emit Ext(".m2ts")
#emit Ext(".mpg")
#emit Ext(".mpeg")
#emit Ext(".3gp")
#emit Ext(".asf")
#emit Ext(".rmvb")
#emit Ext(".vob")
#emit Ext(".ogv")
#emit Ext(".mp3")
#emit Ext(".flac")
#emit Ext(".m4a")
#emit Ext(".wav")

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
; 앱의 '업데이트' 기능이 /SILENT /RELAUNCH=1 로 실행했을 때: 설치 후 자동으로 다시 시작한다.
Filename: "{app}\{#MyAppExe}"; Flags: nowait runasoriginaluser; Check: RelaunchRequested

[Code]
function RelaunchRequested: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;
