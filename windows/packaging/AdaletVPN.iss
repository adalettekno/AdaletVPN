#ifndef PayloadDir
  #error PayloadDir is required
#endif
#ifndef SetupOutputDir
  #error SetupOutputDir is required
#endif
#ifndef AppBuildVersion
  #error AppBuildVersion is required
#endif

[Setup]
AppId={{B07A9C53-DB85-4548-B76D-512122FC9D61}
AppName=AdaletVPN
AppVersion={#AppBuildVersion}
AppPublisher=Adalet Tekno
AppPublisherURL=https://adalettekno.com
DefaultDirName={autopf}\AdaletVPN
DefaultGroupName=AdaletVPN
AllowNoIcons=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
OutputDir={#SetupOutputDir}
OutputBaseFilename=AdaletVPN-{#AppBuildVersion}-Kurulum
SetupIconFile={#PayloadDir}\adaletvpn.ico
UninstallDisplayIcon={app}\AdaletVPN.exe
UninstallDisplayName=AdaletVPN
Compression=lzma2/ultra64
SolidCompression=yes
DiskSpanning=no
WizardStyle=modern
CloseApplications=no
RestartApplications=no
Uninstallable=yes
VersionInfoVersion={#AppBuildVersion}.0
VersionInfoDescription=AdaletVPN Windows Kurulumu

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "Masaüstü kısayolu oluştur"; GroupDescription: "Kısayollar:"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\AdaletVPN"; Filename: "{app}\AdaletVPN.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\AdaletVPN"; Filename: "{app}\AdaletVPN.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\AdaletVPN.exe"; Description: "AdaletVPN'i aç"; Flags: nowait postinstall skipifsilent runasoriginaluser unchecked

[Code]
procedure InitializeWizard;
begin
  WizardForm.WelcomeLabel2.Caption := 'AdaletVPN bilgisayarınıza kurulacak.' + #13#10 + #13#10 +
    'AKİS 64 bit kart sürücüsü ayrıca kurulu olmalıdır.' + #13#10 + #13#10 +
    'Kurulum paketi kişisel sicil, parola veya e-imza PIN kaydı içermez. Bu bilgisayarda daha önce kaydettiğiniz bilgiler Windows kasasında kalır.';
end;
