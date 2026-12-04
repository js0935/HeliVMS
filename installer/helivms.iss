; HeliVMS installer (Inno Setup 6).
;
; Packages the SELF-CONTAINED publish output (scripts/publish-desktop.ps1):
; the .NET 10 Desktop Runtime, ASP.NET Core (built-in web console) and the
; bundled ffmpeg\ folder all travel inside - the target machine installs
; nothing else. Build it with scripts/build-installer.ps1, never by hand:
; the wrapper locates ISCC, extracts the version from Directory.Build.props
; and runs publish first so the payload is fresh.

#define AppName "HeliVMS"
#define AppPublisher "禾秝軟體開發團隊"
#define Root ".."
#ifndef AppVersion
#define AppVersion "0.1.0"
#endif

[Setup]
AppId={{6E7A2C90-8B4E-4B7D-9A2F-1C3D5E7F9A11}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
; 資料根目錄是 C:\HeliVMSData（或 %LOCALAPPDATA% 降級），不在安裝資料夾內——
; 解除安裝只刪程式，錄影與索引永不動。
AppComments=Smart 32-channel NVR/VMS. Data lives in C:\HeliVMSData and survives uninstall.
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\HeliVMS.App.exe
; MIT（本程式）＋隨包 GPL ffmpeg（ffmpeg\ 內含 NOTICE 與授權檔）。
LicenseFile={#Root}\LICENSE
OutputDir={#Root}\publish\Setup
OutputBaseFilename=HeliVMS-Setup-{#AppVersion}
SetupIconFile={#Root}\Assets\app.ico
; 預設裝給目前使用者（%LOCALAPPDATA%\Programs，不需要管理權）——安裝精靈不再詢問
; 「給我或所有使用者」。要每機安裝時用命令列 /ALLUSERS（此時才會要 UAC），
; 沒有 dialog 是刻意的：精靈裡一多這個問題，操作員就會多一次選錯的機會。
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
Compression=lzma2/max
SolidCompression=yes
SetupLogging=yes
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
; 整份自包含輸出（含 .NET Runtime、ASP.NET Core 與隨包的 ffmpeg\）。
Source: "{#Root}\publish\HeliVMS\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\HeliVMS.App.exe"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\HeliVMS.App.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop icon"; GroupDescription: "Additional icons:"; Flags: checkedonce

[Run]
; Web 主控台的 Kestrel 埠（web.port 預設 5080）：放行 TCP 入站，遠端才開得到網頁。
; 預設的使用者層級安裝沒有管理權，這一步會跳過（本機開 localhost 不需要它）；
; /ALLUSERS 安裝才會建立。遠端要開網頁而裝的是使用者層級時，請手動放行或改用 /ALLUSERS。
; 只在每機安裝（有管理權）時做；埠之後在設定中心改的話規則要自己跟著改。
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""HeliVMS Web Console (TCP 5080)"" dir=in action=allow protocol=TCP localport=5080"; Flags: runhidden; Check: IsAdminInstallMode
; WS-Discovery（ONVIF 設備搜尋）：多播 Probe 送出後，攝影機的回應會以 UDP 3702 回來；
; 沒有這條規則時 Windows 防火牆常常吞掉回應，精靈的「搜尋」永遠是空的，
; 操作員只好逐台打 IP——正是這條規則要避免的。
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""HeliVMS ONVIF Discovery (UDP 3702)"" dir=in action=allow protocol=UDP localport=3702"; Flags: runhidden; Check: IsAdminInstallMode
; QCC 相容層（NEMO／回放／即時影像）的埠（qctek.compat.port 預設 5170）：沒有這條規則時
; 遠端 CMS 連得到 Web 卻連不到相容層——實測 2026-12-05：192.168.1.153 的 80/443 開、
; 5170 也通（有手動規則），5171 逾時。埠之後在設定中心改的話規則要自己跟著改。
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""HeliVMS QCC Compat (TCP 5170)"" dir=in action=allow protocol=TCP localport=5170"; Flags: runhidden; Check: IsAdminInstallMode
; 內建 TightVNC（GPL）供 QCC 遠端主機連線。隨安裝包部署；安裝失敗不阻斷 HeliVMS。
; 使用隨包解開的 TightVNC 檔案安裝/設定服務（5555、防火牆、允許連線），避免 msiexec 靜默安裝卡住。
; 安裝程式預設要求管理員權限（雙擊會跳 UAC），確保服務/登錄/防火牆可正確設定。
Filename: "{app}\HeliVMS.App.exe"; Parameters: "--configure-vnc"; StatusMsg: "Configuring TightVNC for remote desktop..."; Flags: runhidden waituntilterminated; Check: ShouldConfigureTightVnc
Filename: "{app}\HeliVMS.App.exe"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""HeliVMS Web Console (TCP 5080)"""; Flags: runhidden; RunOnceId: "DelFirewall"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""HeliVMS ONVIF Discovery (UDP 3702)"""; Flags: runhidden; RunOnceId: "DelDiscoveryRule"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""HeliVMS QCC Compat (TCP 5170)"""; Flags: runhidden; RunOnceId: "DelQccRule"


[Code]
function TightVncInstalled: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SOFTWARE\TightVNC\Server')
    or RegKeyExists(HKLM, 'SOFTWARE\WOW6432Node\TightVNC\Server')
    or RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\tvnserver');
end;

function TightVncHasPassword: Boolean;
var
  V: String;
begin
  Result := RegQueryStringValue(HKLM, 'SOFTWARE\TightVNC\Server', 'Password', V) and (V <> '');
  if not Result then
    Result := RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\TightVNC\Server', 'Password', V) and (V <> '');
end;

function ShouldInstallTightVnc: Boolean;
begin
  Result := IsAdminInstallMode and (not TightVncInstalled);
end;

function ShouldConfigureTightVnc: Boolean;
begin
  Result := IsAdminInstallMode;
end;

function GetTightVncInstallArgs(Param: String): String;
var
  MsiPath: String;
begin
  MsiPath := ExpandConstant('{app}\Vnc\tightvnc-2.8.23-gpl-setup-64bit.msi');
  // MSI fallback does not set plaintext VNC password. Post-install --configure-vnc writes
  // QC-compatible TightVNC registry password bytes (REA evidence from QC InstallService.exe).
  Result := '/i "' + MsiPath + '" /quiet /norestart ' +
    'ADDLOCAL=Server SERVER_REGISTER_AS_SERVICE=1 SERVER_ADD_FIREWALL_EXCEPTION=1 ' +
    'SET_RFBPORT=1 VALUE_OF_RFBPORT=5555 ' +
    'SET_USEVNCAUTHENTICATION=1 VALUE_OF_USEVNCAUTHENTICATION=1 ' +
    'SET_ALLOWLOOPBACK=1 VALUE_OF_ALLOWLOOPBACK=1 ' +
    'SET_LOOPBACKONLY=1 VALUE_OF_LOOPBACKONLY=0';
end;
