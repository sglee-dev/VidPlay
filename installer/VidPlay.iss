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

; 설치 · 업데이트 창은 한국어. (윈도우 표시 언어가 영어면 영어)
ShowLanguageDialog=no
LanguageDetectionMethod=uilanguage
; 업데이트 때 예전 설치(영어로 깔린 0.1.7 이하)의 언어를 그대로 쓰지 않게
UsePreviousLanguage=no

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
korean.AssocTask=동영상 · 음악 파일의 '연결 프로그램' 목록에 VidPlay 추가
english.AssocTask=Add VidPlay to 'Open with' for video/audio files
korean.FileTypes=파일 형식:
english.FileTypes=File types:
korean.Warmup=새 버전을 처음 시작할 준비를 하는 중입니다 (코덱 확인)…
english.Warmup=Preparing the new version for its first start (checking codecs)...
korean.AskDesktop=바탕화면에 VidPlay 바로 가기를 만들까요?
english.AskDesktop=Create a VidPlay shortcut on the desktop?
korean.UpdateCaption=VidPlay 업데이트 중 — 끝나면 자동으로 다시 시작합니다
english.UpdateCaption=Updating VidPlay — it will restart automatically

[Tasks]
; 바탕화면 바로 가기는 설치가 끝난 뒤 묻는다 ([Code] CurStepChanged)
; 기본은 체크 해제 (원하는 사람만 '연결 프로그램' 목록에 추가)
Name: "assoc"; Description: "{cm:AssocTask}"; GroupDescription: "{cm:FileTypes}"; Flags: unchecked

[Files]
; 앱 + libvlc(코덱 플러그인 포함) 전체
Source: "..\artifacts\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; 이전 버전의 오래된 플러그인과 libvlc 플러그인 캐시를 지운다 (새 플러그인 목록을 다시 만들게)
Type: filesandordirs; Name: "{app}\libvlc"

[UninstallDelete]
; 미니 브라우저 기록(쿠키 · 방문 기록 · 캐시 · 사이트 저장 정보) — 프로그램을 지우면 함께 지운다 (설정 파일은 남김)
Type: filesandordirs; Name: "{localappdata}\VidPlay\browser"
; 설치 뒤 물어서 만든 바탕화면 바로 가기
Type: files; Name: "{autodesktop}\{#MyAppName}.lnk"

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"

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
; 새로 깐 파일을 미리 한 번 읽어 둔다 (진행 창에 안내를 띄운 채로). 없으면 첫 실행 창이 10초 넘게 안 떠
; 업데이트가 멈춘 것처럼 보였다. Program.Warmup 참고.
Filename: "{app}\{#MyAppExe}"; Parameters: "--warmup"; StatusMsg: "{cm:Warmup}"; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyAppExe}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
; 앱의 '업데이트' 기능이 /SILENT /RELAUNCH=1 로 실행했을 때: 설치 후 자동으로 다시 시작한다.
Filename: "{app}\{#MyAppExe}"; Flags: nowait runasoriginaluser; Check: RelaunchRequested

[Code]
function RelaunchRequested: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

// 앱의 '지금 업데이트' 로 실행됐을 때: 진행 창 제목을 '업데이트 중' 으로 (그냥 'Setup' 이면 무슨 창인지 몰랐다)
// 설치가 끝나면 바탕화면 바로 가기를 만들지 묻는다 (사용자가 정함).
// 조용한 설치 · 앱의 자동 업데이트(/SILENT · /VERYSILENT)에서는 묻지 않고, 이미 바로 가기가 있으면(다시 설치) 그대로 둔다.
procedure CurStepChanged(CurStep: TSetupStep);
var
  Lnk: String;
begin
  if (CurStep = ssPostInstall) and (not WizardSilent) then
  begin
    Lnk := ExpandConstant('{autodesktop}\{#MyAppName}.lnk');
    if not FileExists(Lnk) then
      if MsgBox(CustomMessage('AskDesktop'), mbConfirmation, MB_YESNO) = IDYES then
        CreateShellLink(Lnk, '{#MyAppName}', ExpandConstant('{app}\{#MyAppExe}'), '', ExpandConstant('{app}'), '', 0, SW_SHOWNORMAL);
  end;
end;

procedure InitializeWizard;
begin
  if RelaunchRequested then
    WizardForm.Caption := CustomMessage('UpdateCaption');
end;
