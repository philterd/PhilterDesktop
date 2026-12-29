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
using Phileas.Services;
using PhilterData;
using PhilterDesktop.PolicyEditing;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>Policies with strategy options the engine doesn't know keep working, and the user is told.</summary>
    public sealed class StrategyKeysTests
    {
        private const string Ssn = "123-45-6789";
        private const string Misspelled = """{"identifiers":{"ssn":{"ssnFilterStrategies":[{"strategy":"MASK","maskChar":"#"}]}}}""";

        private static string Redact(string json) =>
            new FilterService().Filter(PolicyLoader.Load(json), "c", 0, "SSN " + Ssn).FilteredText;

        [Theory]
        [InlineData(Misspelled, "SSN: \"maskChar\" (did you mean \"maskCharacter\"?)")]
        [InlineData("""{"identifiers":{"ssn":{"ssnFilterStrategies":[{"strategy":"REDACT","conditions":"x"}]}}}""", "SSN: \"conditions\" (did you mean \"condition\"?)")]
        [InlineData("""{"identifiers":{"zipCode":{"zipCodeFilterStrategies":[{"strategy":"TRUNCATE","truncateDigits":3}]}}}""", "Zip Code: \"truncateDigits\"")]
        [InlineData("""{"identifiers":{"identifiers":[{"pattern":"A","classification":"case","identifierFilterStrategies":[{"strategy":"REDACT","bogus":1}]}]}}""", "Custom Identifiers (case): \"bogus\"")]
        [InlineData("""{"identifiers":{"pheyes":[{"phEyeFilterStrategies":[{"strategy":"REDACT","bogus":1}]}]}}""", "PhEye: \"bogus\"")]
        public void UnknownOption_IsNamed_AndRemoved(string json, string expected)
        {
            Assert.Equal(expected, Assert.Single(StrategyKeys.FindUnknown(json)));

            string corrected = StrategyKeys.Correct(json);
            Assert.Empty(StrategyKeys.FindUnknown(corrected));
            Assert.True(PolicyValidator.Validate(corrected).IsValid);
            PolicyLoader.Load(json);
        }

        [Theory]
        [InlineData("""{"strategy":"SHIFT","shiftDay":30}""", "\"shiftDay\"")]
        [InlineData("""{"strategy":"REDACT","caseSensitive":true}""", "\"caseSensitive\"")] // valid, but not for dates
        public void UnknownDateOption_IsStillRefusedForRedacting_ButOpensInTheEditor(string strategy, string option)
        {
            // Without shiftDay the dates would shift by nothing, leaving the real ones in the output.
            string json = """{"identifiers":{"date":{"dateFilterStrategies":[STRATEGY]}}}""".Replace("STRATEGY", strategy);
            string error = Assert.Throws<InvalidOperationException>(() => PolicyLoader.LoadSaved("Clinic", json)).Message;
            Assert.Contains("'Clinic'", error);
            Assert.Contains(option.Trim('"'), error);
            Assert.False(PolicyValidator.Validate(PolicyLoader.Clean(json)).IsValid); // so it isn't imported either

            Assert.Contains(option, Assert.Single(StrategyKeys.FindUnknown(json)));
            Assert.Single(RefusedConditions.Load(json).Identifiers.Date!.Strategies!);
        }

        [Theory]
        [InlineData("""{"Strategy":"REDACT","Condition":null}""")]
        [InlineData("""{"Strategy":"MASK","MaskCharacter":"##"}""")]
        [InlineData("""{"Strategy":"MASK","MaskCharacter":"##","bogus":1}""")]
        [InlineData("""{"Strategy":"mask"}""")]
        [InlineData("""{"Strategy":"TRUNCATE","TruncateLeaveCharacters":0}""")]
        [InlineData("""{"Strategy":"REDACT","ReplacementScope":"document"}""")]
        [InlineData("""{"strategy":"REDACT","condition":"confidence > 2","Condition":null}""")]
        public void OptionInAnotherCase_WithAValueTheSchemaRefuses_WorksAsBefore(string strategy)
        {
            string json = """{"identifiers":{"ssn":{"ssnFilterStrategies":[STRATEGY]}}}""".Replace("STRATEGY", strategy);
            string before = new FilterService().Filter(PolicySerializer.DeserializeFromJson(json), "c", 0, "SSN " + Ssn).FilteredText;
            Assert.Equal(before, Redact(json));
            Assert.True(PolicyValidator.Validate(PolicyLoader.Clean(json)).IsValid);
            RefusedConditions.Load(json);
        }

        [Fact]
        public void NullThatMeansUnset_IsRemoved_SoTheNextSchemaAcceptsIt() =>
            Assert.DoesNotContain("ondition", StrategyKeys.Correct("""{"identifiers":{"ssn":{"ssnFilterStrategies":[{"Strategy":"REDACT","Condition":null}]}}}"""));

        [Fact]
        public void FilterWithNoName_IsReportedByTheSchema()
        {
            const string json = """{"identifiers":{"":{"ssnFilterStrategies":[{"strategy":"REDACT","bogus":1}]}}}""";
            Assert.Contains("'Clinic'", Assert.Throws<InvalidOperationException>(() => PolicyLoader.LoadSaved("Clinic", json)).Message);
            Assert.False(PolicyJsonForm.Check(json).Ok);
        }

        [Fact]
        public void RemovingAnUnknownOption_DoesntChangeWhatIsRedacted() =>
            Assert.Equal(new FilterService().Filter(PolicySerializer.DeserializeFromJson(Misspelled, validate: false), "c", 0, "SSN " + Ssn).FilteredText, Redact(Misspelled));

        [Fact]
        public void OptionThatDiffersOnlyByCase_StillWorks_AndIsntReported()
        {
            const string json = """{"identifiers":{"ssn":{"ssnFilterStrategies":[{"Strategy":"MASK","MaskCharacter":"#"}]}}}""";
            Assert.Empty(StrategyKeys.FindUnknown(json));
            Assert.Contains("\"maskCharacter\":\"#\"", StrategyKeys.Correct(json));
            Assert.Contains("###", Redact(json));

            // The engine uses the last of two, whatever its case.
            Assert.Contains("###", Redact("""{"identifiers":{"ssn":{"ssnFilterStrategies":[{"strategy":"MASK","maskCharacter":"X","MaskCharacter":"#"}]}}}"""));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("""{"identifiers":null}""")]
        [InlineData("""{ "identifiers": { "ssn": { "ssnFilterStrategies": [ { "strategy": "MASK", "maskCharacter": "#" } ] } } }""")]
        [InlineData("""{"identifiers":{"ssn":{},"ssn":{}}}""")]
        public void NothingToCorrect_IsLeftAsItWas(string json)
        {
            Assert.Same(json, StrategyKeys.Correct(json));
            Assert.Empty(StrategyKeys.FindUnknown(json));
        }

        [Fact]
        public void EveryOptionTheEditorWrites_IsRecognized()
        {
            foreach (PropertyInfo filter in FilterCatalog.Discover().Values)
            {
                object instance = Activator.CreateInstance(filter.PropertyType)!;
                PropertyInfo? strategies = filter.PropertyType.GetProperty("Strategies");
                if (strategies is null || !strategies.PropertyType.IsGenericType)
                {
                    continue;
                }
                var list = (System.Collections.IList)Activator.CreateInstance(strategies.PropertyType)!;
                list.Add(Activator.CreateInstance(strategies.PropertyType.GetGenericArguments()[0]));
                strategies.SetValue(instance, list);
                var policy = new Policy();
                filter.SetValue(policy.Identifiers, instance);
                Assert.Empty(StrategyKeys.FindUnknown(PolicySerializer.SerializeToJson(policy)));
            }
        }

        [Fact]
        public async Task WatchedFoldersAndTheQueue_KeepRedacting()
        {
            string dir = Directory.CreateTempSubdirectory("strategy-keys-").FullName;
            try
            {
                string source = Path.Combine(dir, "in.txt"), output = Path.Combine(dir, "out.txt");
                File.WriteAllText(source, "SSN " + Ssn);
                // Both load a policy with LoadSaved.
                await RedactionService.RedactFileAsync(source, output, PolicyLoader.LoadSaved("Clinic", Misspelled), "c", new SettingsEntity(), new FilterService(), false);
                Assert.DoesNotContain(Ssn, File.ReadAllText(output));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void EditJson_NamesAnUnknownOption_AndAcceptsAnotherCase()
        {
            PolicyJsonForm.JsonCheck refused = PolicyJsonForm.Check(Misspelled);
            Assert.False(refused.Ok);
            Assert.Contains("\"maskChar\"", refused.Error);
            Assert.True(PolicyJsonForm.Check(Misspelled.Replace("maskChar", "MaskCharacter")).Ok);
        }

        [Fact]
        public void PolicyEditor_NamesTheOption_WhenOpeningUntilSaved_AndWhenImporting()
        {
            string file = Path.Combine(Path.GetTempPath(), $"misspelled-{Guid.NewGuid():N}.json");
            File.WriteAllText(file, Misspelled);
            try
            {
                DpiLayoutTests.Sta(() =>
                {
                    using var db = new LiteDatabase(new MemoryStream());
                    var policies = new PolicyRepository(db);
                    policies.Insert(new PolicyEntity { Name = "Clinic", Json = Misspelled });
                    List<string> Open(Action<PolicyEditorForm>? then = null)
                    {
                        var messages = new List<string>();
                        using var form = new PolicyEditorForm(policies)
                        {
                            StartPosition = FormStartPosition.Manual,
                            Location = new System.Drawing.Point(-32000, -32000),
                            ShowInTaskbar = false,
                            ShowPolicyNotice = messages.Add
                        };
                        form.Show();
                        then?.Invoke(form);
                        form.Close();
                        return messages;
                    }

                    Assert.Contains("\"maskChar\"", Assert.Single(Open()));
                    Assert.Single(Open(form => Assert.True((bool)typeof(PolicyEditorForm)
                        .GetMethod("SaveCurrent", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null)!)));
                    Assert.Empty(Open());
                    Assert.Contains("\"maskChar\"", Assert.Single(Open(form => form.ImportFrom(file))));
                });
            }
            finally { File.Delete(file); }
        }
    }
}
