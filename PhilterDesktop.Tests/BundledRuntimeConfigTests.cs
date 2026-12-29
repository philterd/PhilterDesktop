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
    /// <summary>build-setup.ps1 refuses to package a .NET runtime older than its minimum. Runs the script's own check.</summary>
    public sealed class BundledRuntimeConfigTests
    {
        private const string Core = "Microsoft.NETCore.App", Desktop = "Microsoft.WindowsDesktop.App";

        private static string Framework(string name, string version) => $"{{\"name\":\"{name}\",\"version\":\"{version}\"}}";

        [Fact]
        public void Check_AcceptsTheMinimumOrLater_AndRefusesEverythingElse()
        {
            string dir = Directory.CreateTempSubdirectory("runtime-").FullName;
            try
            {
                var cases = new (string Name, string? Frameworks, bool Accepted)[]
                {
                    ("same", Framework(Core, "10.0.16") + "," + Framework(Desktop, "10.0.16"), true),
                    ("later", Framework(Core, "10.0.100") + "," + Framework(Desktop, "10.0.17"), true),
                    ("old", Framework(Core, "10.0.15") + "," + Framework(Desktop, "10.0.15"), false),
                    ("digits", Framework(Core, "10.0.9") + "," + Framework(Desktop, "10.0.9"), false), // not compared as text
                    ("old-desktop", Framework(Core, "10.0.16") + "," + Framework(Desktop, "10.0.15"), false),
                    ("preview", Framework(Core, "10.0.17-rc.1") + "," + Framework(Desktop, "10.0.17-rc.1"), false),
                    ("no-desktop", Framework(Core, "10.0.16"), false),
                    ("no-file", null, false)
                };
                foreach (var (name, frameworks, _) in cases)
                {
                    Directory.CreateDirectory(Path.Combine(dir, name));
                    if (frameworks is not null)
                    {
                        File.WriteAllText(Path.Combine(dir, name, "PhilterDesktop.runtimeconfig.json"),
                            "{\"runtimeOptions\":{\"includedFrameworks\":[" + frameworks + "]}}");
                    }
                }

                string[] output = RunCheck(dir, cases.Select(c => c.Name));

                Assert.All(cases, c => Assert.Contains($"{c.Name}={(c.Accepted ? "ok" : "refused")}", output));
                Assert.Contains(output, line => line.Contains($"{Core} 10.0.15 (minimum 10.0.16)")); // printed
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void Build_ChecksEveryArchitecture_BeforePackaging()
        {
            string script = File.ReadAllText(ScriptPath());
            int loop = script.IndexOf("foreach ($rid in $Runtime)", StringComparison.Ordinal);
            int check = script.IndexOf("if (-not $FrameworkDependent) { Assert-BundledRuntime -Dir $publishDir -Minimum $minimumRuntime }", StringComparison.Ordinal);
            int loopEnd = script.IndexOf("$publishDirs[$archLabel] = $publishDir", StringComparison.Ordinal);
            Assert.True(loop >= 0 && loop < check && check < loopEnd, "The runtime check must run for each published architecture.");
        }

        // Loads only the function from the script, then runs it on each folder.
        private static string[] RunCheck(string dir, IEnumerable<string> names)
        {
            string runner = Path.Combine(dir, "run.ps1");
            File.WriteAllText(runner,
                "param($Script, $Dir)\n$ErrorActionPreference = 'Stop'\n" +
                "$ast = [System.Management.Automation.Language.Parser]::ParseFile($Script, [ref]$null, [ref]$null)\n" +
                "$f = $ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Assert-BundledRuntime' }, $true)\n" +
                ". ([scriptblock]::Create($f.Extent.Text))\n" +
                "foreach ($n in " + string.Join(",", names.Select(n => $"'{n}'")) + ") {\n" +
                "  try { Assert-BundledRuntime -Dir (Join-Path $Dir $n) -Minimum '10.0.16'; Write-Host \"$n=ok\" } catch { Write-Host \"$n=refused\" }\n}\n");
            var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", runner, ScriptPath(), dir })
            {
                start.ArgumentList.Add(argument);
            }
            using Process process = Process.Start(start)!;
            string output = process.StandardOutput.ReadToEnd();
            Assert.True(process.WaitForExit(60_000), "timed out");
            return output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }

        private static string ScriptPath()
        {
            for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "Installer", "build-setup.ps1");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            throw new FileNotFoundException("Could not locate Installer\\build-setup.ps1 from " + AppContext.BaseDirectory);
        }
    }
}
