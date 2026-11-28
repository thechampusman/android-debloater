# Builds dist\Debloater.exe using the C# compiler that ships with Windows (.NET Framework 4.x).
# No Visual Studio or .NET SDK needed.

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location $root

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe (.NET Framework 4) not found' }

$dex = Join-Path $root 'helper\applister.jar'
if (-not (Test-Path $dex)) { throw 'helper\applister.jar is missing - run build-helper.ps1 first (needs a JDK).' }

# ------------------------------------------------------------------ app icon
$ico = Join-Path $root 'assets\app.ico'
if (-not (Test-Path $ico)) {
    Write-Host 'Generating assets\app.ico...'
    Add-Type -AssemblyName System.Drawing
    New-Item -ItemType Directory -Force (Split-Path $ico) | Out-Null

    function New-RoundedPath([System.Drawing.RectangleF]$r, [float]$radius) {
        $d = $radius * 2
        $p = New-Object System.Drawing.Drawing2D.GraphicsPath
        $p.AddArc($r.X, $r.Y, $d, $d, 180, 90)
        $p.AddArc($r.Right - $d, $r.Y, $d, $d, 270, 90)
        $p.AddArc($r.Right - $d, $r.Bottom - $d, $d, $d, 0, 90)
        $p.AddArc($r.X, $r.Bottom - $d, $d, $d, 90, 90)
        $p.CloseFigure()
        return $p
    }

    function New-IconPng([int]$size) {
        $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $s = $size / 256.0
        $white = [System.Drawing.Color]::White

        $bg = New-Object System.Drawing.RectangleF (8 * $s), (8 * $s), (240 * $s), (240 * $s)
        $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $bg, ([System.Drawing.Color]::FromArgb(37, 99, 235)), ([System.Drawing.Color]::FromArgb(79, 70, 229)), 45.0
        $g.FillPath($bgBrush, (New-RoundedPath $bg (56 * $s)))

        $pen = New-Object System.Drawing.Pen $white, ([Math]::Max(1.5, 14 * $s))
        $phone = New-Object System.Drawing.RectangleF (76 * $s), (40 * $s), (104 * $s), (172 * $s)
        $g.DrawPath($pen, (New-RoundedPath $phone (22 * $s)))

        $wb = New-Object System.Drawing.SolidBrush $white
        foreach ($i in 0..2) {
            $line = New-Object System.Drawing.RectangleF (100 * $s), ((80 + $i * 30) * $s), (56 * $s), (12 * $s)
            $g.FillPath($wb, (New-RoundedPath $line (6 * $s)))
        }

        $badge = New-Object System.Drawing.RectangleF (146 * $s), (142 * $s), (92 * $s), (92 * $s)
        $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(220, 38, 38))), $badge)
        $g.DrawEllipse((New-Object System.Drawing.Pen $white, ([Math]::Max(1, 9 * $s))), $badge)
        $minus = New-Object System.Drawing.RectangleF (168 * $s), (181 * $s), (48 * $s), (14 * $s)
        $g.FillPath($wb, (New-RoundedPath $minus (7 * $s)))

        $g.Dispose()
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        return , $ms.ToArray()
    }

    $sizes = 16, 24, 32, 48, 64, 128, 256
    $pngs = @($sizes | ForEach-Object { , (New-IconPng $_) })
    $fs = [System.IO.File]::Create($ico)
    $w = New-Object System.IO.BinaryWriter $fs
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
        $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([UInt16]1); $w.Write([UInt16]32)
        $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $w.Write($p) }
    $w.Close()
}

# ------------------------------------------------------------------ compile
New-Item -ItemType Directory -Force (Join-Path $root 'dist') | Out-Null
$out = Join-Path $root 'dist\Debloater.exe'
$sources = @(Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName })

Write-Host 'Compiling Debloater.exe...'
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /nowarn:1607 `
    "/out:$out" "/win32manifest:$(Join-Path $root 'app.manifest')" "/win32icon:$ico" `
    "/resource:$dex,applister.jar" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll `
    $sources
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
Write-Host "OK -> $out"
