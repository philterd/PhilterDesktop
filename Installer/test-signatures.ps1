# Copyright 2026 Philterd, LLC
# Licensed under the Apache License, Version 2.0.
#
# Release check: is everything a user installs validly signed? Checks the setup file, every .dll and .exe
# in the installed program folder and its subfolders, and the uninstaller. Install the release first.
#
#   powershell -ExecutionPolicy Bypass -File Installer\test-signatures.ps1 `
#       -SetupFile PhilterDesktop-Setup-1.5.0.exe -InstallDir "C:\Program Files\Philter Desktop"
#
# Pass -Skip for an unsigned build (build-setup.ps1 -NoSign). The result then says SKIPPED, not PASSED.
#
# The last line is "Result: PASSED", "Result: FAILED", or "Result: SKIPPED". The exit code is 1 when the
# check fails and 0 otherwise. Runs in Windows PowerShell 5.1, so a clean machine needs nothing installed.

param(
    [string]$SetupFile,
    [string]$InstallDir,
    # The organization (O=) in Philterd's certificate. It has no comma, unlike the company's legal name.
    [string]$Publisher = 'Philterd LLC',
    [switch]$Skip
)

$ErrorActionPreference = 'Stop'

if ($Skip) {
    Write-Host 'Signatures were not checked (-Skip).'
    Write-Host 'Result: SKIPPED'
    exit 0
}

$problems = New-Object System.Collections.Generic.List[string]

# The O= part of a certificate's subject, compared whole so "Philterd LLC Example" doesn't match.
function Get-Organization($Certificate) {
    if (-not $Certificate) { return '' }
    foreach ($line in $Certificate.SubjectName.Format($true) -split "`r?`n") {
        if ($line -match '^O=(.*)$') { return $Matches[1].Trim().Trim('"') }
    }
    return ''
}

function Test-Signature([string]$Path, [bool]$MustBeOurs) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    $signer = Get-Organization $signature.SignerCertificate
    Write-Host ("  {0,-12} {1} [{2}]" -f $signature.Status, $Path, $signer)
    if ($signature.Status -ne 'Valid') {
        $problems.Add("$($signature.Status): $Path")
        return
    }
    if ($signer -cne $Publisher) {
        if ($MustBeOurs) { $problems.Add("Signed by '$signer', not '$Publisher': $Path") }
        return
    }
    # The certificate lasts only days. Without a timestamp the signature stops being valid with it.
    if (-not $signature.TimeStamperCertificate) { $problems.Add("Not timestamped: $Path") }
}

Write-Host 'Checking signatures ...'

if ($SetupFile -and (Test-Path -LiteralPath $SetupFile -PathType Leaf)) {
    Test-Signature (Resolve-Path -LiteralPath $SetupFile).ProviderPath $true
}
else { $problems.Add("Setup file not found: $SetupFile") }

if ($InstallDir -and (Test-Path -LiteralPath $InstallDir -PathType Container)) {
    $root = (Resolve-Path -LiteralPath $InstallDir).ProviderPath.TrimEnd('\')
    $files = @(Get-ChildItem -LiteralPath $root -Recurse -File -Force | Where-Object { $_.Extension -in '.dll', '.exe' })
    $app = @($files | Where-Object { $_.FullName -eq "$root\PhilterDesktop.exe" })
    $uninstallers = @($files | Where-Object { $_.DirectoryName -eq $root -and $_.Name -match '^unins\d+\.exe$' })
    if (-not $app) { $problems.Add("PhilterDesktop.exe not found in $root") }
    if (-not $uninstallers) { $problems.Add("Uninstaller (unins000.exe) not found in $root") }
    $ours = @($app + $uninstallers | ForEach-Object { $_.FullName })
    foreach ($file in $files) { Test-Signature $file.FullName ($ours -contains $file.FullName) }
    Write-Host "Checked $($files.Count) installed files."
}
else { $problems.Add("Program folder not found: $InstallDir") }

if ($problems.Count) {
    Write-Host ''
    Write-Host "Problems ($($problems.Count)):"
    foreach ($problem in $problems) { Write-Host "  $problem" }
    Write-Host 'Result: FAILED'
    exit 1
}
Write-Host 'Result: PASSED'
exit 0
