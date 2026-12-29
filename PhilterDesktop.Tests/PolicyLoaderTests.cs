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

using Phileas.Policy;
using Phileas.Services;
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
    }
}
