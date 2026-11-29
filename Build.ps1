# Builds Anvil Aide.exe with the Roslyn C# compiler against .NET Framework 4.8 (inbox on every Windows 10/11 PC).
#   powershell -NoProfile -ExecutionPolicy Bypass -File Build.ps1                       app into this folder
#   powershell -NoProfile -ExecutionPolicy Bypass -File Build.ps1 -OutputDirectory build\out
#   powershell -NoProfile -ExecutionPolicy Bypass -File Build.ps1 -OutputDirectory build\out -Test
# -Test also compiles tests\Tests.cs with the Core, Device and Vision sources into build\AnvilAide.Tests.exe.
# Installers are never built here: the 4:00 AM Daily App Installer Queue does that.
param([string]$OutputDirectory = $PSScriptRoot, [switch]$Test)
$ErrorActionPreference = 'Stop'
# Compile in the background without competing with interactive apps (csc inherits the class).
try { [Diagnostics.Process]::GetCurrentProcess().PriorityClass = 'BelowNormal' } catch {}

# Shared sources: a staged _shared copy (installer queue) wins over the live App Maintenance folder.
$sharedRoot = @((Join-Path $PSScriptRoot '_shared'), 'C:\dev\App Maintenance\shared') | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'Build.Common.ps1') } | Select-Object -First 1
if (-not $sharedRoot) { throw 'Shared app source is missing: C:\dev\App Maintenance\shared' }
. (Join-Path $sharedRoot 'Build.Common.ps1')
$cleanupName = 'Anvil Aide'
$exeName = 'Anvil Aide.exe'

