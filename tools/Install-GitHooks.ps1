# Installs the git hooks that keep private names, personal details, research\ and the archived private history out of
# the public repository (curtner04/anvil-aide). Run once per clone; worktrees share the hooks.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\Install-GitHooks.ps1
# The hooks run tools\check_private_names.py from the main checkout, which reads research\private-names.json (local only).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$common = (& git -C $root rev-parse --path-format=absolute --git-common-dir).Trim()
$hooks = Join-Path $common 'hooks'
$script = (Join-Path $root 'tools\check_private_names.py') -replace '\\', '/'
$bodies = @{
    'pre-commit' = "exec python -I `"$script`" --staged"
    'commit-msg' = "exec python -I `"$script`" --message `"`$1`""
    'pre-push'   = "exec python -I `"$script`" --pre-push"
}
$utf8 = New-Object System.Text.UTF8Encoding($false)
foreach ($name in $bodies.Keys) {
    $text = "#!/bin/sh`n# Installed by tools/Install-GitHooks.ps1 (Anvil Aide's public repository guard).`n" + $bodies[$name] + "`n"
    [IO.File]::WriteAllText((Join-Path $hooks $name), $text, $utf8)
    Write-Output "Installed $name"
}
