param()
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$atlasPath = Join-Path $projectRoot 'assets\generated\spritesheet.png'
$framesDir = Join-Path $projectRoot 'assets\extra-frames'

if (-not (Test-Path -LiteralPath $framesDir)) { return }
if (-not (Test-Path -LiteralPath (Join-Path $framesDir 'sleep-0.png'))) { return }

Add-Type -AssemblyName System.Drawing
# 先加载到独立位图再释放文件锁，避免回写同路径失败
$loaded = [System.Drawing.Image]::FromFile($atlasPath)
$atlas = New-Object System.Drawing.Bitmap($loaded.Width, $loaded.Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$graphics = [System.Drawing.Graphics]::FromImage($atlas)
try {
    $graphics.DrawImage($loaded, 0, 0, $loaded.Width, $loaded.Height)
}
finally { $loaded.Dispose() }
try {
    foreach ($entry in @(@('idle', 0), @('sleep', 9), @('happy', 10))) {
        $rowName = $entry[0]
        $row = [int]$entry[1]
        for ($column = 0; $column -lt 6; $column++) {
            $cellPath = Join-Path $framesDir "$rowName-$column.png"
            if (Test-Path -LiteralPath $cellPath) {
                $cell = [System.Drawing.Image]::FromFile($cellPath)
                try { $graphics.DrawImage($cell, $column * 192, $row * 208, 192, 208) }
                finally { $cell.Dispose() }
            }
        }
    }
}
finally { $graphics.Dispose() }
$atlas.Save($atlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$atlas.Dispose()
Write-Output 'Extra animation frames composed into rows 0, 9-10.'
