# Compile Bureau Net. C# : compilateur livré avec Windows. C++ : Visual Studio ou ses Build Tools.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force dist | Out-Null

# Icône de l'application : quatre tuiles bien rangées
Add-Type -AssemblyName System.Drawing
function New-Tile($g, $brush, [float]$x, [float]$y, [float]$w, [float]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $w - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $w - $d, $d, $d, 90, 90)
    $p.CloseFigure(); $g.FillPath($brush, $p)
}
$pngs = foreach ($s in 16, 20, 24, 32, 48, 256) {
    $b = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.PointF 0, 0), (New-Object Drawing.PointF $s, $s), ([Drawing.Color]::FromArgb(255, 20, 130, 220)), ([Drawing.Color]::FromArgb(255, 0, 78, 160))
    New-Tile $g $bg 0 0 ($s - 0.5) ($s * 0.2)
    $t = $s * 0.25; $a = $s * 0.2; $c = $s * 0.54
    $white = [Drawing.Brushes]::White; $soft = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 255, 200, 70))
    New-Tile $g $white $a $a $t ($s * 0.06); New-Tile $g $white $c $a $t ($s * 0.06)
    New-Tile $g $white $a $c $t ($s * 0.06); New-Tile $g $soft $c $c $t ($s * 0.06)
    $m = New-Object IO.MemoryStream; $b.Save($m, [Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $b.Dispose()
    [pscustomobject]@{ Size = $s; Data = $m.ToArray() }
}
$ico = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$pngs.Count); $off = 6 + 16 * $pngs.Count
foreach ($p in $pngs) {
    $w.Write([byte]($p.Size % 256)); $w.Write([byte]($p.Size % 256)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$p.Data.Length); $w.Write([uint32]$off); $off += $p.Data.Length
}
foreach ($p in $pngs) { $w.Write([byte[]]$p.Data) }
[IO.File]::WriteAllBytes("$PSScriptRoot\src\app.ico", $ico.ToArray())

# Si l'application est ouverte, Windows interdit d'écraser son fichier mais pas de le renommer
Get-ChildItem dist -Filter 'BureauNet.ancien*.exe' | Remove-Item -ErrorAction SilentlyContinue
if (Test-Path dist/BureauNet.exe) {
    try { Remove-Item dist/BureauNet.exe -ErrorAction Stop } catch { Rename-Item dist/BureauNet.exe "BureauNet.ancien-$(Get-Date -Format HHmmss).exe" }
}

# Programme d'arrière-plan, embarqué dans l'application
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = if (Test-Path $vswhere) { & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath }
if (-not $vs) { throw 'Visual Studio Build Tools (C++) est nécessaire : https://visualstudio.microsoft.com/downloads/' }
$version = [regex]::Match((Get-Content src\Program.cs -Raw), 'AssemblyVersion\("([\d.]+)"\)').Groups[1].Value
New-Item -ItemType Directory -Force dist\obj | Out-Null
$cmd = "call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul 2>nul && cd tray && rc /nologo /dVERSION_COMMAS=$($version.Replace('.', ',')) /fo ..\dist\obj\tray.res tray.rc && " +
    'cl /nologo /utf-8 /std:c++17 /O1 /GL /MT /W4 /DUNICODE tray.cpp /Fo..\dist\obj\ /Fe..\dist\obj\BureauNetTray.exe ..\dist\obj\tray.res ' +
    '/link /SUBSYSTEM:WINDOWS /MANIFEST:EMBED /MANIFESTUAC:NO /MANIFESTINPUT:..\src\app.manifest user32.lib gdi32.lib shell32.lib ole32.lib oleaut32.lib shlwapi.lib uuid.lib'
[IO.File]::WriteAllText("$PSScriptRoot\dist\obj\build.cmd", "@$cmd`r`n")
& "$env:ComSpec" /c dist\obj\build.cmd
if ($LASTEXITCODE -ne 0) { throw "La compilation de l'arrière-plan a échoué." }

$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /codepage:65001 /optimize+ /nowarn:0649,0169 /target:winexe /platform:x64 "/lib:$fw\WPF" `
    /r:PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Web.Extensions.dll,System.Windows.Forms.dll,System.Drawing.dll `
    /win32icon:src\app.ico /win32manifest:src\app.manifest "/resource:src\ui.xaml,ui.xaml" "/resource:dist\obj\BureauNetTray.exe,BureauNetTray.exe" /out:dist\BureauNet.exe src\*.cs
if ($LASTEXITCODE -ne 0) { throw 'La compilation a échoué.' }

# Installateur : mêmes sources, avec l'application embarquée
& "$fw\csc.exe" /nologo /codepage:65001 /optimize+ /nowarn:0649,0169 /target:winexe /platform:x64 "/lib:$fw\WPF" /main:BureauNet.SetupProgram `
    /r:PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Web.Extensions.dll,System.Windows.Forms.dll,System.Drawing.dll `
    /win32icon:src\app.ico /win32manifest:src\app.manifest "/resource:src\ui.xaml,ui.xaml" "/resource:dist\BureauNet.exe,BureauNet.exe" /out:dist\BureauNet-Setup.exe src\*.cs setup\Setup.cs
if ($LASTEXITCODE -ne 0) { throw "La compilation de l'installateur a échoué." }

# Empreintes lues par la mise à jour automatique
$sums = foreach ($f in 'BureauNet.exe', 'BureauNet-Setup.exe') { "$((Get-FileHash "dist\$f" -Algorithm SHA256).Hash.ToLower())  $f" }
[IO.File]::WriteAllText("$PSScriptRoot\dist\SHA256SUMS.txt", ($sums -join "`n") + "`n")
"OK : dist\BureauNet.exe ($([math]::Round((Get-Item dist\BureauNet.exe).Length / 1KB)) Ko)"
