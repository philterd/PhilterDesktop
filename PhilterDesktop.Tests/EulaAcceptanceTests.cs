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

using System.Globalization;
using System.Reflection;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>
    /// First-run EULA acceptance: agreeing is persisted with the app version, so every new release asks once
    /// (the time of acceptance is recorded too).
    /// The previous opt-out "Don't show this again" checkbox is gone — leaving it unchecked used to
    /// re-prompt on every launch. Tests use an in-memory acceptance store so the real per-user
    /// registry is never touched.
    /// </summary>
    public sealed class EulaAcceptanceTests
    {
        private sealed class InMemoryStore : IAcceptanceStore
        {
            private readonly HashSet<string> _accepted = new();
            private readonly Dictionary<string, string> _values = new();
            public bool HasAccepted(string key) => _accepted.Contains(key);
            public void RememberAccepted(string key) => _accepted.Add(key);
            public string? GetValue(string key) => _values.TryGetValue(key, out string? v) ? v : null;
            public void SetValue(string key, string value) => _values[key] = value;
        }

        private static readonly DateTime Noon = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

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

        [Fact]
        public void ShouldShow_IsTrue_BeforeAcceptance() =>
            WithStore(store => Assert.True(LicenseForm.ShouldShow()));

        [Fact]
        public void RememberAccepted_PersistsAcceptance_AndStopsReprompting() => WithStore(store =>
        {
            Assert.True(LicenseForm.ShouldShow());

            LicenseForm.RememberAccepted();

            Assert.True(store.HasAccepted(Acknowledgements.LicenseKey));
            Assert.False(LicenseForm.ShouldShow()); // never shown again once accepted
        });

        [Fact]
        public void AlreadyAccepted_DoesNotShowOnLaunch() => WithStore(store =>
        {
            LicenseForm.RememberAccepted();
            Assert.False(LicenseForm.ShouldShow());
        });

        // The redaction-review notice is a second, independent gate.
        [Fact]
        public void RedactionNotice_HasItsOwnAcceptance() => WithStore(store =>
        {
            Assert.True(RedactionNoticeForm.ShouldShow());

            RedactionNoticeForm.RememberAccepted();

            Assert.True(store.HasAccepted(Acknowledgements.RedactionNoticeKey));
            Assert.False(RedactionNoticeForm.ShouldShow());
        });

        // The two gates are tracked by separate flags — accepting one must not satisfy the other.
        [Fact]
        public void LicenseAndNotice_AreIndependent() => WithStore(store =>
        {
            LicenseForm.RememberAccepted();
            Assert.False(LicenseForm.ShouldShow());
            Assert.True(RedactionNoticeForm.ShouldShow()); // still owed the notice

            RedactionNoticeForm.RememberAccepted();
            Assert.False(RedactionNoticeForm.ShouldShow());
        });

        [Fact]
        public void LicenseAndNotice_UseDistinctKeys() =>
            Assert.NotEqual(Acknowledgements.LicenseKey, Acknowledgements.RedactionNoticeKey);

        // Regression guard for the actual bug: there must be no opt-out checkbox/property whose unchecked
        // state would skip persisting acceptance.
        [Fact]
        public void LicenseForm_HasNoOptOutControl()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            Assert.Null(typeof(LicenseForm).GetField("_doNotShowAgain", flags));
            Assert.Null(typeof(LicenseForm).GetProperty("DoNotShowAgain", flags));
        }

        // --- Every release asks once ----------------------------------------

        private static readonly Version App140 = new(1, 4, 0);

        [Fact]
        public void AcceptingAtAVersion_StopsAskingAtThatVersion() => WithStore(store =>
        {
            Assert.True(LicenseForm.ShouldShow(App140));
            LicenseForm.RememberAccepted(App140, Noon);
            Assert.False(LicenseForm.ShouldShow(App140));
        });

        [Theory]
        [InlineData("1.4.1")] // a patch release
        [InlineData("1.5.0")]
        [InlineData("2.0.0")]
        public void EveryNewVersion_AsksAgain_EvenWithTheSameLicense(string next) => WithStore(store =>
        {
            LicenseForm.RememberAccepted(App140, Noon);
            Assert.True(LicenseForm.ShouldShow(Version.Parse(next)));
        });

        [Fact]
        public void AnOlderVersion_AsksAgainToo() => WithStore(store =>
        {
            // Reinstalling an older release is a different version: it asks rather than assuming.
            LicenseForm.RememberAccepted(App140, Noon);
            Assert.True(LicenseForm.ShouldShow(new Version(1, 3, 1)));
        });

        [Theory]
        [InlineData("1.4")]       // the same release, spelled differently
        [InlineData("1.4.0.0")]
        public void TheSameVersion_SpelledDifferently_DoesNotAsk(string same) => WithStore(store =>
        {
            LicenseForm.RememberAccepted(App140, Noon);
            Assert.False(LicenseForm.ShouldShow(Version.Parse(same)));
        });

        // Acceptances from releases that didn't record a version (up to 1.3.x) ask once on upgrading,
        // even when they recorded the EULA's own version (as releases that bundled the EULA did).
        [Fact]
        public void AnAcceptanceWithNoAppVersion_AsksOnce() => WithStore(store =>
        {
            store.RememberAccepted(Acknowledgements.LicenseKey);
            store.SetValue("EulaAcceptedVersion", "2.0");
            Assert.True(LicenseForm.ShouldShow(App140));

            LicenseForm.RememberAccepted(App140, Noon);
            Assert.False(LicenseForm.ShouldShow(App140));
        });

        [Fact]
        public void ACorruptStoredAppVersion_Asks() => WithStore(store =>
        {
            store.RememberAccepted(Acknowledgements.LicenseKey);
            store.SetValue(Acknowledgements.LicenseAppVersionKey, "garbage");
            Assert.Null(LicenseForm.AcceptedAppVersion());
            Assert.True(LicenseForm.ShouldShow(App140));
        });

        [Fact]
        public void TheAppVersionAlone_IsNotEnough_WithoutTheAcceptance() => WithStore(store =>
        {
            store.SetValue(Acknowledgements.LicenseAppVersionKey, "1.4.0");
            Assert.True(LicenseForm.ShouldShow(App140));
        });

        [Fact]
        public void Accepting_RecordsTheAppVersion_AndTheTime() => WithStore(store =>
        {
            LicenseForm.RememberAccepted(new Version(1, 4, 0, 7), Noon);
            Assert.True(store.HasAccepted(Acknowledgements.LicenseKey));
            Assert.Equal("1.4.0", store.GetValue(Acknowledgements.LicenseAppVersionKey));
            Assert.Equal(new Version(1, 4, 0), LicenseForm.AcceptedAppVersion());
            Assert.Equal("2026-12-20T12:00:00.0000000Z", store.GetValue(Acknowledgements.LicenseTimeKey));
        });

        // A local time is stored as UTC, so the record means the same thing on any machine.
        [Fact]
        public void Accepting_StoresTheTimeAsUtc() => WithStore(store =>
        {
            DateTime local = new DateTime(2026, 12, 20, 7, 30, 0, DateTimeKind.Local);
            LicenseForm.RememberAccepted(App140, local);
            DateTime stored = DateTime.Parse(store.GetValue(Acknowledgements.LicenseTimeKey)!, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);
            Assert.Equal(DateTimeKind.Utc, stored.Kind);
            Assert.Equal(local.ToUniversalTime(), stored);
        });

        // Accepting again (the next release) replaces the time with the newer one.
        [Fact]
        public void AcceptingAgain_UpdatesTheTime() => WithStore(store =>
        {
            LicenseForm.RememberAccepted(App140, Noon);
            LicenseForm.RememberAccepted(new Version(1, 5, 0), Noon.AddDays(30));
            Assert.Equal("2027-01-19T12:00:00.0000000Z", store.GetValue(Acknowledgements.LicenseTimeKey));
            Assert.Equal(new Version(1, 5, 0), LicenseForm.AcceptedAppVersion());
        });

        // The time is only a record: its absence or corruption never decides whether to ask.
        [Theory]
        [InlineData(null)]
        [InlineData("garbage")]
        public void TheTime_DoesNotDecideWhetherToAsk(string? time) => WithStore(store =>
        {
            store.RememberAccepted(Acknowledgements.LicenseKey);
            store.SetValue(Acknowledgements.LicenseAppVersionKey, "1.4.0");
            if (time is not null)
            {
                store.SetValue(Acknowledgements.LicenseTimeKey, time);
            }
            Assert.False(LicenseForm.ShouldShow(App140));
        });

        [Fact]
        public void TheRunningApp_RecordsTheCurrentTime() => WithStore(store =>
        {
            DateTime before = DateTime.UtcNow.AddSeconds(-1);
            LicenseForm.RememberAccepted();
            DateTime stored = DateTime.Parse(store.GetValue(Acknowledgements.LicenseTimeKey)!, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);
            Assert.InRange(stored, before, DateTime.UtcNow.AddSeconds(1));
        });

        [Fact]
        public void TheRunningApp_IsJudgedByItsOwnVersion() => WithStore(store =>
        {
            Assert.True(LicenseForm.ShouldShow());
            LicenseForm.RememberAccepted();
            Assert.Equal(UpdateChecker.CurrentVersion(), LicenseForm.AcceptedAppVersion());
            Assert.False(LicenseForm.ShouldShow());
        });

        // When nothing is owed the gate returns at once without showing a dialog (a dialog would block here).
        [Fact]
        public void RunGateIfNeeded_NothingOwed_ReturnsTrueWithoutADialog() => WithStore(store =>
        {
            LicenseForm.RememberAccepted();
            Assert.True(LicenseForm.RunGateIfNeeded());
        });

        [Fact]
        public void LicenseKeys_AreDistinct()
        {
            string[] keys = { Acknowledgements.LicenseKey, Acknowledgements.LicenseTimeKey,
                              Acknowledgements.LicenseAppVersionKey, Acknowledgements.RedactionNoticeKey };
            Assert.Equal(keys.Length, keys.Distinct().Count());
        }

        // The default (production) store is the registry-backed one.
        [Fact]
        public void DefaultStore_IsRegistryBacked() =>
            Assert.IsType<RegistryAcceptanceStore>(Acknowledgements.Store);
    }
}
