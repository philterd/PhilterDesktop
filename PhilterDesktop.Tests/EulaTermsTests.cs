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

using System.Text.Json;
using System.Windows.Forms;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>
    /// The update manifest's eulaVersion: a newer agreement on philterd.ai asks users to accept it again,
    /// without a new release. Uses an in-memory store so the real registry is never touched.
    /// </summary>
    public sealed class EulaTermsTests
    {
        private sealed class InMemoryStore : IAcceptanceStore
        {
            private readonly HashSet<string> _accepted = new();
            public readonly Dictionary<string, string> Values = new();
            public bool HasAccepted(string key) => _accepted.Contains(key);
            public void RememberAccepted(string key) => _accepted.Add(key);
            public string? GetValue(string key) => Values.TryGetValue(key, out string? v) ? v : null;
            public void SetValue(string key, string value) => Values[key] = value;
        }

        private static readonly Version App = UpdateChecker.CurrentVersion();
        private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

        private static void WithStore(Action<InMemoryStore> test)
        {
            IAcceptanceStore original = Acknowledgements.Store;
            try
            {
                var store = new InMemoryStore();
                Acknowledgements.Store = store;
                test(store);
            }
            finally
            {
                Acknowledgements.Store = original;
            }
        }

        // --- Parsing ------------------------------------------------------------------------------

        [Theory]
        [InlineData("2.1", "2.1.0")]
        [InlineData("2.1.0", "2.1.0")]
        [InlineData("2.1.0.0", "2.1.0")]
        [InlineData(" 2.1 ", "2.1.0")]
        [InlineData("10.0", "10.0.0")]
        public void Parse_ReadsVersions(string text, string expected) =>
            Assert.Equal(Version.Parse(expected), EulaTerms.Parse(text));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("2")]
        [InlineData("v2.1")]
        [InlineData("2.1-beta")]
        [InlineData("latest")]
        public void Parse_RejectsAnythingElse(string? text) => Assert.Null(EulaTerms.Parse(text));

        // --- Recording what philterd.ai announces -----------------------------------------------

        [Fact]
        public void RecordPublished_StoresTheVersion() => WithStore(store =>
        {
            EulaTerms.RecordPublished("2.1");
            Assert.Equal(new Version(2, 1, 0), EulaTerms.Published());
        });

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("garbage")]
        public void RecordPublished_IgnoresAMissingOrUnreadableVersion(string? announced) => WithStore(store =>
        {
            EulaTerms.RecordPublished("2.1");
            Assert.False(EulaTerms.RecordPublished(announced));
            Assert.Equal(new Version(2, 1, 0), EulaTerms.Published()); // the last good one is kept
        });

        // Agreed before any check (the link showed the live agreement): the first version seen is the baseline.
        [Fact]
        public void AnAcceptanceWithNoKnownVersion_TakesTheFirstOneSeen_WithoutAsking() => WithStore(store =>
        {
            LicenseForm.RememberAccepted(App, Now);
            Assert.False(EulaTerms.RecordPublished("2.1"));
            Assert.Equal(new Version(2, 1, 0), EulaTerms.Accepted());
            Assert.False(LicenseForm.ShouldShow(App));
        });

        // Someone who never agreed gets no recorded acceptance from a check.
        [Fact]
        public void NoAcceptance_GetsNoBaseline() => WithStore(store =>
        {
            Assert.False(EulaTerms.RecordPublished("2.1"));
            Assert.Null(EulaTerms.Accepted());
            Assert.True(LicenseForm.ShouldShow(App)); // still owed the first acceptance
        });

        [Fact]
        public void ANewerAgreement_AsksAgain_AtTheSameAppVersion() => WithStore(store =>
        {
            EulaTerms.RecordPublished("2.1");
            LicenseForm.RememberAccepted(App, Now);
            Assert.False(LicenseForm.ShouldShow(App));

            Assert.True(EulaTerms.RecordPublished("2.2"));
            Assert.True(EulaTerms.HaveChanged());
            Assert.True(LicenseForm.ShouldShow(App));
        });

        [Theory]
        [InlineData("2.1")]
        [InlineData("2.1.0.0")] // the same version, spelled differently
        [InlineData("2.0")]     // older (e.g. the website rolled back): nothing new to accept
        public void TheSameOrAnOlderAgreement_DoesNotAsk(string announced) => WithStore(store =>
        {
            EulaTerms.RecordPublished("2.1");
            LicenseForm.RememberAccepted(App, Now);
            Assert.False(EulaTerms.RecordPublished(announced));
            Assert.False(LicenseForm.ShouldShow(App));
        });

        [Fact]
        public void AcceptingTheNewerAgreement_StopsAsking() => WithStore(store =>
        {
            EulaTerms.RecordPublished("2.1");
            LicenseForm.RememberAccepted(App, Now);
            EulaTerms.RecordPublished("2.2");
            Assert.True(LicenseForm.ShouldShow(App));

            LicenseForm.RememberAccepted(App, Now);
            Assert.Equal(new Version(2, 2, 0), EulaTerms.Accepted());
            Assert.False(LicenseForm.ShouldShow(App));
        });

        // Releases that bundled the EULA recorded its version (e.g. 2.0.0.0); a newer published one asks.
        [Fact]
        public void ALegacyRecordedVersion_IsComparedToo() => WithStore(store =>
        {
            LicenseForm.RememberAccepted(App, Now);
            store.SetValue(Acknowledgements.LicenseVersionKey, "2.0.0.0");
            Assert.True(EulaTerms.RecordPublished("2.1"));
            Assert.True(LicenseForm.ShouldShow(App));
        });

        // Agreeing before any check clears an older record, so the next check doesn't ask again at once.
        [Fact]
        public void AcceptingWithNoVersionSeen_ClearsAnOlderRecord() => WithStore(store =>
        {
            store.SetValue(Acknowledgements.LicenseVersionKey, "2.0.0.0");
            LicenseForm.RememberAccepted(App, Now);
            Assert.Null(EulaTerms.Accepted());
            Assert.False(EulaTerms.RecordPublished("2.1"));
            Assert.False(LicenseForm.ShouldShow(App));
        });

        [Fact]
        public void Accepting_RecordsTheLatestVersionSeen() => WithStore(store =>
        {
            EulaTerms.RecordPublished("2.1");
            LicenseForm.RememberAccepted(App, Now);
            Assert.Equal("2.1.0", store.GetValue(Acknowledgements.LicenseVersionKey));
        });

        [Fact]
        public void AnUnreadableAcceptedVersion_IsTreatedAsUnknown() => WithStore(store =>
        {
            LicenseForm.RememberAccepted(App, Now);
            store.SetValue(Acknowledgements.LicenseVersionKey, "garbage");
            Assert.False(EulaTerms.RecordPublished("2.1")); // becomes the baseline
            Assert.Equal(new Version(2, 1, 0), EulaTerms.Accepted());
        });

        // A new app version still asks on its own, whatever the agreement's version.
        [Fact]
        public void ANewAppVersion_StillAsks_WithUnchangedTerms() => WithStore(store =>
        {
            EulaTerms.RecordPublished("2.1");
            LicenseForm.RememberAccepted(new Version(1, 4, 0), Now);
            Assert.False(EulaTerms.HaveChanged());
            Assert.True(LicenseForm.ShouldShow(new Version(1, 5, 0)));
        });

        [Fact]
        public void Keys_AreDistinct()
        {
            string[] keys = { Acknowledgements.LicenseKey, Acknowledgements.LicenseTimeKey, Acknowledgements.LicenseVersionKey,
                              Acknowledgements.LicensePublishedKey, Acknowledgements.LicenseAppVersionKey,
                              Acknowledgements.RedactionNoticeKey, UsageChoice.ChoiceKey, UsageChoice.ChoiceTimeKey };
            Assert.Equal(keys.Length, keys.Distinct().Count());
        }

        // --- Why the gate is showing ---------------------------------------------------------------

        [Fact]
        public void OnlyTheTermsChanged_WhenAcceptedAtThisVersion_AndTheAgreementIsNewer() => WithStore(store =>
        {
            EulaTerms.RecordPublished("2.1");
            LicenseForm.RememberAccepted(App, Now);
            Assert.False(LicenseForm.OnlyTheTermsChanged());
            EulaTerms.RecordPublished("2.2");
            Assert.True(LicenseForm.OnlyTheTermsChanged());
        });

        // An upgrade (or a first run) is the usual screen, even if the agreement changed too.
        [Fact]
        public void AnUpgrade_IsNotReportedAsAChangedAgreement() => WithStore(store =>
        {
            EulaTerms.RecordPublished("2.1");
            LicenseForm.RememberAccepted(new Version(0, 9, 0), Now);
            EulaTerms.RecordPublished("2.2");
            Assert.False(LicenseForm.OnlyTheTermsChanged());
        });

        [Fact]
        public void FirstRun_IsNotReportedAsAChangedAgreement() => WithStore(store =>
            Assert.False(LicenseForm.OnlyTheTermsChanged()));

        [Fact]
        public void Gate_SaysTheAgreementChanged_WhenItDid() => Sta(() =>
        {
            using var changed = new LicenseForm(viewOnly: false, termsChanged: true);
            Assert.Equal(LicenseForm.ChangedSubtitle, Subtitle(changed));
            using var usual = new LicenseForm(viewOnly: false, termsChanged: false);
            Assert.Equal(LicenseForm.GateSubtitle, Subtitle(usual));
            using var view = new LicenseForm(viewOnly: true, termsChanged: true);
            Assert.Equal(LicenseForm.ViewSubtitle, Subtitle(view)); // nothing to accept from About
        });

        [Fact]
        public void ChangedSubtitle_HasNoEmDash() => Assert.DoesNotContain('—', LicenseForm.ChangedSubtitle);

        // --- The manifest and the check --------------------------------------------------------------

        [Fact]
        public void Manifest_ReadsEulaVersion()
        {
            var m = JsonSerializer.Deserialize<UpdateChecker.UpdateManifest>(
                "{ \"version\": \"1.5.0\", \"eulaVersion\": \"2.1\" }", new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            Assert.Equal("2.1", m!.EulaVersion);
        }

        [Fact]
        public void Manifest_WithoutEulaVersion_HasNone()
        {
            var m = JsonSerializer.Deserialize<UpdateChecker.UpdateManifest>(
                "{ \"version\": \"1.5.0\" }", new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            Assert.Null(m!.EulaVersion);
        }

        // The agreement version is passed on even when there's no new app version.
        [Theory]
        [InlineData("1.0.0")]
        [InlineData("9.0.0")]
        [InlineData("")]
        public async Task Check_PassesOnTheManifest_WhateverTheAppVersion(string version)
        {
            var seen = new List<string?>();
            await UpdateChecker.RunAutoCheckAsync(new FakeUpdatePreferences(),
                _ => Task.FromResult<UpdateChecker.UpdateManifest?>(new UpdateChecker.UpdateManifest { Version = version, EulaVersion = "2.1" }),
                new Version(1, 4, 0), onManifest: m => seen.Add(m.EulaVersion));
            Assert.Equal(new[] { "2.1" }, seen);
        }

        [Fact]
        public async Task Check_PassesOnNothing_WhenItFailsOrIsOff()
        {
            int seen = 0;
            await UpdateChecker.RunAutoCheckAsync(new FakeUpdatePreferences(),
                _ => throw new HttpRequestException("offline"), new Version(1, 4, 0), onManifest: _ => seen++);
            await UpdateChecker.RunAutoCheckAsync(new FakeUpdatePreferences(),
                _ => Task.FromResult<UpdateChecker.UpdateManifest?>(null), new Version(1, 4, 0), onManifest: _ => seen++);
            await UpdateChecker.RunAutoCheckAsync(new FakeUpdatePreferences { AutoCheckEnabled = false },
                _ => Task.FromResult<UpdateChecker.UpdateManifest?>(new UpdateChecker.UpdateManifest { Version = "1.5.0", EulaVersion = "2.1" }),
                new Version(1, 4, 0), onManifest: _ => seen++);
            Assert.Equal(0, seen);
        }

        [Fact]
        public async Task AThrowingManifestCallback_DoesNotHideTheUpdate()
        {
            UpdateChecker.UpdateManifest? m = await UpdateChecker.RunAutoCheckAsync(new FakeUpdatePreferences(),
                _ => Task.FromResult<UpdateChecker.UpdateManifest?>(new UpdateChecker.UpdateManifest { Version = "1.5.0" }),
                new Version(1, 4, 0), onManifest: _ => throw new InvalidOperationException());
            Assert.Equal("1.5.0", m?.Version);
        }

        private static string Subtitle(LicenseForm f) =>
            ((Label)typeof(LicenseForm).GetField("_subtitle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(f)!).Text;

        private static void Sta(Action action)
        {
            Exception? error = null;
            var thread = new Thread(() =>
            {
                try { action(); }
                catch (Exception ex) { error = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            }
        }
    }
}
