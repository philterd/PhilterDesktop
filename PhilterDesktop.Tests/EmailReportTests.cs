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
    /// Bounce messages, read receipts and abuse reports carry a machine-readable part that names the
    /// recipient. It must be redacted, and checked for leftovers, like the rest of the email.
    /// </summary>
    public sealed class EmailReportTests : IDisposable
    {
        private const string Address = "jane.roe@example.com";
        private const string DeliveryReport =
            "Reporting-MTA: dns; mx.example.com\r\n\r\n" +
            "Original-Recipient: rfc822; " + Address + "\r\n" +
            "Final-Recipient: rfc822;\r\n " + Address + "\r\n" +
            "Action: failed\r\n" +
            "Diagnostic-Code: smtp; 550 5.1.1 <" + Address + ">\r\n unknown user\r\n";

        private readonly string _dir = Directory.CreateTempSubdirectory("philter-report-").FullName;
        private string Input => Path.Combine(_dir, "in.eml");
        private string Output => Path.Combine(_dir, "out.eml");

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private static PhileasPolicy EmailPolicy() =>
            new() { Name = "test", Identifiers = new Identifiers { EmailAddress = new EmailAddress() } };

        private static PhileasPolicy TermPolicy(string term) => new()
        {
            Name = "test",
            Identifiers = new Identifiers
            {
                CustomDictionaries = new List<CustomDictionary> { new() { Terms = new List<string> { term } } }
            }
        };

        private static string Part(string type, string content, string headers = "") =>
            $"--B\r\nContent-Type: {type}\r\n{headers}\r\n{content}\r\n";

        private void WriteEml(params string[] parts) => File.WriteAllText(Input,
            "From: MAILER-DAEMON@mx.example.com\r\nTo: a@example.com\r\nSubject: Undeliverable\r\nMIME-Version: 1.0\r\n" +
            "Content-Type: multipart/report; report-type=delivery-status; boundary=B\r\n\r\n" +
            string.Concat(parts) + "--B--\r\n", new UTF8Encoding(false));

        // The output as text, with each part's content decoded, so nothing can hide behind an encoding.
        private string DecodedOutput()
        {
            var text = new StringBuilder(File.ReadAllText(Output));
            using FileStream stream = File.OpenRead(Output);
            var iterator = new MimeIterator(MimeMessage.Load(stream));
            while (iterator.MoveNext())
            {
                if (iterator.Current is MimePart { Content: not null } part)
                {
                    using var content = new MemoryStream();
                    part.Content.DecodeTo(content);
                    text.Append(Encoding.UTF8.GetString(content.ToArray()));
                }
            }
            return text.ToString();
        }

        [Theory]
        [InlineData("message/delivery-status")]
        [InlineData("message/global-delivery-status")]
        [InlineData("message/disposition-notification")]
        [InlineData("message/global-disposition-notification")]
        [InlineData("message/feedback-report")]
        [InlineData("message/tracking-status")]
        [InlineData("message/rfc822-headers")]
        public async Task Report_IsRedacted(string type)
        {
            WriteEml(Part("text/plain", "Could not deliver."), Part(type, DeliveryReport));

            await RedactionService.RedactFileAsync(Input, Output, EmailPolicy(), "ctx");

            string result = DecodedOutput();
            Assert.DoesNotContain(Address, result);
            Assert.Contains("Reporting-MTA: dns; mx.example.com", result); // the rest of the report is kept
            Assert.Contains("Action: failed", result);
            Assert.Contains("unknown user", result);
            Assert.Contains($"Content-Type: {type}", result);
        }

        [Fact]
        public async Task Report_WithLinesThatAreNotFields_IsRedacted()
        {
            WriteEml(Part("message/delivery-status",
                $"not a field {Address}\r\nFinal-Recipient: rfc822; {Address}\r\n\r\n\r\ntrailing text {Address}\r\n"));

            await RedactionService.RedactFileAsync(Input, Output, EmailPolicy(), "ctx");

            Assert.DoesNotContain(Address, DecodedOutput());
        }

        [Fact]
        public async Task Report_InBase64_IsRedacted()
        {
            WriteEml(Part("message/delivery-status", Convert.ToBase64String(Encoding.UTF8.GetBytes(DeliveryReport)),
                "Content-Transfer-Encoding: base64\r\n"));

            await RedactionService.RedactFileAsync(Input, Output, EmailPolicy(), "ctx");

            string result = DecodedOutput();
            Assert.DoesNotContain(Address, result);
            Assert.Contains("Action: failed", result);
        }

        [Fact]
        public async Task Report_MarkedAsAnAttachment_IsRedacted()
        {
            WriteEml(Part("message/delivery-status", DeliveryReport,
                "Content-Disposition: attachment; filename=details.txt\r\n"));

            await RedactionService.RedactFileAsync(Input, Output, EmailPolicy(), "ctx");

            Assert.DoesNotContain(Address, DecodedOutput());
        }

        [Fact]
        public async Task Report_InAForwardedMessage_IsRedacted()
        {
            WriteEml(Part("message/rfc822",
                "Subject: Undeliverable\r\nMIME-Version: 1.0\r\nContent-Type: message/delivery-status\r\n\r\n" + DeliveryReport));

            await RedactionService.RedactFileAsync(Input, Output, EmailPolicy(), "ctx");

            Assert.DoesNotContain(Address, DecodedOutput());
        }

        [Theory]
        [InlineData("=?utf-8?B?Wm/DqyBSb2U=?=")]  // Zoë Roe, encoded as in a header
        [InlineData("Zoë\r\n Roe")]                // split over two lines
        public async Task Report_NameThatIsEncodedOrSplit_IsRedacted(string name)
        {
            WriteEml(Part("message/delivery-status",
                $"Reporting-MTA: dns; mx\r\n\r\nX-Display-Name: {name}\r\nX-Note: café\r\n"));

            await RedactionService.RedactFileAsync(Input, Output, TermPolicy("Zoë Roe"), "ctx");

            string result = DecodedOutput();
            Assert.DoesNotContain("Zo", result);
            Assert.DoesNotContain("Roe", result);
            Assert.DoesNotContain("Wm/DqyBSb2U", result);
            Assert.Contains("X-Note: café", result);
        }

        [Fact]
        public async Task Report_WithNothingToRedact_IsLeftAsItWas()
        {
            const string report = "Reporting-MTA: dns; mx\r\n\r\nX-Display-Name: =?utf-8?B?Wm/DqyBSb2U=?=\r\nX-Long: a\r\n b\r\n";
            WriteEml(Part("message/delivery-status", report));

            await RedactionService.RedactFileAsync(Input, Output, EmailPolicy(), "ctx");

            Assert.Contains(report, File.ReadAllText(Output));
        }

        [Fact]
        public void LeftoverCheck_FindsAnAddressInAReport()
        {
            WriteEml(Part("text/plain", "Could not deliver."), Part("message/delivery-status", DeliveryReport));

            VerificationOutcome result = RedactionVerifier.Verify(Input, TermPolicy(Address), "ctx", new FilterService());

            Assert.Equal(VerificationStatus.ResidualsFound, result.Status);
        }

        [Fact]
        public void SavedSpans_ApplyToTheSameText()
        {
            WriteEml(Part("text/plain", "Could not deliver."), Part("message/delivery-status", DeliveryReport));
            var service = new FilterService();

            List<RedactionSpanEntity> spans = EmailRedactor.Detect(Input, t => service.Filter(EmailPolicy(), "ctx", 0, t));
            EmailRedactor.ApplySpans(Input, Output, spans);

            Assert.DoesNotContain(Address, DecodedOutput());
        }

        // Redactions saved by an earlier version are found by field number, so a report mustn't move the others.
        [Fact]
        public void Report_ComesAfterEveryOtherField()
        {
            WriteEml(Part("text/plain", "Could not deliver."), Part("message/delivery-status", DeliveryReport),
                Part("message/rfc822", "Subject: Original\r\nTo: x@example.com\r\n\r\nHello"));

            List<(string Label, string Text, bool IsBody)> fields = EmailRedactor.ReadFields(Input);

            Assert.Equal(
                new[] { "Subject", "From", "To", "Body (text)", "Forwarded: Subject", "Forwarded: To", "Forwarded: Body (text)", "Delivery report" },
                fields.Select(f => f.Label));
            Assert.True(fields[^1].IsBody); // so its text can be selected in the preview
        }
    }
}
