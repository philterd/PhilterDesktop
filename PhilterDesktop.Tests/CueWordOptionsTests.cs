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

using System.Reflection;
using LiteDB;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using PhilterData;
using PhilterDesktop.PolicyEditing;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>Cue words and patterns of the medical filters, in the Configure dialog and in saved policies.</summary>
    public sealed class CueWordOptionsTests
    {
        private static readonly string[] Filters = { "MedicalRecordNumber", "HealthPlanMemberId", "DeviceIdentifier" };
        public static TheoryData<string> CueWordFilters => new(Filters);

        private static AbstractCueWordPolicyFilter New(string name) =>
            (AbstractCueWordPolicyFilter)Activator.CreateInstance(typeof(Identifiers).GetProperty(name)!.PropertyType)!;

        private static string Redact(string name, AbstractCueWordPolicyFilter filter, string text)
        {
            var policy = new Policy();
            typeof(Identifiers).GetProperty(name)!.SetValue(policy.Identifiers, filter);
            return new FilterService().Filter(PolicyLoader.Load(PolicySerializer.SerializeToJson(policy)), "c", 0, text).FilteredText;
        }

        // Opens the Configure dialog on the filter as the editor does, changes it, and clicks OK. Returns the
        // message shown, or null when it was saved.
        private static string? Configure(string name, AbstractCueWordPolicyFilter filter, string? cueWords = null, bool? builtIn = null, string? patterns = null)
        {
            string? shown = null;
            DpiLayoutTests.Sta(() =>
            {
                var bindings = FilterOptions.For(name).Select(o => (Option: o, Toggle: FilterOptions.Read(o, filter)!)).ToList();
                Assert.Equal(3, bindings.Count);
                using var form = new FilterStrategiesForm(name, Array.Empty<object>(), typeof(Phileas.Policy.Filters.Strategies.MedicalRecordNumberFilterStrategy),
                    bindings.Select(b => b.Toggle).ToList())
                {
                    OptionsError = () => FilterOptions.GetError(filter, bindings),
                    ShowOptionsError = message => shown = message,
                    StartPosition = FormStartPosition.Manual,
                    Location = new System.Drawing.Point(-32000, -32000),
                    ShowInTaskbar = false
                };
                form.Show();
                List<TextBox> boxes = All(form).OfType<TextBox>().ToList();
                if (cueWords is not null)
                {
                    boxes[0].Text = cueWords;
                }
                if (patterns is not null)
                {
                    boxes[1].Text = patterns;
                }
                if (builtIn is { } on)
                {
                    All(form).OfType<CheckBox>().Single().Checked = on;
                }
                All(form).OfType<Button>().Single(b => b.Text == "OK").PerformClick();
                Assert.Equal(shown is null ? DialogResult.OK : DialogResult.None, form.DialogResult);
                if (shown is null)
                {
                    bindings.ForEach(b => FilterOptions.Write(b.Option, filter, b.Toggle));
                }
            });
            return shown;
        }

        private static IEnumerable<Control> All(Control parent) =>
            parent.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));

        [Theory]
        [MemberData(nameof(CueWordFilters))]
        public void BuiltInCueWordsInTheDialog_AreTheEngines(string name)
        {
            string[] listed = FilterOptions.For(name).Single(o => o.Property == "DefaultCueWords").Description.TrimEnd('.').Split(", ");
            Assert.True(listed.Length >= 6);
            Assert.All(listed, cue => Assert.StartsWith(cue + " {{{", Redact(name, New(name), cue + " 12345678")));
            Assert.Contains("12345678", Redact(name, New(name), "12345678")); // none without a cue word
        }

        [Theory]
        [MemberData(nameof(CueWordFilters))]
        public void CueWordsAndPatterns_CanBeAddedChangedAndRemoved(string name)
        {
            AbstractCueWordPolicyFilter filter = New(name);
            Assert.Null(Configure(name, filter, cueWords: "Hospital no.\r\n\r\n  Akte-Nr.  \r\nHospital no."));
            Assert.Equal(new[] { "Hospital no.", "Akte-Nr." }, filter.CueWords);
            Assert.DoesNotContain("12345678", Redact(name, filter, "Hospital no.: 12345678"));

            Assert.Null(Configure(name, filter, cueWords: "Akte-Nr.", builtIn: false, patterns: @"\bZ\d{3}\b"));
            Assert.Equal("Akte-Nr. {{{", Redact(name, filter, "Akte-Nr. Z123")[..12]);
            Assert.Contains("12345678", Redact(name, filter, "Akte-Nr. 12345678"));      // the pattern is replaced
            Assert.Contains("Z123", Redact(name, filter, "MRN member ID serial number Z123")); // built-in ones are off

            Assert.Null(Configure(name, filter, cueWords: "", builtIn: true, patterns: " \r\n"));
            Assert.Null(filter.CueWords);
            Assert.Null(filter.Patterns);
            Assert.True(filter.DefaultCueWords);
        }

        [Theory]
        [InlineData(null, false, null, "add at least one of your own")]
        [InlineData(" ", false, null, "add at least one of your own")]
        [InlineData(null, null, "\\d+\r\n(", "can't be used:\r\n\r\n(\r\n")]
        [InlineData(null, null, "[a[b]]", "inside a character class")]
        [InlineData("№", null, null, "\"№\" would never match")]
        [InlineData("the number printed on your card", null, null, "would never match")]
        public void SettingsThatCannotWork_ArentSaved_AndTheDialogSaysWhy(string? cueWords, bool? builtIn, string? patterns, string expected)
        {
            foreach (string name in Filters)
            {
                AbstractCueWordPolicyFilter filter = New(name);
                Assert.Contains(expected, Configure(name, filter, cueWords, builtIn, patterns));
                Assert.Null(filter.CueWords);
                Assert.Null(filter.Patterns);
                Assert.True(filter.DefaultCueWords);
            }
        }

        [Fact]
        public void OkWithoutChanges_KeepsWhatThePolicyHas()
        {
            var filter = new MedicalRecordNumber { CueWords = new() { " Chart ID ", "-" }, Patterns = new() { @"\d{8} " }, WindowSize = 9 };
            List<string?> cueWords = filter.CueWords, patterns = filter.Patterns;
            Assert.Null(Configure("MedicalRecordNumber", filter));
            Assert.Same(cueWords, filter.CueWords);
            Assert.Same(patterns, filter.Patterns);
            Assert.Equal(9, filter.WindowSize);
        }

        [Fact]
        public void TurningOffTheBuiltInCueWords_NeedsOneThatCanMatch_EvenIfThePolicyHadIt()
        {
            var filter = new MedicalRecordNumber { CueWords = new() { "-" } };
            Assert.Contains("\"-\" would never match", Configure("MedicalRecordNumber", filter, builtIn: false));
            Assert.True(filter.DefaultCueWords);

            filter.CueWords.Add("Chart ID");
            Assert.Null(Configure("MedicalRecordNumber", filter, builtIn: false));
            Assert.False(filter.DefaultCueWords);
        }

        [Fact]
        public void EntriesWithALineBreak_AreKept()
        {
            var filter = new MedicalRecordNumber { CueWords = new() { "Chart\nID" }, Patterns = new() { "(?x)\\d{4}\n -\\d{2}" } };
            List<string?> cueWords = filter.CueWords, patterns = filter.Patterns;
            Assert.Null(Configure("MedicalRecordNumber", filter));
            Assert.Same(cueWords, filter.CueWords);
            Assert.Same(patterns, filter.Patterns);
            Assert.DoesNotContain("1234-56", Redact("MedicalRecordNumber", filter, "Chart ID 1234-56"));
        }

        [Theory]
        [InlineData(1000)]
        [InlineData(640)]
        [InlineData(480)]
        public void ConfigureDialog_FitsASmallScreen_WithOkInView(int height) => DpiLayoutTests.Sta(() =>
        {
            var filter = new HealthPlanMemberId();
            using var form = new FilterStrategiesForm("Health Plan Member ID", Array.Empty<object>(), typeof(Phileas.Policy.Filters.Strategies.HealthPlanMemberIdFilterStrategy),
                FilterOptions.For("HealthPlanMemberId").Select(o => FilterOptions.Read(o, filter)!).ToList())
            {
                StartPosition = FormStartPosition.Manual,
                Location = new System.Drawing.Point(-32000, -32000),
                ShowInTaskbar = false
            };
            form.Show();
            int before = form.Height;
            form.FitTo(new System.Drawing.Rectangle(0, 0, 1000, height));
            Application.DoEvents();

            Assert.Equal(Math.Min(before, height), form.Height);
            Button ok = All(form).OfType<Button>().Single(b => b.Text == "OK");
            Assert.True(form.RectangleToClient(ok.RectangleToScreen(ok.ClientRectangle)).Bottom <= form.ClientSize.Height);
            TextBox patterns = All(form).OfType<TextBox>().Last();
            ((ScrollableControl)patterns.Parent!).ScrollControlIntoView(patterns);
            Assert.True(patterns.Bottom <= patterns.Parent!.ClientSize.Height, "the patterns box can't be reached");
            Assert.True(All(form).OfType<ListBox>().Single().Height > 30);
        });

        [Theory]
        [InlineData("MRN 1234567", true)]
        [InlineData("MRN: 1234567", true)]
        [InlineData("MRN:1234567", true)]
        [InlineData("MRN#1234567", true)]
        [InlineData("MRN-1234567", false)]
        [InlineData("MRN1234567", false)]
        public void CueWordAndValue_NeedTheSeparatorTheDocumentationSays(string text, bool found) =>
            Assert.Equal(!found, Redact("MedicalRecordNumber", new MedicalRecordNumber(), text).Contains("1234567"));

        [Fact]
        public void OpeningAndSavingAPolicy_KeepsTheSettingsFromItsJson() => DpiLayoutTests.Sta(() =>
        {
            const string settings = """{"patterns":["\\bZ\\d{3}\\b"],"cueWords":["Akte-Nr."],"defaultCueWords":false,"windowSize":3}""";
            string json = "{\"identifiers\":{" + string.Join(",", Filters.Select(f => $"\"{char.ToLowerInvariant(f[0])}{f[1..]}\":{settings}")) + "}}";
            using var db = new LiteDatabase(new MemoryStream());
            var policies = new PolicyRepository(db);
            policies.Insert(new PolicyEntity { Name = "Clinic", Json = json });
            using var form = new PolicyEditorForm(policies)
            {
                StartPosition = FormStartPosition.Manual,
                Location = new System.Drawing.Point(-32000, -32000),
                ShowInTaskbar = false
            };
            form.Show();
            Assert.True((bool)typeof(PolicyEditorForm).GetMethod("SaveCurrent", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null)!);
            form.Close();

            Policy saved = PolicyLoader.Load(policies.FindByName("Clinic")!.Json);
            foreach (string name in Filters)
            {
                var filter = (AbstractCueWordPolicyFilter)typeof(Identifiers).GetProperty(name)!.GetValue(saved.Identifiers)!;
                Assert.Equal(new[] { @"\bZ\d{3}\b" }, filter.Patterns);
                Assert.Equal(new[] { "Akte-Nr." }, filter.CueWords);
                Assert.False(filter.DefaultCueWords);
                Assert.Equal(3, filter.WindowSize);
            }
        });

        [Fact]
        public void HipaaTemplate_RedactsMedicalNumbers_AndTheStarterPolicyLeavesThemOff()
        {
            string[] values = { "MRN 48213377", "Member ID ABC123456", "1EG4-TE5-MK73", "1234567893", "AB1234563", "S/N 48213399" };
            Policy template = PolicyLoader.Load(PolicyTemplates.All.Single(t => t.Id == "hipaa-safe-harbor").BuildJson());
            template.Identifiers.PhEyes = null; // names aren't part of this
            Assert.All(values, v => Assert.DoesNotContain(v.Split(' ')[^1], new FilterService().Filter(template, "c", 0, v).FilteredText));

            Identifiers starter = PolicyLoader.Load(DefaultPolicy.Json()).Identifiers;
            Assert.All(new object?[] { starter.MedicalRecordNumber, starter.HealthPlanMemberId, starter.Mbi, starter.Npi, starter.DeaNumber, starter.DeviceIdentifier }, Assert.Null);
        }

        [Fact]
        public void DocumentedExamples_Work()
        {
            Assert.Equal("MRN {{{REDACTED-medical-record-number}}}", Redact("MedicalRecordNumber", new MedicalRecordNumber(), "MRN 12345678"));
            Assert.DoesNotContain("00812345000016", Redact("DeviceIdentifier", new DeviceIdentifier(), "(01)00812345000016"));
        }
    }
}
