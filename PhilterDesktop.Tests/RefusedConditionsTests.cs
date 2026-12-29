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

using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;
using LiteDB;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Policy.Filters.Strategies;
using Phileas.Services;
using PhilterData;
using PhilterDesktop.PolicyEditing;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop.Tests
{
    /// <summary>
    /// Policies with a strategy condition the engine refuses open for correction with the condition intact:
    /// dropping it could make its strategy apply to more values than the policy says.
    /// </summary>
    public sealed class RefusedConditionsTests : IDisposable
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string BadNumber = "confidence == 1E3";
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "refused-conditions-" + Guid.NewGuid().ToString("N"));

        public RefusedConditionsTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private static string ZipPolicy(string condition, string strategy = "REDACT") => new JsonObject
        {
            ["identifiers"] = new JsonObject
            {
                ["zipCode"] = new JsonObject
                {
                    ["zipCodeFilterStrategies"] = new JsonArray(new JsonObject
                    {
                        ["strategy"] = strategy,
                        ["redactionFormat"] = "[ZIP]",
                        ["condition"] = condition
                    })
                }
            }
        }.ToJsonString();

        private static string Redact(string json, string text) =>
            new FilterService().Filter(PolicySerializer.DeserializeFromJson(json), "ctx", 0, text).FilteredText;

        // ---- loading ----

        [Theory]
        [InlineData("token > \"89\"")]
        [InlineData("context > \"a\"")]
        [InlineData("context == 5")]
        [InlineData("token == 90210")]
        [InlineData("type startswith \"SS\"")]
        [InlineData(BadNumber)]
        [InlineData("token == ")]
        [InlineData("token startswith \"a\" or token == \"b\"")]
        public void RefusedCondition_IsKept_AndReportedWithItsFilterAndReason(string condition)
        {
            Assert.Throws<PolicyValidationException>(() => PolicyLoader.Load(ZipPolicy(condition)));

            PhileasPolicy policy = RefusedConditions.Load(ZipPolicy(condition));

            Assert.Equal(condition, policy.Identifiers.ZipCode!.Strategies![0].Condition);
            Assert.Equal("[ZIP]", policy.Identifiers.ZipCode.Strategies[0].RedactionFormat);
            RefusedCondition refused = Assert.Single(RefusedConditions.Find(policy));
            Assert.Equal("Zip Code", refused.Filter);
            Assert.Equal(condition, refused.Condition);
            Assert.False(string.IsNullOrWhiteSpace(refused.Reason));
            Assert.DoesNotContain("/identifiers", refused.Reason);
        }

        [Theory]
        [InlineData("token == \"90210\"")]
        [InlineData("confidence > 0.5 and token startswith \"9\"")]
        [InlineData("")]
        [InlineData("   ")]
        public void AcceptedCondition_IsNotReported(string condition)
        {
            PhileasPolicy policy = RefusedConditions.Load(ZipPolicy(condition));

            Assert.Equal(condition.Trim(), policy.Identifiers.ZipCode!.Strategies![0].Condition?.Trim());
            Assert.Empty(RefusedConditions.Find(policy));
        }

        [Fact]
        public void PolicyRefusedForAnotherReason_StillThrows()
        {
            Assert.Throws<PolicyValidationException>(() => RefusedConditions.Load("{\"identifiers\":{\"nope\":{}}}"));
            Assert.Throws<PolicyValidationException>(() => RefusedConditions.Load(ZipPolicy("token == 90210", "NOT_A_STRATEGY")));
        }

        [Fact]
        public void EveryFilter_KeepsItsConditions_AndAgreesWithTheEngine()
        {
            string[] conditions = { "token == 90", "token is \"birthdate\"", "token == \"x\"", BadNumber, "context == 5" };
            foreach ((string name, PropertyInfo property) in FilterCatalog.Discover())
            {
                foreach (string condition in conditions)
                {
                    object filter = Activator.CreateInstance(property.PropertyType)!;
                    PropertyInfo strategiesProperty = property.PropertyType.GetProperty("Strategies")!;
                    var strategies = (IList)Activator.CreateInstance(strategiesProperty.PropertyType)!;
                    var strategy = (AbstractFilterStrategy)Activator.CreateInstance(strategiesProperty.PropertyType.GetGenericArguments()[0])!;
                    strategy.Strategy = "REDACT";
                    strategy.Condition = condition;
                    strategies.Add(strategy);
                    strategiesProperty.SetValue(filter, strategies);
                    var identifiers = new Identifiers();
                    property.SetValue(identifiers, filter);
                    var policy = new PhileasPolicy { Identifiers = identifiers };

                    PhileasPolicy loaded = RefusedConditions.Load(PolicySerializer.SerializeToJson(policy));

                    var kept = (IList)strategiesProperty.GetValue(property.GetValue(loaded.Identifiers)!)!;
                    Assert.Equal(condition, ((AbstractFilterStrategy)kept[0]!).Condition);
                    Assert.True(PolicyConditions.GetErrors(policy).Count == RefusedConditions.Find(loaded).Count, $"{name}: {condition}");
                }
            }
        }

        [Fact]
        public void ListFilters_AreNamedAndKeptApart()
        {
            var policy = new PhileasPolicy
            {
                Identifiers = new Identifiers
                {
                    CustomIdentifiers = new()
                    {
                        new() { Pattern = "A-\\d+", Classification = "Case", Strategies = new() { new() { Strategy = "REDACT", Condition = "context == 1" } } },
                        new() { Pattern = "B-\\d+", Classification = "Docket", Strategies = new() { new() { Strategy = "REDACT", Condition = "token == \"B-1\"" }, new() { Strategy = "REDACT", Condition = "context == 2" } } }
                    },
                    CustomDictionaries = new() { new() { Terms = new() { "Zephyrous" }, Strategies = new() { new() { Strategy = "REDACT", Condition = BadNumber } } } },
                    PhEyes = new() { new() { Strategies = new() { new() { Strategy = "REDACT", Condition = "context == 3" } } } }
                }
            };

            PhileasPolicy loaded = RefusedConditions.Load(PolicySerializer.SerializeToJson(policy));

            Assert.Equal("token == \"B-1\"", loaded.Identifiers.CustomIdentifiers![1].Strategies![0].Condition);
            Assert.Equal(
                new[] { "Custom Dictionaries|" + BadNumber, "Custom Identifiers (Case)|context == 1", "Custom Identifiers (Docket)|context == 2", "PhEye|context == 3" },
                RefusedConditions.Find(loaded).Select(r => r.Filter + "|" + r.Condition).Order(StringComparer.Ordinal));
        }

        [Fact]
        public void SavedPolicyError_NamesThePolicy_AndWhereToCorrectIt()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => PolicyLoader.LoadSaved("Clinic", ZipPolicy("token == 90210")));

            Assert.Contains("'Clinic'", ex.Message);
            Assert.Contains("Policy Editor", ex.Message);
            Assert.Contains("double quotes", ex.Message);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void BlankSavedPolicy_IsRefused_BecauseItWouldRedactNothing(string? json)
        {
            var ex = Assert.Throws<InvalidOperationException>(() => PolicyLoader.LoadSaved("Clinic", json));
            Assert.Contains("'Clinic' is blank", ex.Message);
        }

        [Fact]
        public void ConditionFromAnEnvironmentVariable_OpensWhateverItHolds()
        {
            string name = "PHILTER_TEST_" + Guid.NewGuid().ToString("N");
            string placeholder = "${" + name + "}";
            try
            {
                PhileasPolicy unset = RefusedConditions.Load(ZipPolicy(placeholder));
                Assert.Equal(placeholder, unset.Identifiers.ZipCode!.Strategies![0].Condition);
                Assert.Contains(name + ", which isn't set", Assert.Single(RefusedConditions.Find(unset)).Reason);

                Environment.SetEnvironmentVariable(name, "token == 90210");
                PhileasPolicy refused = RefusedConditions.Load(ZipPolicy(placeholder));
                Assert.Equal(placeholder, refused.Identifiers.ZipCode!.Strategies![0].Condition);
                Assert.Contains("double quotes", Assert.Single(RefusedConditions.Find(refused)).Reason);

                Environment.SetEnvironmentVariable(name, placeholder); // refers to itself; read only once
                Assert.Single(RefusedConditions.Find(RefusedConditions.Load(ZipPolicy(placeholder))));

                Environment.SetEnvironmentVariable(name, "confidence > 0.5");
                JsonNode both = JsonNode.Parse(ZipPolicy(placeholder))!;
                both["identifiers"]!["zipCode"]!["zipCodeFilterStrategies"]!.AsArray()
                    .Add(new JsonObject { ["strategy"] = "REDACT", ["condition"] = "context == 5" });
                PhileasPolicy resolved = RefusedConditions.Load(both.ToJsonString());
                Assert.Equal("confidence > 0.5", resolved.Identifiers.ZipCode!.Strategies![0].Condition);
                Assert.Equal("context == 5", Assert.Single(RefusedConditions.Find(resolved)).Condition);
            }
            finally
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }

        [Fact]
        public void RefusedCondition_WithAConditionOnTheRemovedStateAbbreviationFilter_Opens()
        {
            JsonNode json = JsonNode.Parse(ZipPolicy("token == 90210"))!;
            json["identifiers"]!["stateAbbreviation"] = new JsonObject
            {
                ["stateAbbreviationFilterStrategies"] = new JsonArray(new JsonObject { ["strategy"] = "REDACT", ["condition"] = "token == \"TX\"" })
            };

            PhileasPolicy policy = RefusedConditions.Load(json.ToJsonString());

            Assert.Equal("token == 90210", Assert.Single(RefusedConditions.Find(policy)).Condition);
        }

        // ---- the strategy dialog ----

        [Theory]
        [InlineData("token == 90210", "token == \"90210\"")]
        [InlineData("context == 5", "context == \"5\"")]
        public void Dialog_WritesANumberAsText_WhichIsHowItWasCompared(string condition, string corrected) => DpiLayoutTests.Sta(() =>
        {
            var strategy = new ZipCodeFilterStrategy { Condition = condition };
            using var form = new AddFilterStrategyForm(strategy, "Zip Code");

            Assert.Contains(corrected, form.ConditionPreview);
            Assert.Null(form.Accept());
            Assert.Equal(corrected, strategy.Condition);
        });

        [Fact]
        public void Dialog_DoesNotAcceptARefusedCondition() => DpiLayoutTests.Sta(() =>
        {
            var strategy = new ZipCodeFilterStrategy { Condition = "token > \"89\"" };
            using var form = new AddFilterStrategyForm(strategy, "Zip Code");

            Assert.Contains("can't be used", form.ConditionPreview);
            Assert.Contains("quoted value", form.Accept());
            Assert.Equal("token > \"89\"", strategy.Condition);
        });

        [Theory]
        [InlineData("token > \"89\"")]
        [InlineData("token == \"a\" and confidence > 0.5")]
        public void Dialog_ClearingTheCondition_DoesNotSayItsKept(string condition) => DpiLayoutTests.Sta(() =>
        {
            var strategy = new ZipCodeFilterStrategy { Condition = condition };
            using var form = new AddFilterStrategyForm(strategy, "Zip Code");
            string before = form.ConditionPreview;

            form.ConditionEnabled.Checked = false;
            Assert.Equal(string.Empty, form.ConditionPreview);
            form.ConditionEnabled.Checked = true;
            Assert.Equal(before, form.ConditionPreview);

            form.ConditionEnabled.Checked = false;
            Assert.Null(form.Accept());
            Assert.True(string.IsNullOrEmpty(strategy.Condition));
        });

        [Fact]
        public void Dialog_RequiresATextValue_BecauseABlankOneNeverMatches() => DpiLayoutTests.Sta(() =>
        {
            var strategy = new SsnFilterStrategy();
            using var form = new AddFilterStrategyForm(strategy, "SSN");
            form.ConditionEnabled.Checked = true;

            Assert.Contains("Enter a value", form.Accept());
            form.ConditionValue.Text = " ";
            Assert.Contains("Enter a value", form.Accept());
            Assert.True(string.IsNullOrEmpty(strategy.Condition));

            form.ConditionValue.Text = "123-45-6789";
            Assert.Null(form.Accept());
            Assert.Equal("token == \"123-45-6789\"", strategy.Condition);
        });

        [Theory]
        [InlineData("token > 89")]
        [InlineData("token == 90")]
        [InlineData("token == \"90\"")]
        public void AgeCondition_IsUnchangedByOpeningAndSaving(string condition) => DpiLayoutTests.Sta(() =>
        {
            var strategy = new AgeFilterStrategy { Condition = condition };
            using var form = new AddFilterStrategyForm(strategy, "Age");

            Assert.Equal("Condition: " + condition, form.ConditionPreview); // shown in the builder, not as advanced
            Assert.Null(form.Accept());
            Assert.Equal(condition, strategy.Condition);
        });

        // ---- the policy editor ----

        [Theory]
        [InlineData("token > \"89\"")]
        [InlineData("context > \"a\"")]
        [InlineData("context == 5")]
        [InlineData("token == 90210")]
        public void Editor_OpensThePolicy_AndWontSaveUntilCorrected(string condition) =>
            WithEditor(ZipPolicy(condition), (editor, repo, messages) =>
            {
                string opened = Assert.Single(messages);
                Assert.Contains("Zip Code: " + condition, opened);
                Assert.DoesNotContain("every match", opened);
                Assert.False((bool)typeof(PolicyEditorForm).GetField("_dirty", Flags)!.GetValue(editor)!);

                Assert.False(Save(editor));
                Assert.Contains("was not saved", messages[1]);
                Assert.Equal(ZipPolicy(condition), repo.FindByName("default")!.Json);

                Policy(editor).Identifiers.ZipCode!.Strategies![0].Condition = "token == \"90210\"";
                Assert.True(Save(editor));
                Assert.Equal("Zip [ZIP] and 10001.", Redact(repo.FindByName("default")!.Json, "Zip 90210 and 10001."));
                Assert.Equal(2, messages.Count);
            });

        [Fact]
        public void Import_KeepsARefusedCondition_AndReportsIt() =>
            WithEditor("{}", (editor, repo, messages) =>
            {
                string file = Path.Combine(_dir, "Clinic.json");
                File.WriteAllText(file, ZipPolicy("token > \"89\""));

                editor.ImportFrom(file);

                Assert.Contains("Zip Code: token > \"89\"", Assert.Single(messages));
                JsonNode saved = JsonNode.Parse(repo.FindByName("Clinic")!.Json)!;
                Assert.Equal("token > \"89\"", (string?)saved["identifiers"]!["zipCode"]!["zipCodeFilterStrategies"]![0]!["condition"]);
            });

        private static bool Save(PolicyEditorForm editor) =>
            (bool)typeof(PolicyEditorForm).GetMethod("SaveCurrent", Flags)!.Invoke(editor, null)!;

        private static PhileasPolicy Policy(PolicyEditorForm editor) =>
            (PhileasPolicy)typeof(PolicyEditorForm).GetField("_policy", Flags)!.GetValue(editor)!;

        private void WithEditor(string json, Action<PolicyEditorForm, PolicyRepository, List<string>> test)
        {
            ExceptionDispatchInfo? captured = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using var db = new LiteDatabase(Path.Combine(_dir, "data.db"));
                    var repo = new PolicyRepository(db);
                    repo.Insert(new PolicyEntity { Name = "default", Json = json });
                    var messages = new List<string>();
                    using var editor = new PolicyEditorForm(repo)
                    {
                        StartPosition = FormStartPosition.Manual,
                        Location = new System.Drawing.Point(-32000, -32000),
                        ShowInTaskbar = false,
                        ShowConditionMessage = messages.Add
                    };
                    editor.Show();
                    Application.DoEvents();
                    test(editor, repo, messages);
                    typeof(PolicyEditorForm).GetField("_dirty", Flags)!.SetValue(editor, false); // close without the save prompt
                    editor.Close();
                }
                catch (Exception ex) { captured = ExceptionDispatchInfo.Capture(ex); }
            })
            { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            captured?.Throw();
        }
    }
}
