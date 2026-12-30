/*
 * Copyright 2026 Philterd, LLC
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

using System.Diagnostics;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>
    /// Covers the parts of Installer\test-upgrade.ps1 that can run without installing anything. The whole check
    /// needs a clean machine and two real installers.
    /// </summary>
    public sealed class UpgradeCheckTests
    {
        [Fact]
        public void LostAndChangedData_IsNamed()
        {
            string[] output = RunCompare("""
                $before = @{
                    'policies 1' = @{ Name = '"mine"'; Json = '{}' }
                    'policies 2' = @{ Name = '"other"'; Json = '{}' }
                    'contexts 1' = @{ Name = '"case"' }
                    'settings 1' = @{ RedactedSuffix = '"_kept"'; LastModified = 'old'; RegexMatchTimeoutSeconds = '5'; LastPolicy = '"mine"' }
                    'redaction_spans 1' = @{ Text = '"George"' }
                    'redaction_spans 2' = @{ _id = '2'; Text = '"Anna"' }
                }
                $after = @{
                    'policies 1' = @{ Name = '"mine"'; Json = '{}'; Added = '1' }
                    'policies 2' = @{ Name = '"other"'; Json = '{ }' }
                    'settings 1' = @{ RedactedSuffix = '"_Kept"'; LastModified = 'new' }
                    'redaction_spans 2' = @{ _id = '2' }
                    'policies 3' = @{ Name = '"new"' }
                }
                """);

            Assert.Equal(new[]
            {
                "Changed: policies 2 (\"other\") Json was {}, now { }",
                "Changed: settings 1 RedactedSuffix was \"_kept\", now \"_Kept\"",
                "Lost: contexts 1 (\"case\")",
                "Lost: redaction_spans 1",
                "Lost: redaction_spans 2 Text was \"Anna\"", // the database leaves out a value that was cleared
                "Lost: settings 1 LastPolicy was \"mine\""    // unlike RegexMatchTimeoutSeconds, which 1.5.0 removed
            }, output.Where(l => l.StartsWith("Problem: ")).Select(l => l["Problem: ".Length..]).Order(StringComparer.Ordinal));
        }

        [Fact]
        public void UnchangedData_HasNoProblems()
        {
            string[] output = RunCompare("$before = @{ 'policies 1' = @{ Name = 'mine' } }; $after = @{ 'policies 1' = @{ Name = 'mine' } }");
            Assert.Equal(new[] { "done" }, output);
        }

        // 1.5.0 moves a policy's description into the policy. Anything else that changed is still reported.
        [Theory]
        [InlineData("""{"metadata":{"description":"it's mine"}}""", null)]
        [InlineData("""{"metadata":{"description":"other"}}""", "Changed,Lost")]
        [InlineData("""{"metadata":{"description":"it's mine","more":1}}""", "Changed,Lost")]
        [InlineData("{}", "Changed,Lost")]
        public void MovedDescription_IsNotLost(string added, string? problems)
        {
            string Stored(string policy) => System.Text.Json.JsonSerializer.Serialize(policy).Replace("'", "''");
            const string filters = "\"identifiers\":{\"ssn\":{\"a\":[1]}}";
            string before = "{" + filters + "}";
            string after = added == "{}" ? "{\"identifiers\":{}}" : "{" + filters + "," + added[1..];

            string[] output = RunCompare($$"""
                $before = @{ 'policies 1' = @{ Name = '"mine"'; Description = '"it''s mine"'; Json = '{{Stored(before)}}' } }
                $after = @{ 'policies 1' = @{ Name = '"mine"'; Json = '{{Stored(after)}}' } }
                """);

            Assert.Equal(problems, output.Length == 1 ? null
                : string.Join(",", output[..^1].Select(l => l.Split(' ')[1].TrimEnd(':')).Order(StringComparer.Ordinal)));
        }

        [Fact]
        public void MissingSetupFile_Fails()
        {
            (int exitCode, string output) = Run("-File", ScriptPath(), "-PreviousSetupFile", @"C:\no\such.exe", "-NewSetupFile", @"C:\no\such.exe");
            Assert.Equal(1, exitCode);
            Assert.EndsWith("Result: FAILED", output.TrimEnd());
        }

        [Fact]
        public void FailedUninstall_IsReported_AndTheNextEntryIsStillTried()
        {
            string[] output = RunFunctions("Uninstall-Apps", """
                $entries = foreach ($v in '1.4.0', '1.5.0') {
                    [pscustomobject]@{ DisplayName = 'Philter Desktop'; DisplayVersion = $v; InstallLocation = 'C:\no\such\'; UninstallString = '"C:\no\such\unins000.exe"' }
                }
                Uninstall-Apps $entries | ForEach-Object { Write-Host $_ }
                """);
            Assert.Contains(output, l => l.StartsWith("Philter Desktop 1.4.0 could not be uninstalled: "));
            Assert.Contains(output, l => l.StartsWith("Philter Desktop 1.5.0 could not be uninstalled: "));
            Assert.Equal("done", output[^1]);
        }

        [Fact]
        public void HungProgram_IsStoppedWithItsChildren()
        {
            string dir = Directory.CreateTempSubdirectory().FullName;
            try
            {
                // The outer PowerShell stands in for setup, and the inner one for the process that does the work.
                string[] output = RunFunctions("Invoke-Program", $$"""
                    $workFolder = '{{dir}}'
                    $pidFile = Join-Path $workFolder 'child.txt'
                    $inner = "`$c = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep 120' -PassThru -WindowStyle Hidden; Set-Content '$pidFile' `$c.Id; Start-Sleep 120"
                    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($inner))
                    try { Invoke-Program 'powershell.exe' @('-NoProfile', '-EncodedCommand', $encoded) 8 } catch { Write-Host "threw: $_" }
                    $child = [int](Get-Content $pidFile)
                    Start-Sleep 1
                    Write-Host "child running: $([bool](Get-Process -Id $child -ErrorAction SilentlyContinue))"
                    """);
                Assert.Contains(output, l => l.StartsWith("threw: ") && l.EndsWith("did not finish in 8 seconds."));
                Assert.Contains("child running: False", output);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        // The check uninstalls the app and deletes its data at the end, so it must first refuse to run where someone
        // already uses the app. Not run here: on a machine without the app it would go on to install.
        [Fact]
        public void ExistingDataOrApp_IsRefusedBeforeAnythingChanges()
        {
            string script = File.ReadAllText(ScriptPath());
            int guard = script.IndexOf("if ((Test-Path $dataFolder) -or (Get-AppEntries) -or (Get-Process PhilterDesktop", StringComparison.Ordinal);
            Assert.True(guard > 0);
            int exit = script.IndexOf("exit 1", guard, StringComparison.Ordinal);
            foreach (string change in new[] { "New-Item -ItemType", "Install-Release $PreviousSetupFile", "(Uninstall-Apps @(Get-AppEntries))", "Remove-Item -LiteralPath $dataFolder" })
            {
                int at = script.IndexOf(change, StringComparison.Ordinal);
                Assert.True(at > exit, $"\"{change}\" must come after the check for an existing install.");
            }
        }

        // This file's name carries the .NET version, so an upgrade never overwrites the previous one.
        [Fact]
        public void Installer_DeletesTheVersionedRuntimeFile_OnEveryArchitecture()
        {
            string iss = File.ReadAllText(Path.Combine(Path.GetDirectoryName(ScriptPath())!, "PhilterDesktop.iss"));
            Assert.Matches(@"(?m)^Type: files; Name: ""\{app\}\\mscordaccore_\*_\*_\*\.dll""\s*$", iss);
        }

        private static string[] RunCompare(string data) => RunFunctions("Compare-Data", data + """

            Compare-Data $before $after | ForEach-Object { Write-Host "Problem: $_" }
            """);

        // Loads one function (and the list of retired settings) from the script, then runs the given code.
        private static string[] RunFunctions(string function, string code)
        {
            string runner = Path.Combine(Path.GetTempPath(), $"upgrade-check-{Guid.NewGuid():N}.ps1");
            try
            {
                File.WriteAllText(runner, """
                    param($Script, $Name)
                    $ErrorActionPreference = 'Stop'
                    $ast = [System.Management.Automation.Language.Parser]::ParseFile($Script, [ref]$null, [ref]$null)
                    $f = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $Name }, $true)
                    . ([scriptblock]::Create($f.Extent.Text))
                    $a = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -eq '$retiredSettings' }, $true)
                    . ([scriptblock]::Create($a.Extent.Text))

                    """ + code + """

                    Write-Host 'done'
                    """);
                (int exitCode, string output) = Run("-File", runner, ScriptPath(), function);
                Assert.Equal(0, exitCode);
                return output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            }
            finally { File.Delete(runner); }
        }

        private static (int ExitCode, string Output) Run(params string[] arguments)
        {
            var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass" }.Concat(arguments))
            {
                start.ArgumentList.Add(argument);
            }
            start.Environment.Remove("PSModulePath"); // PowerShell 7 puts its own modules here, which 5.1 can't load
            using Process process = Process.Start(start)!;
            string output = process.StandardOutput.ReadToEnd();
            Assert.True(process.WaitForExit(60_000), "timed out");
            return (process.ExitCode, output);
        }

        private static string ScriptPath()
        {
            for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "Installer", "test-upgrade.ps1");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            throw new FileNotFoundException("Could not locate Installer\\test-upgrade.ps1 from " + AppContext.BaseDirectory);
        }
    }
}
