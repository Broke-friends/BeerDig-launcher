param([string]$SdkRoot, [string]$Archive, [string]$Team, [string]$Version, [switch]$NetworkTest)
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
# Build a Windows application icon from the game's UI logo.
Add-Type -AssemblyName System.Drawing
$logo=[System.Drawing.Image]::FromFile("$PSScriptRoot/Art/Logo.png")
$bmp=[System.Drawing.Bitmap]::new(256,256)
$graphics=[System.Drawing.Graphics]::FromImage($bmp)
$graphics.InterpolationMode=[System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$graphics.DrawImage($logo,15,0,226,256)
$buffer=[IO.MemoryStream]::new()
$bmp.Save($buffer,[System.Drawing.Imaging.ImageFormat]::Png)
$writer=[IO.BinaryWriter]::new([IO.File]::Create("$work/BigDig.ico"))
try {
    $writer.Write([byte[]](0,0,1,0,1,0,0,0,0,0,1,0,32,0))
    $writer.Write([int]$buffer.Length)
    $writer.Write([int]22)
    $writer.Write($buffer.ToArray())
} finally {$writer.Dispose();$buffer.Dispose();$graphics.Dispose();$bmp.Dispose();$logo.Dispose()}
# The release workflow chooses the number itself, the source file stays unchanged.
$release='Release.cs'
if($Version){
    if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'Use -Version 1.2.3'}
    $release="$work/Release.cs"
    $text=[IO.File]::ReadAllText("$PSScriptRoot/Release.cs")
    [IO.File]::WriteAllText($release,[regex]::Replace($text,'AppVersion="[^"]*"',"AppVersion=`"$Version`""),[Text.UTF8Encoding]::new($true))
}
function New-BigDigBinary($name,$kind,$entry,$main){
    $refs='mscorlib','System','System.Core','System.Xml','System.Xml.Linq','System.Drawing','System.Windows.Forms','System.Web.Extensions','System.IO.Compression','System.IO.Compression.FileSystem' | ForEach-Object {"/r:$fx/$_.dll"}
    & "$SdkRoot/dotnet.exe" $compiler /nologo /nowarn:CS0649 /win32icon:"$work/BigDig.ico" /nostdlib /optimize+ /utf8output /target:$kind /main:$main /out:$name $refs $release Network.cs Route.cs Theme.cs Team.cs Transfers.cs Delta.cs Update.cs Branches.cs Groups.cs Lang.cs $entry /resource:Art/Logo.png,Logo.png /resource:Art/Valley.png,Valley.png
    if($LASTEXITCODE){throw 'Compilation failed'}
}
$folder='BigDigLauncher'
$path=Join-Path $work $folder
New-Item "$path/Engine" -ItemType Directory -Force | Out-Null
New-BigDigBinary "$path/BigDigLauncher.exe" winexe Window.cs BigDig.Window
$guides="ENGLISH TEXT IS BELOW`r`n`r`n"+[IO.File]::ReadAllText("$PSScriptRoot/Guide.ru.md")+"`r`n`r`n"+[IO.File]::ReadAllText("$PSScriptRoot/Guide.md")
[IO.File]::WriteAllText("$path/README.txt",$guides,[Text.UTF8Encoding]::new($true))
$items=@("$folder/BigDigLauncher.exe","$folder/README.txt")
foreach($file in 'syncthing.exe','AUTHORS.txt','LICENSE.txt','README.txt'){
    Copy-Item "$engine/$file" "$path/Engine/$file" -Force
    $items+="$folder/Engine/$file"
}
# One program for everybody. Check the pages and the tabs of each role.
foreach($page in 'player ru','player en','editor ru','editor en','owner ru','owner en'){
    $role,$language=$page -split ' '
    Remove-Item "$path/error.txt" -ErrorAction SilentlyContinue
    $run=Start-Process -FilePath "$path/BigDigLauncher.exe" -ArgumentList '--ui-test',$role,$language -Wait -WindowStyle Hidden -PassThru
    if($run.ExitCode -or !(Test-Path "$path/$role-$language-play.png")){throw "UI test failed for $page. $(Get-Content "$path/error.txt" -Raw)"}
}
# Never package a whole directory. A previous run may contain Storage and private keys.
if($Team){Copy-Item $Team "$path/team.txt" -Force;$items+="$folder/team.txt"}
Push-Location $work
try {
    Remove-Item "$folder.zip" -ErrorAction SilentlyContinue
    & "$env:SystemRoot/System32/tar.exe" -acf "$folder.zip" @items
    if($LASTEXITCODE){throw 'Packaging failed'}
} finally {Pop-Location}
if($NetworkTest){
    New-BigDigBinary "$work/Test.exe" exe Window.cs,Test.cs BigDig.Check
    # The parts use different ports and folders, so they run together, half of them at a time for a small computer.
    $parts='live','branches','access','terms','window','desk','progress','upload','update','ghost','ghost-old','cancel','cancel-ui','download','delta','resume','detour'
    function Start-Part($part){
        $job=Start-Process -FilePath "$work/Test.exe" -ArgumentList "`"$engine/syncthing.exe`"",$part -WorkingDirectory $work -WindowStyle Hidden -PassThru -RedirectStandardOutput "$work/$part.txt"
        $null=$job.Handle
        $job
    }
    $jobs=@()
    for($i=0;$i -lt $parts.Count;$i+=6){
        $wave=@($parts[$i..[Math]::Min($i+5,$parts.Count-1)] | ForEach-Object {Start-Part $_})
        $wave | Wait-Process
        $jobs+=$wave
    }
    for($i=0;$i -lt $parts.Count;$i++){
        "--- $($parts[$i])";Get-Content "$work/$($parts[$i]).txt" -Encoding UTF8
        # On one busy computer an answer may arrive before the engine has added its own folder. The engine then reconnects.
        # Only this failure gets a second try, alone and without the load of the other parts.
        if($jobs[$i].ExitCode -and (Select-String "$work/$($parts[$i]).txt" -Pattern 'Exception: no connection was lost' -SimpleMatch -Quiet)){
            $jobs[$i]=Start-Part $parts[$i];$jobs[$i] | Wait-Process
            "--- $($parts[$i]), second try";Get-Content "$work/$($parts[$i]).txt" -Encoding UTF8
        }
    }
    if($jobs | Where-Object ExitCode -ne 0){throw 'Network test failed'}
    # The program started by the update test opens its pages after the test has ended.
    $player="$work/$(Get-Content "$work/update.txt" -TotalCount 1)/player"
    for($i=0;$i -lt 40 -and !(Test-Path "$player/player-play.png");$i++){Start-Sleep -Milliseconds 500}
    if(!(Test-Path "$player/player-play.png") -or (Test-Path "$player/BigDigLauncher.exe.old") -or (Test-Path "$player/error.txt")){throw 'The updated launcher did not start'}
    'OK the updated launcher started and removed the old file'
}
