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
using Phileas.Policy.Filters;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop
{
    /// <summary>
    /// Keeps redaction on this computer. An imported policy, or one edited as JSON, can name a server for
    /// the engine to send text to: a remote PhEye service, or a generator that makes up replacement values.
    /// <see cref="PolicyLoader.Load"/> and <see cref="PhEyeModel.Prepare"/> both apply this, so a redaction
    /// that skips one of them still sends nothing. The Policy Editor keeps the settings and says they're ignored.
    /// </summary>
    internal static class OnDevicePolicy
    {
        /// <summary>
        /// Not an address the engine can connect to, so if a PhEye entry is ever used without a local model
        /// the redaction fails instead of sending the text.
        /// </summary>
        internal const string BlockedEndpoint = "blocked:remote-detection-is-not-allowed";

        private static readonly string DefaultEndpoint = new PhEyeConfiguration().Endpoint;

        /// <summary>Removes every server address from a policy that's about to be used to redact.</summary>
        internal static PhileasPolicy Enforce(PhileasPolicy policy)
        {
            policy.Generators = null; // a strategy whose generator is missing uses its fallback strategy
            foreach (PhEye phEye in policy.Identifiers?.PhEyes ?? new List<PhEye>())
            {
                phEye.PhEyeConfiguration ??= new PhEyeConfiguration();
                phEye.PhEyeConfiguration.Endpoint = BlockedEndpoint;
                phEye.PhEyeConfiguration.BearerToken = null;
            }
            return policy;
        }

        /// <summary>The settings in <paramref name="policy"/> that are ignored, described for the user.</summary>
        internal static IReadOnlyList<string> Ignored(PhileasPolicy policy)
        {
            var ignored = new List<string>();
            foreach (PhEye phEye in policy.Identifiers?.PhEyes ?? new List<PhEye>())
            {
                // Every saved entry has the default address, so only another one was put there on purpose.
                if (PhEyeModel.IsBundledNameEntry(phEye) && phEye.PhEyeConfiguration is { } config &&
                    !string.IsNullOrWhiteSpace(config.Endpoint) &&
                    !string.Equals(config.Endpoint.TrimEnd('/'), DefaultEndpoint, StringComparison.OrdinalIgnoreCase))
                {
                    ignored.Add($"PhEye server {config.Endpoint}: the on-device names model is used instead, which may find different things.");
                }
            }
            foreach ((string name, Generator generator) in policy.Generators ?? new Dictionary<string, Generator>())
            {
                ignored.Add($"Replacement generator \"{name}\" at {generator?.Endpoint}: strategies that use it use their fallback strategy instead.");
            }
            return ignored;
        }

        internal static string Message(IReadOnlyList<string> ignored) =>
            "This policy has settings that would send text from your documents to a server. Philter Desktop " +
            "ignores them, so your documents stay on this computer:" +
            Environment.NewLine + Environment.NewLine + "  • " +
            string.Join(Environment.NewLine + "  • ", ignored.Take(15)) +
            (ignored.Count > 15 ? Environment.NewLine + $"  and {ignored.Count - 15} more" : string.Empty) +
            Environment.NewLine + Environment.NewLine +
            "Check that the policy still redacts what you need. To remove the settings, use Edit JSON.";
    }
}
