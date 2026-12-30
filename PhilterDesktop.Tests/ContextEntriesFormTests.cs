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
using System.Drawing;
using System.Runtime.ExceptionServices;
using LiteDB;
using PhilterData;
using Xunit;

namespace PhilterDesktop.Tests
{
    /// <summary>The window that lists a context's original values and their replacements, opened from Contexts.</summary>
    public sealed class ContextEntriesFormTests
    {
        private static readonly (string, string)[] Case =
        {
            ("Jane Doe", "Mary Smith"), ("adam@example.com", "zed@fake.com"), ("Bob Jones", "jane Brown")
        };

        private static void WithForm((string Token, string Replacement)[] entries, Action<Form, ListView, TextBox> test) => WithDb(db =>
        {
            var repository = new ContextEntryRepository(db);
            foreach ((string token, string replacement) in entries)
            {
                repository.UpsertEntry("Case", token, replacement);
            }
            repository.UpsertEntry("Other", "Not in this context", "Hidden");
            using var form = new ContextEntriesForm(repository, "Case");
            Show(form);
            test(form, Find<ListView>(form), Find<TextBox>(form));
        });

        [Fact]
        public void ListsOnlyTheSelectedContext_SortedByOriginalValue() => WithForm(Case, (form, list, _) =>
        {
            Assert.Contains("Case", form.Text);
            Assert.Contains(Labels(form), l => l.Contains("in the context \"Case\""));
            Assert.Equal(new[] { "adam@example.com=zed@fake.com", "Bob Jones=jane Brown", "Jane Doe=Mary Smith" }, Rows(list));
            Assert.Contains("Showing 3 of 3 entries", Labels(form));
            Assert.False(list.LabelEdit);
        });

        [Fact]
        public void Filter_MatchesEitherValue_IgnoringCase_AndClearingShowsAll() => WithForm(Case, (form, list, filter) =>
        {
            filter.Text = "JANE";
            Assert.Equal(new[] { "Bob Jones=jane Brown", "Jane Doe=Mary Smith" }, Rows(list)); // a replacement, then an original
            Assert.Contains("Showing 2 of 3 entries", Labels(form));

            filter.Text = string.Empty;
            Assert.Equal(3, Rows(list).Length);
            Assert.Contains("Showing 3 of 3 entries", Labels(form));
        });

        [Fact]
        public void ColumnHeaders_Sort_AndASecondClickReverses() => WithForm(Case, (_, list, filter) =>
        {
            Assert.Equal(ColumnHeaderStyle.Clickable, list.HeaderStyle);
            Click(list, 1);
            Assert.Equal(new[] { "Bob Jones=jane Brown", "Jane Doe=Mary Smith", "adam@example.com=zed@fake.com" }, Rows(list));
            Click(list, 1);
            Assert.Equal("adam@example.com=zed@fake.com", Rows(list)[0]);
            Assert.Equal(new[] { "Original value", "Replacement value  ▼" }, list.Columns.Cast<ColumnHeader>().Select(c => c.Text));

            filter.Text = "jane"; // filtering keeps the order
            Assert.Equal(new[] { "Jane Doe=Mary Smith", "Bob Jones=jane Brown" }, Rows(list));
            Click(list, 0);
            Assert.Equal(new[] { "Bob Jones=jane Brown", "Jane Doe=Mary Smith" }, Rows(list));
        });

        [Fact]
        public void EmptyContext_AndAFilterWithNoMatches_SayDifferentThings()
        {
            string empty = string.Empty, noMatch = string.Empty;
            WithForm(Array.Empty<(string, string)>(), (form, list, _) =>
            {
                Assert.False(list.Visible);
                empty = EmptyMessage(form);
                Assert.Contains("Showing 0 of 0 entries", Labels(form));
            });
            WithForm(Case, (form, list, filter) =>
            {
                filter.Text = "nobody";
                Assert.False(list.Visible);
                noMatch = EmptyMessage(form);
                filter.Text = "Bob";
                Assert.True(list.Visible);
                Assert.Equal(new[] { "Bob Jones=jane Brown" }, Rows(list));
            });
            Assert.Contains("Replace consistently across document contexts", empty);
            Assert.Equal("No entries match the filter.", noMatch);
        }

