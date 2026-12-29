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
using Json.Schema;
using Phileas.Policy.Filters.Strategies;
using Philterd.PhiSql;
using PhilterDesktop.PolicyEditing;

namespace PhilterDesktop
{
    /// <summary>
    /// Handles strategy options the engine doesn't know, such as <c>maskChar</c> for <c>maskCharacter</c>,
    /// which an imported policy can have. Schema 1.4.0 accepts and ignores them, except on dates; 1.5.0 refuses
    /// the policy. So they're taken out when a policy loads, which doesn't change what it redacts, and the
    /// Policy Editor names them. A policy with one on a date strategy has never run, and running it without the
    /// option could leave real dates in the output, so that stays refused until someone saves it in the editor.
    /// </summary>
    internal static class StrategyKeys
    {
        private const string DateStrategies = "dateFilterStrategies";

        /// <summary>The options a list of strategies allows, and the schema for one of its strategies.</summary>
        private sealed record StrategyRules(string[] Options, JsonSchema Schema);

        // By the list's name, from the engine's own schema.
        private static readonly Dictionary<string, StrategyRules> Rules = ReadSchema();

        // Options the engine leaves unset by default, so null means the same as leaving them out.
        private static readonly HashSet<string> UnsetByDefault = typeof(AbstractFilterStrategy).GetProperties()
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetValue(new SsnFilterStrategy()) is null)
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name))
            .ToHashSet(StringComparer.Ordinal);

        private static Dictionary<string, StrategyRules> ReadSchema()
        {
            const string prefix = "#/$defs/";
            var rules = new Dictionary<string, StrategyRules>(StringComparer.Ordinal);
            JsonObject definitions = JsonNode.Parse(PolicySchema.GetSchema())!["$defs"]!.AsObject();
            foreach ((_, JsonNode? definition) in definitions)
            {
                foreach ((string name, JsonNode? property) in definition?["properties"] as JsonObject ?? new JsonObject())
                {
                    if (name.EndsWith("FilterStrategies", StringComparison.Ordinal) &&
                        property?["items"]?["$ref"]?.GetValue<string>() is { } reference && reference.StartsWith(prefix, StringComparison.Ordinal) &&
                        definitions[reference[prefix.Length..]]?["properties"] is JsonObject options)
                    {
                        var schema = new JsonObject { ["$ref"] = reference, ["$defs"] = definitions.DeepClone() };
                        rules[name] = new StrategyRules(options.Select(o => o.Key).ToArray(), JsonSchema.FromText(schema.ToJsonString()));
                    }
                }
            }
            return rules;
        }

        /// <summary>
        /// Returns the policy without unknown strategy options. The engine ignores case in their names and the
        /// schema doesn't, so an option that differs only by case is kept, with its name corrected unless the
        /// schema would then refuse its value. Returns <paramref name="json"/> unchanged when there's nothing to
        /// correct or it isn't valid JSON.
        /// </summary>
        /// <param name="json">The policy.</param>
        /// <param name="forEditing">Also correct date strategies with an unknown option. Never redact with the result.</param>
        internal static string Correct(string json, bool forEditing = false) => Process(json, forEditing, out _);

        /// <summary>The unknown strategy options in the policy, described for the user.</summary>
        internal static IReadOnlyList<string> FindUnknown(string json)
        {
            Process(json, forEditing: true, out List<string> unknown);
            return unknown;
        }

        internal static string Message(IReadOnlyList<string> unknown) =>
            "This policy has strategy options that Philter Desktop doesn't recognize, so they have no effect:" +
            Environment.NewLine + Environment.NewLine + "  • " + string.Join(Environment.NewLine + "  • ", unknown.Take(15)) +
            (unknown.Count > 15 ? Environment.NewLine + $"  and {unknown.Count - 15} more" : string.Empty) +
            Environment.NewLine + Environment.NewLine +
            "Without them, a strategy can leave more text visible than intended. Set the options you need with " +
            "Configure… or Edit JSON.";

        private static string Process(string json, bool forEditing, out List<string> unknown)
        {
            unknown = new List<string>();
            if (string.IsNullOrWhiteSpace(json))
            {
                return json;
            }
            try
            {
                if (JsonNode.Parse(json) is not JsonObject root || root["identifiers"] is not JsonObject identifiers)
                {
                    return json;
                }
                bool changed = false;
                foreach ((string filterKey, JsonNode? value) in identifiers)
                {
                    foreach (JsonObject filter in (value as JsonArray ?? Enumerable.Repeat(value, 1)).OfType<JsonObject>())
                    {
                        foreach ((string listName, JsonNode? list) in filter)
                        {
                            if (list is JsonArray strategies && Rules.TryGetValue(listName, out StrategyRules? rules))
                            {
                                foreach (JsonObject strategy in strategies.OfType<JsonObject>())
                                {
                                    bool keepUnknown = listName == DateStrategies && !forEditing;
                                    changed |= CorrectStrategy(strategy, rules, keepUnknown, FilterName(filterKey, filter), unknown);
                                }
                            }
                        }
                    }
                }
                return changed ? root.ToJsonString() : json;
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                unknown.Clear();
                return json; // malformed or duplicate keys: let the engine report it
            }
        }

        private static bool CorrectStrategy(JsonObject strategy, StrategyRules rules, bool keepUnknown, string filterName, List<string> unknown)
        {
            string[] allowed = rules.Options;
            if (strategy.All(option => allowed.Contains(option.Key, StringComparer.Ordinal)))
            {
                return false;
            }
            var known = new JsonObject();     // as written
            var corrected = new JsonObject(); // with the names corrected
            foreach ((string key, JsonNode? value) in strategy)
            {
                if (allowed.FirstOrDefault(a => a.Equals(key, StringComparison.OrdinalIgnoreCase)) is { } name)
                {
                    known[key] = value?.DeepClone();
                    corrected.Remove(name); // the last one wins, as in the engine
                    if (value is not null || name == key || !UnsetByDefault.Contains(name))
                    {
                        corrected[name] = value?.DeepClone();
                    }
                    continue;
                }
                if (keepUnknown)
                {
                    return false;
                }
                string? meant = allowed.FirstOrDefault(a => a.Length > 3 && key.Length > 3 &&
                    (a.StartsWith(key, StringComparison.OrdinalIgnoreCase) || key.StartsWith(a, StringComparison.OrdinalIgnoreCase)));
                unknown.Add($"{filterName}: \"{key}\"" + (meant is null ? string.Empty : $" (did you mean \"{meant}\"?)"));
            }

            // The schema doesn't check an option under another case, so a policy that works today can have a
            // value there that it refuses. Leave those as they are.
            JsonObject result = rules.Schema.Evaluate(corrected).IsValid ? corrected : known;
            strategy.Clear();
            foreach ((string key, JsonNode? value) in result)
            {
                strategy[key] = value?.DeepClone();
            }
            return true;
        }

        // The filter's name as the editor shows it.
        private static string FilterName(string key, JsonObject filter) => key switch
        {
            "pheyes" or "person" => "PhEye",
            "identifiers" => filter["classification"] is JsonValue value && value.TryGetValue(out string? classification) && classification.Length > 0
                ? $"Custom Identifiers ({classification})"
                : "Custom Identifiers",
            "" => "(no name)", // the schema refuses it
            _ => FilterLabel.Humanize(char.ToUpperInvariant(key[0]) + key[1..])
        };
    }
}
