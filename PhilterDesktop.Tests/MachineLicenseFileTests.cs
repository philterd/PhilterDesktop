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
using System.Net;
using LiteDB;
using PhilterData;
using Xunit;
using Stub = PhilterDesktop.Tests.TestLicenses.StubHandler;

namespace PhilterDesktop.Tests
{
    /// <summary>Importing the administrator's machine-wide license file (against a real temporary database).</summary>
    public sealed class MachineLicenseFileTests : IDisposable
    {
        private static readonly DateTime Now = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

        private readonly string _dir = Path.Combine(Path.GetTempPath(), "machine-license-" + Guid.NewGuid().ToString("N"));
        private readonly LiteDatabase _db;
        private readonly LicenseRepository _repo;
        private readonly WorkLicense _license;

        public MachineLicenseFileTests()
        {
            Directory.CreateDirectory(_dir);
            _db = new LiteDatabase(Path.Combine(_dir, "user.db"));
            _repo = new LicenseRepository(_db);
            _license = new WorkLicense(_repo, TestLicenses.Keys);
        }

        public void Dispose()
        {
            _db.Dispose();
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private string LicenseFile(string text)
        {
            string path = Path.Combine(_dir, "license.txt");
            File.WriteAllText(path, text);
            return path;
        }

        private MachineLicenseImport ImportFile(string path, DateTime? now = null) =>
            MachineLicenseFile.ImportAtStartup(_license, path, Timeout, now ?? Now);

        // --- Importing ---------------------------------------------------------------------------

        [Fact]
        public void AValidCurrentFile_IsImported()
        {
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(LicenseFile(TestLicenses.Valid + "\r\n")));
            Assert.Equal("jane@example.com", _license.Current(Now)?.Email);
            Assert.Equal(TestLicenses.Valid, _repo.Get()!.Token);
            Assert.Equal(Now, _repo.Get()!.LastRefreshUtc);
        }

        [Fact]
        public void AnImportedLicense_IsRefreshedLikeAnyOther()
        {
            ImportFile(LicenseFile(TestLicenses.Valid));
            Assert.False(_license.IsRefreshDue(Now));
            Assert.True(_license.IsRefreshDue(Now + WorkLicense.RefreshInterval));
        }

        // Each Windows user has their own database, so each imports the same file once.
        [Fact]
        public void EachUser_ImportsTheSameFile()
        {
            string path = LicenseFile(TestLicenses.Valid);
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(path));

            using var otherDb = new LiteDatabase(Path.Combine(_dir, "other-user.db"));
            var other = new WorkLicense(new LicenseRepository(otherDb), TestLicenses.Keys);
            Assert.Equal(MachineLicenseImport.Imported, MachineLicenseFile.ImportAtStartup(other, path, Timeout, Now));
            Assert.NotNull(other.Current(Now));
        }

        // --- Handled once ------------------------------------------------------------------------

        [Fact]
        public void TheSameFile_IsHandledOnlyOnce()
        {
            string path = LicenseFile(TestLicenses.Valid);
            ImportFile(path);
            Assert.Equal(MachineLicenseImport.AlreadyHandled, ImportFile(path));
        }

        [Fact]
        public void WhitespaceDifferences_AreTheSameFile()
        {
            ImportFile(LicenseFile(TestLicenses.Valid));
            Assert.Equal(MachineLicenseImport.AlreadyHandled, ImportFile(LicenseFile("  " + TestLicenses.Valid + "\n\n")));
        }

        [Fact]
        public async Task ALicenseTheServerRemoved_IsNotReimportedFromTheSameFile()
        {
            string path = LicenseFile(TestLicenses.Valid);
            ImportFile(path);
            DateTime later = Now + WorkLicense.RefreshInterval;
            LicenseOutcome? outcome = await _license.RefreshIfDueAsync(
                TestLicenses.Client(Stub.Json(HttpStatusCode.OK, "{\"licensed\":false}")), later);

            Assert.Equal(LicenseOutcome.NotLicensed, outcome);
            Assert.Null(_license.Stored());
            Assert.Equal(MachineLicenseImport.AlreadyHandled, ImportFile(path, later));
            Assert.Null(_license.Stored());
        }

