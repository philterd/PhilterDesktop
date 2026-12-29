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
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Policy.Filters.Strategies;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop.PolicyEditing
{
    /// <summary>
    /// The single source of truth for how the built-in (pattern/dictionary) filters are grouped into
    /// categories, used by both the Policy Editor tabs and the New-from-Wizard checklist. The actual
    /// filter set is discovered by reflection over the Phileas <c>Identifiers</c> type, so it never
    /// drifts from the engine: unknown identifiers fall into "Other".
    /// </summary>
    internal static class FilterCatalog
    {
        /// <summary>Category → ordered filter property names.</summary>
        public static readonly IReadOnlyList<(string Category, string[] Properties)> Categories = new[]
        {
            ("Personal", new[] { "FirstName", "Surname", "Age" }),
            ("Contact", new[] { "EmailAddress", "PhoneNumber", "PhoneNumberExtension" }),
            ("Location", new[] { "City", "County", "State", "ZipCode", "StreetAddress" }),
            ("Financial", new[] { "CreditCard", "BankRoutingNumber", "IbanCode", "BitcoinAddress", "Currency" }),
            ("Identifiers", new[] { "Ssn", "Itin", "Ein", "CanadaSin", "DriversLicense", "PassportNumber", "Vin", "TrackingNumber" }),
            ("Technical", new[] { "IpAddress", "MacAddress", "Url" }),
            ("Medical", new[] { "Hospital", "MedicalRecordNumber", "HealthPlanMemberId", "Mbi", "Npi", "DeaNumber", "DeviceIdentifier" }),
            ("Other", new[] { "Date" }),
        };

        public sealed record FilterInfo(string Category, string Property, string Display);

        /// <summary>All pattern/dictionary filter properties on <c>Identifiers</c>, keyed by name.</summary>
        public static Dictionary<string, PropertyInfo> Discover() =>
            typeof(Identifiers)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => typeof(AbstractPolicyFilter).IsAssignableFrom(p.PropertyType) && !IsDeprecatedAlias(p))
                .ToDictionary(p => p.Name);

        /// <summary>
        /// True for a deprecated <c>Identifiers</c> alias: a property that accepts a value (folding it into
        /// another filter, as Phileas does for <c>Person</c>) but never reads it back. It isn't a filter
        /// of its own, so offering it would show a checkbox that never stays ticked.
        /// </summary>
        internal static bool IsDeprecatedAlias(PropertyInfo property)
        {
            if (!property.CanRead || !property.CanWrite)
            {
                return true;
            }
            try
            {
                object probe = Activator.CreateInstance(property.ReflectedType!)!; // e.g. a fresh Identifiers
                property.SetValue(probe, Activator.CreateInstance(property.PropertyType));
                return property.GetValue(probe) is null;
            }
            catch (Exception ex) when (ex is MissingMethodException or TargetInvocationException or MemberAccessException)
            {
                return true; // can't be created, so the editor couldn't enable it either
            }
        }

        /// <summary>
        /// The discovered filters grouped by category in display order; identifiers not listed in
        /// <see cref="Categories"/> are appended under "Other" so nothing is ever hidden.
        /// </summary>
        public static IReadOnlyList<IGrouping<string, FilterInfo>> Grouped()
        {
            Dictionary<string, PropertyInfo> discovered = Discover();
            var placed = new HashSet<string>();
            var result = new List<FilterInfo>();

            foreach ((string category, string[] props) in Categories)
            {
                foreach (string prop in props.Where(discovered.ContainsKey))
                {
                    result.Add(new FilterInfo(category, prop, FilterLabel.Humanize(prop)));
                    placed.Add(prop);
                }
            }

            foreach (PropertyInfo prop in discovered.Values
                         .Where(p => !placed.Contains(p.Name))
                         .OrderBy(p => FilterLabel.Humanize(p.Name)))
            {
                result.Add(new FilterInfo("Other", prop.Name, FilterLabel.Humanize(prop.Name)));
            }

            return result.GroupBy(f => f.Category).ToList();
        }
    }

    /// <summary>
    /// Short, plain-language examples shown under each filter's name in the Policy Editor, keyed by the
    /// Phileas <c>Identifiers</c> property name. Anything without an entry simply shows no example.
    /// </summary>
    internal static class FilterExamples
    {
        private static readonly IReadOnlyDictionary<string, string> Examples =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["FirstName"] = "e.g. Jane",
                ["Surname"] = "e.g. Smith",
                ["Age"] = "e.g. 64 years old",
                ["EmailAddress"] = "e.g. jane@example.com",
                ["PhoneNumber"] = "e.g. (555) 123-4567",
                ["PhoneNumberExtension"] = "e.g. ext. 4567",
                ["City"] = "e.g. Springfield",
                ["County"] = "e.g. Cook County",
                ["State"] = "e.g. California",
                ["ZipCode"] = "e.g. 90210",
                ["StreetAddress"] = "e.g. 123 Main St",
                ["CreditCard"] = "e.g. 4111 1111 1111 1111",
                ["BankRoutingNumber"] = "e.g. 021000021",
                ["IbanCode"] = "e.g. DE89 3704 0044 0532 0130 00",
                ["BitcoinAddress"] = "e.g. 1A1zP1eP5QGefi2DMPTfTL5SLmv7Divf",
                ["Currency"] = "e.g. $1,250.00",
                ["Ssn"] = "e.g. 123-45-6789",
                ["Itin"] = "e.g. 912-70-1234",
                ["Ein"] = "e.g. 12-3456789",
                ["CanadaSin"] = "e.g. 046 454 286",
                ["DriversLicense"] = "e.g. D1234567",
                ["PassportNumber"] = "e.g. X12345678",
                ["Vin"] = "e.g. 1HGCM82633A004352",
                ["TrackingNumber"] = "e.g. 1Z999AA10123456784",
                ["IpAddress"] = "e.g. 192.168.0.1",
                ["MacAddress"] = "e.g. 00:1A:2B:3C:4D:5E",
                ["Url"] = "e.g. https://example.com",
                ["Hospital"] = "e.g. Mercy Hospital",
                ["MedicalRecordNumber"] = "e.g. MRN 12345678",
                ["HealthPlanMemberId"] = "e.g. Member ID ABC123456",
                ["Mbi"] = "e.g. 1EG4-TE5-MK73",
                ["Npi"] = "e.g. 1234567893",
                ["DeaNumber"] = "e.g. AB1234563",
                ["DeviceIdentifier"] = "e.g. S/N 12345678",
                ["Date"] = "e.g. 03/04/2020",
            };

        /// <summary>Returns a short example for the filter, or null if there isn't one.</summary>
        public static string? For(string propertyName) =>
            Examples.TryGetValue(propertyName, out string? example) ? example : null;
    }

    /// <summary>
    /// An option a filter exposes beyond its strategies, shown in the filter's Configure dialog.
    /// <see cref="Property"/> is the Phileas filter property (read/set by reflection). Without
    /// <see cref="Choices"/> or <see cref="IsList"/> it is a boolean checkbox; with choices, a string drop-down.
    /// </summary>
    internal sealed record FilterOption(string Property, string Label, string Description, bool Default)
    {
        /// <summary>
        /// The values of a string option, shown as a drop-down. The first is the engine's default and is
        /// saved by leaving the property out, so policies that never set it don't change.
        /// </summary>
        public IReadOnlyList<FilterOptionChoice>? Choices { get; init; }

        public bool IsChoice => Choices is { Count: > 0 };

        /// <summary>A list of text, shown as a box with one entry on each line.</summary>
        public bool IsList { get; init; }
    }

    /// <summary>One value of a drop-down option: the string saved in the policy, and how it's shown.</summary>
    internal sealed record FilterOptionChoice(string Value, string Label, string Description);

    /// <summary>
    /// Filter-level options the editor surfaces in the Configure dialog, keyed by the Phileas
    /// <c>Identifiers</c> property name. Only filters listed here show an Options section; anything else
    /// shows just its strategies (unchanged). Kept explicit (rather than reflecting every bool property)
    /// so no unintended engine field leaks into the UI.
    /// </summary>
    internal static class FilterOptions
    {
        private static readonly IReadOnlyDictionary<string, FilterOption[]> ByFilter =
            new Dictionary<string, FilterOption[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["Ein"] = new[]
                {
                    new FilterOption(
                        "OnlyValidPrefixes",
                        "Only match valid IRS prefixes",
                        "When on, only EINs whose two-digit prefix is one the IRS currently issues are redacted. " +
                        "Off (the default) matches any NN-NNNNNNN value, so a newly issued prefix still matches.",
                        Default: false),
                },
                ["Itin"] = new[]
                {
                    new FilterOption(
                        "OnlyValidRanges",
                        "Only match ranges the IRS issues",
                        "When on, only ITINs whose fourth and fifth digits are in a range the IRS issues are redacted, " +
                        "and ATINs (93) are not. Off (the default) matches any 9XX-XX-XXXX value, so a newly issued " +
                        "range still matches.",
                        Default: false),
                },
                ["CanadaSin"] = new[]
                {
                    new FilterOption(
                        "OnlyValidPrefixes",
                        "Skip numbers starting with 0 or 8",
                        "When on, SINs starting with 0 or 8 are not redacted, since neither is issued to a person " +
                        "(8 is used for business numbers). Off (the default) matches any valid SIN.",
                        Default: false),
                },
                ["PhoneNumber"] = new[]
                {
                    new FilterOption(
                        "Leniency",
                        "Leniency",
                        "How closely a number must match the numbering plan of the policy's regions. Stricter " +
                        "levels avoid false matches, such as years when a policy checks several regions, but they " +
                        "skip local numbers with no area code, like 555-1234. Check a stricter level against your " +
                        "own documents before relying on it.",
                        Default: false)
                    {
                        Choices = new[]
                        {
                            new FilterOptionChoice("POSSIBLE", "Possible (default)",
                                "Numbers whose length is possible for the region, including local numbers with no " +
                                "area code. Catches the most; with several regions it can also flag years."),
                            new FilterOptionChoice("VALID", "Valid",
                                "Numbers that are valid for the region, such as a US number whose area code exists. " +
                                "Local numbers like 555-1234 are not matched."),
                            new FilterOptionChoice("STRICT_GROUPING", "Strict grouping",
                                "Valid numbers grouped as the region groups them, or not grouped. " +
                                "\"202 55 50182\" is not matched."),
                            new FilterOptionChoice("EXACT_GROUPING", "Exact grouping",
                                "Valid numbers grouped exactly as the region formats them, or not grouped. " +
                                "\"202-5550182\" is not matched."),
                        }
                    },
                },
                ["MedicalRecordNumber"] = CueWordOptions(
                    "A number is redacted only when one of these or a built-in one comes shortly before it.",
                    "MRN, MR #, med rec #, medical record #, medical record no., medical record number, chart #, chart number.",
                    "6 to 12"),
                ["HealthPlanMemberId"] = CueWordOptions(
                    "An ID is redacted only when one of these or a built-in one comes shortly before it.",
                    "member ID, member #, member number, subscriber ID, subscriber #, subscriber number, beneficiary ID, " +
                    "Medicaid ID, insurance ID.",
                    "6 to 20"),
                ["DeviceIdentifier"] = CueWordOptions(
                    "A serial number is redacted only when one of these or a built-in one comes shortly before it. A UDI with a valid " +
                    "check digit doesn't need one.",
                    "serial number, serial no., serial #, S/N, SN, device ID.",
                    "4 to 20"),
            };

        // The settings shared by the filters that find a value by the words before it.
        private static FilterOption[] CueWordOptions(string cueWords, string builtIn, string length) => new[]
        {
            new FilterOption("CueWords", "Your cue words (one on each line)", cueWords, Default: false) { IsList = true },
            new FilterOption("DefaultCueWords", "Also use the built-in cue words", builtIn, Default: true),
            new FilterOption("Patterns", "Your patterns (one regular expression on each line)",
                "What the value itself looks like, without its cue word. These replace the built-in pattern: " +
                length + " letters, digits, and hyphens, with at least one digit.", Default: false) { IsList = true },
        };

        /// <summary>
        /// Why the engine couldn't use a cue word filter with these settings, or null when it can. Also refuses a
        /// new cue word that can never match, such as one with only symbols, because the engine accepts it.
        /// </summary>
        public static string? GetError(object filter, IEnumerable<(FilterOption Option, FilterOptionToggle Toggle)> settings)
        {
            if (filter is not AbstractCueWordPolicyFilter current)
            {
                return null;
            }
            AbstractCueWordPolicyFilter New()
            {
                var created = (AbstractCueWordPolicyFilter)Activator.CreateInstance(filter.GetType())!;
                created.WindowSize = current.WindowSize;
                return created;
            }

            AbstractCueWordPolicyFilter changed = New();
            foreach ((FilterOption option, FilterOptionToggle toggle) in settings)
            {
                Write(option, changed, toggle);
            }
            List<string?> cueWords = (changed.CueWords ?? new List<string?>()).Where(cueWord => !string.IsNullOrWhiteSpace(cueWord)).ToList();
            if (!changed.DefaultCueWords && cueWords.Count == 0)
            {
                return "With the built-in cue words turned off, add at least one of your own. Otherwise nothing would be found.";
            }

            bool CanMatch(string? cueWord)
            {
                const string value = "12345678"; // fits every built-in pattern
                AbstractCueWordPolicyFilter one = New();
                one.CueWords = new List<string?> { cueWord };
                one.DefaultCueWords = false;
                return !new Phileas.Services.FilterService().Filter(With(one), "cue-word-check", 0, $"{cueWord} {value}")
                    .FilteredText.EndsWith(value, StringComparison.Ordinal);
            }

            foreach (string? pattern in changed.Patterns ?? new List<string?>())
            {
                AbstractCueWordPolicyFilter one = New();
                one.Patterns = new List<string?> { pattern };
                try
                {
                    PolicyLoader.Load(PolicySerializer.SerializeToJson(With(one)));
                }
                catch (PolicyValidationException ex)
                {
                    string reason = ex.Errors.FirstOrDefault() ?? ex.Message;
                    int start = reason.IndexOf(": ", StringComparison.Ordinal);
                    return $"This pattern can't be used:{Environment.NewLine}{Environment.NewLine}{pattern}" +
                           $"{Environment.NewLine}{Environment.NewLine}Reason: {(start < 0 ? reason : reason[(start + 2)..])}.";
                }
            }

            // One the policy already had is let through, unless nothing else is left to find a value.
            bool noneWork = !changed.DefaultCueWords && !cueWords.Any(CanMatch);
            foreach (string? cueWord in noneWork ? cueWords : cueWords.Except(current.CueWords ?? new List<string?>()))
            {
                if (!CanMatch(cueWord))
                {
                    return $"The cue word \"{cueWord}\" would never match. Use one with a letter or number, and no more than a few words.";
                }
            }
            return null;
        }

        private static PhileasPolicy With(AbstractCueWordPolicyFilter filter)
        {
            var policy = new PhileasPolicy { Identifiers = new Identifiers() };
            typeof(Identifiers).GetProperties().Single(p => p.PropertyType == filter.GetType()).SetValue(policy.Identifiers, filter);
            return policy;
        }

        /// <summary>The registered options for a filter, or an empty list if it has none.</summary>
        public static IReadOnlyList<FilterOption> For(string filterProperty) =>
            ByFilter.TryGetValue(filterProperty, out FilterOption[]? options) ? options : Array.Empty<FilterOption>();

        /// <summary>
        /// The dialog state for <paramref name="option"/>, seeded from <paramref name="filter"/>; null if the
        /// filter has no writable property of the right type (bool, string for a drop-down, or a list of text).
        /// </summary>
        public static FilterOptionToggle? Read(FilterOption option, object filter)
        {
            PropertyInfo? prop = filter.GetType().GetProperty(option.Property);
            Type expected = option.IsList ? typeof(List<string>) : option.IsChoice ? typeof(string) : typeof(bool);
            if (prop is null || prop.PropertyType != expected || !prop.CanWrite)
            {
                return null;
            }

            var toggle = new FilterOptionToggle { Label = option.Label, Description = option.Description };
            if (option.IsList)
            {
                toggle.OriginalLines = prop.GetValue(filter) as List<string?>;
                toggle.Lines = Lines(toggle.OriginalLines);
                return toggle;
            }
            if (!option.IsChoice)
            {
                toggle.Value = prop.GetValue(filter) is bool b ? b : option.Default;
                return toggle;
            }

            // A value the list doesn't know (a hand-edited policy) is shown as-is so saving keeps it.
            string? current = prop.GetValue(filter) as string;
            List<FilterOptionChoice> choices = option.Choices!.ToList();
            if (current is not null && !choices.Any(c => c.Value == current))
            {
                choices.Add(new FilterOptionChoice(current, current, "Not a value Philter Desktop recognizes."));
            }
            toggle.Choices = choices;
            toggle.Choice = current ?? choices[0].Value;
            toggle.Original = current;
            return toggle;
        }

        /// <summary>
        /// Writes the dialog state back to <paramref name="filter"/>. An unchanged choice keeps exactly what the
        /// policy had (even an explicit default); picking the default saves it as null.
        /// </summary>
        public static void Write(FilterOption option, object filter, FilterOptionToggle toggle)
        {
            PropertyInfo prop = filter.GetType().GetProperty(option.Property)!;
            if (option.IsList)
            {
                // The engine refuses an empty list of patterns, so an empty box leaves the property out.
                List<string?> lines = Lines(toggle.Lines);
                prop.SetValue(filter, lines.SequenceEqual(Lines(toggle.OriginalLines)) ? toggle.OriginalLines : lines.Count == 0 ? null : lines);
            }
            else if (option.IsChoice)
            {
                string defaultValue = option.Choices![0].Value;
                bool unchanged = toggle.Choice == (toggle.Original ?? defaultValue);
                prop.SetValue(filter, unchanged ? toggle.Original : toggle.Choice == defaultValue ? null : toggle.Choice);
            }
            else
            {
                prop.SetValue(filter, toggle.Value);
            }
        }

        // The entries without blank or repeated ones, or the spaces around them, which are easy to paste by accident.
        private static List<string?> Lines(IEnumerable<string?>? lines) =>
            (lines ?? Array.Empty<string?>()).Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => (string?)line!.Trim()).Distinct().ToList();
    }

    /// <summary>
    /// Runtime state for one filter option: a checkbox (<see cref="Value"/>) or, when <see cref="Choices"/>
    /// is set, a drop-down (<see cref="Choice"/>), or a list (<see cref="Lines"/>). The editor seeds it from the filter, the dialog updates it
    /// on OK, and the editor writes it back.
    /// </summary>
    internal sealed class FilterOptionToggle
    {
        public required string Label;
        public required string Description;
        public bool Value;
        public IReadOnlyList<FilterOptionChoice>? Choices;
        public string? Choice;
        /// <summary>The drop-down option's value as read from the policy (null when unset).</summary>
        public string? Original;
        /// <summary>A list option's entries; null for the other kinds.</summary>
        public IReadOnlyList<string?>? Lines;
        /// <summary>The list as read from the policy (null when unset).</summary>
        public List<string?>? OriginalLines;
    }

    /// <summary>Turns a PascalCase filter/property name into a spaced, acronym-aware label.</summary>
    internal static class FilterLabel
    {
        private static readonly Dictionary<string, string> Acronyms = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Ssn"] = "SSN", ["Vin"] = "VIN", ["Url"] = "URL",
            ["Ip"] = "IP", ["Iban"] = "IBAN", ["Mac"] = "MAC", ["Ein"] = "EIN",
            ["Itin"] = "ITIN", ["Sin"] = "SIN", ["Npi"] = "NPI", ["Dea"] = "DEA", ["Mbi"] = "MBI", ["Id"] = "ID"
        };

        public static string Humanize(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            var words = new List<string>();
            int start = 0;
            for (int i = 1; i <= name.Length; i++)
            {
                if (i == name.Length || (char.IsUpper(name[i]) && char.IsLower(name[i - 1])))
                {
                    words.Add(name.Substring(start, i - start));
                    start = i;
                }
            }

            return string.Join(" ", words.Select(Acronym));
        }

        /// <summary>The word in its acronym form (e.g. "ssn" becomes "SSN"), or unchanged if it isn't one.</summary>
        public static string Acronym(string word) => Acronyms.TryGetValue(word, out string? upper) ? upper : word;
    }

    /// <summary>
    /// Makes the engine's <em>implicit</em> default explicit: phileas-dotnet redacts an enabled filter
    /// that has no strategy using <c>{{{REDACTED-%t}}}</c>. When the editor loads a policy, we add that
    /// default strategy to any enabled filter that lacks one, so the user can see (and tweak) it in the
    /// Configure dialog instead of it being hidden. A freshly constructed strategy already defaults to
    /// REDACT + <c>{{{REDACTED-%t}}}</c>, so this is behavior-preserving.
    /// </summary>
    internal static class FilterStrategyDefaults
    {
        public static void MaterializeMissing(PhileasPolicy? policy)
        {
            if (policy?.Identifiers is null)
            {
                return;
            }

            foreach (PropertyInfo prop in typeof(Identifiers).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!typeof(AbstractPolicyFilter).IsAssignableFrom(prop.PropertyType))
                {
                    continue;
                }

                object? filter = prop.GetValue(policy.Identifiers);
                if (filter is null)
                {
                    continue; // filter not enabled
                }

                PropertyInfo? strategiesProp = prop.PropertyType.GetProperty("Strategies");
                if (strategiesProp is null)
                {
                    continue;
                }

                if (strategiesProp.GetValue(filter) is IList existing && existing.Count > 0)
                {
                    continue; // a strategy is already configured — leave it alone
                }

                Type strategyType = strategiesProp.PropertyType.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(strategyType))!;
                list.Add(Activator.CreateInstance(strategyType)!); // defaults to REDACT + {{{REDACTED-%t}}}
                strategiesProp.SetValue(filter, list);
            }

            // The on-device name (PhEye) filters aren't AbstractPolicyFilter properties; handle them too.
            if (policy.Identifiers.PhEyes is { } phEyes)
            {
                foreach (PhEye phEye in phEyes)
                {
                    if (phEye.Strategies is null || phEye.Strategies.Count == 0)
                    {
                        phEye.Strategies = new List<PhEyeFilterStrategy> { new() }; // REDACT + {{{REDACTED-%t}}}
                    }
                }
            }
        }
    }
}
