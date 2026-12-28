; Inno Setup script for Chowme — native 3D model viewer for Windows 10/11 x64.
; Build the payload first:  dotnet publish src/Chowme/Chowme.csproj -c Release -r win-x64 --self-contained true -o build/publish
; Then compile this script:  ISCC.exe installer\Chowme.iss

#define MyAppName "Chowme 3D"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Chowme"
#define MyAppExeName "Chowme.exe"
#define SourceDir "..\build\publish"
#define OutputDir "..\build"

[Setup]
AppId={{A6E0C7D2-3B5F-4C1E-9A7D-2F8B6C4D1E90}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} Setup
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=Chowme-Setup-{#MyAppVersion}
SetupIconFile=..\src\Chowme\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ChangesAssociations=yes
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes
UsePreviousAppDir=yes

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[CustomMessages]
spanish.AppDesc=Chowme 3D es un visor nativo de modelos 3D para Windows. Abre archivos FBX, OBJ, GLB/glTF, VRM, PMX, STL, PLY, DAE, 3DS, 3MF, USD/USDZ, MD2/MD3/MD5, VRML y X.
english.AppDesc=Chowme 3D is a native 3D model viewer for Windows. It opens FBX, OBJ, GLB/glTF, VRM, PMX, STL, PLY, DAE, 3DS, 3MF, USD/USDZ, MD2/MD3/MD5, VRML and X files.
japanese.AppDesc=Chowme 3D は Windows 向けのネイティブ 3D モデルビューアーです。FBX、OBJ、GLB/glTF、VRM、PMX、STL、PLY、DAE、3DS、3MF、USD/USDZ、MD2/MD3/MD5、VRML、X ファイルを開けます。
spanish.Type_fbx=Modelo 3D FBX (Chowme 3D)
english.Type_fbx=FBX 3D model (Chowme 3D)
japanese.Type_fbx=FBX 3D モデル (Chowme 3D)
spanish.Type_glb=Modelo 3D glTF binario (Chowme 3D)
english.Type_glb=glTF binary 3D model (Chowme 3D)
japanese.Type_glb=glTF バイナリ 3D モデル (Chowme 3D)
spanish.Type_gltf=Modelo 3D glTF (Chowme 3D)
english.Type_gltf=glTF 3D model (Chowme 3D)
japanese.Type_gltf=glTF 3D モデル (Chowme 3D)
spanish.Type_vrm=Avatar VRM (Chowme 3D)
english.Type_vrm=VRM avatar (Chowme 3D)
japanese.Type_vrm=VRM アバター (Chowme 3D)
spanish.Type_pmx=Modelo 3D MikuMikuDance PMX (Chowme 3D)
english.Type_pmx=MikuMikuDance PMX 3D model (Chowme 3D)
japanese.Type_pmx=MikuMikuDance PMX 3D モデル (Chowme 3D)
spanish.Type_obj=Modelo 3D Wavefront OBJ (Chowme 3D)
english.Type_obj=Wavefront OBJ 3D model (Chowme 3D)
japanese.Type_obj=Wavefront OBJ 3D モデル (Chowme 3D)
spanish.Type_stl=Modelo 3D STL (Chowme 3D)
english.Type_stl=STL 3D model (Chowme 3D)
japanese.Type_stl=STL 3D モデル (Chowme 3D)
spanish.Type_ply=Modelo 3D PLY (Chowme 3D)
english.Type_ply=PLY 3D model (Chowme 3D)
japanese.Type_ply=PLY 3D モデル (Chowme 3D)
spanish.Type_dae=Modelo 3D Collada (Chowme 3D)
english.Type_dae=Collada 3D model (Chowme 3D)
japanese.Type_dae=Collada 3D モデル (Chowme 3D)
spanish.Type_3ds=Modelo 3D 3D Studio (Chowme 3D)
english.Type_3ds=3D Studio 3D model (Chowme 3D)
japanese.Type_3ds=3D Studio 3D モデル (Chowme 3D)
spanish.Type_3mf=Modelo 3D 3MF (Chowme 3D)
english.Type_3mf=3MF 3D model (Chowme 3D)
japanese.Type_3mf=3MF 3D モデル (Chowme 3D)
spanish.Type_usd=Modelo 3D OpenUSD (Chowme 3D)
english.Type_usd=OpenUSD 3D model (Chowme 3D)
japanese.Type_usd=OpenUSD 3D モデル (Chowme 3D)
spanish.Type_usda=Modelo 3D OpenUSD ASCII (Chowme 3D)
english.Type_usda=OpenUSD ASCII 3D model (Chowme 3D)
japanese.Type_usda=OpenUSD ASCII 3D モデル (Chowme 3D)
spanish.Type_usdc=Modelo 3D OpenUSD binario (Chowme 3D)
english.Type_usdc=OpenUSD binary 3D model (Chowme 3D)
japanese.Type_usdc=OpenUSD バイナリ 3D モデル (Chowme 3D)
spanish.Type_usdz=Modelo 3D USDZ (Chowme 3D)
english.Type_usdz=USDZ 3D model (Chowme 3D)
japanese.Type_usdz=USDZ 3D モデル (Chowme 3D)
spanish.Type_md2=Modelo 3D Quake II MD2 (Chowme 3D)
english.Type_md2=Quake II MD2 3D model (Chowme 3D)
japanese.Type_md2=Quake II MD2 3D モデル (Chowme 3D)
spanish.Type_md3=Modelo 3D Quake III MD3 (Chowme 3D)
english.Type_md3=Quake III MD3 3D model (Chowme 3D)
japanese.Type_md3=Quake III MD3 3D モデル (Chowme 3D)
spanish.Type_md5mesh=Modelo 3D Doom 3 MD5 (Chowme 3D)
english.Type_md5mesh=Doom 3 MD5 3D model (Chowme 3D)
japanese.Type_md5mesh=Doom 3 MD5 3D モデル (Chowme 3D)
spanish.Type_wrl=Modelo 3D VRML (Chowme 3D)
english.Type_wrl=VRML 3D model (Chowme 3D)
japanese.Type_wrl=VRML 3D モデル (Chowme 3D)
spanish.Type_vrml=Modelo 3D VRML (Chowme 3D)
english.Type_vrml=VRML 3D model (Chowme 3D)
japanese.Type_vrml=VRML 3D モデル (Chowme 3D)
spanish.Type_x=Modelo 3D DirectX X (Chowme 3D)
english.Type_x=DirectX X 3D model (Chowme 3D)
japanese.Type_x=DirectX X 3D モデル (Chowme 3D)
spanish.OpenWith=Chowme 3D: visor nativo de modelos 3D
english.OpenWith=Chowme 3D: native 3D model viewer
japanese.OpenWith=Chowme 3D: ネイティブ 3D モデルビューアー

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Chowme 3D"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Comment: "{cm:OpenWith}"
Name: "{userdesktop}\Chowme 3D"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon; Comment: "{cm:OpenWith}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[Registry]
; ---- Application registration (per user, so no administrator rights are needed) ----
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#MyAppExeName}"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#MyAppExeName}"; ValueType: string; ValueName: "Path"; ValueData: "{app}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Chowme"; ValueData: "Software\Chowme\Capabilities"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Chowme\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Chowme 3D"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Chowme\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "{cm:AppDesc}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "Chowme 3D"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

; ---- FBX ----
Root: HKCU; Subkey: "Software\Classes\.fbx"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.fbx"
Root: HKCU; Subkey: "Software\Classes\.fbx\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.fbx"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.fbx"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_fbx}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.fbx\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.fbx\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".fbx"; ValueData: "Chowme.Model.fbx"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".fbx"; ValueData: ""

; ---- GLB / GLTF ----
Root: HKCU; Subkey: "Software\Classes\.glb"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.glb"
Root: HKCU; Subkey: "Software\Classes\.glb\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.glb"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.glb"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_glb}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.glb\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.glb\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".glb"; ValueData: "Chowme.Model.glb"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".glb"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.gltf"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.gltf"
Root: HKCU; Subkey: "Software\Classes\.gltf\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.gltf"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.gltf"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_gltf}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.gltf\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.gltf\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".gltf"; ValueData: "Chowme.Model.gltf"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".gltf"; ValueData: ""

; ---- VRM ----
Root: HKCU; Subkey: "Software\Classes\.vrm"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.vrm"
Root: HKCU; Subkey: "Software\Classes\.vrm\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.vrm"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.vrm"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_vrm}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.vrm\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.vrm\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".vrm"; ValueData: "Chowme.Model.vrm"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".vrm"; ValueData: ""

; ---- PMX ----
Root: HKCU; Subkey: "Software\Classes\.pmx"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.pmx"
Root: HKCU; Subkey: "Software\Classes\.pmx\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.pmx"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.pmx"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_pmx}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.pmx\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.pmx\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".pmx"; ValueData: "Chowme.Model.pmx"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".pmx"; ValueData: ""

; ---- OBJ ----
Root: HKCU; Subkey: "Software\Classes\.obj"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.obj"
Root: HKCU; Subkey: "Software\Classes\.obj\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.obj"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.obj"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_obj}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.obj\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.obj\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".obj"; ValueData: "Chowme.Model.obj"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".obj"; ValueData: ""

; ---- STL ----
Root: HKCU; Subkey: "Software\Classes\.stl"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.stl"
Root: HKCU; Subkey: "Software\Classes\.stl\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.stl"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.stl"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_stl}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.stl\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.stl\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".stl"; ValueData: "Chowme.Model.stl"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".stl"; ValueData: ""

; ---- PLY ----
Root: HKCU; Subkey: "Software\Classes\.ply"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.ply"
Root: HKCU; Subkey: "Software\Classes\.ply\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.ply"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.ply"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_ply}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.ply\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.ply\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".ply"; ValueData: "Chowme.Model.ply"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".ply"; ValueData: ""

; ---- Collada DAE ----
Root: HKCU; Subkey: "Software\Classes\.dae"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.dae"
Root: HKCU; Subkey: "Software\Classes\.dae\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.dae"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.dae"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_dae}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.dae\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.dae\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".dae"; ValueData: "Chowme.Model.dae"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".dae"; ValueData: ""

; ---- 3DS ----
Root: HKCU; Subkey: "Software\Classes\.3ds"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.3ds"
Root: HKCU; Subkey: "Software\Classes\.3ds\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.3ds"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.3ds"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_3ds}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.3ds\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.3ds\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".3ds"; ValueData: "Chowme.Model.3ds"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".3ds"; ValueData: ""

; ---- 3MF ----
Root: HKCU; Subkey: "Software\Classes\.3mf"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.3mf"
Root: HKCU; Subkey: "Software\Classes\.3mf\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.3mf"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.3mf"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_3mf}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.3mf\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.3mf\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".3mf"; ValueData: "Chowme.Model.3mf"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".3mf"; ValueData: ""

; ---- OpenUSD: USD, USDA, USDC ----
Root: HKCU; Subkey: "Software\Classes\.usd"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.usd"
Root: HKCU; Subkey: "Software\Classes\.usd\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.usd"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usd"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_usd}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usd\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usd\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".usd"; ValueData: "Chowme.Model.usd"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".usd"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.usda"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.usda"
Root: HKCU; Subkey: "Software\Classes\.usda\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.usda"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usda"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_usda}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usda\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usda\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".usda"; ValueData: "Chowme.Model.usda"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".usda"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.usdc"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.usdc"
Root: HKCU; Subkey: "Software\Classes\.usdc\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.usdc"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usdc"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_usdc}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usdc\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usdc\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".usdc"; ValueData: "Chowme.Model.usdc"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".usdc"; ValueData: ""

; ---- USDZ ----
Root: HKCU; Subkey: "Software\Classes\.usdz"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.usdz"
Root: HKCU; Subkey: "Software\Classes\.usdz\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.usdz"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usdz"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_usdz}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usdz\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.usdz\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".usdz"; ValueData: "Chowme.Model.usdz"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".usdz"; ValueData: ""

; ---- Quake: MD2, MD3, MD5 ----
Root: HKCU; Subkey: "Software\Classes\.md2"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.md2"
Root: HKCU; Subkey: "Software\Classes\.md2\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.md2"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.md2"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_md2}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.md2\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.md2\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".md2"; ValueData: "Chowme.Model.md2"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".md2"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.md3"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.md3"
Root: HKCU; Subkey: "Software\Classes\.md3\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.md3"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.md3"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_md3}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.md3\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.md3\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".md3"; ValueData: "Chowme.Model.md3"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".md3"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.md5mesh"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.md5mesh"
Root: HKCU; Subkey: "Software\Classes\.md5mesh\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.md5mesh"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.md5mesh"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_md5mesh}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.md5mesh\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.md5mesh\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".md5mesh"; ValueData: "Chowme.Model.md5mesh"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".md5mesh"; ValueData: ""

; ---- VRML: WRL, VRML ----
Root: HKCU; Subkey: "Software\Classes\.wrl"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.wrl"
Root: HKCU; Subkey: "Software\Classes\.wrl\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.wrl"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.wrl"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_wrl}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.wrl\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.wrl\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".wrl"; ValueData: "Chowme.Model.wrl"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".wrl"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\.vrml"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.vrml"
Root: HKCU; Subkey: "Software\Classes\.vrml\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.vrml"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.vrml"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_vrml}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.vrml\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.vrml\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".vrml"; ValueData: "Chowme.Model.vrml"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".vrml"; ValueData: ""

; ---- DirectX X ----
Root: HKCU; Subkey: "Software\Classes\.x"; ValueType: string; ValueName: ""; ValueData: "Chowme.Model.x"
Root: HKCU; Subkey: "Software\Classes\.x\OpenWithProgids"; ValueType: none; ValueName: "Chowme.Model.x"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.x"; ValueType: string; ValueName: ""; ValueData: "{cm:Type_x}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.x\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Chowme.Model.x\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Chowme\Capabilities\FileAssociations"; ValueType: string; ValueName: ".x"; ValueData: "Chowme.Model.x"
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".x"; ValueData: ""

[Code]
// On uninstall, only remove the default handler for a format when it still points to Chowme.
// This never clobbers an association that the user or another application set later.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Exts: array[0..20] of String;
  I: Integer;
  Key, ProgId, Current: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    Exts[0] := '.fbx';  Exts[1] := '.glb';  Exts[2] := '.gltf'; Exts[3] := '.obj';
    Exts[4] := '.stl';  Exts[5] := '.ply';  Exts[6] := '.dae';  Exts[7] := '.3ds';
    Exts[8] := '.3mf';  Exts[9] := '.usd';  Exts[10] := '.usda'; Exts[11] := '.usdc';
    Exts[12] := '.usdz'; Exts[13] := '.md2'; Exts[14] := '.md3'; Exts[15] := '.md5mesh';
    Exts[16] := '.wrl'; Exts[17] := '.vrml'; Exts[18] := '.x'; Exts[19] := '.vrm'; Exts[20] := '.pmx';
    for I := 0 to 20 do
    begin
      Key := 'Software\Classes\' + Exts[I];
      ProgId := 'Chowme.Model' + Exts[I];
      if RegQueryStringValue(HKCU, Key, '', Current) and (CompareText(Current, ProgId) = 0) then
        RegDeleteValue(HKCU, Key, '');
    end;
  end;
end;