        // A name can span two lines in a document. It's found by the text that the list shows for it.
        [Fact]
        public void ValueAcrossLines_IsShownAndFilteredOnOneLine() => WithForm(new[] { ("Jane\r\n  Doe", "Mary\nSmith") }, (_, list, filter) =>
        {
            Assert.Equal(new[] { "Jane Doe=Mary Smith" }, Rows(list));
            foreach (string text in new[] { "jane doe", "mary smith", "Jane  Doe" })
            {
                filter.Text = text;
                Assert.Equal(new[] { "Jane Doe=Mary Smith" }, Rows(list));
            }
            Assert.Equal(0, list.FindItemWithText("Jane D", false, 0, true)?.Index);
        });

        // The database reads an empty value back as null.
        [Fact]
        public void EmptyReplacement_IsListedAsBlank() => WithForm(new[] { ("Jane Doe", ""), ("Bob Jones", "Ann Lee") }, (_, list, filter) =>
        {
            Click(list, 1);
            Assert.Equal(new[] { "Jane Doe=", "Bob Jones=Ann Lee" }, Rows(list));
            filter.Text = "ann";
            Assert.Equal(new[] { "Bob Jones=Ann Lee" }, Rows(list));
        });

        [Fact]
        public void Escape_ClearsTheFilter_ThenCloses() => WithForm(Case, (form, list, filter) =>
        {
            filter.Text = "Bob";
            filter.Focus();
            Escape(form);
            Assert.Equal(string.Empty, filter.Text);
            Assert.Equal(DialogResult.None, form.DialogResult);
            Escape(form);
            Assert.Equal(DialogResult.OK, form.DialogResult); // closes it when it's open as a dialog
        });

        [Fact]
        public void TypingInTheList_FindsTheNextOriginalValue() => WithForm(Case, (_, list, _) =>
        {
            Assert.Equal(2, list.FindItemWithText("jane", false, 0, true)?.Index);
            Assert.Null(list.FindItemWithText("nobody", false, 0, true));
        });

        [Fact]
        public void Controls_HaveAccessibleNames_AndTheFilterComesFirst() => WithForm(Case, (form, list, filter) =>
        {
            Assert.False(string.IsNullOrEmpty(filter.AccessibleName));
            Assert.False(string.IsNullOrEmpty(list.AccessibleName));
            Assert.Equal("&Close", Find<Button>(form).Text);
            var order = new List<Control>();
            for (Control? c = form.GetNextControl(null, true); c is not null; c = form.GetNextControl(c, true))
            {
                if (c is TextBox or ListView or Button) { order.Add(c); }
            }
            Assert.Equal(new Control[] { filter, list, Find<Button>(form) }, order);
        });

        // A shorter result must not leave the list scrolled past its end, which makes a virtual list throw.
        [Fact]
        public void FiftyThousandEntries_OpenSortAndFilterQuickly() => WithDb(db =>
        {
            const int count = 50_000;
            var repository = new ContextEntryRepository(db);
            repository.InsertBulk(Enumerable.Range(0, count).Select(i => new ContextEntryEntity
            {
                Context = "Case", Token = $"Person {i:D5}", Replacement = $"Stand-in {i * 7919L % count:D5}"
            }));

            var time = Stopwatch.StartNew();
            using var form = new ContextEntriesForm(repository, "Case");
            Show(form);
            TimeSpan open = time.Elapsed;
            ListView list = Find<ListView>(form);
            TextBox filter = Find<TextBox>(form);
            Assert.Equal(count, list.VirtualListSize);
            list.SelectedIndices.Add(count - 1);
            list.EnsureVisible(count - 1);
            Application.DoEvents();

            time.Restart();
            filter.Text = "Person 4999";
            Application.DoEvents();
            TimeSpan filtering = time.Elapsed;
            Assert.Equal(10, list.VirtualListSize);
            Assert.Empty(list.SelectedIndices);
            Assert.Equal("Person 49990", list.Items[0].Text);

            // Far above what it takes (about 0.4 s and 0.02 s), so a busy build machine doesn't fail it.
            Assert.True(open < TimeSpan.FromSeconds(5), $"opening took {open}");
            Assert.True(filtering < TimeSpan.FromSeconds(1), $"filtering took {filtering}");
        });

