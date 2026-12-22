[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$InputPath,
    [string]$Region,
    [string]$OutputPath,
    [string]$DetailPath
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if (-not ('FoodPhoto.Grid' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'GridFilter.cs')
}

function Resolve-GridDestination([string]$path) {
    if (-not $path) { return $null }
    $file = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path)
    if ([IO.Path]::GetExtension($file) -ine '.png') { throw 'Output must have a .png extension.' }
    if (-not [IO.Directory]::Exists([IO.Path]::GetDirectoryName($file))) { throw "Missing output folder: $file" }
    if (Test-Path -LiteralPath $file) { throw "Destination already exists: $file" }
    return $file
}
function Save-GridPng([Drawing.Bitmap]$picture, [string]$file) {
    $stream = [IO.File]::Open($file, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try { $picture.Save($stream, [Drawing.Imaging.ImageFormat]::Png) }
    finally { $stream.Dispose() }
}

$source = (Get-Item -LiteralPath $InputPath -ErrorAction Stop).FullName
$dest = Resolve-GridDestination $OutputPath
$preview = Resolve-GridDestination $DetailPath
if ($preview -and ($preview -eq $dest)) { throw 'Choose distinct output and detail paths.' }
$pf = [Drawing.Imaging.PixelFormat]::Format24bppRgb
$img = [Drawing.Bitmap]::new($source)
try {
    $w = $img.Width
    $h = $img.Height
    $jpeg = $img.RawFormat.Guid -eq [Drawing.Imaging.ImageFormat]::Jpeg.Guid
    if ($w -lt 256 -or $h -lt 256 -or $w -gt 4096 -or $h -gt 4096) {
        throw 'Each image side must be between 256 and 4096 pixels.'
    }
    $frame = [Drawing.Rectangle]::new(0,0,$w,$h)
    if ($img.RawFormat.Guid -eq [Drawing.Imaging.ImageFormat]::Png.Guid) {
        $stream = [IO.File]::OpenRead($source)
        try {
            $stream.Position = 24
            $depth = $stream.ReadByte()
            $model = $stream.ReadByte()
        } finally { $stream.Dispose() }
        if ($depth -ne 8 -or $model -notin 2,6) { throw 'Expected 8-bit RGB or opaque RGBA PNG.' }
        if ($img.PixelFormat -eq [Drawing.Imaging.PixelFormat]::Format32bppArgb) {
            $alpha = $img.LockBits($frame,[Drawing.Imaging.ImageLockMode]::ReadOnly,$img.PixelFormat)
            try {
                $rgba = [byte[]]::new($h*$alpha.Stride)
                [Runtime.InteropServices.Marshal]::Copy($alpha.Scan0,$rgba,0,$rgba.Length)
                if (-not [FoodPhoto.Grid]::Opaque($rgba)) { throw 'Transparent image, stopped to preserve alpha.' }
                $rgba = $null
            } finally { $img.UnlockBits($alpha) }
        } elseif ($img.PixelFormat -ne $pf) { throw 'Unsupported pixel format.' }
    } elseif (-not $jpeg -or $img.PixelFormat -ne $pf) {
        throw 'Use an 8-bit RGB PNG or RGB JPEG.'
    }
    if ($img.PropertyIdList -contains 274 -and $img.GetPropertyItem(274).Value[0] -gt 1) {
        throw 'Normalize the EXIF orientation before using pixel coordinates.'
    }
    if ($Region -and $Region -notmatch '^\s*\d+\s*(,\s*\d+\s*){3}$') { throw 'Use -Region "x,y,width,height".' }
    [int[]]$box = if ($Region) { $Region.Split(',') } else { 0,0,$w,$h }
    $bits = $img.LockBits($frame,[Drawing.Imaging.ImageLockMode]::ReadOnly,$pf)
    try {
        $pitch = $bits.Stride
        $raw = [byte[]]::new($pitch*$h)
        [Runtime.InteropServices.Marshal]::Copy($bits.Scan0,$raw,0,$raw.Length)
    } finally { $img.UnlockBits($bits) }
} finally { $img.Dispose() }

$r = [FoodPhoto.Grid]::Run($raw,$w,$h,$pitch,$box,[bool]$dest,$jpeg)
$found = $r.Pattern -ne 'none'
$hasResult = $null -ne $r.Output
$status = if (-not $found) { 'no_confident_grid' } elseif ($r.Pattern -like 'jpeg_overlap_*') { 'ambiguous_jpeg' } elseif (-not $dest) { 'detected' } else { 'exported' }

# When the requested region shows no reduction, leave the input in place.
if ($hasResult -and $r.After -ge $r.Before) {
    $hasResult = $false
    $status = 'no_improvement'
}
if ($hasResult -or $preview) {
    $picture = [Drawing.Bitmap]::new($w,$h,$pf)
    try {
        $bits = $picture.LockBits($frame,[Drawing.Imaging.ImageLockMode]::WriteOnly,$pf)
        try {
            if ($bits.Stride -ne $pitch) { throw 'Unexpected row stride.' }
            if ($hasResult) { $raw = $r.Output }
            [Runtime.InteropServices.Marshal]::Copy($raw,0,$bits.Scan0,$raw.Length)
        } finally { $picture.UnlockBits($bits) }
        if ($hasResult) { Save-GridPng $picture $dest }
        if ($preview) {
            if ($Region) { $x,$y,$cw,$ch = $box }
            else {
                $cw = [Math]::Min(600,$w)
                $ch = [Math]::Min(500,$h)
                $x = [int](($w-$cw)/2)
                $y = [int](($h-$ch)/2)
            }
            $detail = [Drawing.Bitmap]::new(2*$cw,2*$ch,$pf)
            try {
                $drawing = [Drawing.Graphics]::FromImage($detail)
                try {
                    $drawing.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                    $drawing.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
                    $targetRect = [Drawing.Rectangle]::new(0,0,$detail.Width,$detail.Height)
                    $drawing.DrawImage($picture,$targetRect,$x,$y,$cw,$ch,[Drawing.GraphicsUnit]::Pixel)
                } finally { $drawing.Dispose() }
                Save-GridPng $detail $preview
            } finally { $detail.Dispose() }
        }
    } finally { $picture.Dispose() }
}

$directions = if ($r.Pattern -like '*diagonal') { $r.Rising,$r.Falling } else { $r.Horizontal,$r.Vertical }
$report = [ordered]@{
    status = $status
    width = $w
    height = $h
    pattern = $r.Pattern
    period_px = $null
    region_xywh = $box
    amplitude_before = $null
    amplitude_after = $null
    change_percent = $null
    mean_abs_channel_change = $null
    output = $null
    detail = $preview
    detail_xywh = $null
    detail_source = $null
}
if ($found) {
    $report.period_px = @([Math]::Round(1/$directions[0].Frequency,5), [Math]::Round(1/$directions[1].Frequency,5))
    $report.amplitude_before = [Math]::Round($r.Before,6)
}
if ($hasResult) {
    $report.output = $dest
    $report.amplitude_after = [Math]::Round($r.After,6)
    $report.mean_abs_channel_change = [Math]::Round($r.MeanChange,4)
    if ($r.Before -gt 0.01) { $report.change_percent = [Math]::Round(100*(1-$r.After/$r.Before),2) }
}
if ($preview) {
    $report.detail_xywh = @($x,$y,$cw,$ch)
    $report.detail_source = if ($hasResult) { 'output' } else { 'input' }
}
$report | ConvertTo-Json -Depth 4
