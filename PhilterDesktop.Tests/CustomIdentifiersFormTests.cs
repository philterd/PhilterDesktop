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
using System.Text.Json;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using PhilterDesktop.PolicyEditing;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>The custom identifier windows keep the settings they don't show.</summary>
    public sealed class CustomIdentifiersFormTests
    {
        // Every setting, as a policy's JSON has it.
        private const string Full = """
            {"identifierFilterStrategies":[{"strategy":"REDACT","redactionFormat":"[ID]"}],"pattern":"(\\d{10})","groupNumber":1,
             "caseSensitive":false,"classification":"health-card","validator":{"name":"mod11","params":{"variant":"cpf"}},"cueWords":["card"],
             "id":"card-1","enabled":false,"ignored":["1234567897"],"ignoredFiles":["ignored.txt"],
             "ignoredPatterns":[{"name":"test","pattern":"0+"}],"windowSize":7,"priority":3}
            """;

        private static Identifier Load(string json) => JsonSerializer.Deserialize<Identifier>(json)!;
        private static string Json(Identifier identifier) => JsonSerializer.Serialize(identifier);

        private static T Field<T>(Form form, string name) =>
            (T)form.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;

        private static void ShowAndClickOk(Form form)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new System.Drawing.Point(-32000, -32000);
            form.ShowInTaskbar = false;
            form.Show();
            Field<Button>(form, "_ok").PerformClick();
            Assert.Equal(DialogResult.OK, form.DialogResult);
        }

        [Fact]
        public void TheTestIdentifier_SetsEveryProperty()
        {
            // Fails when a later Phileas adds a property, until it's added to the JSON above.
            Identifier full = Load(Full), empty = new();
            Assert.All(typeof(Identifier).GetProperties().Where(p => p.CanRead && p.CanWrite), p =>
                Assert.False(Equals(p.GetValue(full), p.GetValue(empty)), $"{p.Name} isn't set"));
        }

        [Fact]
        public void OkWithoutChanges_KeepsEverySetting() => DpiLayoutTests.Sta(() =>
        {
            Identifier original = Load(Full);
            string before = Json(original);
            using var form = new CustomIdentifiersForm(new[] { original });
            ShowAndClickOk(form);

            Identifier kept = Assert.Single(form.Identifiers);
            Assert.Equal(before, Json(kept));
            Assert.Contains("cpf", before); // the validator's parameters are compared too
        });

        [Fact]
        public void Editing_ChangesOnlyWhatTheWindowShows_AndCancelingTheListDiscardsIt() => DpiLayoutTests.Sta(() =>
        {
            Identifier original = Load(Full);
            string before = Json(original);
            using var list = new CustomIdentifiersForm(new[] { original });
            Identifier edited = Assert.Single(list.Identifiers);
            using (var form = new CustomIdentifierForm(edited) { AskAboutPatternSettings = _ => true })
            {
                Field<TextBox>(form, "_classification").Text = "renamed";
                Field<TextBox>(form, "_pattern").Text = "\\d{9}";
                Field<CheckBox>(form, "_caseSensitive").Checked = true;
                ShowAndClickOk(form);
            }

            Identifier expected = Load(Full);
            expected.Classification = "renamed";
            expected.Pattern = "\\d{9}";
            expected.CaseSensitive = true;
            Assert.Equal(Json(expected), Json(edited));
            Assert.Equal(before, Json(original)); // the policy's own identifier changes only when the list is accepted
        });

        [Fact]
        public void ChangingThePattern_AsksAboutHiddenSettings_AndCanRemoveThem() => DpiLayoutTests.Sta(() =>
        {
            Identifier original = Load(Full);
            string before = Json(original);
            using var list = new CustomIdentifiersForm(new[] { original });
            Identifier edited = Assert.Single(list.Identifiers);
            IReadOnlyList<string>? asked = null;
            using var form = new CustomIdentifierForm(edited) { AskAboutPatternSettings = s => { asked = s; return false; } };
            Field<TextBox>(form, "_pattern").Text = "CASE-\\d+";
            ShowAndClickOk(form);

            Assert.Equal(4, asked!.Count);
            Assert.Contains("\"mod11\"", asked[0]);
            Identifier expected = Load(Full);
            expected.Pattern = "CASE-\\d+";
            expected.Validator = null;
            expected.GroupNumber = 0;
            expected.CueWords = null;
            expected.Ignored = expected.IgnoredFiles = null;
            expected.IgnoredPatterns = null;
            Assert.Equal(Json(expected), Json(edited));
            Assert.Equal(before, Json(original));
        });

        [Fact]
        public void ChangingThePattern_CancelGoesBackAndChangesNothing() => DpiLayoutTests.Sta(() =>
        {
            Identifier identifier = Load(Full);
            using var form = new CustomIdentifierForm(identifier)
            {
                AskAboutPatternSettings = _ => null,
                StartPosition = FormStartPosition.Manual,
                Location = new System.Drawing.Point(-32000, -32000),
                ShowInTaskbar = false
            };
            Field<TextBox>(form, "_pattern").Text = "CASE-\\d+";
            form.Show();
            Field<Button>(form, "_ok").PerformClick();

            Assert.Equal(DialogResult.None, form.DialogResult);
            Assert.Equal(Json(Load(Full)), Json(identifier));
        });

        [Theory]
        [InlineData(Full, "(\\d{10})")]              // the pattern didn't change
        [InlineData("""{"pattern":"A+"}""", "B+")] // nothing hidden to ask about
        public void DoesntAskWithoutAReason(string json, string pattern) => DpiLayoutTests.Sta(() =>
        {
            using var form = new CustomIdentifierForm(Load(json)) { AskAboutPatternSettings = _ => throw new InvalidOperationException("asked") };
            Field<TextBox>(form, "_classification").Text = "renamed";
            Field<TextBox>(form, "_pattern").Text = pattern;
            ShowAndClickOk(form);
        });

        [Fact]
        public void Validator_StillAppliesAfterOk() => DpiLayoutTests.Sta(() =>
        {
            Policy policy = PolicyLoader.Load("""{"identifiers":{"identifiers":[{"pattern":"\\b\\d{10}\\b","classification":"card","validator":"luhn"}]}}""");
            using var form = new CustomIdentifiersForm(policy.Identifiers.CustomIdentifiers!);
            ShowAndClickOk(form);
            policy.Identifiers.CustomIdentifiers = form.Identifiers;

            string text = new FilterService().Filter(PolicyLoader.Load(PolicySerializer.SerializeToJson(policy)), "c", 0, "1234567897 and 5551234567").FilteredText;
            Assert.DoesNotContain("1234567897", text);
            Assert.Contains("5551234567", text); // fails the check, so it isn't redacted
        });
    }
}