        [Fact]
        public void ALicenseRemovedByHand_IsNotReimportedFromTheSameFile()
        {
            string path = LicenseFile(TestLicenses.Valid);
            ImportFile(path);
            _license.Remove();
            Assert.Equal(MachineLicenseImport.AlreadyHandled, ImportFile(path));
            Assert.Null(_license.Stored());
        }

        [Fact]
        public void ADifferentFile_IsImported_AfterTheFirstWasRemoved()
        {
            ImportFile(LicenseFile(TestLicenses.Valid));
            _license.Remove();
            string renewal = TestLicenses.Make(expires: "2028-11-15");
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(LicenseFile(renewal)));
            Assert.Equal(renewal, _repo.Get()!.Token);
        }

        [Fact]
        public void ARenewalFile_ReplacesTheEarlierImport()
        {
            ImportFile(LicenseFile(TestLicenses.Valid)); // expires 2027-11-15
            string renewal = TestLicenses.Make(expires: "2028-11-15");
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(LicenseFile(renewal)));
            Assert.Equal(new DateTime(2028, 11, 15), _license.Current(Now)!.Expires);
        }

        [Fact]
        public void TheHandledFile_SurvivesANewInstance()
        {
            string path = LicenseFile(TestLicenses.Valid);
            ImportFile(path);
            var again = new WorkLicense(new LicenseRepository(_db), TestLicenses.Keys);
            Assert.Equal(MachineLicenseImport.AlreadyHandled, MachineLicenseFile.ImportAtStartup(again, path, Timeout, Now));
        }

        // --- The user's own license --------------------------------------------------------------

        [Fact]
        public void AUsersLongerLicense_IsKept()
        {
            string own = TestLicenses.Make(email: "own@example.com", expires: "2028-01-01");
            _license.Accept(own, Now);
            Assert.Equal(MachineLicenseImport.KeptExisting, ImportFile(LicenseFile(TestLicenses.Valid)));
            Assert.Equal(own, _repo.Get()!.Token);
        }

        [Fact]
        public void AKeptFile_IsQuietOnLaterStarts()
        {
            _license.Accept(TestLicenses.Make(email: "own@example.com", expires: "2028-01-01"), Now);
            string path = LicenseFile(TestLicenses.Valid);
            Assert.Equal(MachineLicenseImport.KeptExisting, ImportFile(path));
            Assert.Equal(MachineLicenseImport.AlreadyHandled, ImportFile(path));
            Assert.Equal("own@example.com", _license.Current(Now)?.Email);
        }

        // The user's own license is refunded or removed: the deployed file takes over.
        [Fact]
        public void AKeptFile_IsImported_OnceTheUsersOwnLicenseIsGone()
        {
            _license.Accept(TestLicenses.Make(email: "own@example.com", expires: "2028-01-01"), Now);
            string path = LicenseFile(TestLicenses.Valid);
            ImportFile(path);
            _license.Remove();

            Assert.Equal(MachineLicenseImport.Imported, ImportFile(path));
            Assert.Equal("jane@example.com", _license.Current(Now)?.Email);
            // Handled for good now: if the server removes it, it isn't imported again.
            _license.Remove();
            Assert.Equal(MachineLicenseImport.AlreadyHandled, ImportFile(path));
        }

        [Fact]
        public async Task AKeptFile_IsImported_WhenTheServerRemovesTheUsersOwnLicense()
        {
            _license.Accept(TestLicenses.Make(email: "own@example.com", expires: "2028-01-01"), Now);
            string path = LicenseFile(TestLicenses.Valid);
            ImportFile(path);
            DateTime later = Now + WorkLicense.RefreshInterval;
            await _license.RefreshIfDueAsync(TestLicenses.Client(Stub.Json(HttpStatusCode.OK, "{\"licensed\":false}")), later);
            Assert.Null(_license.Stored());

            Assert.Equal(MachineLicenseImport.Imported, ImportFile(path, later));
            Assert.Equal("jane@example.com", _license.Current(later)?.Email);
        }

        [Fact]
        public void AKeptFile_ThatHasSinceExpired_IsNotImported()
        {
            _license.Accept(TestLicenses.Make(email: "own@example.com", expires: "2028-01-01"), Now);
            string path = LicenseFile(TestLicenses.Valid); // expires 2027-11-15, grace to 2027-12-15
            ImportFile(path);
            _license.Remove();
            DateTime later = new(2027, 12, 20, 0, 0, 0, DateTimeKind.Utc);
            Assert.Equal(MachineLicenseImport.Expired, ImportFile(path, later));
            Assert.Null(_license.Stored());
            Assert.Equal(MachineLicenseImport.AlreadyHandled, ImportFile(path, later));
        }

        [Fact]
        public void AUsersLicenseExpiringTheSameDay_IsKept()
        {
            string own = TestLicenses.Make(email: "own@example.com", expires: "2027-11-15");
            _license.Accept(own, Now);
            Assert.Equal(MachineLicenseImport.KeptExisting, ImportFile(LicenseFile(TestLicenses.Valid)));
            Assert.Equal(own, _repo.Get()!.Token);
        }

        [Fact]
        public void AUsersShorterLicense_IsReplaced()
        {
            _license.Accept(TestLicenses.Make(email: "own@example.com", expires: "2027-01-01"), Now);
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(LicenseFile(TestLicenses.Valid)));
            Assert.Equal("jane@example.com", _license.Current(Now)?.Email);
        }

        [Fact]
        public void AUsersLapsedLicense_IsReplaced()
        {
            DateTime now = new(2027, 6, 1, 0, 0, 0, DateTimeKind.Utc);
            _license.Accept(TestLicenses.Make(email: "own@example.com", expires: "2027-01-01"), now); // past grace
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(LicenseFile(TestLicenses.Valid), now));
            Assert.Equal("jane@example.com", _license.Current(now)?.Email);
        }

        [Fact]
        public void AUsersUnverifiableStoredToken_IsReplaced()
        {
            _repo.Save(TestLicenses.BadSignature, Now);
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(LicenseFile(TestLicenses.Valid)));
            Assert.Equal(TestLicenses.Valid, _repo.Get()!.Token);
        }

        // --- Files that are ignored --------------------------------------------------------------

        [Fact]
        public void NoFile_IsIgnored()
        {
            Assert.Equal(MachineLicenseImport.NoFile, ImportFile(Path.Combine(_dir, "missing.txt")));
            Assert.Equal(MachineLicenseImport.NoFile, ImportFile(Path.Combine(_dir, "no-such-dir", "license.txt")));
            Assert.Null(_repo.Get());
            Assert.Null(_repo.GetHandledFile());
        }

        [Theory]
        [InlineData("")]
        [InlineData("   \r\n")]
        public void AnEmptyFile_IsIgnored(string text)
        {
            Assert.Equal(MachineLicenseImport.Empty, ImportFile(LicenseFile(text)));
            Assert.Null(_repo.Get());
        }

        [Fact]
        public void AnOversizedFile_IsIgnored()
        {
            string text = TestLicenses.Valid + new string(' ', LicenseActivation.MaxLicenseFileBytes);
            Assert.Equal(MachineLicenseImport.Unreadable, ImportFile(LicenseFile(text)));
            Assert.Null(_repo.Get());
        }

        [Theory]
        [InlineData(TestLicenses.TamperedPayload)]
        [InlineData(TestLicenses.BadSignature)]
        [InlineData("not a license")]
        public void AnInvalidFile_IsIgnored(string text)
        {
            Assert.Equal(MachineLicenseImport.Invalid, ImportFile(LicenseFile(text)));
            Assert.Null(_repo.Get());
        }

        [Fact]
        public void AnInvalidFile_DoesNotDisturbTheUsersLicense()
        {
            _license.Accept(TestLicenses.Valid, Now);
            Assert.Equal(MachineLicenseImport.Invalid, ImportFile(LicenseFile(TestLicenses.BadSignature)));
            Assert.Equal(TestLicenses.Valid, _repo.Get()!.Token);
        }

        [Fact]
        public void AFileSignedWithAnUntrustedKey_IsIgnored()
        {
            var production = new WorkLicense(_repo);
            Assert.Equal(MachineLicenseImport.Invalid,
                MachineLicenseFile.ImportAtStartup(production, LicenseFile(TestLicenses.Valid), Timeout, Now));
            Assert.Null(_repo.Get());
        }

        [Fact]
        public void AnExpiredFile_IsIgnored()
        {
            Assert.Equal(MachineLicenseImport.Expired, ImportFile(LicenseFile(TestLicenses.Make(expires: "2026-01-01"))));
            Assert.Null(_repo.Get());
        }

        [Fact]
        public void AFileWithinItsGracePeriod_IsImported()
        {
            // Expired 2026-11-01; grace runs 30 days past that.
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(LicenseFile(TestLicenses.Make(expires: "2026-11-01"))));
        }

        // A bad file is handled once (logged once), but replacing it with a good one imports that.
        [Fact]
        public void ABadFileReplacedWithAGoodOne_IsImported()
        {
            ImportFile(LicenseFile(TestLicenses.Make(expires: "2026-01-01")));
            Assert.Equal(MachineLicenseImport.AlreadyHandled, ImportFile(Path.Combine(_dir, "license.txt")));
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(LicenseFile(TestLicenses.Valid)));
        }

        // --- Reading -----------------------------------------------------------------------------

        // Admins may save the file in Notepad, which can write a byte-order mark or UTF-16.
        [Theory]
        [InlineData("utf-8-bom")]
        [InlineData("utf-16")]
        [InlineData("utf-16BE")]
        public void AFileWithAByteOrderMark_IsImported(string encoding)
        {
            System.Text.Encoding e = encoding == "utf-8-bom" ? new System.Text.UTF8Encoding(true) : System.Text.Encoding.GetEncoding(encoding);
            string path = Path.Combine(_dir, "license.txt");
            File.WriteAllText(path, TestLicenses.Valid + "\r\n", e);
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(path));
        }

        [Fact]
        public void Read_GivesUpAfterTheTimeout()
        {
            using var release = new ManualResetEventSlim();
            var watch = Stopwatch.StartNew();
            (bool found, string? text) = MachineLicenseFile.Read("\\\\unreachable\\share\\license.txt", TimeSpan.FromMilliseconds(200),
                _ => { release.Wait(TimeSpan.FromSeconds(30)); return (true, "late"); });
            watch.Stop();
            release.Set();

            Assert.True(found);
            Assert.Null(text);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        }

        [Fact]
        public void Read_AFailingRead_IsUnreadable()
        {
            (bool found, string? text) = MachineLicenseFile.Read("x", Timeout, _ => throw new IOException("boom"));
            Assert.True(found);
            Assert.Null(text);
        }

        [Fact]
        public void Read_AFolderAtThePath_IsNoFile()
        {
            Assert.Equal((false, (string?)null), MachineLicenseFile.Read(_dir, Timeout));
        }

        [Fact]
        public void TheStartupTimeout_IsAFewSeconds()
        {
            Assert.InRange(MachineLicenseFile.ReadTimeout, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        }

        // --- Trying again before the usage screen -----------------------------------------------

        [Theory]
        [InlineData(null, true)]
        [InlineData(nameof(MachineLicenseImport.NoFile), true)]
        [InlineData(nameof(MachineLicenseImport.Unreadable), true)]
        [InlineData(nameof(MachineLicenseImport.Empty), false)]
        [InlineData(nameof(MachineLicenseImport.AlreadyHandled), false)]
        [InlineData(nameof(MachineLicenseImport.Invalid), false)]
        [InlineData(nameof(MachineLicenseImport.Expired), false)]
        [InlineData(nameof(MachineLicenseImport.KeptExisting), false)]
        [InlineData(nameof(MachineLicenseImport.Imported), false)]
        public void ShouldRetry_OnlyWhenNothingWasRead(string? last, bool retry)
        {
            MachineLicenseImport? result = last is null ? null : Enum.Parse<MachineLicenseImport>(last);
            Assert.Equal(retry, MachineLicenseFile.ShouldRetry(result, Now - TimeSpan.FromHours(1), Now));
        }

        [Fact]
        public void ShouldRetry_NotRightAfterTheLastAttempt()
        {
            Assert.False(MachineLicenseFile.ShouldRetry(MachineLicenseImport.Unreadable, Now - TimeSpan.FromSeconds(5), Now));
            Assert.True(MachineLicenseFile.ShouldRetry(MachineLicenseImport.Unreadable, Now - MachineLicenseFile.RetryInterval, Now));
            Assert.True(MachineLicenseFile.ShouldRetry(MachineLicenseImport.NoFile, DateTime.MinValue, Now)); // never tried
        }

        [Fact]
        public void ShouldRetry_WhenTheClockMovedBack()
        {
            Assert.True(MachineLicenseFile.ShouldRetry(MachineLicenseImport.NoFile, Now + TimeSpan.FromHours(1), Now));
        }

        // A share that wasn't reachable at sign-in, then is.
        [Fact]
        public void AFileThatAppearsLater_IsImportedOnTheRetry()
        {
            string path = Path.Combine(_dir, "license.txt");
            Assert.Equal(MachineLicenseImport.NoFile, ImportFile(path));
            File.WriteAllText(path, TestLicenses.Valid);
            Assert.Equal(MachineLicenseImport.Imported, ImportFile(path));
        }

        // --- Where the file is -------------------------------------------------------------------

        [Fact]
        public void DefaultPath_IsUnderProgramData()
        {
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            Assert.Equal(Path.Combine(programData, "Philterd", "PhilterDesktop", "license.txt"), MachineLicenseFile.DefaultPath);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\"\"")]
        public void ResolvePath_WithoutAPolicy_UsesTheDefault(string? policy)
        {
            Assert.Equal(@"C:\default\license.txt", MachineLicenseFile.ResolvePath(policy, @"C:\default\license.txt"));
        }

        [Theory]
        [InlineData(@"\\server\share\license.txt", @"\\server\share\license.txt")]
        [InlineData(@" ""D:\licenses\philter.txt"" ", @"D:\licenses\philter.txt")]
        public void ResolvePath_UsesThePolicyPath(string policy, string expected)
        {
            Assert.Equal(expected, MachineLicenseFile.ResolvePath(policy, @"C:\default\license.txt"));
        }

        [Fact]
        public void ResolvePath_ExpandsEnvironmentVariables()
        {
            string expected = Path.Combine(Environment.GetEnvironmentVariable("SystemRoot")!, "license.txt");
            Assert.Equal(expected, MachineLicenseFile.ResolvePath(@"%SystemRoot%\license.txt", @"C:\default\license.txt"));
        }

        [Fact]
        public void ThePolicy_IsTheMachineValue()
        {
            Assert.Equal(@"SOFTWARE\Policies\PhilterDesktop", MachineLicenseFile.PolicyKeyPath);
            Assert.Equal("LicenseFile", MachineLicenseFile.PolicyValueName);
        }

        // --- Logging -----------------------------------------------------------------------------

        [Theory]
        [InlineData(nameof(MachineLicenseImport.NoFile), false)]
        [InlineData(nameof(MachineLicenseImport.AlreadyHandled), false)]
        [InlineData(nameof(MachineLicenseImport.Unreadable), true)]
        [InlineData(nameof(MachineLicenseImport.Empty), true)]
        [InlineData(nameof(MachineLicenseImport.Invalid), true)]
        [InlineData(nameof(MachineLicenseImport.Expired), true)]
        [InlineData(nameof(MachineLicenseImport.KeptExisting), true)]
        [InlineData(nameof(MachineLicenseImport.Imported), true)]
        public void OnlyRealOutcomes_AreLogged(string result, bool logged)
        {
            Assert.Equal(logged, MachineLicenseFile.ShouldLog(Enum.Parse<MachineLicenseImport>(result)));
        }
    }
}
