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
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using LiteDB;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Policy.Filters.Strategies;
using Phileas.Services;
using PhilterData;
using PhilterDesktop.PolicyEditing;
using Xunit;
using X = DocumentFormat.OpenXml.Spreadsheet;

namespace PhilterDesktop.Tests
{
    /// <summary>A file is one document: a value gets one random replacement in it, and another file gets its own.</summary>
    public sealed class DocumentReplacementTests : IDisposable
    {
        private const string Ssn = "123-45-6789";
        private static readonly string[] Dates = { "2024-01-10", "2024-02-20", "2024-03-15", "2024-04-25" };
        private readonly string _dir = Directory.CreateTempSubdirectory("one-doc-").FullName;

        public void Dispose() => Directory.Delete(_dir, recursive: true);

        private static Policy RandomSsn(string scope = AbstractFilterStrategy.ReplacementScopeDocument) => new()
        {
            Identifiers = new Identifiers
            {
                Ssn = new Ssn { Strategies = new() { new SsnFilterStrategy { Strategy = AbstractFilterStrategy.RandomReplace, ReplacementScope = scope } } }
            }
        };

        private static Policy RandomShift() => new()
        {
            Identifiers = new Identifiers
            {
                Date = new Date { Strategies = new() { new DateFilterStrategy { Strategy = StrategyCatalog.Shift, ShiftRandom = true } } }
            }
        };

        // A file with each value in a paragraph, cell, or field of its own.
        private string Write(string format, string name, params string[] values)
        {
            string path = Path.Combine(_dir, name + "." + format);
            switch (format)
            {
                case "docx":
                    WordDocs.Create(path, values.Select(v => $"The value is {v} here.").ToArray());
                    break;
                case "csv":
                    File.WriteAllText(path, "id,value\r\n" + string.Concat(values.Select((v, i) => $"{i},{v}\r\n")));
                    break;
                case "eml":
                    // The subject and the body are separate fields.
                    File.WriteAllText(path, "From: a@example.com\r\nTo: b@example.com\r\nSubject: About " + values[0] +
                        "\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n" +
                        string.Join("\r\n\r\n", values.Skip(1).Select(v => $"The value is {v} here.")) + "\r\n");
                    break;
                case "xlsx":
                    using (SpreadsheetDocument doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook))
                    {
                        WorkbookPart book = doc.AddWorkbookPart();
                        WorksheetPart sheet = book.AddNewPart<WorksheetPart>();
                        sheet.Worksheet = new X.Worksheet(new X.SheetData(values.Select((v, i) => new X.Row(new X.Cell
                        {
                            CellReference = "A" + (i + 1),
                            DataType = X.CellValues.InlineString,
                            InlineString = new X.InlineString(new X.Text($"The value is {v} here."))
                        }))));
                        book.Workbook = new X.Workbook(new X.Sheets(new X.Sheet { Id = book.GetIdOfPart(sheet), SheetId = 1, Name = "Sheet1" }));
                    }
                    break;
            }
            return path;
        }

        private async Task<List<RedactionSpanEntity>> Redact(string input, Policy policy, FilterService service) =>
            await RedactionService.RedactFileAsync(input, input + ".out" + Path.GetExtension(input), policy, "ctx", new SettingsEntity(), service);

        private static string[] ReplacementsOf(IEnumerable<RedactionSpanEntity> spans, string text) =>
            spans.Where(s => s.Text == text).Select(s => s.Replacement).ToArray();

        [Theory]
        [InlineData("docx")]
        [InlineData("xlsx")]
        [InlineData("csv")]
        [InlineData("eml")]
        public async Task RepeatedValue_GetsOneReplacementInAFile_AndAnotherInTheNext(string format)
        {
            var service = new FilterService(); // shared, as in the app
            string[] first = ReplacementsOf(await Redact(Write(format, "one", Ssn, Ssn, Ssn), RandomSsn(), service), Ssn);
            string[] second = ReplacementsOf(await Redact(Write(format, "two", Ssn, Ssn, Ssn), RandomSsn(), service), Ssn);

            Assert.Equal(3, first.Length);
            Assert.Single(first.Distinct());
            Assert.NotEqual(Ssn, first[0]);
            Assert.Single(second.Distinct());
            Assert.NotEqual(first[0], second[0]);
        }

        [Theory]
        [InlineData("docx")]
        [InlineData("xlsx")]
        [InlineData("csv")]
        [InlineData("eml")]
        public async Task ConsistentAcrossContexts_KeepsTheReplacementInTheNextFile(string format)
        {
            using var db = new LiteDatabase(new MemoryStream());
            var service = new FilterService(new LiteDbContextService(new ContextEntryRepository(db)));
            Policy Policy() => RandomSsn(AbstractFilterStrategy.ReplacementScopeContext);
            string[] first = ReplacementsOf(await Redact(Write(format, "one", Ssn, Ssn), Policy(), service), Ssn);
            string[] second = ReplacementsOf(await Redact(Write(format, "two", Ssn, Ssn), Policy(), service), Ssn);

            Assert.Equal(4, first.Length + second.Length);
            Assert.Single(first.Concat(second).Distinct());
            Assert.Equal(1, new ContextEntryRepository(db).CountByContext("ctx"));
        }

