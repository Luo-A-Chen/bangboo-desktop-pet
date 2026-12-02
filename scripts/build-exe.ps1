param(
    [switch]$StopRunningPet,
    [switch]$SkipValidation
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$configPath = Join-Path $projectRoot 'config\pet.config.json'
$config = if (Test-Path -LiteralPath $configPath) { Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 | ConvertFrom-Json } else { $null }
$appName = if ($config -and $config.name) { [string]$config.name } else { 'CodexDesktopPet' }
foreach ($invalidCharacter in [IO.Path]::GetInvalidFileNameChars()) {
    $appName = $appName.Replace([string]$invalidCharacter, '_')
}
$appName = $appName.Trim().TrimEnd('.')
if (-not $appName) { $appName = 'CodexDesktopPet' }
$outputName = $appName + '.exe'
$output = Join-Path $projectRoot $outputName
$activeNamePath = Join-Path $projectRoot 'dist\active-exe-name.txt'
$buildDir = Join-Path $projectRoot 'build'

$source = Join-Path $projectRoot 'src\CodexDesktopPet.cs'
$atlas = Join-Path $buildDir 'spritesheet.png'
$icon = Join-Path $buildDir 'pet.ico'
New-Item -ItemType Directory -Path $buildDir -Force | Out-Null
New-Item -ItemType Directory -Path (Split-Path -Parent $activeNamePath) -Force | Out-Null
if (-not (Test-Path -LiteralPath $configPath)) { throw 'config/pet.config.json is missing.' }

if (Test-Path -LiteralPath $activeNamePath) {
    $oldOutputName = (Get-Content -LiteralPath $activeNamePath -Raw).Trim()
    if ($oldOutputName -and $oldOutputName -ne $outputName -and $oldOutputName -match '\.exe$') {
        $oldOutput = Join-Path $projectRoot $oldOutputName
        $rootPrefix = ([IO.Path]::GetFullPath($projectRoot)).TrimEnd('\') + '\'
        if (([IO.Path]::GetFullPath($oldOutput)).StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $oldOutput -Force -ErrorAction SilentlyContinue
        }
    }
}

if (-not (Test-Path -LiteralPath $atlas)) {
    & (Join-Path $PSScriptRoot 'setup.ps1')
}
if (-not (Test-Path -LiteralPath $atlas)) { throw 'build/spritesheet.png is missing.' }

& (Join-Path $PSScriptRoot 'create-icon.ps1') -AtlasPath $atlas -OutputPath $icon
if (-not (Test-Path -LiteralPath $icon)) { throw 'build/pet.ico was not created.' }

$outputFullPath = [IO.Path]::GetFullPath($output)
$processName = [IO.Path]::GetFileNameWithoutExtension($outputName)
$running = @(Get-Process -Name $processName -ErrorAction SilentlyContinue | Where-Object {
    try {
        [string]::Equals([IO.Path]::GetFullPath($_.Path), $outputFullPath, [StringComparison]::OrdinalIgnoreCase)
    }
    catch { $false }
})
if ($running.Count -gt 0) {
    if (-not $StopRunningPet) {
        throw "This project's $outputName is running. Exit it from the tray or rebuild with -StopRunningPet."
    }

    Write-Output 'Stopping this project''s running desktop pet...'
    $running | Stop-Process -Force
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    do {
        Start-Sleep -Milliseconds 100
        $stillRunning = @($running | Where-Object { Get-Process -Id $_.Id -ErrorAction SilentlyContinue })
    } while ($stillRunning.Count -gt 0 -and [DateTime]::UtcNow -lt $deadline)
    if ($stillRunning.Count -gt 0) { throw "Could not stop the running $outputName. Exit it manually and try again." }
}

if (-not $SkipValidation) {
    & (Join-Path $PSScriptRoot 'validate-pet.ps1') -Path $atlas
}

$compilerCandidates = @(
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
    'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
)
$compiler = $compilerCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $compiler) { throw 'The .NET Framework C# compiler (csc.exe) was not found.' }

$references = @(
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationFramework.dll',
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll',
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll',
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Xaml.dll',
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Windows.Forms.dll',
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Drawing.dll',
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll'
)

if (-not (Test-Path -LiteralPath $references[0])) {
    $references = $references | ForEach-Object { $_ -replace 'Framework64', 'Framework' }
}
foreach ($reference in $references) {
    if (-not (Test-Path -LiteralPath $reference)) { throw "Missing framework reference: $reference" }
}

$logOut = Join-Path $PSScriptRoot 'build-exe.stdout.log'
$logErr = Join-Path $PSScriptRoot 'build-exe.stderr.log'
Remove-Item -LiteralPath $logOut,$logErr -Force -ErrorAction SilentlyContinue

$arguments = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/debug-',
    ('/win32icon:"' + $icon + '"'),
    ('/out:"' + $output + '"'),
    ('/resource:"' + $atlas + '",CodexDesktopPet.Atlas.png'),
    ('/resource:"' + $configPath + '",CodexDesktopPet.Config.json'),
    ('"' + $source + '"')
)
$arguments += $references | ForEach-Object { '/reference:"' + $_ + '"' }

# 使用直接调用代替 Start-Process：本机环境同时存在 HTTPS_PROXY/https_proxy 两个
# 仅大小写不同的环境变量，PowerShell 5.1 的 Start-Process 会因字典键冲突而失败。
& $compiler $arguments 1> $logOut 2> $logErr | Out-Null
$exitCode = $LASTEXITCODE
if ($exitCode -ne 0 -or -not (Test-Path -LiteralPath $output)) {
    if (Test-Path -LiteralPath $logOut) { Get-Content -LiteralPath $logOut }
    if (Test-Path -LiteralPath $logErr) { Get-Content -LiteralPath $logErr }
    throw "EXE build failed with exit code $exitCode."
}

Remove-Item -LiteralPath $logOut,$logErr -Force -ErrorAction SilentlyContinue
Set-Content -LiteralPath $activeNamePath -Value $outputName -Encoding UTF8
$legacyOutput = Join-Path $projectRoot 'dist\CodexDesktopPet.exe'
Remove-Item -LiteralPath $legacyOutput -Force -ErrorAction SilentlyContinue
Write-Output "Built $output"
