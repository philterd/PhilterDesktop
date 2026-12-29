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

namespace PhilterDesktop
{
    /// <summary>
    /// Tracks the EULA version published on philterd.ai (the update manifest's <c>eulaVersion</c>) against the
    /// version in force when the user agreed, so a change to the agreement asks for acceptance again.
    /// </summary>
    internal static class EulaTerms
    {
        /// <summary>A version such as "2.1"; 2.1, 2.1.0 and 2.1.0.0 are equal. Null if it isn't one.</summary>
        internal static Version? Parse(string? value) =>
            Version.TryParse(value?.Trim(), out Version? v)
                ? new Version(Math.Max(v.Major, 0), Math.Max(v.Minor, 0), Math.Max(v.Build, 0))
                : null;

        /// <summary>The newest version philterd.ai has published, as last seen; null if never seen.</summary>
        internal static Version? Published() => Parse(Acknowledgements.Store.GetValue(Acknowledgements.LicensePublishedKey));

        /// <summary>The version in force when the user last agreed; null if not known.</summary>
        internal static Version? Accepted() => Parse(Acknowledgements.Store.GetValue(Acknowledgements.LicenseVersionKey));

        /// <summary>Whether philterd.ai has published a newer agreement than the one the user accepted.</summary>
        internal static bool HaveChanged() =>
            Published() is Version published && Accepted() is Version accepted && published > accepted;

        /// <summary>
        /// Records the version the manifest announced. An acceptance with no known version (agreed before any
        /// check) takes this one, since the link always shows the live agreement. Returns whether the terms
        /// have changed since the user agreed. A missing or unreadable version changes nothing.
        /// </summary>
        internal static bool RecordPublished(string? announced)
        {
            Version? version = Parse(announced);
            if (version is null)
            {
                return HaveChanged();
            }
            Acknowledgements.Store.SetValue(Acknowledgements.LicensePublishedKey, version.ToString());
            if (Acknowledgements.Store.HasAccepted(Acknowledgements.LicenseKey) && Accepted() is null)
            {
                Acknowledgements.Store.SetValue(Acknowledgements.LicenseVersionKey, version.ToString());
            }
            return HaveChanged();
        }

        /// <summary>
        /// On agreeing: the latest version seen is the one accepted. If none has been seen, any older record is
        /// cleared so the next check sets it.
        /// </summary>
        internal static void RememberAccepted() =>
            Acknowledgements.Store.SetValue(Acknowledgements.LicenseVersionKey, Published()?.ToString() ?? string.Empty);
    }
}
