# Signs the Gordium add-in's own files (Gordium*.dll in -Folder) so Revit trusts their publisher instead of asking
# "Always Load" after every build. Called by install_trial_addin.ps1; can be run on its own on an installed build.
# Two ways, chosen by what this Windows user has set up:
# 1. Microsoft Artifact Signing (a publicly trusted certificate in Ben's verified name, trusted on any Windows machine):
#    used when %LOCALAPPDATA%\Gordium\artifact_signing.json exists. That file is the signing client's own metadata
#    file: {"Endpoint": "https://eus.codesigning.azure.net", "CodeSigningAccountName": "...", "CertificateProfileName": "..."}
#    (the account's region endpoint, its name, and the Public Trust certificate profile's name, from the Azure portal).
#    It needs Microsoft's Artifact Signing client tools and the Windows SDK's signtool (winget install
#    Microsoft.Azure.ArtifactSigningClientTools), and a signed-in Azure account with the Artifact Signing Certificate
#    Profile Signer role (az login). Any failure stops the install, which signs beside the installed build, so that
#    one stays as it was: a build is never installed half signed, or quietly signed some other way than the one set up.
# 2. Otherwise this machine's own trial certificate (trust_trial_addin.ps1, run once), trusted on this machine only.
# With neither, nothing is signed and Revit asks whether to load the add-in. Prints which way was used, and returns it
# ("artifact", "trial" or "none": the only output; messages go to the screen).
param([Parameter(Mandatory = $true)][string]$Folder,
      [string]$Settings = (Join-Path $env:LOCALAPPDATA "Gordium\artifact_signing.json"))   # -Settings: another file (a test)
$ErrorActionPreference = "Stop"
$files = @(Get-ChildItem $Folder -Filter "Gordium*.dll" | ForEach-Object { $_.FullName })
if ($files.Count -eq 0) { throw "no Gordium*.dll in $Folder to sign" }

$metadata = $Settings
if (Test-Path $metadata) {
    $config = Get-Content $metadata -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($key in "Endpoint", "CodeSigningAccountName", "CertificateProfileName") {
        if (-not $config.$key -or "$($config.$key)" -match "^<") { throw "$metadata has no $key (see sign_addin.ps1's header)" }
    }
    $dlib = Join-Path $env:LOCALAPPDATA "Microsoft\MicrosoftArtifactSigningClientTools\Azure.CodeSigning.Dlib.dll"
    if (-not (Test-Path $dlib)) { throw "no Artifact Signing client at $dlib (winget install Microsoft.Azure.ArtifactSigningClientTools)" }
    # the newest Windows SDK's 64-bit signtool (the client's Dlib is 64-bit)
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (-not $signtool) { throw "no Windows SDK signtool.exe (it comes with Microsoft.Azure.ArtifactSigningClientTools)" }
    & $signtool.FullName sign /v /fd SHA256 /tr "http://timestamp.acs.microsoft.com" /td SHA256 /dlib $dlib /dmdf $metadata @files | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Artifact Signing failed (signtool exit $LASTEXITCODE, above). Signed in? Run: az login. Has your account the Artifact Signing Certificate Profile Signer role on $($config.CertificateProfileName)?"
    }
    $way = "artifact"
} else {
    $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
        Where-Object { $_.Subject -eq "CN=Gordium trial add-in (this machine)" -and $_.NotAfter -gt (Get-Date) } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) {
        Write-Host "No signing set up (artifact_signing.json, or trust_trial_addin.ps1 once): installed unsigned, so Revit will ask whether to load it"
        return "none"
    }
    foreach ($file in $files) {
        $signed = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256
        if ($signed.Status -ne "Valid") { throw "signing $(Split-Path $file -Leaf) gave $($signed.Status): $($signed.StatusMessage)" }
    }
    $way = "trial"
}
# every file signed, and its signature one Windows accepts
foreach ($file in $files) {
    $check = Get-AuthenticodeSignature $file
    if ($check.Status -ne "Valid") { throw "$(Split-Path $file -Leaf) is not validly signed after signing: $($check.Status) $($check.StatusMessage)" }
}
Write-Host "Signed $($files.Count) file(s) with $(if ($way -eq 'artifact') { 'Artifact Signing' } else { "this machine's trial certificate" })"
return $way