# --- toolchain -------------------------------------------------------------------------------------
# The inbox csc is C# 5 only. Anvil Aide uses the Roslyn compiler from the VS2022 build tools (build-time only);
# the program it produces needs nothing but .NET Framework 4.8.
function Find-Roslyn {
    $candidates = @($env:AA_ROSLYN_CSC, 'C:\dev\Toolchains\VS2022\MSBuild\Current\Bin\Roslyn\csc.exe')
    foreach ($root in @($env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if ($root) { $candidates += @(Get-ChildItem -Path (Join-Path $root 'Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe') -ErrorAction SilentlyContinue | ForEach-Object FullName) }
    }
    $found = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
    if (-not $found) { throw "The Roslyn C# compiler was not found. Expected C:\dev\Toolchains\VS2022\MSBuild\Current\Bin\Roslyn\csc.exe (or set AA_ROSLYN_CSC to a Roslyn csc.exe, for example from Visual Studio 2022 Build Tools)." }
    return $found
}

# The Windows SDK "union metadata" describes the WinRT types (Windows.Media.Ocr). It is only needed to compile.
function Find-WindowsMetadata {
    $root = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\UnionMetadata'
    $found = $null
    if (Test-Path -LiteralPath $root) {
        $found = Get-ChildItem -LiteralPath $root -Directory | Where-Object { $_.Name -match '^\d+(\.\d+)+$' } |
            Sort-Object { [version]$_.Name } -Descending |
            ForEach-Object { Join-Path $_.FullName 'Windows.winmd' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    }
    if (-not $found) { throw "Windows.winmd was not found under $root. Install the Windows 10/11 SDK (build-time only; it is not needed to run the app)." }
    return $found
}

$compiler = Find-Roslyn
$metadata = Find-WindowsMetadata
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'

$references = @(
    'mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Web.Extensions.dll', 'System.Windows.Forms.dll', 'System.Xml.dll', 'System.Xaml.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'WPF\WindowsBase.dll', 'WPF\UIAutomationClient.dll', 'WPF\UIAutomationTypes.dll', 'WPF\UIAutomationProvider.dll',
    'System.Runtime.dll', 'System.Threading.Tasks.dll', 'System.Runtime.WindowsRuntime.dll', 'System.Runtime.InteropServices.WindowsRuntime.dll'
) | ForEach-Object { '/r:' + (Join-Path $framework $_) }
$references += ('/r:' + $metadata)
$common = @('-noconfig', '-nologo', '-langversion:latest', '-nullable-', '-platform:x64', '-optimize+', '-debug-', '-codepage:65001', '-utf8output')

function Invoke-Roslyn([string]$What, [string[]]$Arguments) {
    & $compiler @common @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$What compilation failed." }
}

function Install-Binary([string]$Candidate, [string]$Target, [string]$Stage) {
    # The replaced file stays in the staging folder; Move-BuildLeftovers sends it to C:\dev\_cleanup next build.
    if (Test-Path -LiteralPath $Target) { [IO.File]::Replace($Candidate, $Target, (Join-Path $Stage 'previous.exe')) } else { [IO.File]::Move($Candidate, $Target) }
    if (-not (Get-ChildItem -LiteralPath $Stage -Force)) { [IO.Directory]::Delete($Stage) }
}

function Test-SameFile([string]$A, [string]$B) {
    $fa = Get-Item -LiteralPath $A -Force; $fb = Get-Item -LiteralPath $B -Force
    if ($fa.Length -ne $fb.Length) { return $false }
    # Reading a file that the running app holds open is allowed (shared read); if even that fails the files are treated as different.
    try { return (Get-FileHash -LiteralPath $A -Algorithm SHA256 -ErrorAction Stop).Hash -eq (Get-FileHash -LiteralPath $B -Algorithm SHA256 -ErrorAction Stop).Hash } catch { return $false }
}

# Copies a payload file or folder only where it differs. The running app keeps assets\AA.ico open, so an identical locked file is fine;
# a different locked file is an error with a clear message (close the app or build elsewhere).
function Copy-PayloadItem([string]$Source, [string]$Destination) {
    if (Test-Path -LiteralPath $Source -PathType Container) {
        New-Item -ItemType Directory -Path $Destination -Force | Out-Null
        foreach ($child in Get-ChildItem -LiteralPath $Source -Force) { Copy-PayloadItem -Source $child.FullName -Destination (Join-Path $Destination $child.Name) }
        return
    }
    if ((Test-Path -LiteralPath $Destination -PathType Leaf) -and (Test-SameFile $Source $Destination)) { return }
    try { Copy-Item -LiteralPath $Source -Destination $Destination -Force -ErrorAction Stop }
    catch [System.IO.IOException] { throw "Cannot update '$Destination': it is in use by a running program and differs from the source. Close the app (or build into another folder) and try again. ($($_.Exception.Message))" }
}

$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
# Earlier staging folders (each holds that build's replaced exe) and *-previous-*.exe files are moved
# to C:\dev\_cleanup\Anvil Aide\build-leftovers (never deleted); files still in use wait for the next build.
Move-BuildLeftovers -AppRoot $PSScriptRoot -App $cleanupName -Folders @($OutputDirectory)

$src = Join-Path $PSScriptRoot 'src'
function New-Stage { $s = Join-Path $PSScriptRoot ('build\compile-' + [Guid]::NewGuid().ToString('N')); New-Item -ItemType Directory -Path $s -Force | Out-Null; return $s }

# --- the app ---------------------------------------------------------------------------------------
$stage = New-Stage
$candidate = Join-Path $stage $exeName
$sources = @(Get-ChildItem -LiteralPath $src -Filter '*.cs' -File -Recurse | ForEach-Object FullName)
$sources += @(Get-SharedSource @('AppRestart.cs', 'SingleInstance.cs', 'ConfigurationTransfer.cs', 'ReleaseNotes.cs', 'ReleaseAttributes.cs', 'LauncherHandoff.cs'))
$resources = @(
    ('/resource:' + (Join-Path $PSScriptRoot 'MainWindow.xaml') + ',MainWindow.xaml'),
    ('/resource:' + (Join-Path $PSScriptRoot 'CHANGELOG.md') + ',App.Changelog.md')
)
# A web\ folder (the phone app, a later wave) is embedded with its relative paths as resource names.
$web = Join-Path $PSScriptRoot 'web'
if (Test-Path -LiteralPath $web) {
    foreach ($file in Get-ChildItem -LiteralPath $web -File -Recurse) {
        $relative = $file.FullName.Substring($web.Length + 1).Replace('\', '/')
        $resources += ('/resource:' + $file.FullName + ',web/' + $relative)
    }
}
Invoke-Roslyn 'Anvil Aide' (@('-target:winexe', ('-win32manifest:' + (Join-Path $PSScriptRoot 'app.manifest')), ('-win32icon:' + (Join-Path $PSScriptRoot 'assets\AA.ico')), ('-out:' + $candidate)) + $resources + $references + $sources)
$launcherStage = New-Stage
$launcherName = $cleanupName + ' Launcher.exe'
$launcherCandidate = Join-Path $launcherStage $launcherName
& (Join-Path $sharedRoot 'Build-Launcher.ps1') -AppRoot $PSScriptRoot -AppBinary $candidate -Output $launcherCandidate
$target = Join-Path $OutputDirectory $exeName
Install-Binary $candidate $target $stage
Install-Binary $launcherCandidate (Join-Path $OutputDirectory $launcherName) $launcherStage

if ($OutputDirectory -ne $PSScriptRoot) {
    foreach ($item in @('assets', 'README.md', 'CHANGELOG.md', 'NOTICE.md', 'Anvil Aide.exe.config')) { Copy-PayloadItem -Source (Join-Path $PSScriptRoot $item) -Destination (Join-Path $OutputDirectory $item) }
}
Copy-TransferHelper -Destination $OutputDirectory -App $cleanupName
Write-Output "Built app: $target. Installer files were not changed."

# The exe in the project root is the app's own copy and must always be the latest version (the owner, 2026-11-11): a build of this folder
# into another directory also rebuilds the root (the shared helper skips the installer queue's stages, worktrees and other checkouts).
Update-ProjectRoot -AppRoot $PSScriptRoot -OutputDirectory $OutputDirectory -BuildScript $PSCommandPath

# --- tests -----------------------------------------------------------------------------------------
if ($Test) {
    $stage = New-Stage
    $candidate = Join-Path $stage 'AnvilAide.Tests.exe'
    # Every source folder except the WPF app shell is under test; new layers need no Build.ps1 change.
    $sources = @(Get-ChildItem -LiteralPath $src -Directory | Where-Object Name -ne 'App' | ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Filter '*.cs' -File -Recurse | ForEach-Object FullName })
    $sources += @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*.cs' -File | ForEach-Object FullName)
    Invoke-Roslyn 'Tests' (@('-target:exe', ('-win32manifest:' + (Join-Path $PSScriptRoot 'app.manifest')), ('-out:' + $candidate)) + $references + $sources)
    $testTarget = Join-Path $PSScriptRoot 'build\AnvilAide.Tests.exe'
    Install-Binary $candidate $testTarget $stage
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Anvil Aide.exe.config') -Destination ($testTarget + '.config') -Force
    Write-Output "Built tests: $testTarget"
}
