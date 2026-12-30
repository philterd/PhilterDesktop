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
    /// Email headers other than Subject, From, To and Cc can hold the same names and addresses. The ones that
    /// stay in the redacted email are redacted, and checked for leftovers, like the rest of it.
    /// </summary>
    public sealed class EmailOtherHeaderTests : IDisposable
    {
        private const string Address = "jane.roe@example.com";

        private readonly string _dir = Directory.CreateTempSubdirectory("philter-headers-").FullName;
        private string Input => Path.Combine(_dir, "in.eml");
        private string Output => Path.Combine(_dir, "out.eml");

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private static PhileasPolicy EmailPolicy() =>
            new() { Name = "test", Identifiers = new Identifiers { EmailAddress = new EmailAddress() } };

        private void WriteEml(string headers, string body = "Hello") =>
            File.WriteAllText(Input, $"Subject: Notes\r\nTo: Bob\r\n{headers}\r\n{body}\r\n");

        private async Task<string> RedactAsync(PhileasPolicy? policy = null, SettingsEntity? settings = null)
        {
            await RedactionService.RedactFileAsync(Input, Output, policy ?? EmailPolicy(), "ctx", settings ?? new SettingsEntity());
            return File.ReadAllText(Output);
        }

        [Theory]
        [InlineData("Delivered-To")]
        [InlineData("Envelope-To")]
        [InlineData("Original-Recipient")]
        [InlineData("Apparently-To")]
        [InlineData("Disposition-Notification-To")]
        [InlineData("Return-Receipt-To")]
        [InlineData("Errors-To")]
        [InlineData("In-Reply-To")]
        [InlineData("References")]
        [InlineData("List-Unsubscribe")]
        [InlineData("Thread-Topic")]
        [InlineData("Comments")]
        [InlineData("Keywords")]
        [InlineData("Some-Vendor-Header")]
        public async Task KeptHeader_IsRedacted(string header)
        {
            WriteEml($"{header}: <{Address}>\r\n");

            string result = await RedactAsync();

            Assert.DoesNotContain(Address, result);
            Assert.Contains(header + ":", result); // redacted, not removed
            Assert.Contains("Subject: Notes", result);
            Assert.Contains("Hello", result);
        }

        [Fact]
        public async Task KeptHeader_InAForwardedMessage_IsRedacted()
        {
            WriteEml("MIME-Version: 1.0\r\nContent-Type: message/rfc822\r\n", $"Subject: Original\r\nDelivered-To: {Address}\r\n\r\nHi");

            Assert.DoesNotContain(Address, await RedactAsync());
        }

        [Fact]
        public async Task RepeatedHeader_IsRedactedEachTime()
        {
            WriteEml($"Delivered-To: {Address}\r\nDelivered-To: {Address}\r\nTo: {Address}\r\nSubject: {Address}\r\n");

            Assert.DoesNotContain(Address, await RedactAsync());
        }

        [Fact]
        public async Task EncodedHeader_IsRedacted()
        {
            WriteEml("Thread-Topic: =?utf-8?B?Wm/DqyBSb2U=?=\r\n"); // Zoë Roe
            var policy = new PhileasPolicy
            {
                Name = "test",
                Identifiers = new Identifiers
                {
                    CustomDictionaries = new List<CustomDictionary> { new() { Terms = new List<string> { "Zoë Roe" } } }
                }
            };

            await RedactAsync(policy);

            using FileStream stream = File.OpenRead(Output);
            Assert.DoesNotContain("Roe", MimeMessage.Load(stream).Headers["Thread-Topic"]);
        }

        // The Date header has its own setting, and a redacted one couldn't be read as a date.
        [Fact]
        public async Task DateHeader_IsKept()
        {
            const string date = "Date: Tue, 01 Apr 2025 10:00:00 +0000";
            WriteEml(date + "\r\nMIME-Version: 1.0\r\n");
            var policy = new PhileasPolicy { Name = "test", Identifiers = new Identifiers { Date = new Date() } };

            string result = await RedactAsync(policy);

            Assert.Contains(date, result);
            Assert.Contains("MIME-Version: 1.0", result, StringComparison.OrdinalIgnoreCase);
        }

        // Turning off a setting that removes headers keeps them exactly as they were.
        [Fact]
        public async Task HeadersTheUserChoseToKeep_AreUnchanged()
        {
            string headers = $"Return-Path: <{Address}>\r\nX-Sender: {Address}\r\nReply-To: {Address}\r\nResent-To: {Address}\r\n";
            WriteEml(headers);

            string result = await RedactAsync(settings: new SettingsEntity { ScrubEmailHeaders = false, RemoveCommonEmailHeaders = false });

            Assert.All(headers.Split("\r\n", StringSplitOptions.RemoveEmptyEntries), h => Assert.Contains(h, result));
        }

        [Fact]
        public void LeftoverCheck_FindsAnAddressInAHeader()
        {
            WriteEml($"Delivered-To: {Address}\r\n");

            VerificationOutcome result = RedactionVerifier.Verify(Input, EmailPolicy(), "ctx", new FilterService());

            Assert.Equal(VerificationStatus.ResidualsFound, result.Status);
        }

        // Redactions saved by an earlier version are found by field number, so these mustn't move the others.
        [Fact]
        public void OtherHeaders_ComeAfterTheOriginalFields()
        {
            WriteEml("Delivered-To: a@example.com\r\nX-Mailer: x\r\nReferences: <1@example.com>\r\n");

            Assert.Equal(new[] { "Subject", "To", "Body (text)", "Delivered-To", "References" },
                EmailRedactor.ReadFields(Input).Select(f => f.Label));
        }
    }
}
