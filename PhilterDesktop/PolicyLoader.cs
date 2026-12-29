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
using System.Text.Json.Nodes;
using Phileas.Policy;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop
{
    /// <summary>
    /// Loads saved and imported policies. Phileas 1.9.0 removed the State Abbreviation filter and refuses
    /// any policy that still has it, even disabled, so it's taken out first to keep those policies working.
    /// </summary>
    internal static class PolicyLoader
    {
        /// <summary>Loads a policy, ignoring filters the engine has removed.</summary>
        internal static PhileasPolicy Load(string json) =>
            PolicySerializer.DeserializeFromJson(RemoveRetiredFilters(json));

        /// <summary>
        /// Returns <paramref name="json"/> without <c>identifiers.stateAbbreviation</c> (unchanged when it
        /// isn't there, or when the text isn't valid JSON).
        /// </summary>
        internal static string RemoveRetiredFilters(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return json;
            }
            try
            {
                return JsonNode.Parse(json) is JsonObject root
                    && root["identifiers"] is JsonObject identifiers
                    && identifiers.Remove("stateAbbreviation")
                        ? root.ToJsonString()
                        : json;
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                return json; // malformed or duplicate keys: let the engine report it
            }
        }
    }
}
