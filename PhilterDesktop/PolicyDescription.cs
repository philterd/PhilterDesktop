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
using PhilterData;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop
{
    /// <summary>
    /// A policy's description, kept in the policy itself (<c>metadata.description</c>) so it goes wherever the
    /// policy does. It has no effect on redaction. Versions before 1.5.0 kept it in
    /// <see cref="PolicyEntity.Description"/> instead.
    /// </summary>
    internal static class PolicyDescription
    {
        private const string Key = "description";

        internal static string Get(PhileasPolicy policy) =>
            policy.Metadata?[Key] is JsonValue value && value.TryGetValue(out string? text) ? text ?? string.Empty : string.Empty;

        /// <summary>Sets the description, or removes it when blank. Other metadata is kept.</summary>
        internal static void Set(PhileasPolicy policy, string? description)
        {
            if (!string.IsNullOrWhiteSpace(description))
            {
                policy.Metadata ??= new JsonObject();
                policy.Metadata[Key] = description;
            }
            else if (policy.Metadata?.Remove(Key) == true && policy.Metadata.Count == 0)
            {
                policy.Metadata = null;
            }
        }

        /// <summary>
        /// Moves descriptions saved by earlier versions into their policies. One whose policy can't be read stays
        /// where it is; the Policy Editor still shows it, and moves it when the policy is saved.
        /// </summary>
        internal static void MoveSaved(PolicyRepository policies)
        {
            foreach (PolicyEntity entity in policies.GetAll().ToList())
            {
                if (!string.IsNullOrWhiteSpace(entity.Description) && WithDescription(entity.Json, entity.Description) is string json)
                {
                    entity.Json = json;
                    entity.Description = null;
                    policies.Update(entity);
                }
            }
        }

        // The policy with nothing else changed, or null when it can't be read. A blank policy is left alone too:
        // it's refused when redacting, and adding a description would turn it into one that redacts nothing.
        private static string? WithDescription(string? json, string description)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }
            try
            {
                if (JsonNode.Parse(json) is not JsonObject root)
                {
                    return null;
                }
                if (root["metadata"] is null)
                {
                    root["metadata"] = new JsonObject();
                }
                if (root["metadata"] is not JsonObject metadata)
                {
                    return null;
                }
                metadata[Key] = description;
                return root.ToJsonString();
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                return null; // malformed or duplicate keys
            }
        }
    }
}
