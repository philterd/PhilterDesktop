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
    /// Runs Installer\test-signatures.ps1, the release check that everything installed is signed. Files from the
    /// .NET runtime stand in for a signed release, so "ours" is Microsoft in most of these.
    /// </summary>
    public sealed class SignatureCheckTests : IDisposable
    {
        private const string Microsoft = "Microsoft Corporation";
        private static readonly string Signed = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll");
        private static readonly string Unsigned = typeof(SignatureCheckTests).Assembly.Location;

        private readonly string _dir = Directory.CreateTempSubdirectory("signed [1] ").FullName; // brackets are wildcards in PowerShell
        private readonly string _setup;
        private readonly string _app;

        public SignatureCheckTests()
        {
            _setup = Path.Combine(_dir, "setup.exe");
            _app = Path.Combine(_dir, "app");
            Directory.CreateDirectory(Path.Combine(_app, "runtimes", "native"));
            foreach (string file in new[] { _setup, InApp("PhilterDesktop.exe"), InApp("unins000.exe"), InApp("Library.dll"), InApp(@"runtimes\native\Deep.dll") })
            {
                File.Copy(Signed, file);
            }
            File.WriteAllText(InApp("readme.txt"), "not a program");
        }

        public void Dispose() => Directory.Delete(_dir, recursive: true);

        private string InApp(string name) => Path.Combine(_app, name);

        private (int ExitCode, string Output) Check(string publisher = Microsoft) =>
            Run("-File", ScriptPath(), "-SetupFile", _setup, "-InstallDir", _app, "-Publisher", publisher);

        private static (int ExitCode, string Output) Run(params string[] arguments)
        {
            var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass" }.Concat(arguments))
            {
                start.ArgumentList.Add(argument);
            }
            // PowerShell 7 puts its own modules here, which 5.1 can't load.
            start.Environment.Remove("PSModulePath");
            using Process process = Process.Start(start)!;
            string output = process.StandardOutput.ReadToEnd();
            Assert.True(process.WaitForExit(60_000), "timed out");
            return (process.ExitCode, output);
        }

        private static string[] Problems(string output) =>
            output[output.IndexOf("Problems (", StringComparison.Ordinal)..].Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[1..^1];

        private static void AssertFailed((int ExitCode, string Output) result, params string[] problems)
        {
            Assert.Equal(1, result.ExitCode);
            Assert.EndsWith("Result: FAILED", result.Output.TrimEnd());
            Assert.Equal(problems.Order(), Problems(result.Output).Order());
        }

        [Fact]
        public void EverythingSigned_Passes()
        {
            (int exitCode, string output) = Check();
            Assert.True(exitCode == 0, output);
            Assert.EndsWith("Result: PASSED", output.TrimEnd());
            Assert.Contains("Checked 4 installed files.", output);
        }

        [Fact]
        public void UnsignedAndChangedFiles_AreListedWithTheirStatus()
        {
            File.Copy(Unsigned, InApp(@"runtimes\native\Deep.dll"), overwrite: true);
            byte[] changed = File.ReadAllBytes(Signed);
            changed[changed.Length / 4] ^= 0xFF;
            File.WriteAllBytes(InApp("Library.dll"), changed);
            AssertFailed(Check(), $"NotSigned: {InApp(@"runtimes\native\Deep.dll")}", $"HashMismatch: {InApp("Library.dll")}");
        }

        [Fact]
        public void UnsignedBuild_FailsUnlessSkipped()
        {
            foreach (string file in new[] { _setup, InApp("PhilterDesktop.exe"), InApp("unins000.exe") })
            {
                File.Copy(Unsigned, file, overwrite: true);
            }
            AssertFailed(Check(), $"NotSigned: {_setup}", $"NotSigned: {InApp("PhilterDesktop.exe")}", $"NotSigned: {InApp("unins000.exe")}");

            (int exitCode, string output) = Run("-File", ScriptPath(), "-SetupFile", _setup, "-InstallDir", _app, "-Skip");
            Assert.Equal(0, exitCode);
            Assert.EndsWith("Result: SKIPPED", output.TrimEnd());
            Assert.DoesNotContain("PASSED", output);
        }

        [Fact]
        public void SignedBySomeoneElse_FailsForOurFilesOnly()
        {
            // The default publisher, and one that is only part of the real name.
            foreach (string publisher in new[] { "Philterd LLC", "Microsoft" })
            {
                string by = $"Signed by '{Microsoft}', not '{publisher}': ";
                AssertFailed(Check(publisher), by + _setup, by + InApp("PhilterDesktop.exe"), by + InApp("unins000.exe"));
            }
        }

        [Fact]
        public void MissingFiles_Fail()
        {
            File.Delete(_setup);
            File.Delete(InApp("PhilterDesktop.exe"));
            File.Move(InApp("unins000.exe"), InApp(@"runtimes\unins000.exe"));
            AssertFailed(Check(), $"Setup file not found: {_setup}", $"PhilterDesktop.exe not found in {_app}",
                $"Uninstaller (unins000.exe) not found in {_app}");
            AssertFailed(Run("-File", ScriptPath()), "Setup file not found:", "Program folder not found:");
        }

        [Fact]
        public void OurSignatureWithoutATimestamp_Fails()
        {
            // A function replaces the cmdlet to hide the timestamp on every file, since a real file like that
            // needs a trusted certificate to make. Only files signed by the publisher need one.
            string runner = Path.Combine(_dir, "runner.ps1");
            File.WriteAllText(runner, """
                param($Script, $Setup, $App, $Publisher)
                function Get-AuthenticodeSignature($LiteralPath) {
                    $real = Microsoft.PowerShell.Security\Get-AuthenticodeSignature -LiteralPath $LiteralPath
                    [pscustomobject]@{ Status = $real.Status; SignerCertificate = $real.SignerCertificate; TimeStamperCertificate = $null }
                }
                & $Script -SetupFile $Setup -InstallDir $App -Publisher $Publisher
                exit $LASTEXITCODE
                """);
            AssertFailed(Run("-File", runner, ScriptPath(), _setup, _app, Microsoft),
                new[] { _setup, InApp("PhilterDesktop.exe"), InApp("unins000.exe"), InApp("Library.dll"), InApp(@"runtimes\native\Deep.dll") }
                    .Select(f => $"Not timestamped: {f}").ToArray());
            Assert.DoesNotContain("Not timestamped", Run("-File", runner, ScriptPath(), _setup, _app, "Philterd LLC").Output);
        }

        private static string ScriptPath()
        {
            for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "Installer", "test-signatures.ps1");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            throw new FileNotFoundException("Could not locate Installer\\test-signatures.ps1 from " + AppContext.BaseDirectory);
        }
    }
}
