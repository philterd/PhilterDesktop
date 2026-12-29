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

using Phileas.Model;
using PhilterData;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>What Modify Redaction does with text that is filtered again instead of redacted by position.</summary>
    public sealed class ReapplyFilteredTextTests
    {
        // Nothing listens on the engine's default web service in a test run, so using it fails.
        [Theory]
        [InlineData(".docx")]
        [InlineData(".xlsx")]
        public async Task DefaultPolicy_NeverSendsTextToTheNameDetectionWebService(string fileType)
        {
            string dir = Directory.CreateTempSubdirectory("reapply-").FullName;
            try
            {
                string source = Path.Combine(dir, "in" + fileType), output = Path.Combine(dir, "out" + fileType);
                if (fileType == ".docx")
                {
                    WordDocs.CreateWithSmartArt(source, WordDocs.AParagraph("SSN 123-45-6789"), "Body.");
                }
                else
                {
                    SpreadsheetTestHelper.CreateXlsxWithLegacyComment(source, new[] { new string?[] { "Body" } }, "A1", "SSN 123-45-6789");
                }

                await RedactionService.ApplySpansAsync(source, output, fileType, false, Array.Empty<RedactionSpanEntity>(),
                    PolicyLoader.Load(DefaultPolicy.Json()), worksheet: "Sheet1");

                string text = fileType == ".docx" ? WordDocs.AllDrawingText(output) : SpreadsheetTestHelper.AllCommentText(output);
                Assert.DoesNotContain("123-45-6789", text);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        private static RedactionSpanEntity Saved(string text, string replacement, int start = -1) =>
            new() { ParagraphIndex = -1, Text = text, Replacement = replacement, CharacterStart = start };

        private static Func<string, TextFilterResult> Policy(params (int Start, int End, string Replacement)[] found) => text =>
        {
            var spans = found.Select(f => new Span { CharacterStart = f.Start, CharacterEnd = f.End, Text = text[f.Start..f.End], Replacement = f.Replacement, Applied = true }).ToList<Span>();
            string filtered = text;
            foreach (Span s in spans.OrderByDescending(s => s.CharacterStart))
            {
                filtered = filtered[..s.CharacterStart] + s.Replacement + filtered[s.CharacterEnd..];
            }
            return new TextFilterResult(filtered, spans);
        };

        [Fact]
        public void SavedRedactions_AreAddedToWhatThePolicyFinds()
        {
            var filter = SavedRedactionFilter.Wrap(Policy((0, 3, "[P]")), new[] { Saved("Jane", "[N]") })!;
            TextFilterResult result = filter("Bob met Jane and Jane.");
            Assert.Equal("[P] met [N] and [N].", result.FilteredText);
            Assert.Equal(new[] { 0, 8, 17 }, result.Spans.Select(s => s.CharacterStart));
        }

        [Theory]
        [InlineData("Jane", 0, 10, "[P].")]        // the policy covers more
        [InlineData("Jane Smith", 0, 4, "[S].")]   // the saved redaction covers more
        [InlineData("Jane Smith", 0, 10, "[S].")]  // the same text: the saved replacement
        [InlineData("Jane Sm", 3, 10, "[S].")]     // partly overlapping: nothing left readable
        public void Overlaps_LeaveNothingReadable(string saved, int start, int end, string expected)
        {
            int at = "Jane Smith.".IndexOf(saved, StringComparison.Ordinal);
            var filter = SavedRedactionFilter.Wrap(Policy((start, end, "[P]")), new[] { Saved(saved, "[S]", at) })!;
            Assert.Equal(expected, filter("Jane Smith.").FilteredText);
        }

        [Fact]
        public void SavedText_InsideALongerWord_IsRedactedOnlyAtItsSavedPosition()
        {
            Assert.Equal("In 2025, [A].", SavedRedactionFilter.Wrap(null, new[] { Saved("5", "[A]") })!("In 2025, 5.").FilteredText);
            Assert.Equal("In 202[A], [A].", SavedRedactionFilter.Wrap(null, new[] { Saved("5", "[A]", 6) })!("In 2025, 5.").FilteredText);
        }

        [Fact]
        public void SavedRedactionThatChangesNothing_LeavesItToThePolicy()
        {
            Func<string, TextFilterResult> policy = Policy((0, 4, "[P]"));
            Assert.Equal("[P] left.", SavedRedactionFilter.Wrap(policy, new[] { Saved("Jane", "Jane", 0) })!("Jane left.").FilteredText);
        }

        [Fact]
        public void SameTextSavedTwice_UsesTheOneSavedAtThatPosition()
        {
            var filter = SavedRedactionFilter.Wrap(null, new[] { Saved("John Smith", "[PATIENT]", 8), Saved("John Smith", "[DOCTOR]", 11) })!;
            Assert.Equal("Patient [PATIENT]", filter("Patient John Smith").FilteredText);
            Assert.Equal("My doctor: [DOCTOR]", filter("My doctor: John Smith").FilteredText);
        }

        [Fact]
        public void PositionedRedactions_LeaveTheFilterAlone()
        {
            Func<string, TextFilterResult> policy = Policy();
            Assert.Same(policy, SavedRedactionFilter.Wrap(policy, new[] { new RedactionSpanEntity { ParagraphIndex = 0, Text = "Jane" } }));
            Assert.Null(SavedRedactionFilter.Wrap(null, Array.Empty<RedactionSpanEntity>()));
        }
    }
}
