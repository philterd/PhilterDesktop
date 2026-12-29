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
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Policy.Filters.Strategies;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop.PolicyEditing
{
    /// <summary>A strategy condition the engine refuses: the filter it's on, its text, and why.</summary>
    internal sealed record RefusedCondition(string Filter, string Condition, string Reason)
    {
        public override string ToString() => $"{Filter}: {Condition}{Environment.NewLine}     The condition {Reason}.";
    }

    /// <summary>
    /// Opens policies that hold strategy conditions the engine refuses, so they can be corrected. The engine
    /// won't load such a policy, and dropping a condition could make its strategy apply to more values than
    /// the policy says, so the conditions are kept and reported instead.
    /// </summary>
    internal static class RefusedConditions
    {
        private const string StrategiesSuffix = "FilterStrategies";

        // Stands in for a condition while the engine loads the rest of the policy. Numbered, so each one
        // finds its way back to the strategy it came from.
        private const string Marker = "confidence == 90000";

        /// <summary>
        /// Loads a policy for editing, keeping any refused conditions as they were. A policy refused for
        /// another reason throws, as <see cref="PolicyLoader.LoadForEditing"/> does.
        /// </summary>
        internal static PhileasPolicy Load(string json)
        {
            try
            {
                return PolicyLoader.LoadForEditing(json);
            }
            catch (PolicyValidationException)
            {
                var conditions = new Dictionary<string, string>(StringComparer.Ordinal);
                JsonNode? root = JsonNode.Parse(PolicyLoader.Clean(json, forEditing: true));
                SetAside(root, conditions);
                if (conditions.Count == 0)
                {
                    throw;
                }

                PhileasPolicy policy = PolicyLoader.LoadForEditing(root!.ToJsonString());
                int restored = 0;
                foreach ((_, AbstractFilterStrategy strategy) in Strategies(policy))
                {
                    if (strategy.Condition is not null && conditions.TryGetValue(strategy.Condition, out string? condition))
                    {
                        // As the engine does, use an environment variable's value, unless it's refused.
                        strategy.Condition = VariableName(condition) is { } variable &&
                                             Environment.GetEnvironmentVariable(variable) is { } value &&
                                             EngineError(strategy.GetType(), value) is null
                            ? value
                            : condition;
                        restored++;
                    }
                }
                if (restored != conditions.Count)
                {
                    throw; // never open a policy with a condition that isn't its own
                }
                return policy;
            }
        }

        /// <summary>The policy's conditions that the engine refuses. Empty when it would accept them all.</summary>
        internal static IReadOnlyList<RefusedCondition> Find(PhileasPolicy policy)
        {
            var refused = new List<RefusedCondition>();
            foreach ((string filter, AbstractFilterStrategy strategy) in Strategies(policy))
            {
                if (GetError(strategy.GetType(), strategy.Condition) is { } reason)
                {
                    refused.Add(new RefusedCondition(filter, strategy.Condition!, reason));
                }
            }
            return refused;
        }

        /// <summary>
        /// Why the engine refuses a condition on this type of strategy, or null when it's accepted. The
        /// strategy matters: comparing the matched text with a number is only for ages, and the birth and
        /// death date classes are only for dates.
        /// </summary>
        internal static string? GetError(Type strategyType, string? condition)
        {
            if (string.IsNullOrWhiteSpace(condition))
            {
                return null; // blank means "always"
            }
            if (VariableName(condition) is { } variable)
            {
                if (Environment.GetEnvironmentVariable(variable) is not { } value)
                {
                    return $"comes from the environment variable {variable}, which isn't set for Philter Desktop";
                }
                return EngineError(strategyType, value) is { } problem
                    ? $"comes from the environment variable {variable}, and its value {problem}"
                    : null;
            }
            return EngineError(strategyType, condition);
        }

        private static string? EngineError(Type strategyType, string condition)
        {
            if (string.IsNullOrWhiteSpace(condition))
            {
                return null;
            }
            var identifiers = new Identifiers();
            if (typeof(AgeFilterStrategy).IsAssignableFrom(strategyType))
            {
                identifiers.Age = new Age { Strategies = new() { new() { Condition = condition } } };
            }
            else if (typeof(DateFilterStrategy).IsAssignableFrom(strategyType))
            {
                identifiers.Date = new Date { Strategies = new() { new() { Condition = condition } } };
            }
            else
            {
                identifiers.Ssn = new Ssn { Strategies = new() { new() { Condition = condition } } };
            }

            const string lead = ": the condition ";
            string? error = PolicyConditions.GetErrors(new PhileasPolicy { Identifiers = identifiers }).FirstOrDefault();
            int start = error?.IndexOf(lead, StringComparison.Ordinal) ?? -1;
            return start < 0 ? error : error![(start + lead.Length)..];
        }

        // The name in a condition that is only "${NAME}", which the engine reads from the environment.
        private static string? VariableName(string condition) =>
            Regex.Match(condition.Trim(), @"^\$\{([A-Za-z0-9_]+)\}$") is { Success: true } match ? match.Groups[1].Value : null;

        // Every strategy in the policy, with the name of its filter as the editor shows it.
        private static IEnumerable<(string Filter, AbstractFilterStrategy Strategy)> Strategies(PhileasPolicy policy)
        {
            if (policy.Identifiers is null)
            {
                yield break;
            }
            foreach (PropertyInfo property in typeof(Identifiers).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!property.CanRead || property.GetIndexParameters().Length > 0)
                {
                    continue;
                }
                object? value = property.GetValue(policy.Identifiers);
                IEnumerable filters = value switch
                {
                    AbstractPolicyFilter single => new[] { single },
                    string or null => Array.Empty<object>(),
                    IEnumerable many => many,
                    _ => Array.Empty<object>()
                };
                foreach (object? filter in filters)
                {
                    if (filter?.GetType().GetProperty("Strategies")?.GetValue(filter) is not IEnumerable strategies)
                    {
                        continue;
                    }
                    string name = filter switch
                    {
                        PhEye => "PhEye",
                        Identifier { Classification: { Length: > 0 } classification } => $"Custom Identifiers ({classification})",
                        _ => FilterLabel.Humanize(property.Name)
                    };
                    foreach (AbstractFilterStrategy strategy in strategies.OfType<AbstractFilterStrategy>())
                    {
                        yield return (name, strategy);
                    }
                }
            }
        }

        // Swaps each strategy's condition for a numbered marker the engine accepts.
        private static void SetAside(JsonNode? node, Dictionary<string, string> conditions)
        {
            if (node is JsonArray array)
            {
                foreach (JsonNode? item in array)
                {
                    SetAside(item, conditions);
                }
                return;
            }
            if (node is not JsonObject obj)
            {
                return;
            }

            foreach ((string name, JsonNode? value) in obj.ToList())
            {
                if (value is not JsonArray strategies || !name.EndsWith(StrategiesSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    SetAside(value, conditions);
                    continue;
                }
                foreach (JsonObject strategy in strategies.OfType<JsonObject>())
                {
                    string? key = strategy.Select(p => p.Key).FirstOrDefault(k => k.Equals("condition", StringComparison.OrdinalIgnoreCase));
                    if (key is null || strategy[key] is not JsonValue text || !text.TryGetValue(out string? condition) ||
                        string.IsNullOrWhiteSpace(condition))
                    {
                        continue;
                    }
                    string marker = Marker + conditions.Count;
                    conditions[marker] = condition;
                    strategy[key] = marker;
                }
            }
        }
    }
}
