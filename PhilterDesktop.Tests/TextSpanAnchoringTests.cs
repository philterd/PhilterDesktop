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
using System.Runtime.ExceptionServices;
using LiteDB;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using PhilterData;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop.Tests
{
    /// <summary>
    /// Saved plain-text and CSV spans are checked against the source before Modify Redaction re-applies
    /// them, so a source edited after it was redacted is refused instead of getting replacements on the
    /// wrong characters while its values stay readable.
    /// </summary>
    public sealed class TextSpanAnchoringTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsa-" + Guid.NewGuid().ToString("N"));

        public TextSpanAnchoringTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        private string File(string name) => Path.Combine(_dir, name);

        private string Write(string name, string content)
        {
            System.IO.File.WriteAllText(File(name), content);
            return File(name);
        }

        private static PhileasPolicy EmailSsnPolicy() => new()
        {
            Name = "p",
            Identifiers = new Identifiers { EmailAddress = new EmailAddress(), Ssn = new Ssn() }
        };

        private static RedactionSpanEntity Span(int start, int end, string text, bool userAdded = false) => new()
        {
            ParagraphIndex = -1, CharacterStart = start, CharacterEnd = end, Text = text, UserAdded = userAdded, Replacement = "[R]"
        };

        // --- LinesUp ---------------------------------------------------------------------------------

        [Theory]
        [InlineData(8, 24, "jane@example.com", true)]   // still at its text
        [InlineData(7, 23, "jane@example.com", false)]  // offsets moved
        [InlineData(8, 24, "john@example.com", false)]  // different value at the offsets
        [InlineData(8, 20, "jane@example.com", false)]  // length differs from the saved text
        [InlineData(8, 24, "", true)]                   // no saved text: bounds only
        [InlineData(30, 99, "", false)]                 // past the end
        [InlineData(-1, 4, "", false)]
        [InlineData(5, 5, "", false)]                   // empty range
        public void LinesUp_ChecksBoundsAndSavedText(int start, int end, string text, bool expected) =>
            Assert.Equal(expected, TextSpanAnchoring.LinesUp("Contact jane@example.com today.", Span(start, end, text)));

        [Theory]
        [InlineData(8, 12, "jane")]
        [InlineData(0, 99, "")]
        [InlineData(4, 4, "")]
        public void Slice_ReturnsTheCoveredText_OrEmpty(int start, int stop, string expected) =>
            Assert.Equal(expected, TextSpanAnchoring.Slice("Contact jane@example.com", start, stop));

        [Fact]
        public void Slice_WithoutText_IsEmpty() => Assert.Equal(string.Empty, TextSpanAnchoring.Slice(null, 0, 1));

        // --- Plain text through RedactionService (Modify Redaction's path) ---------------------------

        [Fact]
        public async Task Text_EditedSource_ThrowsBeforeWritingAnything()
        {
            // Without the check, a line added above shifts every saved span: the output became
            // "Case 229{{{REDACTED-email-address}}} jane@{{{REDACTED-ssn}}}, SSN 123-45-6789."
            string input = Write("notes.txt", "Contact jane@example.com, SSN 123-45-6789.\r\n");
            List<RedactionSpanEntity> spans = await RedactionService.RedactFileAsync(input, File("v1.txt"), EmailSsnPolicy(), "ctx");
            Write("notes.txt", "Case 2291 notes\r\nContact jane@example.com, SSN 123-45-6789.\r\n");

            StaleRedactionSpansException ex = await Assert.ThrowsAsync<StaleRedactionSpansException>(() =>
                RedactionService.ApplySpansAsync(input, File("v2.txt"), ".txt", highlight: false, spans));

            Assert.False(System.IO.File.Exists(File("v2.txt")));
            Assert.Equal(new[] { "jane@example.com", "123-45-6789" }, ex.Unmatched.Select(s => s.Text));
        }

        [Fact]
        public async Task Text_ShorterSource_RefusesASpanAddedByPositionPastTheEnd()
        {
            // An added span has no saved text, so it was silently dropped when the file got shorter.
            string input = Write("notes.txt", "Short now.");

            await Assert.ThrowsAsync<StaleRedactionSpansException>(() =>
                RedactionService.ApplySpansAsync(input, File("v2.txt"), ".txt", highlight: false,
                    new[] { Span(20, 26, string.Empty, userAdded: true) }));
            Assert.False(System.IO.File.Exists(File("v2.txt")));
        }

        [Fact]
        public async Task Text_UnchangedSource_ReappliesToTheSameOutput()
        {
            // The default policy over mixed line endings and non-ASCII text, so a span the engine reports
            // must line up with the text the re-apply path reads.
            string input = Write("in.txt",
                "Patient: José Núñez\r\nEmail jose.nunez@example.com, phone (555) 123-4567.\n" +
                "SSN 123-45-6789\rCard 4111 1111 1111 1111, IP 192.168.10.20, visited 2024-03-15.\r\n");
            PhileasPolicy policy = PolicySerializer.DeserializeFromJson(DefaultPolicy.Json());
            List<RedactionSpanEntity> spans = await RedactionService.RedactFileAsync(input, File("v1.txt"), policy, "ctx");
            Assert.True(spans.Count >= 4);

            await RedactionService.ApplySpansAsync(input, File("v2.txt"), ".txt", highlight: false, spans);

            Assert.Equal(System.IO.File.ReadAllText(File("v1.txt")), System.IO.File.ReadAllText(File("v2.txt")));
        }

        // --- CSV through RedactionService --------------------------------------------------------------

        [Fact]
        public async Task Csv_RowAddedAbove_ThrowsBeforeWritingAnything()
        {
            // Without the check, Jane's email and SSN were left readable, and Bob's SSN got Jane's
            // replacement because it now sits at her field's ordinal.
            string input = Write("people.csv", "name,email,ssn\r\nJane,jane@example.com,123-45-6789\r\n");
            List<RedactionSpanEntity> spans = await RedactionService.RedactFileAsync(input, File("v1.csv"), EmailSsnPolicy(), "ctx");
            Write("people.csv", "name,email,ssn\r\nBob,bob@example.com,987-65-4320\r\nJane,jane@example.com,123-45-6789\r\n");

            StaleRedactionSpansException ex = await Assert.ThrowsAsync<StaleRedactionSpansException>(() =>
                RedactionService.ApplySpansAsync(input, File("v2.csv"), ".csv", highlight: false, spans));

            Assert.False(System.IO.File.Exists(File("v2.csv")));
            Assert.Equal(new[] { "jane@example.com", "123-45-6789" }, ex.Unmatched.Select(s => s.Text));
        }

        [Fact]
        public async Task Csv_RowRemoved_RefusesSpansForFieldsTheFileNoLongerHas()
        {
            string input = Write("people.csv", "name,email\r\nJane,jane@example.com\r\nBob,bob@example.com\r\n");
            List<RedactionSpanEntity> spans = await RedactionService.RedactFileAsync(input, File("v1.csv"), EmailSsnPolicy(), "ctx");
            Write("people.csv", "name,email\r\nJane,jane@example.com\r\n");

            StaleRedactionSpansException ex = await Assert.ThrowsAsync<StaleRedactionSpansException>(() =>
                RedactionService.ApplySpansAsync(input, File("v2.csv"), ".csv", highlight: false, spans));

            Assert.Equal("bob@example.com", Assert.Single(ex.Unmatched).Text);
            Assert.False(System.IO.File.Exists(File("v2.csv")));
        }

        [Fact]
        public async Task Csv_UnchangedSource_ReappliesToTheSameOutput()
        {
            string input = Path.Combine(AppContext.BaseDirectory, "test-documents", "test1.csv");
            PhileasPolicy policy = PolicySerializer.DeserializeFromJson(DefaultPolicy.Json());
            List<RedactionSpanEntity> spans = await RedactionService.RedactFileAsync(input, File("v1.csv"), policy, "ctx",
                fullyRedactedColumns: new[] { 1 });
            Assert.NotEmpty(spans);

            await RedactionService.ApplySpansAsync(input, File("v2.csv"), ".csv", highlight: false, spans);

            Assert.Equal(System.IO.File.ReadAllText(File("v1.csv")), System.IO.File.ReadAllText(File("v2.csv")));
        }

        // --- Spans saved to the database, which trims strings ------------------------------------------

        [Fact]
        public async Task Csv_ValueWithSurroundingSpace_ReappliesAfterBeingSaved()
        {
            string input = Write("people.csv", "name, ssn\r\nJane, 123-45-6789 \r\n");
            List<RedactionSpanEntity> spans = SaveAndLoad(await RedactionService.RedactFileAsync(
                input, File("v1.csv"), EmailSsnPolicy(), "ctx", fullyRedactedColumns: new[] { 2 }));
            Assert.Equal("123-45-6789", Assert.Single(spans).Text); // trimmed

            await RedactionService.ApplySpansAsync(input, File("v2.csv"), ".csv", highlight: false, spans);

            Assert.Equal(System.IO.File.ReadAllText(File("v1.csv")), System.IO.File.ReadAllText(File("v2.csv")));
        }

        [Fact]
        public async Task Text_SelectionWithSurroundingSpace_ReappliesAfterBeingSaved()
        {
            const string text = "Hi John Smith \r\nbye";
            string input = Write("notes.txt", text);

            await RedactionService.ApplySpansAsync(input, File("v2.txt"), ".txt", highlight: false,
                SaveAndLoad(new[] { ManualRedaction.FromSelection(text, 2, 14)! }));

            Assert.DoesNotContain("John Smith", System.IO.File.ReadAllText(File("v2.txt")));
        }

        // --- Editing a hand-added redaction ------------------------------------------------------------

        [Fact]
        public void Edit_ReplacementOnly_KeepsTheSavedText_SoAChangedSourceIsStillRefused() => OnSta(() =>
        {
            const string changed = "Case 2291 notes\r\nContact John Smith.";
            RedactionSpanEntity span = Span(8, 18, "John Smith", userAdded: true);
            using var dlg = new SpanEditForm("Edit", SpanPositionKind.TextOffset, span, positionEditable: true, maxOffset: changed.Length);
            SetField(dlg, "_replacement", "[NAME]");

            ModifyRedactionForm.ApplyEdit(span, SpanPositionKind.TextOffset, dlg, positionEditable: true, null, changed);

            Assert.Equal("[NAME]", span.Replacement);
            Assert.Equal("John Smith", span.Text);
            Assert.False(TextSpanAnchoring.LinesUp(changed, span));
        });

        [Fact]
        public void Edit_ReplacementOnly_WhenTheSourceGotShorter_KeepsThePosition() => OnSta(() =>
        {
            // The dialog caps the offsets it shows at the text's length; that isn't the user moving the span.
            RedactionSpanEntity span = Span(8, 18, "John Smith", userAdded: true);
            using var dlg = new SpanEditForm("Edit", SpanPositionKind.TextOffset, span, positionEditable: true, maxOffset: 12);

            ModifyRedactionForm.ApplyEdit(span, SpanPositionKind.TextOffset, dlg, positionEditable: true, null, "Contact John");

            Assert.Equal((8, 18, "John Smith"), (span.CharacterStart, span.CharacterEnd, span.Text));
        });

        [Fact]
        public void Edit_MovedPosition_RecordsTheTextItNowCovers() => OnSta(() =>
        {
            const string text = "Contact John Smith.";
            RedactionSpanEntity span = Span(8, 12, "John", userAdded: true);
            using var dlg = new SpanEditForm("Edit", SpanPositionKind.TextOffset, span, positionEditable: true, maxOffset: text.Length);
            SetField(dlg, "_stop", 18);

            ModifyRedactionForm.ApplyEdit(span, SpanPositionKind.TextOffset, dlg, positionEditable: true, null, text);

            Assert.Equal((8, 18, "John Smith"), (span.CharacterStart, span.CharacterEnd, span.Text));
        });

        // --- Positions edited in 1.4.0 or earlier, which left the old text behind ------------------------

        [Fact]
        public async Task OldEditedPosition_CanBeConfirmed_ThenReapplies()
        {
            const string text = "Contact John Smith.";
            string input = Write("notes.txt", text);
            RedactionSpanEntity span = Span(8, 18, "John", userAdded: true);
            await Assert.ThrowsAsync<StaleRedactionSpansException>(() =>
                RedactionService.ApplySpansAsync(input, File("v2.txt"), ".txt", highlight: false, new[] { span }));

            var confirmable = ModifyRedactionForm.ConfirmableSpans(text, new[] { span });

            Assert.Contains("Characters 8-18: \"John Smith\"", ModifyRedactionForm.ConfirmSpansMessage(confirmable));
            Assert.Equal("John", span.Text); // unchanged until the user agrees
            await RedactionService.ApplySpansAsync(input, File("v2.txt"), ".txt", highlight: false,
                new[] { Assert.Single(confirmable).Confirmed });
            Assert.Equal("Contact [R].", System.IO.File.ReadAllText(File("v2.txt")));
        }

        [Fact]
        public void ConfirmableSpans_IsEmpty_WhenTheDocumentChangedOrCannotBeRead()
        {
            const string text = "Contact John Smith.";
            RedactionSpanEntity old = Span(8, 18, "John", userAdded: true);

            Assert.Empty(ModifyRedactionForm.ConfirmableSpans(null, new[] { old }));
            Assert.Empty(ModifyRedactionForm.ConfirmableSpans(text, new[] { Span(8, 18, "Jane Jones", userAdded: true) }));
            Assert.Empty(ModifyRedactionForm.ConfirmableSpans(text, new[] { Span(8, 18, "John") })); // detected, never edited
            Assert.Empty(ModifyRedactionForm.ConfirmableSpans(text, new[] { Span(8, 99, "John", userAdded: true) }));
            Assert.Empty(ModifyRedactionForm.ConfirmableSpans(text, new[] { old, Span(0, 4, "Jane") })); // one is really stale
        }

        private static List<RedactionSpanEntity> SaveAndLoad(IEnumerable<RedactionSpanEntity> spans)
        {
            using var db = new LiteDatabase(new MemoryStream());
            var repository = new RedactionSpanRepository(db);
            foreach (RedactionSpanEntity span in spans)
            {
                repository.Insert(span);
            }
            return repository.GetAll().ToList();
        }

        private static void SetField(SpanEditForm form, string name, object value)
        {
            object control = typeof(SpanEditForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
            if (control is NumericUpDown number)
            {
                number.Value = Convert.ToDecimal(value);
            }
            else
            {
                ((Control)control).Text = (string)value;
            }
        }

        private static void OnSta(Action body)
        {
            ExceptionDispatchInfo? captured = null;
            var thread = new Thread(() =>
            {
                try { body(); }
                catch (Exception ex) { captured = ExceptionDispatchInfo.Capture(ex); }
            })
            { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            captured?.Throw();
        }

        // --- Modify Redaction's message --------------------------------------------------------------

        [Fact]
        public void StaleSpansMessage_ShowsTheSavedText_OrPosition_ForSpansWithoutAParagraph()
        {
            var ex = new StaleRedactionSpansException(new List<RedactionSpanEntity>
            {
                Span(8, 24, "jane@example.com"),
                Span(3, 7, string.Empty, userAdded: true)
            });

            string message = ModifyRedactionForm.StaleSpansMessage(ex);

            Assert.StartsWith("2 saved redactions no longer match the original document.", message);
            Assert.Contains("  \"jane@example.com\"", message);
            Assert.Contains("  Characters 3-7", message);
            Assert.DoesNotContain("Paragraph", message);
        }
    }
}
