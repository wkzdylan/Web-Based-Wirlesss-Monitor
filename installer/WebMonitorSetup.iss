[Setup]
AppId={{D25D0E4C-3B7B-4DA8-8F05-55C0E3B7A6B6}
AppName=WebMonitor
AppVersion=1.1.0
AppPublisher=WebMonitor
DefaultDirName={autopf}\WebMonitor
DefaultGroupName=WebMonitor
DisableProgramGroupPage=yes
PrivilegesRequired=admin
OutputBaseFilename=WebMonitorSetup
OutputDir=..\dist\Installer
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "..\dist\WebMonitor\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "assets\config.json"; DestDir: "{commonappdata}\WebMonitor"; DestName: "config.json"; Flags: onlyifdoesntexist uninsneveruninstall

[Icons]
Name: "{group}\WebMonitor"; Filename: "{app}\WebMonitor.Gui.exe"
Name: "{group}\WebMonitor Desktop Client"; Filename: "{app}\WebMonitor.DesktopClient.exe"
Name: "{autodesktop}\WebMonitor"; Filename: "{app}\WebMonitor.Gui.exe"; Tasks: desktopicon
Name: "{autodesktop}\WebMonitor Desktop Client"; Filename: "{app}\WebMonitor.DesktopClient.exe"; Tasks: desktopclienticon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "desktopclienticon"; Description: "Create a desktop shortcut for the desktop client"; Flags: unchecked

[Run]
Filename: "{cmd}"; Parameters: "/c netsh advfirewall firewall add rule name=""WebMonitor"" dir=in action=allow protocol=TCP localport=8080 >nul 2>&1"; Flags: runhidden; Check: FirewallRuleCheck
Filename: "{app}\WebMonitor.Gui.exe"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/c netsh advfirewall firewall delete rule name=""WebMonitor"" >nul 2>&1"; Flags: runhidden; RunOnceId: "RemoveWebMonitorFirewallRule"

[Code]
function FirewallRuleCheck(): Boolean;
begin
  Result := True;
end;
