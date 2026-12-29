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
        /// <summary>
        /// Loads a policy to redact with, ignoring filters the engine has removed and any server it names
        /// (see <see cref="OnDevicePolicy"/>).
        /// </summary>
        internal static PhileasPolicy Load(string json) => OnDevicePolicy.Enforce(PolicySerializer.DeserializeFromJson(Clean(json)));

        /// <summary>
        /// Loads a policy to edit and save, keeping settings that are ignored when redacting. Never redact
        /// with it.
        /// </summary>
        internal static PhileasPolicy LoadForEditing(string json) =>
            PolicySerializer.DeserializeFromJson(Clean(json, forEditing: true));

        /// <summary>
        /// Returns the policy without the parts that have no effect and that the engine refuses, or will: removed
        /// filters and unknown strategy options (see <see cref="StrategyKeys"/> for what
        /// <paramref name="forEditing"/> adds).
        /// </summary>
        internal static string Clean(string json, bool forEditing = false) =>
            StrategyKeys.Correct(RemoveRetiredFilters(json), forEditing);

        /// <summary>
        /// Loads a saved policy to redact with no one choosing it (queue, watched folders, command line).
        /// When the engine refuses it, the error names the policy and says where to correct it. A blank one
        /// is refused too: read as a policy with no filters, it would redact nothing and still succeed.
        /// </summary>
        internal static PhileasPolicy LoadSaved(string name, string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new InvalidOperationException($"The policy '{name}' is blank, so it can't be used. Set it up again in the Policy Editor.");
            }
            try
            {
                return Load(json);
            }
            catch (PolicyValidationException ex)
            {
                throw new InvalidOperationException(
                    $"The policy '{name}' can't be used until it's corrected in the Policy Editor. {ex.Message}", ex);
            }
        }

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

        /// <summary>
        /// Whether a policy has the State Abbreviation filter turned on, so removing it changes what the
        /// policy redacts.
        /// </summary>
        internal static bool UsesStateAbbreviation(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }
            try
            {
                return JsonNode.Parse(json) is JsonObject root
                    && root["identifiers"] is JsonObject identifiers
                    && identifiers["stateAbbreviation"] is JsonObject filter
                    && !(filter["enabled"] is JsonValue enabled && enabled.TryGetValue(out bool on) && !on);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                return false;
            }
        }
    }
}
