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

using System.Diagnostics;
using System.Text.Json.Nodes;
using LiteDB;
using PhilterData;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>
    /// Modify Redaction never re-redacts a Word, Excel, or PDF file without a policy: some of what the policy
    /// redacts isn't saved as a redaction, so it would come back readable.
    /// </summary>
    public sealed class ModifyRedactionDeletedPolicyTests : IDisposable
    {
        private const string Ssn = "123-45-6789";
        private const string SsnPolicy = "{\"identifiers\":{\"ssn\":{}}}";
        private readonly string _dir = Directory.CreateTempSubdirectory("mrf-deleted-").FullName;

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private string CreateSource(string fileType)
        {
            string path = Path.Combine(_dir, "in" + fileType);
            switch (fileType)
            {
                case ".docx": WordDocs.CreateWithSmartArt(path, WordDocs.AParagraph("SSN " + Ssn), "Body."); break;
                case ".xlsx": SpreadsheetTestHelper.CreateXlsxWithLegacyComment(path, new[] { new string?[] { "Body" } }, "A1", "SSN " + Ssn); break;
                case ".pdf": File.WriteAllBytes(path, MinimalPdf.PlainText("Body")); break;
                default: File.WriteAllText(path, "Body."); break;
            }
            return path;
        }

        private static string HiddenText(string path) => Path.GetExtension(path) switch
        {
            ".docx" => WordDocs.AllDrawingText(path),
            ".xlsx" => SpreadsheetTestHelper.AllCommentText(path),
            _ => string.Empty
        };

        private sealed record Asked(string Missing, string FileType, List<string> Policies, string Last);

        // Redacts a version whose policy, "Clinic", no longer exists, answering the question with `choice`.
        private (List<Asked> Asked, List<string> Errors, List<string> Opened, RedactionVersionEntity Saved, bool Changed) Redact(
            string fileType, string? choice, int times = 1, string legalPolicy = SsnPolicy,
            RedactionSpanEntity? listed = null, Action<string>? whileAsking = null,
            Func<string, bool>? withoutNames = null)
        {
            var asked = new List<Asked>();
            var errors = new List<string>();
            var opened = new List<string>();
            RedactionVersionEntity? saved = null;
            bool changed = false;
            DpiLayoutTests.Sta(() =>
            {
                using var db = new LiteDatabase(Path.Combine(_dir, "data.db"));
                var policies = new PolicyRepository(db);
                policies.Insert(new PolicyEntity { Name = "default", Json = "{}" });
                policies.Insert(new PolicyEntity { Name = "Legal", Json = legalPolicy });
                var versions = new RedactionVersionRepository(db);
                var version = new RedactionVersionEntity
                {
                    DocumentId = ObjectId.NewObjectId(), Version = 1, SourcePath = CreateSource(fileType), FileType = fileType,
                    Policy = "Clinic", Context = "ctx", Worksheet = "Sheet1"
                };
                versions.Insert(version);
                var spans = new RedactionSpanRepository(db);
                if (listed is not null)
                {
                    listed.VersionId = version.Id;
                    spans.InsertBulk(new[] { listed });
                }
                using var form = new ModifyRedactionForm(version.DocumentId, versions, spans, policies)
                {
                    StartPosition = FormStartPosition.Manual,
                    Location = new System.Drawing.Point(-32000, -32000),
                    ShowInTaskbar = false,
                    ShowPolicyError = errors.Add,
                    OpenOutput = opened.Add,
                    NamesUnavailable = _ => withoutNames is not null,
                    ConfirmWithoutNames = text => withoutNames!(text),
                    ChooseReplacementPolicy = (missing, type, names, last) =>
                    {
                        asked.Add(new Asked(missing, type, names.ToList(), last));
                        whileAsking?.Invoke(version.SourcePath);
                        return choice;
                    }
                };
                form.Show(); // loads and selects the version
                for (int i = 0; i < times; i++)
                {
                    // DoEvents with no message loop drops the context that brings awaits back to this thread.
                    SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                    Task redact = form.RedactAsync();
                    var waited = Stopwatch.StartNew();
                    while (!redact.IsCompleted && waited.Elapsed < TimeSpan.FromSeconds(30))
                    {
                        Application.DoEvents();
                        Thread.Sleep(5);
                    }
                    Assert.True(redact.IsCompleted, "timed out");
                    redact.GetAwaiter().GetResult();
                }
                changed = form.RedactionChanged;
                saved = Assert.Single(versions.GetForDocument(version.DocumentId));
                form.Close();
            });
            return (asked, errors, opened, saved!, changed);
        }

        private string[] Outputs() => Directory.GetFiles(_dir, "in_*");

        [Theory]
        [InlineData(".docx")]
        [InlineData(".xlsx")]
        public async Task WithoutAPolicy_TextThatIsntASavedRedactionIsLeftIn_WhichIsWhyOneIsAskedFor(string fileType)
        {
            string output = Path.Combine(_dir, "out" + fileType);
            await RedactionService.ApplySpansAsync(CreateSource(fileType), output, fileType, false, Array.Empty<RedactionSpanEntity>(), policy: null, worksheet: "Sheet1");
            Assert.Contains(Ssn, HiddenText(output));
        }

        [Theory]
        [InlineData(".docx")]
        [InlineData(".xlsx")]
        [InlineData(".pdf")]
        public void DeletedPolicy_AsksForAnother_UsesIt_AndOffersItNextTime(string fileType)
        {
            var result = Redact(fileType, "Legal", times: 2);

            Assert.Equal(new[] { "", "Legal" }, result.Asked.Select(a => a.Last)); // asked again, so it can be changed
            Asked asked = result.Asked[0];
            Assert.Equal("Clinic", asked.Missing);
            Assert.Equal(fileType, asked.FileType);
            Assert.Equal(new[] { "Legal", "default" }, asked.Policies.Order(StringComparer.Ordinal));
            Assert.Empty(result.Errors);
            Assert.Equal("Clinic", result.Saved.Policy); // still what found the redactions
            Assert.Equal("Legal", result.Saved.ReplacementPolicy);
            Assert.Equal(2, result.Opened.Count);
            Assert.All(result.Opened, output =>
            {
                Assert.True(File.Exists(output));
                Assert.DoesNotContain(Ssn, HiddenText(output));
                if (fileType != ".pdf")
                {
                    Assert.Contains("REDACTED", HiddenText(output));
                }
            });
        }

        [Theory]
        [InlineData(".docx")]
        [InlineData(".xlsx")]
        [InlineData(".pdf")]
        public void Canceling_WritesNothing_AndChangesNothing(string fileType)
        {
            var result = Redact(fileType, null);

            Assert.Single(result.Asked);
            Assert.Empty(Outputs());
            Assert.Empty(result.Opened);
            Assert.False(result.Changed);
            Assert.Equal("Clinic", result.Saved.Policy);
        }

        [Fact]
        public void ReplacementThatCantBeUsed_SaysWhy_AndWritesNothing()
        {
            var result = Redact(".docx", "Legal",
                legalPolicy: "{\"identifiers\":{\"zipCode\":{\"zipCodeFilterStrategies\":[{\"strategy\":\"REDACT\",\"condition\":\"token == 90210\"}]}}}");

            Assert.Contains("'Legal'", Assert.Single(result.Errors));
            Assert.Empty(Outputs());
            Assert.Equal("Clinic", result.Saved.Policy);
        }

        [Theory]
        [InlineData(".docx")]
        [InlineData(".xlsx")]
        public void ListedRedaction_IsApplied_EvenWhenTheReplacementDoesntLookForIt(string fileType)
        {
            var listed = new RedactionSpanEntity { ParagraphIndex = -1, CharacterStart = 4, CharacterEnd = 15, Text = Ssn, Replacement = "[ID]" };

            var result = Redact(fileType, "Legal", legalPolicy: "{\"identifiers\":{\"emailAddress\":{}}}", listed: listed);

            string text = HiddenText(Assert.Single(result.Opened));
            Assert.DoesNotContain(Ssn, text);
            Assert.Contains("SSN [ID]", text);
        }

        [Theory]
        [InlineData(".docx", false)]
        [InlineData(".docx", true)]
        [InlineData(".xlsx", false)]
        [InlineData(".xlsx", true)]
        public void NamesModelMissing_AsksBeforeWritingACopy(string fileType, bool proceed)
        {
            var messages = new List<string>();
            var result = Redact(fileType, "Legal", withoutNames: text => { messages.Add(text); return proceed; });

            Assert.Contains(fileType == ".xlsx" ? "comments" : "shapes", Assert.Single(messages));
            Assert.Equal(proceed ? 1 : 0, Outputs().Length);
            Assert.Equal(proceed, result.Changed);
        }

        [Fact]
        public void NamesModelMissing_DoesntAskForAPdf() =>
            Assert.Single(Redact(".pdf", "Legal", withoutNames: _ => throw new InvalidOperationException("asked")).Opened);

        [Fact]
        public void LeftoverCheck_UsesTheReplacement_AndNeverAnEmptyPolicy()
        {
            var version = new RedactionVersionEntity { Policy = "Clinic", ReplacementPolicy = "Legal" };
            var clinic = new PolicyEntity { Name = "Clinic", Json = "{\"identifiers\":{\"emailAddress\":{}}}" };
            var legal = new PolicyEntity { Name = "Legal", Json = SsnPolicy };
            Func<string, PolicyEntity?> Saved(params PolicyEntity[] saved) => name => saved.FirstOrDefault(p => p.Name == name);

            Assert.NotNull(VerificationPolicy.Same(version, Saved(clinic, legal)).Identifiers.EmailAddress);
            Assert.NotNull(VerificationPolicy.Same(version, Saved(legal)).Identifiers.Ssn);
            Assert.Contains("'Clinic'", Assert.Throws<InvalidOperationException>(() => VerificationPolicy.Same(version, Saved())).Message);
            version.ReplacementPolicy = string.Empty;
            Assert.Throws<InvalidOperationException>(() => VerificationPolicy.Same(version, Saved(legal)));
            clinic.Json = "";
            Assert.Throws<InvalidOperationException>(() => VerificationPolicy.Same(version, Saved(clinic)));
        }

        [Fact]
        public void FileWrittenWhileAsking_IsNotOverwritten()
        {
            string? other = null;
            var result = Redact(".docx", "Legal", whileAsking: source =>
            {
                other = RedactionService.GetOutputPath(source, true, string.Empty, RedactionService.NormalizeSuffix(null));
                File.WriteAllText(other, "another redaction");
            });

            Assert.Equal("another redaction", File.ReadAllText(other!));
            Assert.NotEqual(other, Assert.Single(result.Opened));
        }

        [Fact]
        public void ReportAndExplanation_NameBothPolicies()
        {
            var version = new RedactionVersionEntity { Version = 1, SourcePath = "a.docx", FileType = ".docx", Policy = "Clinic", ReplacementPolicy = "Legal" };
            string json = RedactionExplanation.ToJson(version, Array.Empty<RedactionSpanEntity>(), "1", DateTimeOffset.UtcNow);
            Assert.Contains("\"policy\": \"Clinic\"", json);
            Assert.Contains("\"replacementPolicy\": \"Legal\"", json);
            string html = RedactionReport.ToHtml(new RedactionReportModel { Policy = "Clinic", ReplacementPolicy = "Legal" });
            Assert.Contains("Clinic", html);
            Assert.Contains("Legal (used for the redacted copy", html);
            string Pdf(string replacement)
            {
                using var pdf = UglyToad.PdfPig.PdfDocument.Open(RedactionReportPdf.ToPdfBytes(new RedactionReportModel { Policy = "Clinic", ReplacementPolicy = replacement }));
                return string.Concat(pdf.GetPages().Select(p => p.Text)).Replace(" ", "");
            }
            Assert.Contains("Legal(usedfortheredactedcopy", Pdf("Legal"));
            Assert.DoesNotContain("Replacementpolicy", Pdf(""));

            version.ReplacementPolicy = string.Empty;
            Assert.DoesNotContain("replacementPolicy", RedactionExplanation.ToJson(version, Array.Empty<RedactionSpanEntity>(), "1", DateTimeOffset.UtcNow));
            Assert.DoesNotContain("Replacement policy", RedactionReport.ToHtml(new RedactionReportModel { Policy = "Clinic" }));
        }

        [Fact]
        public void TextFile_IsRedactedFromItsSavedRedactions_WithoutAsking()
        {
            var result = Redact(".txt", null);

            Assert.Empty(result.Asked);
            Assert.Single(Outputs());
            Assert.Equal("Clinic", result.Saved.Policy);
        }

        [Fact]
        public void Dialog_NamesTheMissingPolicy_AndNeedsAChoice() => DpiLayoutTests.Sta(() =>
        {
            using var form = new ReplacementPolicyForm("Clinic", ".xlsx", new[] { "Legal", "default" });

            Assert.Contains("'Clinic'", ReplacementPolicyForm.Message("Clinic", ".xlsx"));
            Assert.Contains("comments", ReplacementPolicyForm.Message("Clinic", ".xlsx"));
            Assert.Null(form.SelectedPolicy);
            Assert.False(form.CanAccept);
            form.PolicyChoice.SelectedItem = "Legal";
            Assert.True(form.CanAccept);
            Assert.Equal("Legal", form.SelectedPolicy);

            using var again = new ReplacementPolicyForm("Clinic", ".xlsx", new[] { "Legal", "default" }, "Legal");
            Assert.Equal("Legal", again.SelectedPolicy);
            Assert.True(again.CanAccept);
            using var gone = new ReplacementPolicyForm("Clinic", ".xlsx", new[] { "default" }, "Legal");
            Assert.False(gone.CanAccept);
        });
    }
}
