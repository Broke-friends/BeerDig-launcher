param([string]$SdkRoot, [string]$Archive, [switch]$NetworkTest)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if(!$SdkRoot){
    $SdkRoot=Split-Path (Get-Command dotnet.exe).Source
    if(!(Test-Path "$SdkRoot/sdk")){
        $SdkRoot=(Get-ChildItem "$env:ProgramFiles/Unity/Hub/Editor/*/Editor/Data/DotNetSdk" -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
    }
}
$compiler=(Get-ChildItem "$SdkRoot/sdk/*/Roslyn/bincore/csc.dll" | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
if(!$compiler){throw 'Use -SdkRoot <path to .NET SDK root>'}
$fx="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319"
$work=Join-Path $PSScriptRoot 'dist'
New-Item $work -ItemType Directory -Force | Out-Null
if(!$Archive){
    $Archive="$work/syncthing-2.2.0.zip"
    if(!(Test-Path $Archive)){
        Invoke-WebRequest 'https://github.com/syncthing/syncthing/releases/download/v2.2.0/syncthing-windows-amd64-v2.2.0.zip' -OutFile $Archive
    }
}
if((Get-FileHash $Archive).Hash -ne 'B1D231DE3656F3F0160F0CAC88C6652DA8E568827971A7B418B2C07DE3184315'){throw 'Incorrect Syncthing package'}
Expand-Archive $Archive -Force -DestinationPath "$work/vendor"
$engine="$work/vendor/syncthing-windows-amd64-v2.2.0"
function New-BigDigBinary($name,$kind,$entry){
    $refs='mscorlib','System','System.Core','System.Xml','System.Xml.Linq','System.Drawing','System.Windows.Forms','System.Web.Extensions' | ForEach-Object {"/r:$fx/$_.dll"}
    & "$SdkRoot/dotnet.exe" $compiler /nologo /nostdlib /optimize+ /utf8output /target:$kind /out:$name $refs Release.cs Network.cs Theme.cs $entry
    if($LASTEXITCODE){throw 'Compilation failed'}
}
New-BigDigBinary "$work/BigDigLauncher.exe" winexe Window.cs
foreach($role in 'Launcher','Publisher'){
    $folder=if($role -eq 'Launcher'){'BigDigTester'}else{'Publisher'}
    $path=Join-Path $work $folder
    New-Item "$path/Engine" -ItemType Directory -Force | Out-Null
    $items=@("$folder/BigDig$role.exe","$folder/README.txt")
    Copy-Item "$work/BigDigLauncher.exe" "$path/BigDig$role.exe" -Force
    $instructions=if($role -eq 'Launcher'){'Tester.md'}else{'Publisher.md'}
    Copy-Item $instructions "$path/README.txt" -Force
    foreach($file in 'syncthing.exe','AUTHORS.txt','LICENSE.txt','README.txt'){
        Copy-Item "$engine/$file" "$path/Engine/$file" -Force
        $items+="$folder/Engine/$file"
    }
    # Never package a whole directory. A previous run may contain Storage and private keys.
    $run=Start-Process -FilePath "$path/BigDig$role.exe" -ArgumentList '--ui-test' -Wait -WindowStyle Hidden -PassThru
    if($run.ExitCode -or !(Test-Path "$path/preview.png")){throw "UI smoke test failed in $folder"}
    Push-Location $work
    try {
        tar.exe -acf "$folder.zip" @items
        if($LASTEXITCODE){throw 'Packaging failed'}
    } finally {Pop-Location}
}
if($NetworkTest){
    New-BigDigBinary "$work/Test.exe" exe Test.cs
    Push-Location $work
    try { & "$work/Test.exe" "$engine/syncthing.exe";if($LASTEXITCODE){throw 'Network test failed'} }
    finally {Pop-Location}
}