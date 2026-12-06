#define AppName    "Win TV Client"
#define AppVersion "0.1.1"
#define AppPublisher "Oskar Agustsson"
#define AppURL     "https://github.com/sillkongen/win-tv-client"
#define PublishDir "..\WinTvClient\bin\Release\net11.0-windows\win-x64\publish"

[Setup]
AppId={{3FD8C2FB-D5E0-42F5-8B1C-192DFEFC8148}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppUpdatesURL={#AppURL}/releases
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
LicenseFile=..\installer\COMBINED_LICENSES.txt
OutputDir=..\dist
OutputBaseFilename=WinTvClient-{#AppVersion}-win-x64-setup
SetupIconFile=..\WinTvClient\assets\Icon.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayIcon={app}\WinTvClient.exe
UninstallDisplayName={#AppName}
VersionInfoVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Installer

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[Files]
; Main executable
Source: "{#PublishDir}\WinTvClient.exe";              DestDir: "{app}"; Flags: ignoreversion
; mpv shared library (LGPL 2.1+) — https://github.com/mpv-player/mpv
Source: "{#PublishDir}\mpv-2.dll";                    DestDir: "{app}"; Flags: ignoreversion
; WPF native runtime components
Source: "{#PublishDir}\DirectWriteForwarder.dll";      DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\D3DCompiler_47_cor3.dll";      DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\ijwhost.dll";                  DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\PenImc_cor3.dll";              DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\PresentationNative_cor3.dll";  DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\vcruntime140_cor3.dll";        DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\wpfgfx_cor3.dll";              DestDir: "{app}"; Flags: ignoreversion
; License and third-party notices
Source: "..\LICENSE";                                 DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.txt";                 DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}";           Filename: "{app}\WinTvClient.exe"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{userdesktop}\{#AppName}";     Filename: "{app}\WinTvClient.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\WinTvClient.exe"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent
