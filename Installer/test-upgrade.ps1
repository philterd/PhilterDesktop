# Copyright 2026 Philterd, LLC
# Licensed under the Apache License, Version 2.0.
#
# Release check: does upgrading from the previous release keep the user's data? Installs the previous release,
# has it create data, installs the new release over it, and checks that the data is still there and usable.
#
#   powershell -ExecutionPolicy Bypass -File Installer\test-upgrade.ps1 `
#       -PreviousSetupFile PhilterDesktop-Setup-1.4.0.exe -NewSetupFile PhilterDesktop-Setup-1.5.0.exe -AllUsers
#
# Run it on a clean test machine. It refuses to start if Philter Desktop or its data is already there, because
# it uninstalls the app and deletes the data it made when it finishes. Name detection needs the Visual C++
# Runtime, which a silent install brings only with -AllUsers from an elevated prompt, so pass that on a machine
# without it.
#
# The last line is "Result: PASSED" or "Result: FAILED". The exit code is 0 only when it passed. Setup logs and
# the data read before and after go to -LogFolder. Runs in Windows PowerShell 5.1.

param(
    [Parameter(Mandatory = $true)][string]$PreviousSetupFile,
    [Parameter(Mandatory = $true)][string]$NewSetupFile,
    [switch]$AllUsers,
    [string]$LogFolder = (Join-Path $env:TEMP 'philter-upgrade-check')
)

$ErrorActionPreference = 'Stop'

$dataFolder = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'PhilterDesktop'
$workFolder = Join-Path $env:TEMP ('philter-upgrade-' + [guid]::NewGuid().ToString('N'))
$problems = New-Object System.Collections.Generic.List[string]
$email = 'george@fake.com'

# This runs inside the installed app as it starts (a .NET startup hook), so each release writes and reads the
# data with its own database code. Late binding keeps it working with both releases.
$hookSource = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

internal class StartupHook
{
    public static void Initialize()
    {
        int exitCode = 0;
        string file = Environment.GetEnvironmentVariable("PHILTER_CHECK_FILE");
        try
        {
            Assembly app = Assembly.Load("PhilterDesktop");
            Type encrypted = app.GetType("PhilterDesktop.EncryptedDatabase", true);
            string path = (string)encrypted.GetMethod("DefaultPath").Invoke(null, null);
            using (IDisposable database = (IDisposable)encrypted.GetMethod("Open", new[] { typeof(string) }).Invoke(null, new object[] { path }))
            {
                if (Environment.GetEnvironmentVariable("PHILTER_CHECK_MODE") == "write") { Write(app, database); }
                File.WriteAllLines(file, Read(database));
            }
        }
        catch (Exception ex)
        {
            exitCode = 1;
            File.WriteAllText(file + ".error", ex.ToString());
        }
        Environment.Exit(exitCode);
    }

    private static dynamic Repository(Assembly app, string name, object database)
    {
        return Activator.CreateInstance(app.GetType("PhilterData." + name + "Repository", true), database);
    }

    private static dynamic Entity(Assembly app, string name)
    {
        return Activator.CreateInstance(app.GetType("PhilterData." + name + "Entity", true));
    }

    private static void Write(Assembly app, object database)
    {
        dynamic policy = Entity(app, "Policy");
        policy.Name = "Upgrade check";
        policy.Description = "Made before the upgrade";
        policy.Json = Environment.GetEnvironmentVariable("PHILTER_CHECK_POLICY");
        Repository(app, "Policy", database).Insert(policy);

        dynamic context = Entity(app, "Context");
        context.Name = "Upgrade check";
        Repository(app, "Context", database).Insert(context);

        dynamic settingsRepository = Repository(app, "Settings", database);
        dynamic settings = settingsRepository.GetSettings();
        settings.OutputToOriginalLocation = false;
        settings.CustomOutputFolder = Environment.GetEnvironmentVariable("PHILTER_CHECK_OUTPUT");
        settings.RedactedSuffix = "_kept";
        settingsRepository.SaveSettings(settings);

        dynamic document = Entity(app, "RedactionQueue");
        document.Name = "C:\\upgrade-check.txt";
        document.Status = "Completed";
        document.Policy = "Upgrade check";
        document.Context = "Upgrade check";
        Repository(app, "RedactionQueue", database).Insert(document);

        dynamic version = Entity(app, "RedactionVersion");
        version.DocumentId = document.Id;
        version.Version = 1;
        version.SourcePath = document.Name;
        version.Policy = "Upgrade check";
        Repository(app, "RedactionVersion", database).Insert(version);

        dynamic span = Entity(app, "RedactionSpan");
        span.VersionId = version.Id;
        span.Text = "George";
        span.Replacement = "Martha";
        Repository(app, "RedactionSpan", database).Insert(span);
    }

    // One line for each field of each record: collection, id, field, value.
    private static List<string> Read(dynamic database)
    {
        var lines = new List<string>();
        foreach (string collection in database.GetCollectionNames())
        {
            foreach (dynamic record in database.GetCollection(collection).FindAll())
            {
                foreach (dynamic field in record)
                {
                    lines.Add(collection + "\t" + record["_id"].ToString() + "\t" + field.Key + "\t" + field.Value.ToString());
                }
            }
        }
        return lines;
    }
}
'@

$policyJson = '{"identifiers":{"emailAddress":{"emailAddressFilterStrategies":[{"strategy":"RANDOM_REPLACE","replacementScope":"CONTEXT"}]}}}'

function Write-Check([string]$Name, [string[]]$Found) {
    $Found = @($Found | Where-Object { $_ })
    Write-Host ("  {0,-6} {1}" -f $(if ($Found) { 'FAILED' } else { 'ok' }), $Name)
    foreach ($problem in $Found) { $problems.Add($problem); Write-Host "           $problem" }
}

function Get-AppEntries {
    foreach ($root in 'HKCU:\Software', 'HKLM:\Software', 'HKLM:\Software\WOW6432Node') {
        Get-ItemProperty "$root\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue |
            Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -like 'Philter Desktop*' }
    }
}

# "1.5.0" from "1.5.0.0" or "1.5.0".
function Get-ShortVersion([string]$Version) { ([version]$Version.Trim()).ToString(3) }

# Runs a program and returns its exit code and output. Throws if it hangs.
function Invoke-Program([string]$Path, [string[]]$Arguments, [int]$Seconds = 120) {
    $out = Join-Path $workFolder 'stdout.txt'
    $err = Join-Path $workFolder 'stderr.txt'
    $process = Start-Process $Path -ArgumentList $Arguments -PassThru -RedirectStandardOutput $out -RedirectStandardError $err
    $null = $process.Handle # keeps ExitCode readable after it exits
    if (-not $process.WaitForExit($Seconds * 1000)) {
        # Setup does its work in a child process, so stop that too.
        & taskkill.exe /T /F /PID $process.Id | Out-Null
        throw "$([IO.Path]::GetFileName($Path)) $Arguments did not finish in $Seconds seconds."
    }
    [pscustomobject]@{ ExitCode = $process.ExitCode; Output = ((Get-Content $out -Raw) + (Get-Content $err -Raw)) }
}

function Install-Release([string]$SetupFile, [string]$Log) {
    $scope = if ($AllUsers) { '/ALLUSERS' } else { '/CURRENTUSER' }
    $result = Invoke-Program $SetupFile @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', $scope, "/LOG=`"$Log`"") 900
    if ($result.ExitCode -ne 0) { throw "$SetupFile failed with exit code $($result.ExitCode). See $Log." }
}

# Opens the app in the notification area, as at sign-in, then stops it.
function Start-AppOnce {
    $process = Start-Process $script:app -ArgumentList '--minimized' -PassThru
    $null = $process.Handle
    if ($process.WaitForExit(20000)) { return "The app closed by itself with exit code $($process.ExitCode)." }
    Stop-Process -Id $process.Id -Force
    $process.WaitForExit()
    $log = Join-Path $dataFolder 'application.log'
    if ((Test-Path $log) -and (Select-String -Path $log -Pattern 'Unhandled exception' -Quiet)) { return "The app reported an error. See $log." }
}

# Reads all the data with the installed release, after writing the test data if asked to.
function Read-Data([string]$Mode, [string]$File) {
    $env:PHILTER_CHECK_MODE = $Mode
    $env:PHILTER_CHECK_FILE = $File
    $env:PHILTER_CHECK_POLICY = $policyJson
    $env:PHILTER_CHECK_OUTPUT = Join-Path $workFolder 'output'
    $env:DOTNET_STARTUP_HOOKS = Join-Path $workFolder 'UpgradeCheckHook.dll'
    try { $result = Invoke-Program $script:app @('--help') }
    finally { Remove-Item Env:DOTNET_STARTUP_HOOKS, Env:PHILTER_CHECK_* }
    if (Test-Path "$File.error") { throw "The installed release could not open the data: $(Get-Content "$File.error" -TotalCount 1). See $File.error." }
    if (-not (Test-Path $File)) { throw "The installed release did not read the data (exit code $($result.ExitCode))." }
    $records = @{}
    foreach ($line in [IO.File]::ReadAllLines($File)) {
        $collection, $id, $field, $value = $line -split "`t", 4
        $key = "$collection $id"
        if (-not $records.ContainsKey($key)) { $records[$key] = @{} }
        $records[$key][$field] = $value
    }
    $records
}

# Redacts a file from the command line with the saved policy, context, and settings; returns the stand-in used.
function Get-Redacted([string]$Name) {
    $file = Join-Path $workFolder "$Name.txt"
    Set-Content -LiteralPath $file -Value "Contact $email today." -Encoding Ascii
    $result = Invoke-Program $script:app @('/p', '"Upgrade check"', '/c', '"Upgrade check"', "`"$file`"")
    $output = Join-Path $workFolder "output\${Name}_kept.txt"
    if ($result.ExitCode -ne 0) { throw "Redacting with the saved policy failed: $($result.Output)" }
    if (-not (Test-Path $output)) { throw "The saved output folder and file name ending were not used: $($result.Output)" }
    $text = (Get-Content $output -Raw).Trim()
    if ($text -notmatch '^Contact (.+) today\.$' -or $Matches[1] -eq $email) { throw "The saved policy did not redact the email address: $text" }
    $Matches[1]
}

# Settings that a release removed on purpose. They go away the next time settings are saved.
$retiredSettings = @('RegexMatchTimeoutSeconds') # 1.5.0

function Compare-Data($Before, $After) {
    # 1.5.0 moved a policy's description into the policy. True when that is the only change.
    function Test-DescriptionMoved($Old, $New) {
        if (-not $Old['Description'] -or $New['Description']) { return $false }
        try {
            # The values are JSON text, and a policy is JSON text inside that.
            $was = $Old['Json'] | ConvertFrom-Json | ConvertFrom-Json
            $now = $New['Json'] | ConvertFrom-Json | ConvertFrom-Json
            if ($now.metadata.description -cne ($Old['Description'] | ConvertFrom-Json)) { return $false }
            $now.metadata.PSObject.Properties.Remove('description')
            if (-not @($now.metadata.PSObject.Properties).Count) { $now.PSObject.Properties.Remove('metadata') }
            ($was | ConvertTo-Json -Depth 50 -Compress) -ceq ($now | ConvertTo-Json -Depth 50 -Compress)
        }
        catch { $false }
    }
    foreach ($key in ($Before.Keys | Sort-Object)) {
        $old = $Before[$key]
        $label = if ($old['Name']) { "$key ($($old['Name']))" } else { $key }
        if (-not $After.ContainsKey($key)) { "Lost: $label"; continue }
        $moved = $key -like 'policies *' -and (Test-DescriptionMoved $old $After[$key])
        foreach ($field in $old.Keys) {
            if ($moved -and $field -in 'Description', 'Json') { continue }
            # Changes whenever settings are saved.
            if ($field -eq 'LastModified') { continue }
            # The database leaves out empty values, so a missing field is one that was cleared.
            if (-not $After[$key].ContainsKey($field)) {
                if ($key -notlike 'settings *' -or $retiredSettings -notcontains $field) { "Lost: $label $field was $($old[$field])" }
                continue
            }
            if ($After[$key][$field] -cne $old[$field]) { "Changed: $label $field was $($old[$field]), now $($After[$key][$field])" }
        }
    }
}

# Runs each entry's own uninstaller. Carries on after a failure, so that everything else is still cleaned up.
function Uninstall-Apps($Entries) {
    foreach ($entry in $Entries) {
        try {
            $uninstaller = $entry.UninstallString.Trim('"')
            $null = Start-Process $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru
            # It continues from a copy of itself and deletes the original last, so wait for that, not the process.
            for ($i = 0; $i -lt 120 -and (Test-Path -LiteralPath $uninstaller); $i++) { Start-Sleep -Milliseconds 500 }
            if (Test-Path -LiteralPath $uninstaller) { "$uninstaller did not finish" }
        }
        catch { "$($entry.DisplayName) $($entry.DisplayVersion) could not be uninstalled: $_" }
    }
    foreach ($root in @($Entries | ForEach-Object { $_.InstallLocation } | Select-Object -Unique)) {
        for ($i = 0; $i -lt 20 -and (Test-Path -LiteralPath $root); $i++) { Start-Sleep -Milliseconds 500 }
        if (Test-Path -LiteralPath $root) { "The program folder is still there after uninstalling: $root" }
    }
}

foreach ($file in $PreviousSetupFile, $NewSetupFile) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { Write-Host "Setup file not found: $file"; Write-Host 'Result: FAILED'; exit 1 }
}
$PreviousSetupFile = (Resolve-Path -LiteralPath $PreviousSetupFile).ProviderPath
$NewSetupFile = (Resolve-Path -LiteralPath $NewSetupFile).ProviderPath

# Nothing below this may run on a machine where someone uses the app.
if ((Test-Path $dataFolder) -or (Get-AppEntries) -or (Get-Process PhilterDesktop -ErrorAction SilentlyContinue)) {
    Write-Host "Philter Desktop or its data ($dataFolder) is already on this machine. Nothing was changed."
    Write-Host 'Run this on a clean test machine.'
    Write-Host 'Result: FAILED'
    exit 1
}

New-Item -ItemType Directory -Force $workFolder, (Join-Path $workFolder 'output'), $LogFolder | Out-Null
$LogFolder = (Resolve-Path -LiteralPath $LogFolder).ProviderPath
Get-ChildItem -LiteralPath $LogFolder -File | Where-Object { $_.Name -match '^(previous|new)-(setup\.log|data\.txt(\.error)?)$' } | Remove-Item
$newLog = Join-Path $LogFolder 'new-setup.log'

try {
    $previousVersion = Get-ShortVersion (Get-Item -LiteralPath $PreviousSetupFile).VersionInfo.FileVersion
    $newVersion = Get-ShortVersion (Get-Item -LiteralPath $NewSetupFile).VersionInfo.FileVersion
    if ([version]$previousVersion -ge [version]$newVersion) { throw "$previousVersion is not older than $newVersion." }
    Add-Type -TypeDefinition $hookSource -ReferencedAssemblies System.Core, Microsoft.CSharp -OutputAssembly (Join-Path $workFolder 'UpgradeCheckHook.dll')

    Write-Host "Installing $previousVersion ..."
    Install-Release $PreviousSetupFile (Join-Path $LogFolder 'previous-setup.log')
    $folder = @(Get-AppEntries)[0].InstallLocation.TrimEnd('\')
    $app = Join-Path $folder 'PhilterDesktop.exe'
    Write-Check "$previousVersion starts" (Start-AppOnce)
    $null = Read-Data 'write' (Join-Path $LogFolder 'previous-data.txt')
    $standIn = Get-Redacted 'before'
    $before = Read-Data 'read' (Join-Path $LogFolder 'previous-data.txt')
    $missing = foreach ($collection in 'policies', 'contexts', 'contextentries', 'settings', 'redaction_queue', 'redaction_versions', 'redaction_spans') {
        if (-not ($before.Keys -like "$collection *")) { "$previousVersion saved nothing in $collection" }
    }
    Write-Check "$previousVersion created $($before.Count) records" $missing

    Write-Host "Upgrading to $newVersion ..."
    Install-Release $NewSetupFile $newLog

    $entries = @(Get-AppEntries)
    Write-Check "The Apps list has one entry, showing $newVersion" $(
        if ($entries.Count -ne 1) { "The Apps list has $($entries.Count) entries: $(($entries | ForEach-Object { "$($_.DisplayName) $($_.DisplayVersion)" }) -join ', ')" }
        elseif ($entries[0].DisplayVersion -ne $newVersion) { "The Apps list shows version $($entries[0].DisplayVersion), not $newVersion" })

    # Setup's log names every file it installed. Anything else in the folder came from the previous release.
    # Inno Setup 7 puts \\?\ before the paths.
    $installed = @(Select-String -LiteralPath $newLog -Pattern 'Dest filename: (?:\\\\\?\\)?(.+)$' | ForEach-Object { $_.Matches[0].Groups[1].Value.Trim() })
    Write-Check 'No files are left from the previous release' $(
        if (-not $installed) { "No installed files are listed in $newLog" }
        else {
            Get-ChildItem -LiteralPath $folder -Recurse -File -Force |
                Where-Object { $_.Name -notmatch '^unins\d+\.' -and $installed -notcontains $_.FullName } |
                ForEach-Object { "Left behind: $($_.FullName)" }
        })

    Write-Check "$newVersion starts" (Start-AppOnce)
    Write-Check 'The saved policy, context, and settings still work' $(
        try { $now = Get-Redacted 'after'; if ($now -cne $standIn) { "The saved context gave $now for $email, not $standIn" } } catch { "$_" })
    Write-Check 'All saved data is still there' $(
        try { Compare-Data $before (Read-Data 'read' (Join-Path $LogFolder 'new-data.txt')) } catch { "$_" })

    $test = Invoke-Program $app @('--selftest') 300
    $line = ($test.Output -split "`r?`n" | Where-Object { $_ -like 'Result:*' }) -join ' '
    # The self-test exits with 0 when the name model is missing, so its result line has to say names were tested.
    Write-Check 'The self-test passes' $(
        if ($test.ExitCode -ne 0 -or $line -notlike '*incl. name detection') { "The self-test failed (exit code $($test.ExitCode)): $($test.Output)" })
}
catch { Write-Check 'The check finished' "$_" }
finally {
    Write-Host 'Cleaning up ...'
    Write-Check 'The app uninstalls' (Uninstall-Apps @(Get-AppEntries))
    $log = Join-Path $dataFolder 'application.log'
    if (Test-Path $log) { Copy-Item $log $LogFolder -Force }
    Remove-Item -LiteralPath $dataFolder, $workFolder -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "Logs: $LogFolder"
if ($problems.Count) {
    Write-Host ''
    Write-Host "Problems ($($problems.Count)):"
    foreach ($problem in $problems) { Write-Host "  $problem" }
    Write-Host 'Result: FAILED'
    exit 1
}
Write-Host 'Result: PASSED'
exit 0
