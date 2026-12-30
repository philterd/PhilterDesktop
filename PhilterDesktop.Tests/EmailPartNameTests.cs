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
using MimeKit;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using PhilterData;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop.Tests
{
    /// <summary>
    /// The parts of an email have file names and descriptions, and there can be text around the parts that mail
    /// programs don't show. The names and descriptions are redacted, and that text is removed.
    /// </summary>
    public sealed class EmailPartNameTests : IDisposable
    {
        private const string Address = "jane.roe@example.com";

        private readonly string _dir = Directory.CreateTempSubdirectory("philter-parts-").FullName;
        private string Input => Path.Combine(_dir, "in.eml");
        private string Output => Path.Combine(_dir, "out.eml");

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private static PhileasPolicy TestPolicy() => new()
        {
            Name = "test",
            Identifiers = new Identifiers
            {
                EmailAddress = new EmailAddress(),
                Ssn = new Ssn(),
                CustomDictionaries = new List<CustomDictionary> { new() { Terms = new List<string> { "John Smith", "Zoë", "case_77" } } }
            }
        };

        private static string Part(string headers, string content = "QUJD") => $"--q\r\n{headers}\r\n{content}\r\n";

        private void WriteEml(string parts, string before = "", string after = "") => File.WriteAllText(Input,
            "From: a@example.org\r\nSubject: Test\r\nMIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=q\r\n\r\n" +
            before + parts + "--q--\r\n" + after, new UTF8Encoding(false));

        private async Task<Multipart> RedactAsync(SettingsEntity? settings = null)
        {
            await RedactionService.RedactFileAsync(Input, Output, TestPolicy(), "ctx", settings ?? new SettingsEntity());
            return (Multipart)MimeMessage.Load(new MemoryStream(File.ReadAllBytes(Output))).Body;
        }

        // The example in issue #88.
        [Fact]
        public async Task NamesDescriptionsAndHiddenText_DoNotKeepAnAddress()
        {
            WriteEml(Part($"Content-Type: text/plain; name=\"{Address}.txt\"\r\nContent-Description: notes {Address}\r\n" +
                          $"Content-Disposition: inline; filename=\"{Address}.txt\"\r\n", "Hello"),
                $"preamble {Address}\r\n", $"epilogue {Address}\r\n");

            Multipart body = await RedactAsync();

            string text = File.ReadAllText(Output);
            Assert.DoesNotContain(Address, text);
            Assert.DoesNotContain("preamble", text);
            Assert.DoesNotContain("epilogue", text);
            Assert.StartsWith("notes ", body[0].Headers[HeaderId.ContentDescription]);
            Assert.Contains("Hello", text);
        }

        [Theory]
        [InlineData("jane.roe@example.com.txt", "{{{REDACTED-email-address}}}.txt")]     // the file type is kept
        [InlineData("jane.roe@example.com", "{{{REDACTED-email-address}}}")]             // .com isn't one
        [InlineData("scan 123-45-6789.pdf", "scan {{{REDACTED-ssn}}}.pdf")]
        [InlineData("scan_123-45-6789_final.pdf", "scan_{{{REDACTED-ssn}}}_final.pdf")]  // _ joins words
        [InlineData("jane_roe@example.com_1.pdf", "{{{REDACTED-email-address}}}_1.pdf")] // but is part of an address
        [InlineData("jane.roe@example.me", "{{{REDACTED-email-address}}}.me")]           // .me is a file type too
        [InlineData("logo@2x.png", "{{{REDACTED-email-address}}}.png")]                  // looks like an address, but keeps its type
        [InlineData("budget_2025.xlsx", "budget_2025.xlsx")]
        [InlineData("image001.png", "image001.png")]
        public async Task AttachmentName_IsRedacted_AndItsContentIsKept(string name, string expected)
        {
            WriteEml(Part($"Content-Type: application/pdf; name=\"{name}\"\r\nContent-Disposition: attachment; filename=\"{name}\"\r\n" +
                          "Content-Transfer-Encoding: base64\r\n"));

            var part = (MimePart)(await RedactAsync())[0];

            Assert.Equal(expected, part.ContentDisposition.FileName);
            Assert.Equal(expected, part.ContentType.Name);
            using var content = new MemoryStream();
            part.Content.DecodeTo(content);
            Assert.Equal("ABC", Encoding.ASCII.GetString(content.ToArray()));
        }

        [Theory]
        [InlineData("john_smith_ssn.pdf")]
        [InlineData("John Smith.pdf")]
        [InlineData("case_77.pdf")] // a term that has the underscore itself
        public async Task NameWithATerm_IsRedacted(string name)
        {
            WriteEml(Part($"Content-Type: application/pdf; name=\"{name}\"\r\n"));

            string result = (await RedactAsync())[0].ContentType.Name;

            Assert.DoesNotContain("smith", result, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("77", result);
            Assert.EndsWith(".pdf", result);
        }

        [Fact]
        public async Task EncodedAndDifferingNames_AreEachRedacted()
        {
            WriteEml(Part("Content-Type: application/pdf; name=\"=?utf-8?Q?Zo=C3=AB_1.pdf?=\"\r\n" +
                          "Content-Disposition: attachment; filename*=utf-8''Zo%C3%AB%202.pdf\r\n"));

            MimeEntity part = (await RedactAsync())[0];

            Assert.DoesNotContain("Zo", part.ContentType.Name);
            Assert.DoesNotContain("Zo", part.ContentDisposition.FileName);
            Assert.EndsWith("1.pdf", part.ContentType.Name);
            Assert.EndsWith("2.pdf", part.ContentDisposition.FileName);
        }

        [Fact]
        public async Task ForwardedMessage_IsCoveredToo()
        {
            WriteEml(Part($"Content-Type: message/rfc822; name=\"{Address}.eml\"\r\n",
                "Subject: Inner\r\nMIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=z\r\n\r\n" +
                $"preamble {Address}\r\n--z\r\nContent-Type: image/png; name=\"{Address}.png\"\r\n\r\nx\r\n--z--\r\nepilogue {Address}"));

            await RedactAsync();

            Assert.DoesNotContain(Address, File.ReadAllText(Output));
        }

        [Fact]
        public void LeftoverCheck_ReadsFileNames()
        {
            WriteEml(Part("Content-Type: application/pdf; name=john_smith.pdf\r\n"));
            var policy = new PhileasPolicy
            {
                Name = "test",
                Identifiers = new Identifiers { CustomDictionaries = new List<CustomDictionary> { new() { Terms = new List<string> { "John Smith" } } } }
            };

            VerificationOutcome result = RedactionVerifier.Verify(Input, policy, "ctx", new FilterService());

            Assert.Equal(VerificationStatus.ResidualsFound, result.Status);
        }

        [Fact]
        public async Task SavedSpans_GiveTheSameResult()
        {
            WriteEml(Part("Content-Type: application/pdf; name=\"john_smith_123-45-6789.pdf\"\r\nContent-Description: John Smith\r\n"), "hidden\r\n", "hidden\r\n");
            List<RedactionSpanEntity> spans = await RedactionService.RedactFileAsync(Input, Output, TestPolicy(), "ctx");
            string again = Path.Combine(_dir, "again.eml");

            EmailRedactor.ApplySpans(Input, again, spans);

            Assert.Equal(File.ReadAllText(Output), File.ReadAllText(again));
            Assert.DoesNotContain("hidden", File.ReadAllText(again));
            Assert.Equal(new[] { "john_smith", "123-45-6789", "John Smith" }, spans.Where(s => s.ParagraphIndex > 1).Select(s => s.Text));
        }

        // Outlook repeats the file name in the description. Other headers of a part can repeat it too.
        [Theory]
        [InlineData("Content-Description")]
        [InlineData("Content-Location")]
        [InlineData("X-Original-Name")]
        public async Task FileNameRepeatedInAnotherHeader_IsRedacted(string header)
        {
            WriteEml(Part($"Content-Type: application/pdf; name=john_smith_ssn.pdf\r\n{header}: john_smith_ssn.pdf\r\nContent-ID: <{Address}>\r\n"));

            MimeEntity part = (await RedactAsync())[0];

            Assert.Equal(part.ContentType.Name, part.Headers[header]);
            Assert.DoesNotContain("smith", part.Headers[header]);
            Assert.Equal(Address, part.ContentId); // the message body refers to a part by this
        }

        // With no line matching the boundary, the whole message is "before the first part".
        [Theory]
        [InlineData("")]
        [InlineData("--q--\r\nand more from jane.roe@example.com\r\n")]
        public async Task MultipartWithoutParts_KeepsItsText_Redacted(string end)
        {
            File.WriteAllText(Input, "From: a@example.org\r\nMIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=q\r\n\r\n" +
                                     $"Please write to {Address} today.\r\n" + end);

            await RedactAsync();

            string text = File.ReadAllText(Output);
            Assert.Contains("Please write to {{{REDACTED-email-address}}} today.", text);
            Assert.DoesNotContain(Address, text);
            Assert.Equal(end.Length > 0, text.Contains("and more from"));
            Assert.Contains(EmailRedactor.ReadFields(Input), f => f.IsBody && f.Text.Contains("Please write"));
        }

        // Clearing a blank line would invalidate the signature of a signed email that has nothing to redact.
        [Fact]
        public async Task BlankTextAroundTheParts_IsLeftAlone()
        {
            const string signed = "Content-Type: multipart/alternative; boundary=z\r\n\r\n\r\n--z\r\nContent-Type: text/plain\r\n\r\nHello\r\n--z--\r\n\r\n";
            WriteEml("--q\r\n" + signed + "\r\n");

            await RedactAsync();

            Assert.Contains(signed, File.ReadAllText(Output));
        }

        [Fact]
        public async Task WordsBeforeAnAddress_AreRedacted_WhenThePolicyDoesNotFindAddresses()
        {
            WriteEml(Part("Content-Type: application/pdf; name=\"john_smith_123-45-6789_jane@example.com.pdf\"\r\n"));
            PhileasPolicy policy = TestPolicy();
            policy.Identifiers.EmailAddress = null;

            await RedactionService.RedactFileAsync(Input, Output, policy, "ctx");

            var body = (Multipart)MimeMessage.Load(new MemoryStream(File.ReadAllBytes(Output))).Body;
            Assert.Equal("{{{REDACTED-custom-dictionary}}}_{{{REDACTED-ssn}}}_jane@example.com.pdf", body[0].ContentType.Name);
        }

        // An address is the same one in a file name as in the body: ignored in both, or replaced alike in both.
        [Theory]
        [InlineData("support@example.com")]
        [InlineData("help_desk@example.com")]
        public async Task AddressInAFileName_IsReadWithoutTheFileType(string address)
        {
            WriteEml(Part($"Content-Type: application/pdf; name=\"{address}.pdf\"\r\n"));
            var seen = new List<string>();
            PhileasPolicy policy = TestPolicy();
            var service = new FilterService();
            EmailRedactor.Redact(Input, Output, text =>
            {
                Phileas.Model.TextFilterResult result = service.Filter(policy, "ctx", 0, text);
                seen.AddRange(result.Spans.Select(s => s.Text));
                return result;
            });
            Assert.Contains(address, seen);
            Assert.All(seen.Where(s => s != "a@example.org"), s => Assert.Equal(address, s));

            policy.Ignored = new List<Ignored> { new() { Terms = new List<string> { address } } };
            await RedactionService.RedactFileAsync(Input, Output, policy, "ctx");
            Assert.Contains(address + ".pdf", File.ReadAllText(Output));
        }

        // Modify Redaction uses the current settings, so the attachment can come back.
        [Fact]
        public async Task RemovedAttachment_StillHasItsNameRedacted_IfTheSettingIsTurnedOffLater()
        {
            WriteEml(Part("Content-Type: text/plain\r\n", $"Hello {Address}") +
                     Part($"Content-Type: application/pdf; name=\"{Address}.pdf\"\r\nContent-Disposition: attachment; filename=\"{Address}.pdf\"\r\n"));

            List<RedactionSpanEntity> spans = await RedactionService.RedactFileAsync(Input, Output, TestPolicy(), "ctx",
                new SettingsEntity { RemoveEmailAttachments = true });

            Assert.DoesNotContain(".pdf", File.ReadAllText(Output));

            EmailRedactor.ApplySpans(Input, Output, spans);
            Assert.Contains(".pdf", File.ReadAllText(Output));
            Assert.DoesNotContain(Address, File.ReadAllText(Output));
        }

        // Redactions saved by an earlier version are found by field number, so these mustn't move the others.
        [Fact]
        public void NamesAndDescriptions_ComeAfterTheOriginalFields()
        {
            WriteEml(Part("Content-Type: application/pdf; name=a.pdf\r\nContent-Disposition: attachment; filename=a.pdf\r\nContent-Description: d\r\n") +
                     Part("Content-Type: text/plain\r\n", "Hello"));

            Assert.Equal(new[] { "Subject", "From", "Body (text)", "File name", "Part description" },
                EmailRedactor.ReadFields(Input).Select(f => f.Label));
        }

        // Two detections can overlap: "John Smith" and an address starting partway through it.
        [Fact]
        public void OverlappingDetections_LeaveNothingBetween()
        {
            WriteEml(Part("Content-Type: application/pdf; name=\"abcdef.pdf\"\r\n"));
            Phileas.Model.TextFilterResult Filter(string text)
            {
                int at = text.IndexOf("abcdef", StringComparison.Ordinal);
                var spans = at < 0 ? new List<Phileas.Model.Span>() : new List<Phileas.Model.Span> { Span(at, at + 3), Span(at + 2, at + 6) };
                return new Phileas.Model.TextFilterResult(at < 0 ? text : "changed", spans);
            }

            EmailRedactor.Redact(Input, Output, Filter);

            string name = ((Multipart)MimeMessage.Load(new MemoryStream(File.ReadAllBytes(Output))).Body)[0].ContentType.Name;
            Assert.Equal("**.pdf", name);
        }

        private static Phileas.Model.Span Span(int start, int end) => new() { CharacterStart = start, CharacterEnd = end, Replacement = "*" };
    }
}
