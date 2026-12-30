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

using System.Reflection;
using System.Text.RegularExpressions;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using PhilterData;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>A pattern that runs out of time fails the redaction instead of leaving text readable.</summary>
    public sealed class PatternTimeoutTests
    {
        // Takes exponential time on a long run of letters.
        private const string Slow = "([A-Za-z]+)+Z9|\\d{3}-\\d{2}-\\d{4}";

        // Takes exponential time on any text, so each sample can be used as it is.
        private const string SlowOnAnything = "(([\\s\\S]?)+)+\\u0001";
        private static readonly string Letters = new('A', 60);

        private static Policy With(string pattern) => new()
        {
            Identifiers = new Identifiers { CustomIdentifiers = new() { new Identifier { Pattern = pattern, Classification = "case" } } }
        };

        // The self-test's sample for a format.
        private static string Sample(string dir, string format)
        {
            MethodInfo write = typeof(SelfTest).GetMethod("Write" + char.ToUpperInvariant(format[0]) + format[1..], BindingFlags.NonPublic | BindingFlags.Static)!;
            string path = (string)write.Invoke(null, new object[] { Path.Combine(dir, "in." + format) })!;
            return path;
        }

        [Theory]
        [InlineData("txt")]
        [InlineData("csv")]
        [InlineData("rtf")]
        [InlineData("eml")]
        [InlineData("docx")]
        [InlineData("xlsx")]
        [InlineData("pdf")]
        public async Task EveryFormat_FailsAndWritesNothing(string format)
        {
            string dir = Directory.CreateTempSubdirectory("slow-").FullName;
            try
            {
                string input = Sample(dir, format), output = Path.Combine(dir, "out." + format);
                var ex = await Assert.ThrowsAsync<PatternTimeoutException>(() =>
                    RedactionService.RedactFileAsync(input, output, With(SlowOnAnything), "c", new SettingsEntity(), new FilterService()));
                Assert.Contains("custom identifier \"case\"", ex.Message);
                Assert.DoesNotContain("u0001", ex.Message); // the pattern could hold a value from the documents
                Assert.Equal(new[] { input }, Directory.GetFiles(dir));
                Assert.Equal(ex.Message, UserError.Describe(ex, input, writing: true));

                // The leftover check reports that it couldn't finish, not that the file is clean.
                VerificationOutcome check = RedactionVerifier.Verify(input, With(SlowOnAnything), "c", new FilterService());
                Assert.Equal(VerificationStatus.Error, check.Status);
                Assert.Equal(ex.Message, check.Error);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        // The engine carries on after a failure in a file inside another one, keeping it as it was or removing it.
        [Theory]
        [InlineData("docx", true)]
        [InlineData("docx", false)]
        [InlineData("xlsx", true)]
        [InlineData("xlsx", false)]
        public async Task FileInsideAWordDocument_FailsAndWritesNothing(string format, bool removeUninspectable)
        {
            string dir = Directory.CreateTempSubdirectory("slow-").FullName;
            try
            {
                string input = Path.Combine(dir, "in.docx"), output = Path.Combine(dir, "out.docx");
                string type = format == "docx" ? "wordprocessingml.document" : "spreadsheetml.sheet";
                string inner = Sample(Directory.CreateDirectory(Path.Combine(dir, "inner")).FullName, format);
                // Slow only on the sample's text, not on the outer document's.
                Policy Policy() => With("([\\s\\S]+)+example\\.com\\u0001");
                WordDocs.CreateWithEmbeddedPackage(input, File.ReadAllBytes(inner), "application/vnd.openxmlformats-officedocument." + type, "1");

                await Assert.ThrowsAsync<PatternTimeoutException>(() => RedactionService.RedactFileAsync(input, output, Policy(), "c",
                    new SettingsEntity { RemoveUninspectableEmbeddedObjects = removeUninspectable }, new FilterService()));
                await Assert.ThrowsAsync<PatternTimeoutException>(() => RedactionService.ApplySpansAsync(input, output, ".docx", false,
                    Array.Empty<RedactionSpanEntity>(), Policy(), removeUninspectableEmbeddedObjects: removeUninspectable));
                Assert.False(File.Exists(output));
                Assert.Equal(VerificationStatus.Error, RedactionVerifier.Verify(input, Policy(), "c", new FilterService()).Status);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void CueWordPattern_IsNamedByItsFilter()
        {
            var policy = new Policy { Identifiers = new Identifiers { MedicalRecordNumber = new MedicalRecordNumber { Patterns = new() { Slow } } } };
            Assert.Contains("your Medical Record Number patterns", Assert.Throws<PatternTimeoutException>(() =>
                new FilterService().FilterAll(policy, "c", "MRN 123-45-6789 " + Letters)).Message);
        }

        [Fact]
        public void IgnoredPattern_ThatRunsOutOfTime_StillRedacts()
        {
            // The value stays redacted when the engine can't tell whether to ignore it, so there's nothing to report.
            var policy = new Policy
            {
                Identifiers = new Identifiers { CustomIdentifiers = new() { new Identifier { Pattern = "A{60}" } } },
                IgnoredPatterns = new() { new Phileas.Policy.IgnoredPattern { Name = "slow", Pattern = "(A+)+Z" } }
            };
            Assert.DoesNotContain(Letters, new FilterService().FilterAll(policy, "c", "x " + Letters + " y").FilteredText);
        }

        [Fact]
        public void Pdf_PatternThatIsAlsoIgnored_StillFails()
        {
            string dir = Directory.CreateTempSubdirectory("slow-").FullName;
            try
            {
                Policy policy = With(SlowOnAnything);
                policy.IgnoredPatterns = new() { new Phileas.Policy.IgnoredPattern { Name = "same", Pattern = SlowOnAnything } };
                byte[] pdf = File.ReadAllBytes(Sample(dir, "pdf"));
                Assert.Throws<PatternTimeoutException>(() => new FilterService().FilterPdf(policy, "c", pdf));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public async Task PdfsFilteredAtTheSameTime_DontFailEachOther()
        {
            string dir = Directory.CreateTempSubdirectory("slow-").FullName;
            try
            {
                byte[] pdf = File.ReadAllBytes(Sample(dir, "pdf"));
                Policy slow = With(SlowOnAnything), quick = With("\\d{3}-\\d{2}-\\d{4}");
                Task failing = Task.Run(() => new FilterService().FilterPdf(slow, "c", pdf));
                Task<int>[] working = Enumerable.Range(0, 3).Select(_ => Task.Run(() => new FilterService().FilterPdf(quick, "c", pdf).Spans.Count)).ToArray();
                Assert.All(await Task.WhenAll(working), count => Assert.True(count > 0));
                await Assert.ThrowsAsync<PatternTimeoutException>(() => failing);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        // Runs out of time once, as a pattern does while .NET is still compiling it.
        private sealed class SlowOnce : Phileas.Services.Pdf.ITextExtractor
        {
            public int Reads;

            public IReadOnlyList<Phileas.Services.Pdf.PdfLine> GetLines(byte[] document)
            {
                Reads++;
                try
                {
                    throw new RegexMatchTimeoutException("text", "\\d", TimeSpan.FromSeconds(1));
                }
                catch (RegexMatchTimeoutException) { }
                return new Phileas.Services.Pdf.PdfTextExtractor().GetLines(document);
            }
        }

        [Fact]
        public void Pdf_ThatRanOutOfTimeOnlyTheFirstTime_IsRedacted()
        {
            string dir = Directory.CreateTempSubdirectory("slow-").FullName;
            try
            {
                var extractor = new SlowOnce();
                Assert.NotEmpty(new FilterService().FilterPdf(With("\\d{3}-\\d{2}-\\d{4}"), "c", File.ReadAllBytes(Sample(dir, "pdf")), extractor).Spans);
                Assert.Equal(1, extractor.Reads); // a scanned PDF isn't read again
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void EveryDocumentFilter_GoesThroughTheWrapper()
        {
            // A direct call to the engine would bring back the silent skip, and one to FilterAll would give each
            // part of a file its own replacements.
            string root = AppContext.BaseDirectory;
            while (!Directory.Exists(Path.Combine(root, "PhilterDesktop", "PolicyEditing")))
            {
                root = Path.GetDirectoryName(root)!;
            }
            string source = Path.Combine(root, "PhilterDesktop");
            string[] allowed = { "CompleteFilter.cs", "AppStartup.cs", "FilterMetadata.cs" }; // the wrapper, warm-up, and cue word check
            IEnumerable<string> direct = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories)
                .Where(f => !Regex.IsMatch(Path.GetRelativePath(source, f), @"^(bin|obj)\\") && !allowed.Contains(Path.GetFileName(f)))
                .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\)\s*\.Filter\(policy|[sS]ervice\s*\.Filter\(|\.FilterAll\("))
                .Select(f => Path.GetFileName(f));
            Assert.Empty(direct);
        }
    }
}
