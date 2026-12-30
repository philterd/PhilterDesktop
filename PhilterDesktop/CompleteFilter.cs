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
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Phileas.Services.Pdf;
using PhilterDesktop.PolicyEditing;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop
{
    /// <summary>A detection pattern ran out of time, so the text wasn't fully searched. The message is ready to show.</summary>
    internal sealed class PatternTimeoutException : Exception
    {
        public PatternTimeoutException(string message) : base(message) { }
    }

    /// <summary>
    /// Runs the engine so that a pattern that runs out of time is an error. The engine skips the pattern and
    /// returns the rest, leaving what the pattern would have found readable in a result that looks complete.
    /// Everything that redacts, previews, or checks a document goes through here.
    /// </summary>
    internal static class CompleteFilter
    {
        /// <summary>Filters text, throwing <see cref="PatternTimeoutException"/> when a pattern ran out of time.</summary>
        internal static TextFilterResult FilterAll(this FilterService service, PhileasPolicy policy, string context, string text)
        {
            TextFilterResult result;
            try
            {
                result = service.Filter(policy, context, 0, text);
            }
            catch (RegexMatchTimeoutException ex)
            {
                throw Error(policy, ex.Pattern);
            }

            // "<filter> pattern '<pattern>'". An ignored pattern that runs out of time keeps the redaction, so
            // nothing is left readable.
            const string lead = " pattern '";
            foreach (string timeout in result.RegexTimeouts)
            {
                int start = timeout.IndexOf(lead, StringComparison.Ordinal);
                if (start >= 0)
                {
                    throw Error(policy, timeout[(start + lead.Length)..].TrimEnd('\''));
                }
            }
            return result;
        }

        /// <summary>
        /// Filters a PDF, throwing <see cref="PatternTimeoutException"/> when a pattern ran out of time. The
        /// engine's PDF result doesn't list those, so they're noticed as they happen. The engine tries again when a
        /// pattern was slow only because .NET was still compiling it, which looks the same from here, so a PDF gets
        /// a second run and only a run with none is used.
        /// </summary>
        internal static BinaryDocumentFilterResult FilterPdf(
            this FilterService service, PhileasPolicy policy, string context, byte[] input, ITextExtractor? extractor = null)
        {
            HashSet<string> ignored = IgnoredPatterns(policy);
            var once = new ExtractOnce(extractor ?? new PdfTextExtractor()); // reading a scanned PDF is slow
            for (int attempt = 1; ; attempt++)
            {
                var timedOut = new List<string>();
                List<string>? outer = Watching.Value;
                Watching.Value = timedOut;
                try
                {
                    BinaryDocumentFilterResult result = new PdfFilterService(service, once).Filter(policy, context, input, MimeType.ApplicationPdf);
                    string? pattern;
                    lock (timedOut)
                    {
                        pattern = timedOut.Find(p => !ignored.Contains(p));
                    }
                    if (pattern is null)
                    {
                        return result;
                    }
                    if (attempt == 2)
                    {
                        throw Error(policy, pattern);
                    }
                }
                catch (RegexMatchTimeoutException ex)
                {
                    throw Error(policy, ex.Pattern);
                }
                finally
                {
                    Watching.Value = outer;
                }
            }
        }

        // Keeps the text of the one document it reads, for the second run.
        private sealed class ExtractOnce : ITextExtractor
        {
            private readonly ITextExtractor _inner;
            private IReadOnlyList<PdfLine>? _lines;

            public ExtractOnce(ITextExtractor inner) => _inner = inner;

            public IReadOnlyList<PdfLine> GetLines(byte[] document) => _lines ??= _inner.GetLines(document);
        }

        // The patterns that ran out of time in the PDF being filtered; null when none is.
        private static readonly AsyncLocal<List<string>?> Watching = new();

        static CompleteFilter() => AppDomain.CurrentDomain.FirstChanceException += OnException;

        private static void OnException(object? sender, FirstChanceExceptionEventArgs e)
        {
            if (e.Exception is RegexMatchTimeoutException timeout && Watching.Value is { } timedOut)
            {
                lock (timedOut)
                {
                    timedOut.Add(timeout.Pattern);
                }
            }
        }

        private static IEnumerable<(string Property, AbstractPolicyFilter Filter)> Filters(PhileasPolicy policy) =>
            typeof(Identifiers).GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                .SelectMany(p => (p.GetValue(policy.Identifiers) switch
                {
                    AbstractPolicyFilter one => new[] { one },
                    string or null => Array.Empty<AbstractPolicyFilter>(),
                    IEnumerable many => many.OfType<AbstractPolicyFilter>(),
                    _ => Array.Empty<AbstractPolicyFilter>()
                }).Select(filter => (p.Name, filter)));

        private static HashSet<string> IgnoredPatterns(PhileasPolicy policy) =>
            Filters(policy).SelectMany(f => f.Filter.IgnoredPatterns ?? new()).Concat(policy.IgnoredPatterns ?? new())
                .Select(ignored => ignored.Pattern ?? string.Empty)
                .Where(pattern => OwnerOf(policy, pattern) is null) // also used to detect, so it counts
                .ToHashSet(StringComparer.Ordinal);

        // What the policy's own detection pattern belongs to, for a message; null when it's one of the engine's.
        private static string? OwnerOf(PhileasPolicy policy, string pattern) =>
            Filters(policy).Select(f => f.Filter switch
            {
                Identifier identifier when identifier.Pattern == pattern =>
                    string.IsNullOrWhiteSpace(identifier.Classification) ? "A custom identifier's pattern" : $"The pattern of the custom identifier \"{identifier.Classification}\"",
                AbstractCueWordPolicyFilter cue when cue.Patterns?.Contains(pattern) == true =>
                    $"One of your {FilterLabel.Humanize(f.Property)} patterns",
                _ => null
            }).FirstOrDefault(name => name is not null);

        // Names the filter and not the pattern, which can hold a value from the documents and would reach the logs.
        private static PatternTimeoutException Error(PhileasPolicy policy, string pattern)
        {
            string? own = OwnerOf(policy, pattern);
            return new PatternTimeoutException(
                (own ?? "A detection pattern") + " took too long, so some information could have been left readable. " +
                "Philter Desktop stopped before finishing. " +
                (own is null ? "Splitting the document into smaller files may help." : "Simplify the pattern in the Policy Editor and try again."));
        }
    }
}
