param(
    [string]$Path = (Join-Path (Split-Path -Parent $PSScriptRoot) 'build\spritesheet.png'),
    [string]$ReportPath
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$errors = New-Object System.Collections.Generic.List[string]
$visibleCells = New-Object 'bool[,]' 11, 32
$source = $null
$bitmap = $null
$data = $null

try {
    if (-not (Test-Path -LiteralPath $Path)) { throw "Atlas not found: $Path" }
    $source = [System.Drawing.Image]::FromFile($Path)
    if ($source.Width -ne 6144 -or $source.Height -ne 2288) {
        [void]$errors.Add("Atlas must be 6144x2288, got $($source.Width)x$($source.Height).")
    }

    $bitmap = New-Object System.Drawing.Bitmap(6144, 2288, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.DrawImage($source, 0, 0, 6144, 2288) } finally { $graphics.Dispose() }

    $rect = New-Object System.Drawing.Rectangle(0, 0, 6144, 2288)
    $data = $bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = [Math]::Abs($data.Stride)
    $bytes = New-Object byte[] ($stride * 2288)
    [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)

    for ($row = 0; $row -lt 11; $row++) {
        for ($column = 0; $column -lt 32; $column++) {
            $visible = $false
            $startX = $column * 192
            $startY = $row * 208
            for ($y = $startY; $y -lt ($startY + 208) -and -not $visible; $y++) {
                $offset = ($y * $stride) + ($startX * 4) + 3
                for ($x = 0; $x -lt 192; $x++) {
                    if ($bytes[$offset + ($x * 4)] -gt 0) { $visible = $true; break }
                }
            }
            $visibleCells[$row, $column] = $visible
            if (-not $visible) { [void]$errors.Add("Required cell row $row column $column is empty.") }
        }
    }

    $report = [ordered]@{
        ok = $errors.Count -eq 0
        file = [IO.Path]::GetFullPath($Path)
        width = $source.Width
        height = $source.Height
        columns = 32
        rows = 11
        cellWidth = 192
        cellHeight = 208
        spriteLayout = if ($errors.Count -eq 0) { 'v3-32x11' } else { 'invalid' }
        errors = @($errors)
    }
    if ($ReportPath) {
        $reportDirectory = Split-Path -Parent $ReportPath
        if ($reportDirectory) { New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null }
        $report | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ReportPath -Encoding UTF8
    }
    if ($errors.Count -gt 0) { throw ($errors -join [Environment]::NewLine) }
    Write-Output 'LOCAL_ATLAS_VALIDATION_OK (32x11)'
}
finally {
    if ($null -ne $data -and $null -ne $bitmap) { $bitmap.UnlockBits($data) }
    if ($null -ne $bitmap) { $bitmap.Dispose() }
    if ($null -ne $source) { $source.Dispose() }
}
