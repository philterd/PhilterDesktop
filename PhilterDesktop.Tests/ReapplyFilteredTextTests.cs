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
    }
}
