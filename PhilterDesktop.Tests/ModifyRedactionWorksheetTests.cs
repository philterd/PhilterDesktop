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
using System.Reflection;
using LiteDB;
using Phileas.Services;
using PhilterData;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>Modify Redaction keeps to the worksheet that was redacted, in every version.</summary>
    public sealed class ModifyRedactionWorksheetTests : IDisposable
    {
        private const string Ssn = "123-45-6789", OtherSsn = "987-65-4321";
        private const string SsnPolicy = "{\"identifiers\":{\"ssn\":{}}}";
        private readonly string _dir = Directory.CreateTempSubdirectory("mrf-sheet-").FullName;

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        [Theory]
        [InlineData(false)] // made with New Version now
        [InlineData(true)]  // made before the worksheet was saved
        public async Task NewVersion_RedactsTheSameWorksheet(bool savedWithoutWorksheet)
        {
            string source = Path.Combine(_dir, "in.xlsx");
            SpreadsheetTestHelper.CreateXlsx(source, new[] { new string?[] { "Untouched " + OtherSsn }, new string?[] { "More" } });
            SpreadsheetTestHelper.AppendSheet(source, new[] { new string?[] { "SSN " + Ssn } }, "Second");
            List<RedactionSpanEntity> found = await RedactionService.RedactFileAsync(source, Path.Combine(_dir, "first.xlsx"),
                PolicyLoader.Load(SsnPolicy), "c", new SettingsEntity(), new FilterService(), false, worksheet: "Second");
            Assert.Equal(Ssn, Assert.Single(found).Text);

            var opened = new List<string>();
            string? worksheet = null;
            DpiLayoutTests.Sta(() =>
            {
                using var db = new LiteDatabase(Path.Combine(_dir, "data.db"));
                var policies = new PolicyRepository(db);
                policies.Insert(new PolicyEntity { Name = "Clinic", Json = SsnPolicy });
                var versions = new RedactionVersionRepository(db);
                var spans = new RedactionSpanRepository(db);
                var first = new RedactionVersionEntity
                {
                    DocumentId = ObjectId.NewObjectId(), Version = 1, SourcePath = source, FileType = ".xlsx",
                    Policy = "Clinic", Context = "c", Worksheet = "Second"
                };
                versions.Insert(first);
                found.ForEach(s => s.VersionId = first.Id);
                spans.InsertBulk(found);

                using var form = new ModifyRedactionForm(first.DocumentId, versions, spans, policies)
                {
                    StartPosition = FormStartPosition.Manual,
                    Location = new System.Drawing.Point(-32000, -32000),
                    ShowInTaskbar = false,
                    OpenOutput = opened.Add
                };
                form.Show();
                ((Button)typeof(ModifyRedactionForm).GetField("_newVersion", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!).PerformClick();
                RedactionVersionEntity second = versions.GetForDocument(first.DocumentId)[^1];
                Assert.Equal(2, second.Version);
                worksheet = second.Worksheet;
                if (savedWithoutWorksheet)
                {
                    var selected = (RedactionVersionEntity)typeof(ModifyRedactionForm)
                        .GetField("_selectedVersion", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
                    Assert.Equal(second.Id, selected.Id);
                    selected.Worksheet = string.Empty;
                }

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
                form.Close();
            });

            Assert.Equal("Second", worksheet);
            string text = SpreadsheetTestHelper.AllText(Assert.Single(opened));
            Assert.DoesNotContain(Ssn, text);
            Assert.Contains(OtherSsn, text); // the other worksheet wasn't chosen, so it's left alone
        }

        [Fact]
        public async Task RenamedWorksheet_WritesNothing_AndSaysWhich()
        {
            string source = Path.Combine(_dir, "renamed.xlsx"), output = Path.Combine(_dir, "out.xlsx");
            SpreadsheetTestHelper.CreateXlsx(source, new[] { new string?[] { "SSN " + Ssn } }, "Clients");

            var modify = await Assert.ThrowsAsync<DocumentLoadException>(() => RedactionService.ApplySpansAsync(
                source, output, ".xlsx", false, Array.Empty<RedactionSpanEntity>(), PolicyLoader.Load(SsnPolicy), worksheet: "Sheet1"));
            var redact = await Assert.ThrowsAsync<DocumentLoadException>(() => RedactionService.RedactFileAsync(
                source, output, PolicyLoader.Load(SsnPolicy), "c", new SettingsEntity(), new FilterService(), false, worksheet: "Sheet1"));

            Assert.All(new[] { modify, redact }, e => Assert.Contains("'Sheet1'", UserError.Describe(e, output, writing: true)));
            Assert.False(File.Exists(output));
        }

        [Fact]
        public void WorksheetFor_UsesTheVersionItWasCopiedFrom()
        {
            using var db = new LiteDatabase(new MemoryStream());
            var versions = new RedactionVersionRepository(db);
            RedactionVersionEntity Add(ObjectId document, int number, string worksheet)
            {
                var version = new RedactionVersionEntity { DocumentId = document, Version = number, Worksheet = worksheet };
                versions.Insert(version);
                return version;
            }
            ObjectId one = ObjectId.NewObjectId(), whole = ObjectId.NewObjectId();
            RedactionVersionEntity first = Add(one, 1, "Second"), second = Add(one, 2, ""), third = Add(one, 3, "");
            Assert.All(new[] { first, second, third }, v => Assert.Equal("Second", versions.WorksheetFor(v)));

            Add(whole, 1, "");
            Assert.Equal(string.Empty, versions.WorksheetFor(Add(whole, 2, ""))); // the whole workbook was redacted
        }
    }
}
