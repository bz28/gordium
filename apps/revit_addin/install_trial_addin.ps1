# Installs the trial build of the Gordium Revit add-in for the current Windows user (docs/revit/windows_trial_runbook.md,
# days 3 and 4). Builds it, copies the build to one fixed folder (%LOCALAPPDATA%\Gordium\addin\<version>\current),
# writes the clone's path beside it, and writes Revit's manifest (.addin) pointing at it.
# Revit locks the files it loads, so this refuses while Revit is running: close Revit first. Revit asked "Always Load"
# again after every rebuild of an unsigned add-in, in a new folder or the same one (seen on the trial laptop,
# 2026-11-19), so each build is signed (sign_addin.ps1: Artifact Signing when set up, else this machine's own certificate
# from trust_trial_addin.ps1, run once): Revit trusts the publisher, and doesn't ask.
# -Python names the Python to run for a clone with no venv of its own (a git worktree): written beside the build
# (gordium_python.txt); the add-in then points it at this clone's packages (PYTHONPATH), so the code run is this clone's.
# By default it installs the build an architect gets (Ben, 2026-11-23, for demos to architects): the Gordium tab shows
# Gordium, Results and Help only. The developer tools (the Trial panel: Check box house, Record scenes, Read inside,
# Record houses) come back with -Dev (a trial build, -p:GordiumTrial=true: the Trial panel always), or in any build
# with GORDIUM_TRIAL=1 set in the environment Revit starts in. -Architect is the default, kept so older notes work.
# The request files (run_request.json and the others) work in both.
# Requires Revit 2027 (Ben, 2026-12-21, GOD-123: the Revit 2026 build was dropped): -Revit is kept so older notes work,
# and anything but 2027 is refused, saying so; so is a machine with no Revit 2027 installed, naming the Revit it found.
param([string]$Revit = "2027", [string]$Python = "", [switch]$Dev, [switch]$Architect)
$ErrorActionPreference = "Stop"
if ($Revit -ne "2027") { throw "Gordium requires Revit 2027 (it is no longer built for Revit $Revit): run this without -Revit" }
$tfm = "net10.0-windows"
$autodesk = Join-Path $env:ProgramW6432 "Autodesk"
if (-not (Test-Path (Join-Path $autodesk "Revit 2027\RevitAPI.dll"))) {
    $found = @(Get-ChildItem -Directory $autodesk -Filter "Revit 20*" -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -ne "Revit 2027" } | ForEach-Object { $_.Name })   # a Revit 2027 folder left without its API isn't another Revit
    $what = if ($found.Count) { "only $($found -join ', ')" } else { "no other Revit either" }
    throw "Gordium requires Revit 2027: no Revit 2027 (its RevitAPI.dll) under $autodesk, $what. Install Revit 2027, then run this again"
}
if (Get-Process Revit -ErrorAction SilentlyContinue) { throw "Revit is running: close it first (it locks the add-in's files)" }
# where the build goes: Revit loads current; the new build is put together and signed beside it (current.new) and swapped
# in by renames (the old one to current.old), so a step that fails leaves the build Revit loads as it was
$target = Join-Path $env:LOCALAPPDATA "Gordium\addin\$Revit\current"
$staging = "$target.new"
$old = "$target.old"
function Stop-Install([string]$why) {
    Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
    throw "Not installed: $why"
}
# first, what an earlier install that stopped may have left: a build moved aside and never put back (put back now, before
# anything else can fail), and folders it couldn't remove
if ((Test-Path $old) -and -not (Test-Path $target)) {
    try { Rename-Item $old (Split-Path $target -Leaf) }
    catch { throw "Not installed: the previous build is in $old and couldn't be put back ($($_.Exception.Message)): rename it to current" }
}
foreach ($left in $staging, $old) {
    if (Test-Path $left) {
        Remove-Item $left -Recurse -Force -ErrorAction SilentlyContinue
        if (Test-Path $left) { throw "Not installed: $left (left by an earlier install) is in use; the build Revit loads is unchanged" }
    }
}
$project = Join-Path $PSScriptRoot "src\Gordium.Revit.Addin"
$clone = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
if ($Dev -and $Architect) { throw "-Dev and -Architect: choose one (-Dev adds the Trial panel's developer tools)" }
$trialBuild = if ($Dev) { "true" } else { "false" }
# Compile, then freeze (rule_format/published.py): each rulebook's certificate (state laws' and zoning districts') is written from exactly the files
# installed, with the Python the add-in runs (gordium_python.txt pointed at this clone's packages, or its venv), so the
# worker reads laws validated once. A law with problems is refused here, before anything is installed.
$python = if ($Python) { (Resolve-Path $Python).Path } else { Join-Path $clone ".venv\Scripts\python.exe" }
if (-not (Test-Path $python)) { throw "no Python at $python (give -Python for a clone with no venv)" }
$packages = (Get-ChildItem -Directory (Join-Path $clone "packages") | Sort-Object Name | ForEach-Object { $_.FullName }) -join ";"
$kept = $env:PYTHONPATH
try {
    $env:PYTHONPATH = $packages
    & $python -m rule_format publish
    if ($LASTEXITCODE -ne 0) { throw "python -m rule_format publish failed: a rulebook can't be published (see above)" }
    # every YAML file's reading kept on disk (rulebook.warm): publish parses afresh on purpose and keeps nothing, so
    # without this the worker's first check after an update parses them all itself (the twelve-unit: 60 files, 11 s)
    # in a block of its own, so a failed warm always reaches the warning below, never a throw: its error output when
    # redirected inside PowerShell (`2>&1`, as stack_revit.ps1 runs the installer) and its exit code (7.3+,
    # PSNativeCommandUseErrorActionPreference)
    & {
        $ErrorActionPreference = "Continue"; $PSNativeCommandUseErrorActionPreference = $false
        & $python -m rule_format warm
    }
    # a failed warm never stops the install: nothing about any answer depends on it, only the first check's speed
    if ($LASTEXITCODE -ne 0) {
        Write-Warning ("python -m rule_format warm failed (exit $LASTEXITCODE, see above): the install carries on, " +
                       "but the first check will be slower (it parses the rulebooks itself)")
    }
} finally { $env:PYTHONPATH = $kept }
# -t:Rebuild: the trial switch is compiled in, so a build left by the other kind is never reused
dotnet build $project -c Release -f $tfm -v q -t:Rebuild "-p:GordiumTrial=$trialBuild"
if ($LASTEXITCODE -ne 0) { throw "build failed" }
# the build is put together and signed beside the installed one (current.new), and only then put in its place: a
# signing that fails (not signed in to Azure) leaves the build Revit loads as it was, never an unsigned one in its place
New-Item -ItemType Directory -Force $staging | Out-Null
Copy-Item (Join-Path $project "bin\Release\$tfm\*") $staging -Recurse
[IO.File]::WriteAllText((Join-Path $staging "gordium_clone.txt"), $clone, (New-Object Text.UTF8Encoding $false))
if ($Python) {
    if (-not (Test-Path $Python)) { throw "no Python at $Python" }
    [IO.File]::WriteAllText((Join-Path $staging "gordium_python.txt"), (Resolve-Path $Python).Path, (New-Object Text.UTF8Encoding $false))
}
# signed so Revit doesn't ask "Always Load" after every build (sign_addin.ps1): with Artifact Signing when this user has
# set it up (a certificate trusted on any machine), else with this machine's trial certificate (trust_trial_addin.ps1);
# with neither, installed unsigned, and Revit asks
try {
    $signedWith = & (Join-Path $PSScriptRoot "sign_addin.ps1") -Folder $staging
} catch { Stop-Install "$($_.Exception.Message) (the build Revit loads is unchanged)" }
# the swap: the old build moved aside whole (a rename either happens or doesn't: a file something else holds open
# stops it with the old build intact, where deleting in place would leave it half gone), then the new one moved in
if (Test-Path $target) {
    try { Rename-Item $target (Split-Path $old -Leaf) }
    catch { Stop-Install "$target is in use ($($_.Exception.Message)); the build Revit loads is unchanged" }
}
try { Rename-Item $staging (Split-Path $target -Leaf) }
catch {
    $why = $_.Exception.Message
    if (Test-Path $old) {
        try { Rename-Item $old (Split-Path $target -Leaf) }
        catch { Stop-Install "couldn't move the new build into place ($why), nor put the previous one back: it is in $old (rename it to current, or install again)" }
    }
    Stop-Install "couldn't move the new build into place ($why); the build Revit loads is unchanged"
}
if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue }   # tidying only: never fails the install
$manifestDir = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$Revit"
New-Item -ItemType Directory -Force $manifestDir | Out-Null
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>Gordium</Name>
    <Assembly>$target\Gordium.Revit.Addin.dll</Assembly>
    <AddInId>6f1d3c0e-5a8b-4f7e-9c2d-1b7a4e9d2c51</AddInId>
    <FullClassName>Gordium.Revit.Addin.App</FullClassName>
    <VendorId>Gordium</VendorId>
    <VendorDescription>Gordium: zoning and egress checks</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
[IO.File]::WriteAllText((Join-Path $manifestDir "Gordium.addin"), $manifest, (New-Object Text.UTF8Encoding $false))
"Installed $tfm $(if ($Architect) { 'architect' } else { 'trial' }) build for Revit $Revit at $target (clone: $clone), signed: $signedWith. Start Revit."
