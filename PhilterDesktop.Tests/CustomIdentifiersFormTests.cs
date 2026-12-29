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

        private static void Choose(Form form, string label)
        {
            var box = Field<ComboBox>(form, "_validator");
            box.SelectedItem = box.Items.Cast<ValidatorChoice>().Single(c => c.Label == label);
        }

        [Fact]
        public void EveryValidatorInTheSchema_IsOffered_AndTheEngineAcceptsIt()
        {
            // Fails when a later Phileas adds a validator that needs settings, until ValidatorChoices offers it.
            Assert.Null(ValidatorChoices.All[0].Validator);
            Assert.Equal(ValidatorChoices.SchemaNames, ValidatorChoices.All.Skip(1).Select(c => c.Validator!.Name).Distinct());
            Assert.Equal(ValidatorChoices.All.Count, ValidatorChoices.All.Select(c => c.Label).Distinct().Count());
            foreach (ValidatorChoice choice in ValidatorChoices.All)
            {
                var policy = new Policy();
                policy.Identifiers.CustomIdentifiers = new() { new Identifier { Pattern = "\\d+", Validator = choice.Validator } };
                string json = PolicySerializer.SerializeToJson(policy);
                Assert.True(PolicyValidator.Validate(json).IsValid, choice.Label);
                new FilterService().Filter(PolicyLoader.Load(json), "c", 0, "123");
            }
        }

        // A valid value for each choice, and the separators the window and documentation say it accepts.
        [Theory]
        [InlineData("Luhn (card numbers, Canadian SIN)", "1234567897", " -./")]
        [InlineData("Brazilian CPF (mod11)", "52998224725", " -./")]
        [InlineData("Brazilian CNPJ (mod11)", "11222333000181", " -./")]
        [InlineData("French NIR / INSEE (mod97)", "255081416802538", " ")]
        [InlineData("IBAN (mod97)", "DE89370400440532013000", " ")]
        [InlineData("Spanish DNI or NIE (mod23-letter)", "12345678Z", " -")]
        [InlineData("US bank routing number (aba)", "021000021", " -./")]
        [InlineData("Verhoeff", "2363", " -./")]
        [InlineData("Damm", "5724", " -./")]
        [InlineData("Spanish CIF (es-cif)", "A58818501", " -")]
        [InlineData("German tax ID (de-steuerid)", "86095742719", " -./")]
        [InlineData("German ID card (de-personalausweis)", "T220001293", "")]
        [InlineData("SWIFT / BIC code (bic-structural)", "DEUTDEFF", "")]
        public void Validator_AcceptsWhatTheWindowSays(string label, string value, string separators)
        {
            ValidatorChoice choice = ValidatorChoices.All.Single(c => c.Label == label);
            bool Redacts(string text, string pattern = "^.*$")
            {
                var policy = new Policy();
                policy.Identifiers.CustomIdentifiers = new() { new Identifier { Pattern = pattern, Validator = choice.Validator } };
                return !new FilterService().Filter(PolicyLoader.Load(PolicySerializer.SerializeToJson(policy)), "c", 0, text).FilteredText.Contains(value[^2..]);
            }

            Assert.True(Redacts(value));
            Assert.All(" -./", c => Assert.Equal(separators.Contains(c), Redacts(value[..2] + c + value[2..])));
            Assert.False(Redacts("ID2-" + value));                  // a label in the match fails the check
            Assert.True(Redacts("ID2-" + value, "(?<=ID2-).*$"));   // unless it's only looked for
            Assert.Contains(separators switch
            {
                " -./" => "any separators",
                " -" => "Spaces and hyphens are fine",
                " " => "Spaces are fine",
                _ => "Separators aren't allowed"
            }, choice.Accepts);
        }

        [Fact]
        public void EveryValidatorsHint_FitsTheWindow() => DpiLayoutTests.Sta(() =>
        {
            using var form = new CustomIdentifierForm(new Identifier())
            {
                StartPosition = FormStartPosition.Manual,
                Location = new System.Drawing.Point(-32000, -32000),
                ShowInTaskbar = false
            };
            form.Show();
            var hint = Field<Label>(form, "_validatorHint");
            foreach (ValidatorChoice choice in ValidatorChoices.All)
            {
                Choose(form, choice.Label);
                Application.DoEvents();
                Assert.True(choice.Validator is null || (choice.Accepts is not null && hint.Text.StartsWith(choice.Accepts)), choice.Label);
                Assert.True(hint.GetPreferredSize(new System.Drawing.Size(hint.Width, 0)).Height <= hint.Height, choice.Label);
                LayoutAudit.AssertClean(LayoutAudit.Audit(form));
            }
        });

        [Fact]
        public void Validator_IsNoneByDefault_AndCanBeAddedChangedAndRemoved() => DpiLayoutTests.Sta(() =>
        {
            var identifier = new Identifier();
            string Edit(string? label)
            {
                using var form = new CustomIdentifierForm(identifier) { AskAboutPatternSettings = _ => throw new InvalidOperationException("asked") };
                string shown = Field<ComboBox>(form, "_validator").Text;
                Field<TextBox>(form, "_pattern").Text = "\\b\\d{4}-?\\d{3}-?\\d{3}\\b";
                if (label is not null)
                {
                    Choose(form, label);
                }
                ShowAndClickOk(form);
                return shown;
            }
            string Redact()
            {
                var policy = new Policy();
                policy.Identifiers.CustomIdentifiers = new() { identifier };
                return new FilterService().Filter(PolicyLoader.Load(PolicySerializer.SerializeToJson(policy)), "c", 0,
                    "1234-567-897, 1234-567-890, 5551234567").FilteredText;
            }

            const string redacted = "{{{REDACTED-id}}}";
            Assert.Equal("None", Edit(null));
            Assert.Null(identifier.Validator);
            Assert.Equal($"{redacted}, {redacted}, {redacted}", Redact());

            Assert.Equal("None", Edit("Luhn (card numbers, Canadian SIN)"));
            Assert.Equal($"{redacted}, 1234-567-890, 5551234567", Redact()); // as the documentation says

            Assert.Equal("Luhn (card numbers, Canadian SIN)", Edit("Brazilian CNPJ (mod11)"));
            Assert.Contains("\"validator\":{\"name\":\"mod11\",\"params\":{\"variant\":\"cnpj\"}}", Json(identifier));

            Assert.Equal("Brazilian CNPJ (mod11)", Edit("None"));
            Assert.Null(identifier.Validator);
            Assert.Equal($"{redacted}, {redacted}, {redacted}", Redact());
        });

        [Theory]
        [InlineData("""{"name":"mod97","params":{"variant":"nir","substitutions":{"2A":"19"}}}""", "mod97, as set in the policy's JSON")]
        [InlineData("""{"name":"mod11","params":{"variant":"CPF"}}""", "Brazilian CPF (mod11)")]
        public void ExistingValidator_IsShown_AndItsParametersKept(string validator, string label) => DpiLayoutTests.Sta(() =>
        {
            Identifier identifier = Load("""{"pattern":"A","validator":VALIDATOR}""".Replace("VALIDATOR", validator));
            string before = Json(identifier);
            using var form = new CustomIdentifierForm(identifier);
            Assert.Equal(label, Field<ComboBox>(form, "_validator").Text);
            ShowAndClickOk(form);
            Assert.Equal(before, Json(identifier));
        });

        [Fact]
        public void ChangingThePatternAndValidator_DoesntAskAboutTheValidator_OrRemoveTheNewOne() => DpiLayoutTests.Sta(() =>
        {
            Identifier identifier = Load(Full);
            IReadOnlyList<string>? asked = null;
            using var form = new CustomIdentifierForm(identifier) { AskAboutPatternSettings = s => { asked = s; return false; } };
            Field<TextBox>(form, "_pattern").Text = "\\d{9}";
            Choose(form, "US bank routing number (aba)");
            ShowAndClickOk(form);

            Assert.Equal(3, asked!.Count);
            Assert.DoesNotContain(asked, s => s.Contains("Validator"));
            Assert.Equal("aba", identifier.Validator!.Name);
            Assert.Null(identifier.Ignored);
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
