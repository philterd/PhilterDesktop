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

using Microsoft.Win32;

namespace PhilterDesktop
{
    /// <summary>What happened to the machine-wide license file at startup.</summary>
    internal enum MachineLicenseImport
    {
        /// <summary>No file at the path.</summary>
        NoFile,
        /// <summary>The file couldn't be read in time, or is too big to be a license.</summary>
        Unreadable,
        Empty,
        /// <summary>This file was already handled for this user.</summary>
        AlreadyHandled,
        Invalid,
        Expired,
        /// <summary>The user's own current license runs at least as long.</summary>
        KeptExisting,
        Imported
    }

    /// <summary>
    /// A license file an administrator places for every user of a computer, at
    /// <c>%ProgramData%\Philterd\PhilterDesktop\license.txt</c> or the path in the machine policy value
    /// <c>HKLM\SOFTWARE\Policies\PhilterDesktop\LicenseFile</c>. Each user's copy imports it at startup.
    /// </summary>
    internal static class MachineLicenseFile
    {
        internal const string PolicyKeyPath = @"SOFTWARE\Policies\PhilterDesktop";
        internal const string PolicyValueName = "LicenseFile";

        /// <summary>How long startup waits for the file (it may be on an unreachable share).</summary>
        internal static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(3);

        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Philterd", "PhilterDesktop", "license.txt");

        /// <summary>The policy path (quotes trimmed, environment variables expanded) if set, else the default.</summary>
        internal static string ResolvePath(string? policyValue, string defaultPath)
        {
            string value = policyValue?.Trim().Trim('"').Trim() ?? string.Empty;
            return value.Length == 0 ? defaultPath : Environment.ExpandEnvironmentVariables(value);
        }

        /// <summary>The machine policy value only; a per-user (HKCU) value is deliberately ignored.</summary>
        internal static string? ReadPolicyValue()
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(PolicyKeyPath, writable: false);
                return key?.GetValue(PolicyValueName) as string;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Reads the file within <paramref name="timeout"/>. Returns found=false when there's no file, and
        /// found=true with null text when it can't be read in time, fails, or is too big. Never throws.
        /// </summary>
        internal static (bool Found, string? Text) Read(string path, TimeSpan timeout) => Read(path, timeout, ReadCore);

        /// <summary>With the file read tests can replace.</summary>
        internal static (bool Found, string? Text) Read(string path, TimeSpan timeout, Func<string, (bool, string?)> readFile)
        {
            try
            {
                // Run even the existence check off-thread: a dead UNC path can block for a long time.
                Task<(bool, string?)> read = Task.Run(() => readFile(path));
                return read.Wait(timeout) ? read.Result : (true, null);
            }
            catch
            {
                return (true, null);
            }
        }

        private static (bool, string?) ReadCore(string path)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists)
                {
                    return (false, null);
                }
                return file.Length > LicenseActivation.MaxLicenseFileBytes ? (true, null) : (true, File.ReadAllText(path));
            }
            catch
            {
                return (true, null);
            }
        }

        /// <summary>Finds, reads, and imports the file for this user. Never throws.</summary>
        internal static MachineLicenseImport ImportAtStartup(WorkLicense license, string path, TimeSpan timeout, DateTime nowUtc)
        {
            (bool found, string? text) = Read(path, timeout);
            if (!found)
            {
                return MachineLicenseImport.NoFile;
            }
            if (text is null)
            {
                return MachineLicenseImport.Unreadable;
            }
            return license.ImportMachineFile(text, nowUtc);
        }

        /// <summary>The least time between attempts when one found nothing to read.</summary>
        internal static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Whether to look for the file again before showing the usage screen: the last attempt found no
        /// file or couldn't read it (a share not yet reachable at sign-in, or a file pushed since start),
        /// and wasn't just now, so an unreachable share doesn't cost its timeout twice in a row.
        /// </summary>
        internal static bool ShouldRetry(MachineLicenseImport? last, DateTime lastTriedUtc, DateTime nowUtc) =>
            last is (null or MachineLicenseImport.NoFile or MachineLicenseImport.Unreadable) &&
            (lastTriedUtc > nowUtc || nowUtc - lastTriedUtc >= RetryInterval);

        /// <summary>Whether a result belongs in the log (not the quiet, every-start ones).</summary>
        internal static bool ShouldLog(MachineLicenseImport result) =>
            result is not (MachineLicenseImport.NoFile or MachineLicenseImport.AlreadyHandled);
    }
}
