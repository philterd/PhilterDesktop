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
using Phileas.Policy.Filters;
using Phileas.Services.Validators;
using Philterd.PhiSql;

namespace PhilterDesktop.PolicyEditing
{
    /// <summary>
    /// A validator the Custom Identifier window offers. A null one keeps every match. <c>Accepts</c> says how a
    /// value must be written to pass, since a correct one written another way fails.
    /// </summary>
    internal sealed record ValidatorChoice(string Label, Validator? Validator, string? Accepts = null)
    {
        public override string ToString() => Label;
    }

    /// <summary>The validators a custom identifier can use, from the engine's own schema.</summary>
    internal static class ValidatorChoices
    {
        // Validators that need a "variant", which the schema doesn't list. Each is offered as its own choice.
        private static readonly Dictionary<string, string[]> Variants = new(StringComparer.Ordinal)
        {
            ["mod11"] = new[] { "cpf", "cnpj" },
            ["mod97"] = new[] { "nir", "iban" }
        };

        // A validator without a label here is shown by its name.
        private static readonly Dictionary<string, (string Label, string Accepts)> Known = new(StringComparer.Ordinal)
        {
            ["luhn"] = ("Luhn (card numbers, Canadian SIN)", "Accepts digits with any separators."),
            ["mod11 cpf"] = ("Brazilian CPF (mod11)", "Accepts 11 digits with any separators."),
            ["mod11 cnpj"] = ("Brazilian CNPJ (mod11)", "Accepts 14 digits with any separators."),
            ["mod97 nir"] = ("French NIR / INSEE (mod97)", "Accepts 15 characters, including the 2-digit key. Spaces are fine, other separators aren't."),
            ["mod97 iban"] = ("IBAN (mod97)", "Accepts a whole IBAN. Spaces are fine, other separators aren't."),
            ["mod23-letter"] = ("Spanish DNI or NIE (mod23-letter)", "Accepts 9 characters, including the letter. Spaces and hyphens are fine, other separators aren't."),
            ["aba"] = ("US bank routing number (aba)", "Accepts 9 digits with any separators."),
            ["verhoeff"] = ("Verhoeff", "Accepts digits with any separators."),
            ["damm"] = ("Damm", "Accepts digits with any separators."),
            ["es-cif"] = ("Spanish CIF (es-cif)", "Accepts 9 characters. Spaces and hyphens are fine, other separators aren't."),
            ["de-steuerid"] = ("German tax ID (de-steuerid)", "Accepts 11 digits with any separators."),
            ["de-personalausweis"] = ("German ID card (de-personalausweis)", "Accepts 10 characters: the 9 of the number and its check digit. Separators aren't allowed."),
            ["bic-structural"] = ("SWIFT / BIC code (bic-structural)", "Accepts 8 or 11 characters. Separators aren't allowed.")
        };

        /// <summary>The validator names in the engine's schema.</summary>
        internal static IReadOnlyList<string> SchemaNames { get; } =
            JsonNode.Parse(PolicySchema.GetSchema())!["$defs"]!["validatorName"]!["enum"]!.AsArray()
                .Select(name => name!.GetValue<string>()).ToList();

        /// <summary>
        /// None, then every validator the engine can run as offered. One that needs settings this list doesn't
        /// know is left out; it can still be set in the policy's JSON.
        /// </summary>
        internal static IReadOnlyList<ValidatorChoice> All { get; } =
            SchemaNames.SelectMany(Choices).Where(choice => IsUsable(choice.Validator!))
                .Prepend(new ValidatorChoice("None", null)).ToList();

        /// <summary>The choice for an identifier's validator, or null when it has settings no choice has.</summary>
        internal static ValidatorChoice? Find(Validator? validator) => All.FirstOrDefault(choice => Same(choice.Validator, validator));

        private static IEnumerable<ValidatorChoice> Choices(string name) =>
            Variants.TryGetValue(name, out string[]? variants)
                ? variants.Select(variant => Choice($"{name} {variant}",
                    new Validator(name, new Dictionary<string, JsonElement> { ["variant"] = System.Text.Json.JsonSerializer.SerializeToElement(variant) })))
                : new[] { Choice(name, new Validator(name)) };

        private static ValidatorChoice Choice(string key, Validator validator) =>
            Known.TryGetValue(key, out (string Label, string Accepts) known)
                ? new ValidatorChoice(known.Label, validator, known.Accepts)
                : new ValidatorChoice(key, validator);

        private static bool IsUsable(Validator validator)
        {
            try
            {
                return IdentifierValidators.FromPolicy(validator) is not null;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static bool Same(Validator? a, Validator? b)
        {
            if (a is null || b is null)
            {
                return a is null && b is null;
            }
            return a.Name == b.Name && (a.Params?.Count ?? 0) == (b.Params?.Count ?? 0) &&
                   (a.Params is null || a.Params.All(p => b.Params!.TryGetValue(p.Key, out JsonElement value) &&
                       string.Equals(value.ToString(), p.Value.ToString(), StringComparison.OrdinalIgnoreCase)));
        }
    }
}