        [Fact]
        public void ContextsWindow_EnablesTheButton_OnlyWithASelection() => WithDb(db =>
        {
            var contexts = new ContextRepository(db);
            contexts.Insert(new ContextEntity { Name = "Case" });
            using var form = new Contexts(contexts, new ContextEntryRepository(db));
            Show(form);
            Button view = Descendants(form).OfType<Button>().Single(b => b.Text == "&View Entries");
            ListView list = Find<ListView>(form);

            Assert.False(view.Enabled);
            list.Items[0].Selected = true;
            Assert.True(view.Enabled);

            // Clicking it opens the selected context. The timer closes the window once it's open.
            string? opened = null;
            using var timer = new System.Windows.Forms.Timer { Interval = 50 };
            timer.Tick += (_, _) =>
            {
                if (Application.OpenForms.OfType<ContextEntriesForm>().FirstOrDefault() is { } entries && !entries.InvokeRequired)
                {
                    opened = entries.Text;
                    entries.Close();
                }
            };
            timer.Start();
            view.PerformClick();
            Assert.Equal("Context Entries — Case", opened);

            list.Items[0].Selected = false;
            Assert.False(view.Enabled);
        });

        [Theory]
        [InlineData("&Delete", 2, "Are you sure you want to delete the context 'Case'?\n\nThis will also delete its 2 saved replacements.")]
        [InlineData("&Delete", 1, "Are you sure you want to delete the context 'Case'?\n\nThis will also delete its 1 saved replacement.")]
        [InlineData("&Delete", 0, "Are you sure you want to delete the context 'Case'?")]
        [InlineData("&Empty", 2, "Are you sure you want to empty the context 'Case'?\n\nThis will delete 2 entries.")]
        public void DeleteAndEmpty_AskFirst_AndNoKeepsEverything(string button, int count, string expected) => WithDb(db =>
        {
            var contexts = new ContextRepository(db);
            contexts.Insert(new ContextEntity { Name = "Case" });
            var entries = new ContextEntryRepository(db);
            for (int i = 0; i < count; i++) { entries.UpsertEntry("Case", $"value {i}", "x"); }
            var asked = new List<string>();
            using var form = new Contexts(contexts, entries) { Confirm = (question, _) => { asked.Add(question); return false; } };
            Show(form);
            Find<ListView>(form).Items[0].Selected = true;

            Descendants(form).OfType<Button>().Single(b => b.Text == button).PerformClick();

            Assert.Equal(new[] { expected }, asked);
            Assert.NotNull(contexts.FindByName("Case"));
            Assert.Equal(count, entries.CountByContext("Case"));
        });

        private static string[] Rows(ListView list) =>
            Enumerable.Range(0, list.VirtualListSize).Select(i => $"{list.Items[i].Text}={list.Items[i].SubItems[1].Text}").ToArray();

        private static string EmptyMessage(Form form) =>
            Descendants(form).OfType<Label>().Single(l => l.Visible && l.TextAlign == ContentAlignment.MiddleCenter).Text;

        private static List<string> Labels(Form form) => Descendants(form).OfType<Label>().Where(l => l.Visible).Select(l => l.Text).ToList();

        private static T Find<T>(Form form) where T : Control => Descendants(form).OfType<T>().First();

        private static IEnumerable<Control> Descendants(Control parent) =>
            parent.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));

        private static void Click(ListView list, int column) => Call(list, "OnColumnClick", new ColumnClickEventArgs(column));

        private static void Escape(Form form)
        {
            Call(form, "ProcessDialogKey", Keys.Escape);
            Application.DoEvents();
        }

        private static void Call(Control control, string method, object argument) =>
            control.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(control, new[] { argument });

        private static void Show(Form form)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-32000, -32000);
            form.Show();
            Application.DoEvents();
        }

        private static void WithDb(Action<LiteDatabase> test)
        {
            ExceptionDispatchInfo? captured = null;
            var thread = new Thread(() =>
            {
                string path = Path.Combine(Path.GetTempPath(), "entries-" + Guid.NewGuid().ToString("N") + ".db");
                try
                {
                    using var db = new LiteDatabase(path);
                    test(db);
                }
                catch (Exception ex) { captured = ExceptionDispatchInfo.Capture(ex); }
                finally { try { File.Delete(path); } catch { /* best effort */ } }
            })
            { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            captured?.Throw();
        }
    }
}
