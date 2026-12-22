# Builds Gordium Documentation and installs it for this Windows user, in its own folder and under its own add-in name:
# Gordium's own add-in isn't touched. Revit has to be closed (it keeps the file open).
#   install.ps1          install            install.ps1 -Trial    also answer hands-free trial runs (Trial.cs)
#   install.ps1 -Remove  take it out again
#   install.ps1 -Python <python.exe>   a Python other than the repo's .venv (any with pyyaml, and shapely and numpy for step 06's paths: the checker's code is read from this clone, Checker.cs)
param([switch]$Trial, [switch]$Remove, [string]$Python = "")
$ErrorActionPreference = "Stop"
$to = Join-Path $env:LOCALAPPDATA "GordiumDocs"
$manifest = "$env:APPDATA\Autodesk\Revit\Addins\2027\GordiumDocs.addin"
if (Get-Process Revit -ErrorAction SilentlyContinue) { throw "Close Revit first, then run this again." }
if ($Remove) {
    Remove-Item $manifest -ErrorAction SilentlyContinue
    Write-Host "Removed. Its marks stay in the projects they were written in."
    return
}
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$root = Join-Path $repo "packages\documentation_steps"
$python = if ($Python) { (Resolve-Path $Python).Path } else { Join-Path $repo ".venv\Scripts\python.exe" }
if (-not (Test-Path $python)) { throw "No Python at $python" }
dotnet build "$PSScriptRoot\GordiumDocs.csproj" -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "The build failed." }
New-Item -ItemType Directory -Force "$to\work" | Out-Null
Copy-Item "$to\build\addin\GordiumDocs.dll", "$to\build\addin\GordiumDocs.pdb", "$to\build\addin\GordiumDocs.deps.json" $to -Force
# signed as Gordium's trial builds on this computer are (Gordium's sign_addin.ps1), so Revit doesn't ask at each build
$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Subject -eq "CN=Gordium trial add-in (this machine)" -and $_.NotAfter -gt (Get-Date) } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if ($cert) {
    $signed = Set-AuthenticodeSignature "$to\GordiumDocs.dll" -Certificate $cert -HashAlgorithm SHA256
    if ($signed.Status -ne "Valid") { throw "Signing gave $($signed.Status): $($signed.StatusMessage)" }
} else { Write-Host "Not signed: Revit will ask whether to load it." }
$utf8 = New-Object System.Text.UTF8Encoding $false
[IO.File]::WriteAllText("$to\settings.json", (@{ python = $python; folder = $root; trial = [bool]$Trial } | ConvertTo-Json), $utf8)
[IO.File]::WriteAllText($manifest, @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>Gordium Documentation</Name>
    <Assembly>$([Security.SecurityElement]::Escape("$to\GordiumDocs.dll"))</Assembly>
    <AddInId>9c41e7b2-5d0a-4e86-b3f7-18a6d2c90e53</AddInId>
    <FullClassName>GordiumDocs.App</FullClassName>
    <VendorId>GORDIUM</VendorId>
    <VendorDescription>Gordium Documentation: room use and occupancy groups</VendorDescription>
  </AddIn>
</RevitAddIns>
"@, $utf8)
Write-Host "Installed. Open Revit: on the Gordium tab, Gordium File, then File."
