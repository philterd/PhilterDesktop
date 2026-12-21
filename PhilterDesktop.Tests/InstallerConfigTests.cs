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

using System.Text.RegularExpressions;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>
    /// Guards how the installer presents itself to Windows and to the user. These assert on
    /// Installer\PhilterDesktop.iss, not runtime behavior. Architecture wiring lives in
    /// <see cref="Arm64BuildConfigTests"/>.
    /// </summary>
    public sealed class InstallerConfigTests
    {
        [Fact]
        public void AddRemovePrograms_ShowsTheAppNameWithoutTheVersion()
        {
            // Inno defaults the Add/Remove Programs name to AppVerName ("Philter Desktop version
            // 1.1.0"). The version has its own column there, so the name carries only the app name.
            Assert.Contains("UninstallDisplayName={#AppName}", InnoScript());
        }

        [Fact]
        public void AddRemovePrograms_StillReportsTheVersion()
        {
            // UninstallDisplayName only renames the entry; AppVersion is what fills the Version
            // column, so dropping it would hide the version rather than tidy the name.
            Assert.Contains("AppVersion={#AppVersion}", InnoScript());
        }

        [Fact]
        public void SetupFile_HasTheAppVersionAsItsFileVersion()
        {
            // Without it, the setup file's "File version" in Explorer is 0.0.0.0.
            Assert.Contains("VersionInfoVersion={#AppVersion}", InnoScript());
        }

        [Fact]
        public void DefaultAppVersion_IsNumeric_AsVersionInfoVersionRequires()
        {
            Match m = Regex.Match(InnoScript(), "#define AppVersion \"([^\"]*)\"");
            Assert.True(m.Success);
            Assert.Matches(@"^\d+\.\d+\.\d+(\.\d+)?$", m.Groups[1].Value);
        }

        [Fact]
        public void AppId_IsPinned_SoUpgradesReplaceThePriorInstall()
        {
            // A changed AppId makes Windows treat a new release as a separate product, leaving the
            // old one installed alongside it.
            Assert.Contains("AppId={{B7E5A3D2-9C41-4E8A-A1F6-2D0C7B9E4F31}", InnoScript());
        }

        [Fact]
        public void Install_DefaultsToPerUser_WithoutRequiringAdmin()
        {
            Assert.Contains("PrivilegesRequired=lowest", InnoScript());
        }

        [Fact]
        public void Install_AcceptsAllUsersAndCurrentUserOnTheCommandLine()
        {
            // "commandline" is what makes the /CURRENTUSER and /ALLUSERS switches work. The user docs
            // (docs/docs/getting-started.md, "Installing without the wizard") tell people to pass
            // /CURRENTUSER for an unattended install, so dropping it would break a documented flow.
            Assert.Contains("PrivilegesRequiredOverridesAllowed=dialog commandline", InnoScript());
        }

        [Fact]
        public void DesktopIcon_IsTickedInTheWizard()
        {
            Assert.DoesNotContain("Flags: unchecked", TaskEntry("desktopicon"));
        }

        [Fact]
        public void StartAtSignIn_IsNotOfferedByTheInstaller()
        {
            // It's turned on from the app's Settings instead; the installer neither offers nor writes it.
            string[] lines = InnoScript().Split('\n').Select(l => l.Trim()).ToArray();
            Assert.DoesNotContain(lines, l => l.StartsWith("Name: \"autostart\"", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.StartsWith("Root: HKCU; Subkey: \"Software\\Microsoft\\Windows\\CurrentVersion\\Run\"", StringComparison.Ordinal));
        }

        [Fact]
        public void Uninstall_StillRemovesTheSignInEntry_HoweverItWasSet()
        {
            // The app's Settings toggle (or an older installer) may have written it.
            Assert.Matches(@"RegDeleteValue\(HKEY_CURRENT_USER,\s+'Software\\Microsoft\\Windows\\CurrentVersion\\Run', 'PhilterDesktop'\);", InnoScript());
        }

        [Fact]
        public void ASilentInstall_AddsTheDesktopIconOnlyWhenAsked()
        {
            // The task is ticked, so the shortcut itself checks: the docs promise an unattended install adds
            // no desktop icon unless /TASKS or /MERGETASKS names it.
            string iss = InnoScript();
            string shortcut = Assert.Single(
                iss.Split('\n').Select(l => l.Trim()),
                l => l.StartsWith("Name: \"{autodesktop}", StringComparison.Ordinal));

            Assert.Contains("Tasks: desktopicon; Check: DesktopIconWanted", shortcut);
            Assert.Contains("Result := not WizardSilent or TaskRequestedOnCommandLine('desktopicon');", iss);
            Assert.Contains("if Pos('/TASKS=', Uppercase(Param)) = 1 then", iss);
            Assert.Contains("else if Pos('/MERGETASKS=', Uppercase(Param)) = 1 then", iss);
            Assert.Contains("if (Item = Lowercase(Name)) or (Item = '*' + Lowercase(Name)) then", iss);
        }

        [Theory]
        [InlineData("WizardImageFile", 164.0 / 314.0)] // the Welcome and Finished pages' side panel
        [InlineData("WizardSmallImageFile", 1.0)]      // the square in the other pages' corner
        public void WizardImages_ArePhilterThemed_AndShapedForTheirSpace(string directive, double aspect)
        {
            Match m = Regex.Match(InnoScript(), @"(?m)^" + directive + @"=(.+)$");
            Assert.True(m.Success, directive + " isn't set, so the installer shows Inno's generic image.");
            string iss = InstallerPath();
            string image = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(iss)!, m.Groups[1].Value.Trim()));
            Assert.True(File.Exists(image), "Missing " + image + ".");

            using var bitmap = new System.Drawing.Bitmap(image);
            Assert.InRange((double)bitmap.Width / bitmap.Height, aspect * 0.98, aspect * 1.02);
            // Sharp at high display scaling (Inno recommends more than 202x386 and 58x58).
            Assert.True(bitmap.Width >= (aspect < 1 ? 202 : 58), $"{image} is {bitmap.Width}px wide.");
        }

        [Fact]
        public void Setup_OpensOnTheWelcomePage_SoTheArtworkIsSeen()
        {
            // Inno 6 skips the Welcome page unless told otherwise; without it the side panel only shows at the end.
            Assert.Matches(@"(?m)^DisableWelcomePage=no\s*$", InnoScript());
        }

        private static string InstallerPath()
        {
            for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "Installer", "PhilterDesktop.iss");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            throw new FileNotFoundException("Could not locate Installer\\PhilterDesktop.iss");
        }

        private static string TaskEntry(string task) => Assert.Single(
            InnoScript().Split('\n').Select(l => l.Trim()),
            l => l.StartsWith("Name: \"" + task + "\"", StringComparison.Ordinal));

        [Fact]
        public void SilentUninstall_NeverAsksAboutSavedData()
        {
            // A scripted uninstall must not stop on the "also remove your data?" dialog: it would hang
            // unattended, and deletes policies, contexts, settings and redaction history if answered
            // Yes. UninstallSilent covers a bare /VERYSILENT (plain MsgBox ignores /SUPPRESSMSGBOXES
            // and displays anyway), so the prompt is reachable only with a person there to answer it.
            Assert.Contains("not UninstallSilent", InnoScript());
        }

        [Fact]
        public void SavedDataPrompt_DefaultsToKeepingTheData()
        {
            string iss = InnoScript();

            // SuppressibleMsgBox with an explicit IDNO default, not MsgBox: the suppressed answer must
            // be "keep". MB_DEFBUTTON2 makes No the default button for the interactive case too.
            Assert.Contains("SuppressibleMsgBox(", iss);
            Assert.Contains("MB_YESNO or MB_DEFBUTTON2, IDNO)", iss);
        }

        [Fact]
        public void SavedData_IsDeletedOnlyOnAnExplicitYes()
        {
            // The one DelTree of the data directory must sit behind the = IDYES test, so no other path
            // can reach it.
            string iss = InnoScript();
            string[] lines = iss.Split('\n').Select(l => l.Trim()).ToArray();

            int delete = Array.FindIndex(lines, l => l.StartsWith("DelTree(DataDir", StringComparison.Ordinal));
            Assert.True(delete >= 0, "The data-directory DelTree call is gone; this test needs updating.");
            Assert.Equal(1, lines.Count(l => l.StartsWith("DelTree(DataDir", StringComparison.Ordinal)));

            string guard = string.Join(" ", lines[Math.Max(0, delete - 8)..delete]);
            Assert.Contains("= IDYES then", guard);
        }

        // The app's first-run screen is the one place users accept the EULA (per Windows user, per app
        // version); a setup-wizard license page would be a second, unrecorded acceptance.
        [Fact]
        public void Installer_HasNoLicensePage() =>
            Assert.DoesNotMatch(@"(?m)^\s*LicenseFile\s*=", InnoScript());

        // The app links the live EULA on philterd.ai, so no copy ships (a copy would go stale between releases).
        [Fact]
        public void Installer_DoesNotShipAnEulaCopy()
        {
            string iss = InnoScript();
            Assert.DoesNotMatch(@"(?m)^Source:.*philterd-eula", iss);
            Assert.DoesNotContain("philterd-eula.txt\"; Check", iss); // no longer listed in Excludes either
        }

        // Upgrades remove the stale copy earlier releases installed.
        [Fact]
        public void Installer_DeletesTheEulaCopyEarlierReleasesShipped()
        {
            string iss = InnoScript();
            int section = iss.IndexOf("[InstallDelete]", StringComparison.Ordinal);
            Assert.True(section >= 0);
            int next = iss.IndexOf("\n[", section + 1, StringComparison.Ordinal);
            string body = next < 0 ? iss[section..] : iss[section..next];
            Assert.Contains(@"Type: files; Name: ""{app}\philterd-eula.txt""", body);
        }

        // The installer build no longer downloads the EULA.
        [Fact]
        public void InstallerBuild_DoesNotDownloadTheEula()
        {
            string script = BuildScript();
            Assert.DoesNotMatch(@"(?im)^(?!\s*#).*(Invoke-WebRequest|DownloadFile|curl|Start-BitsTransfer).*eula", script);
            Assert.DoesNotContain("philterd.ai/philterd-eula", script, StringComparison.OrdinalIgnoreCase);
        }

        // Publish keeps old output and the installer packages the whole publish dir, so the build
        // removes a copy left by an earlier build and refuses to package one.
        [Fact]
        public void InstallerBuild_RemovesAndRejectsALeftoverEulaCopy()
        {
            string script = BuildScript();
            int remove = script.IndexOf("Remove-Item -LiteralPath $staleEula", StringComparison.Ordinal);
            int publish = script.IndexOf("dotnet publish $proj", StringComparison.Ordinal);
            int reject = publish < 0 ? -1 : script.IndexOf("if (Test-Path -LiteralPath $staleEula) {", publish, StringComparison.Ordinal);
            int compile = publish < 0 ? -1 : script.IndexOf("ISCC", publish, StringComparison.OrdinalIgnoreCase);
            Assert.True(remove >= 0 && publish > remove, "the leftover copy is removed before publishing");
            Assert.True(reject > publish, "the publish output is checked after publishing");
            Assert.True(compile < 0 || compile > reject, "the check runs before the installer is compiled");
            Assert.Contains("throw \"philterd-eula.txt is in the publish output", script);
            Assert.Contains("Join-Path $publishDir 'philterd-eula.txt'", script);
        }

        // Nothing in the project copies an EULA into the build output.
        [Fact]
        public void Project_DoesNotBundleAnEula()
        {
            string root = Path.GetDirectoryName(Path.GetDirectoryName(InnoScriptPath()))!;
            foreach (string csproj in Directory.GetFiles(root, "*.csproj", SearchOption.AllDirectories))
            {
                if (csproj.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                    csproj.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                {
                    continue;
                }
                Assert.DoesNotContain("eula", File.ReadAllText(csproj), StringComparison.OrdinalIgnoreCase);
            }
            Assert.Empty(Directory.GetFiles(Path.Combine(root, "PhilterDesktop"), "*eula*.txt", SearchOption.TopDirectoryOnly));
            Assert.False(File.Exists(Path.Combine(root, "philterd-eula.txt")));
        }

        // The app never falls back to a local EULA file: the license screen only links the live one.
        [Fact]
        public void App_HasNoFallbackEulaFile()
        {
            string root = Path.GetDirectoryName(Path.GetDirectoryName(InnoScriptPath()))!;
            string app = Path.Combine(root, "PhilterDesktop");
            foreach (string cs in Directory.GetFiles(app, "*.cs", SearchOption.AllDirectories))
            {
                if (cs.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                    cs.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                {
                    continue;
                }
                Assert.DoesNotMatch(@"(?i)eula[^""]*\.(txt|rtf|md|html?)""", File.ReadAllText(cs));
            }
        }

        private static string BuildScript() =>
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(InnoScriptPath())!, "build-setup.ps1"));

        private static string InnoScript() => File.ReadAllText(InnoScriptPath());

        private static string InnoScriptPath()
        {
            for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "Installer", "PhilterDesktop.iss");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            throw new FileNotFoundException("Could not locate Installer\\PhilterDesktop.iss from " + AppContext.BaseDirectory);
        }
    }
}
