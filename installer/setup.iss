; Build with installer\build.ps1
#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z
#endif
#define Service "WebsiteAndAppBlocker"

[Setup]
AppId={{6B0C0A53-5B2E-4B2B-9D0B-3B1E5A6C2F20}
AppName=Website and App Blocker
AppVersion={#AppVersion}
AppPublisher=Dr. Mohammed Studio
AppPublisherURL=https://github.com/MohammedTsmu/WebsiteAndAppBlocker
AppSupportURL=https://github.com/MohammedTsmu/WebsiteAndAppBlocker/issues
DefaultDirName={autopf}\Website and App Blocker
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\out
OutputBaseFilename=WebsiteAndAppBlocker-{#AppVersion}-setup
SetupIconFile=..\src\Locker.App\Assets\app.ico
UninstallDisplayIcon={app}\Locker.App.exe
LicenseFile=..\LICENSE.txt
Compression=lzma2/max
LZMAUseSeparateProcess=yes
LZMANumBlockThreads=4
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"

[CustomMessages]
en.OldVersion=Version 1 is still installed. Two blockers at once get in each other's way.%n%nRemove version 1 now? Your lists are kept.
ar.OldVersion=الإصدار الأول ما زال مثبتًا، ووجود برنامجي حجب معًا يسبب تعارضًا.%n%nهل نزيل الإصدار الأول الآن؟ ستبقى قوائمك محفوظة.
en.ServiceFailed=The blocking service could not be started. Restart the computer, then open the program again.
ar.ServiceFailed=تعذر تشغيل خدمة الحجب. أعد تشغيل الجهاز ثم افتح البرنامج.
en.Held=A strict lock is running, so the program cannot be removed now.%n%nOpen the program and choose "Unlock early": after the wait and the sentence you can remove it.
ar.Held=يعمل الآن قفل صارم، فلا يمكن إزالة البرنامج.%n%nافتح البرنامج واطلب الفتح المبكر. بعد الانتظار وكتابة الجملة تستطيع إزالته.

[Files]
Source: "..\out\app\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "..\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Website and App Blocker"; Filename: "{app}\Locker.App.exe"
Name: "{autodesktop}\Website and App Blocker"; Filename: "{app}\Locker.App.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Registry]
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WebsiteAndAppBlocker"; ValueData: """{app}\Locker.App.exe"" --tray"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Locker.App.exe"; Description: "{cm:LaunchProgram,Website and App Blocker}"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\WebsiteAndAppBlocker"
Type: files; Name: "{localappdata}\WebsiteAndAppBlocker\window.json"
Type: dirifempty; Name: "{localappdata}\WebsiteAndAppBlocker"

[Code]
function MsiEnumRelatedProducts(Upgrade: String; Reserved, Index: DWORD; Code: String): UINT;
  external 'MsiEnumRelatedProductsW@msi.dll stdcall setuponly';

function Run(const FileName, Params: String): Integer;
begin
  if not Exec(FileName, Params, '', SW_HIDE, ewWaitUntilTerminated, Result) then Result := -1;
end;

function Sc(const Params: String): Integer;
begin
  Result := Run(ExpandConstant('{sys}\sc.exe'), Params);
end;

{ Waits until the service has really stopped, so its files are free and it cannot write the hosts file again. }
procedure StopEverything;
begin
  Run(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Locker.App.exe');
  Run(ExpandConstant('{sys}\net.exe'), 'stop {#Service}');
end;

function OldProduct: String;
begin
  Result := StringOfChar(#0, 39);
  if MsiEnumRelatedProducts('{41B29E63-C9A7-4832-937C-44D71A01F022}', 0, 0, Result) = 0 then
    Result := Copy(Result, 1, 38)
  else
    Result := '';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Old: String;
begin
  Result := '';
  Old := OldProduct;
  if (Old <> '') and (SuppressibleMsgBox(CustomMessage('OldVersion'), mbConfirmation, MB_YESNO, IDYES) = IDYES) then
  begin
    Run(ExpandConstant('{sys}\taskkill.exe'), '/F /IM WebsiteAndAppBlocker.exe');
    Run(ExpandConstant('{sys}\msiexec.exe'), '/x ' + Old + ' /qb /norestart');
  end;
  StopEverything;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Path: String;
begin
  if CurStep <> ssPostInstall then Exit;
  Path := '"\"' + ExpandConstant('{app}\Locker.Service.exe') + '\""';
  Sc('create {#Service} binPath= ' + Path + ' start= auto DisplayName= "Website and App Blocker"');
  Sc('config {#Service} binPath= ' + Path + ' start= auto');
  Sc('description {#Service} "Blocks the chosen websites and apps during locked hours."');
  Sc('failure {#Service} reset= 86400 actions= restart/2000/restart/5000/restart/30000');
  if Sc('start {#Service}') <> 0 then
    SuppressibleMsgBox(CustomMessage('ServiceFailed'), mbError, MB_OK, IDOK);
end;

{ Removing the program is no shortcut out of a strict lock. The way out stays the same: the wait, then the sentence. }
function InitializeUninstall: Boolean;
begin
  Result := Run(ExpandConstant('{app}\Locker.Service.exe'), '--held') <> 1;
  if not Result then SuppressibleMsgBox(CustomMessage('Held'), mbInformation, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usUninstall then Exit;
  StopEverything;
  Sc('delete {#Service}');
  Run(ExpandConstant('{app}\Locker.Service.exe'), '--cleanup');
end;