        // The leftover check reads the output again, where it detects the stand-ins. They aren't originals.
        [Theory]
        [InlineData("docx")]
        [InlineData("xlsx")]
        [InlineData("csv")]
        [InlineData("eml")]
        public async Task LeftoverCheck_WithTheSamePolicy_SavesNothingInTheContext(string format)
        {
            using var db = new LiteDatabase(new MemoryStream());
            var entries = new ContextEntryRepository(db);
            var service = new FilterService(new LiteDbContextService(entries));
            Policy policy = RandomSsn(AbstractFilterStrategy.ReplacementScopeContext);
            string input = Write(format, "one", Ssn, Ssn);
            List<RedactionSpanEntity> spans = await Redact(input, policy, service);
            Assert.Equal(1, entries.CountByContext("ctx"));

            VerificationOutcome outcome = RedactionVerifier.VerifyIfEnabled(new SettingsEntity { VerificationUseBroadPolicy = false },
                input + ".out" + Path.GetExtension(input), policy, "ctx", service, spans, input)!;

            Assert.Equal(VerificationStatus.Clean, outcome.Status);
            Assert.Equal(Ssn, Assert.Single(entries.FindByContext("ctx")).Token);

            // Redacting afterwards saves again.
            await Redact(Write(format, "two", "234-56-7890", Ssn), policy, service);
            Assert.Equal(2, entries.CountByContext("ctx"));
        }

        [Fact]
        public async Task ScopeOff_StoresNothingInTheContext()
        {
            using var db = new LiteDatabase(new MemoryStream());
            await Redact(Write("docx", "one", Ssn, Ssn), RandomSsn(), new FilterService(new LiteDbContextService(new ContextEntryRepository(db))));
            Assert.Equal(0, new ContextEntryRepository(db).CountByContext("ctx"));
        }

        [Theory]
        [InlineData("docx")]
        [InlineData("xlsx")]
        [InlineData("csv")]
        [InlineData("eml")]
        public async Task RandomDateShift_MovesEveryDateInAFileTheSame(string format)
        {
            List<RedactionSpanEntity> spans = await Redact(Write(format, "dates", Dates), RandomShift(), new FilterService());
            double[] moved = Dates.Select(d => (DateTime.Parse(Assert.Single(ReplacementsOf(spans, d))) - DateTime.Parse(d)).TotalDays).ToArray();
            Assert.Single(moved.Distinct());
            Assert.NotEqual(0, moved[0]);
        }

        [Fact]
        public void AfterAFailure_TryingAgainCanSucceed_WithTheSameReplacements()
        {
            // The Word preview keeps its filter, so a failed save must not make the next one fail.
            Policy policy = RandomSsn();
            DocumentFilter document = new FilterService().ForDocument(policy, "ctx");
            string first = document.Complete(filter => filter($"SSN {Ssn}.").FilteredText);

            policy.Identifiers.CustomIdentifiers = new() { new Identifier { Pattern = "(([\\s\\S]?)+)+\\u0001" } };
            Assert.Throws<PatternTimeoutException>(() => document.Complete(filter =>
            {
                try { return filter($"SSN {Ssn}.").FilteredText; }
                catch (PatternTimeoutException) { return "kept"; } // as the engine does for a file inside another one
            }));

            policy.Identifiers.CustomIdentifiers = null;
            Assert.Equal(first, document.Complete(filter => filter($"SSN {Ssn}.").FilteredText));
        }

        [Fact]
        public void TextInWindows_GetsOneReplacement()
        {
            string input = Path.Combine(_dir, "long.txt"), output = Path.Combine(_dir, "long-out.txt");
            File.WriteAllText(input, string.Concat(Enumerable.Repeat($"The number is {Ssn} on this line of text. ", 12)));
            var spans = TextStreamRedactor.Redact(input, output, new FilterService().ForDocument(RandomSsn(), "ctx").Filter, new UTF8Encoding(false),
                chunkChars: 60, overlapChars: 40);

            Assert.Equal(12, spans.Count);
            string replacement = Assert.Single(spans.Select(s => s.Replacement).Distinct())!;
            Assert.Equal(12, Regex.Matches(File.ReadAllText(output), Regex.Escape(replacement)).Count);
        }

        // ---- Word shapes and charts, which are filtered again when a copy is written -------------------------

        private string WithChart()
        {
            string path = Path.Combine(_dir, "chart.docx");
            WordDocs.CreateWithChart(path, WordDocs.AParagraph($"Chart of {Ssn} here"), $"The value is {Ssn} here.");
            return path;
        }

