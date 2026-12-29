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

using System.Text;
using Phileas.Model;
using PhilterData;

namespace PhilterDesktop
{
    /// <summary>
    /// Applies saved redactions that have no position to go back to. In Word shapes and charts, and in Excel
    /// comments, headers, footers and charts, the text is filtered again when a new copy is made, so without
    /// this a saved redaction there would be lost whenever the policy no longer finds it.
    /// </summary>
    internal static class SavedRedactionFilter
    {
        private sealed record Range(int Start, int End, string Replacement, bool Saved, bool InPlace, Span? Source);

        /// <summary>
        /// Wraps <paramref name="policyFilter"/> (null for none) so the saved redactions are applied as well.
        /// Returns it unchanged when every saved redaction has a position. One that leaves its text as it was
        /// hides nothing, so it's skipped and the policy decides.
        /// </summary>
        internal static Func<string, TextFilterResult>? Wrap(
            Func<string, TextFilterResult>? policyFilter, IReadOnlyList<RedactionSpanEntity> spans)
        {
            List<RedactionSpanEntity> saved = spans.Where(s => s.ParagraphIndex < 0 && !string.IsNullOrEmpty(s.Text) &&
                !string.Equals(s.Text, s.Replacement, StringComparison.Ordinal)).ToList();
            return saved.Count == 0 ? policyFilter : text => Apply(text, policyFilter?.Invoke(text), saved);
        }

        private static TextFilterResult Apply(string text, TextFilterResult? found, List<RedactionSpanEntity> saved)
        {
            found ??= new TextFilterResult(text, new List<Span>());
            List<Range> ranges = saved.SelectMany(s => Occurrences(text, s)
                .Select(start => new Range(start, start + s.Text.Length,
                    string.IsNullOrEmpty(s.Replacement) ? RedactionService.DefaultReplacement : s.Replacement,
                    Saved: true, InPlace: start == s.CharacterStart, null))).ToList();
            if (ranges.Count == 0)
            {
                return found;
            }
            ranges.AddRange(found.Spans.Where(s => s.Applied)
                .Select(s => new Range(s.CharacterStart, s.CharacterEnd, s.Replacement ?? string.Empty, Saved: false, InPlace: false, s)));

            // Overlapping ranges become one, so no part of either is left readable. The longest decides the
            // replacement. At the same length it's the saved redaction, first the one saved at this position.
            var output = new StringBuilder();
            var spans = found.Spans.Where(s => !s.Applied).ToList();
            int copied = 0;
            List<Range> ordered = ranges.OrderBy(r => r.Start).ToList();
            for (int i = 0; i < ordered.Count;)
            {
                int start = ordered[i].Start, end = ordered[i].End;
                Range chosen = ordered[i];
                for (i++; i < ordered.Count && ordered[i].Start < end; i++)
                {
                    Range next = ordered[i];
                    end = Math.Max(end, next.End);
                    int longer = (next.End - next.Start).CompareTo(chosen.End - chosen.Start);
                    if (longer > 0 || (longer == 0 && ((next.Saved && !chosen.Saved) || (next.InPlace && !chosen.InPlace))))
                    {
                        chosen = next;
                    }
                }
                output.Append(text, copied, start - copied).Append(chosen.Replacement);
                copied = end;
                spans.Add(new Span
                {
                    CharacterStart = start,
                    CharacterEnd = end,
                    Text = text[start..end],
                    Replacement = chosen.Replacement,
                    Classification = chosen.Source?.Classification,
                    Applied = true
                });
            }
            output.Append(text, copied, text.Length - copied);
            return new TextFilterResult(output.ToString(), spans);
        }

        // Where the saved text is: at its saved offset, or anywhere it stands on its own, so a saved "5"
        // isn't redacted inside "2025".
        private static IEnumerable<int> Occurrences(string text, RedactionSpanEntity span)
        {
            string value = span.Text;
            for (int at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            {
                int end = at + value.Length;
                bool alone = (at == 0 || !char.IsLetterOrDigit(value[0]) || !char.IsLetterOrDigit(text[at - 1])) &&
                             (end == text.Length || !char.IsLetterOrDigit(value[^1]) || !char.IsLetterOrDigit(text[end]));
                if (alone || at == span.CharacterStart)
                {
                    yield return at;
                }
            }
        }
    }
}
