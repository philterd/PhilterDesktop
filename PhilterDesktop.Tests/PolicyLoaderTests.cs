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
    public sealed class PolicyLoaderTests
    {
        [Theory]
        [InlineData("""{"identifiers":{"stateAbbreviation":{},"ssn":{}}}""")]
        [InlineData("""{"identifiers":{"stateAbbreviation":{"enabled":false},"ssn":{}}}""")]
        [InlineData("""{"identifiers":{"stateAbbreviation":{"stateAbbreviationFilterStrategies":[{"strategy":"REDACT"}]},"ssn":{}}}""")]
        public void Load_DropsStateAbbreviation_AndKeepsTheOtherFilters(string json)
        {
            // Why the cleanup exists.
            Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(json));

            string text = new FilterService().Filter(PolicyLoader.Load(json), "ctx", 0, "TX, SSN 123-45-6789.").FilteredText;

            Assert.Equal("TX, SSN {{{REDACTED-ssn}}}.", text);
            Assert.True(PolicyValidator.Validate(PolicyLoader.RemoveRetiredFilters(json)).IsValid);
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("{}")]
        [InlineData("""{"identifiers":null}""")]
        [InlineData("""{ "identifiers": { "state": {} } }""")]
        public void RemoveRetiredFilters_LeavesOtherTextUnchanged(string json) =>
            Assert.Same(json, PolicyLoader.RemoveRetiredFilters(json));

        [Theory]
        [InlineData("""{"identifiers":{"stateAbbreviation":{}}}""", true)]
        [InlineData("""{"identifiers":{"stateAbbreviation":{"enabled":true}}}""", true)]
        [InlineData("""{"identifiers":{"stateAbbreviation":{"enabled":false}}}""", false)]
        [InlineData("""{"identifiers":{"stateAbbreviation":null}}""", false)]
        [InlineData("""{"identifiers":{"state":{}}}""", false)]
        [InlineData("not json", false)]
        [InlineData("", false)]
        public void UsesStateAbbreviation_OnlyWhenItsOn(string json, bool expected) =>
            Assert.Equal(expected, PolicyLoader.UsesStateAbbreviation(json));

        [Fact]
        public void PolicyEditor_SaysStateAbbreviationWasRemoved_UntilThePolicyIsSaved()
        {
            const string old = """{"identifiers":{"stateAbbreviation":{},"ssn":{}}}""";
            string file = Path.Combine(Path.GetTempPath(), $"old-{Guid.NewGuid():N}.json");
            File.WriteAllText(file, old);
            try
            {
                DpiLayoutTests.Sta(() =>
                {
                    using var db = new LiteDatabase(new MemoryStream());
                    var policies = new PolicyRepository(db);
                    policies.Insert(new PolicyEntity { Name = "Clinic", Json = old });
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

                    Assert.Contains("State Abbreviation", Assert.Single(Open()));
                    Assert.Single(Open(form => Assert.True((bool)typeof(PolicyEditorForm)
                        .GetMethod("SaveCurrent", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null)!)));
                    Assert.Contains("ssn", policies.FindByName("Clinic")!.Json);
                    Assert.Empty(Open()); // saved without the filter

                    string imported = Assert.Single(Open(form => form.ImportFrom(file)));
                    Assert.Contains("State Abbreviation", imported);
                    Assert.DoesNotContain("Save the policy", imported);
                });
            }
            finally { File.Delete(file); }
        }
    }
}
