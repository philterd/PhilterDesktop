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

using PhilterData;

namespace PhilterDesktop
{
    /// <summary>
    /// Checks saved plain-text and CSV spans against the source before Modify Redaction re-applies them.
    /// These formats apply a span purely by character offsets (into the file, or into the CSV field at
    /// the span's ordinal), so a span saved before the source was edited would replace the wrong
    /// characters and leave the value it was saved for readable. Unlike <see cref="WordSpanAnchoring"/>,
    /// a span is never moved to its text here: spans that don't line up are refused.
    /// </summary>
    internal static class TextSpanAnchoring
    {
        /// <summary>
        /// True when <paramref name="span"/> still lines up with <paramref name="text"/>: it lies inside the
        /// text and, when it has saved text, covers exactly that text. A span with no saved text (one added
        /// by position) can only be bounds-checked.
        /// </summary>
        public static bool LinesUp(string text, RedactionSpanEntity span)
        {
            bool inBounds = span.CharacterStart >= 0 && span.CharacterEnd > span.CharacterStart && span.CharacterEnd <= text.Length;
            if (!inBounds)
            {
                return false;
            }
            return string.IsNullOrEmpty(span.Text)
                || (span.CharacterEnd - span.CharacterStart == span.Text.Length
                    && string.CompareOrdinal(text, span.CharacterStart, span.Text, 0, span.Text.Length) == 0);
        }

        /// <summary>The spans that no longer line up with <paramref name="text"/>, in their saved order.</summary>
        public static List<RedactionSpanEntity> Unmatched(string text, IEnumerable<RedactionSpanEntity> spans) =>
            spans.Where(s => !LinesUp(text, s)).ToList();

        /// <summary>
        /// The text a span over <c>[start, stop)</c> covers, so re-applying it can check it still lines up;
        /// empty when the text is unavailable or the range is outside it.
        /// </summary>
        public static string Slice(string? text, int start, int stop) =>
            text is not null && start >= 0 && stop > start && stop <= text.Length
                ? text[start..stop]
                : string.Empty;
    }
}