        private static object? Field(object form, string name) => form.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form);

        // Opens a preview and waits for its detection.
        private void Preview(Func<PolicyRepository, ContextRepository, Form> create, Policy policy, Action<Form> test) => DpiLayoutTests.Sta(() =>
        {
            using var db = new LiteDatabase(new MemoryStream());
            var policies = new PolicyRepository(db);
            var contexts = new ContextRepository(db);
            policies.Insert(new PolicyEntity { Name = "default", Json = PolicySerializer.SerializeToJson(policy) });
            contexts.Insert(new ContextEntity { Name = "default" });
            using Form form = create(policies, contexts);
            Task closing = CloseMessageBoxes(out CancellationTokenSource stop);
            SynchronizationContext.SetSynchronizationContext(null);
            form.GetType().GetMethod(form.GetType().Name + "_Load", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, new object[] { form, EventArgs.Empty });
            Assert.True(SpinWait.SpinUntil(() => !(bool)Field(form, "_busy")!, 30000));
            stop.Cancel();
            closing.Wait();
            test(form);
        });

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr FindWindow(string cls, string title);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

        // Closes this process's "Redaction failed" message, which the preview waits on.
        private static Task CloseMessageBoxes(out CancellationTokenSource stop)
        {
            var source = stop = new CancellationTokenSource();
            return Task.Run(() =>
            {
                while (!source.IsCancellationRequested)
                {
                    foreach (string title in new[] { "Redact (Preview)", "Redact Email (Preview)" })
                    {
                        IntPtr box = FindWindow("#32770", title);
                        if (box != IntPtr.Zero && GetWindowThreadProcessId(box, out uint process) != 0 && process == Environment.ProcessId)
                        {
                            PostMessage(box, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
                        }
                    }
                    Thread.Sleep(50);
                }
            });
        }

        [Fact]
        public async Task WordPreview_AndThenModify_GiveAChartTheParagraphsReplacement()
        {
            string input = WithChart(), saved = Path.Combine(_dir, "saved.docx"), modified = Path.Combine(_dir, "modified.docx");
            List<RedactionSpanEntity> spans = new();
            Preview((policies, contexts) => new WordRedactionPreviewForm(input, policies, contexts, new SettingsEntity()), RandomSsn(), form =>
            {
                spans = (List<RedactionSpanEntity>)Field(form, "_spans")!;
                ((WordRedactionPreviewForm)form).WriteRedacted(saved);
            });
            string replacement = Assert.Single(ReplacementsOf(spans, Ssn).Distinct());
            Assert.Contains(replacement, WordDocs.AllBodyText(saved));
            Assert.Contains(replacement, WordDocs.AllDrawingText(saved));

            await RedactionService.ApplySpansAsync(input, modified, ".docx", false, spans, RandomSsn());
            Assert.Contains(replacement, WordDocs.AllBodyText(modified));
            Assert.Contains(replacement, WordDocs.AllDrawingText(modified));
        }

        [Fact]
        public async Task Modify_KeepsAChartsSavedReplacement()
        {
            string input = WithChart(), modified = Path.Combine(_dir, "modified.docx");
            List<RedactionSpanEntity> spans = await Redact(input, RandomSsn(), new FilterService());
            string replacement = Assert.Single(ReplacementsOf(spans, Ssn).Distinct());
            await RedactionService.ApplySpansAsync(input, modified, ".docx", false, spans, RandomSsn());
            Assert.Contains(replacement, WordDocs.AllDrawingText(modified));
        }

        [Theory]
        [InlineData("txt")]
        [InlineData("docx")]
        [InlineData("eml")]
        public void Preview_CantBeSavedAfterItsRedactionFailed(string format)
        {
            string input = format == "txt" ? Path.Combine(_dir, "in.txt") : Write(format, "in", Ssn, Ssn);
            if (format == "txt")
            {
                File.WriteAllText(input, $"The value is {Ssn} here.");
            }
            Form Create(PolicyRepository policies, ContextRepository contexts) => format switch
            {
                "txt" => new TextRedactionPreviewForm(input, policies, contexts, new SettingsEntity()),
                "docx" => new WordRedactionPreviewForm(input, policies, contexts, new SettingsEntity()),
                _ => new EmailRedactionPreviewForm(input, policies, contexts, new SettingsEntity())
            };
            Policy slow = RandomSsn();
            slow.Identifiers.CustomIdentifiers = new() { new Identifier { Pattern = "(([\\s\\S]?)+)+\\u0001", Classification = "slow" } };

            Preview(Create, slow, form => Assert.False(((Button)Field(form, "_save")!).Enabled));
            Preview(Create, RandomSsn(), form => Assert.True(((Button)Field(form, "_save")!).Enabled));
        }
    }
}
