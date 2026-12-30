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

using System.Text.RegularExpressions;
using PhilterData;

namespace PhilterDesktop
{
    /// <summary>
    /// A read-only list of the original values saved in a context and their replacements, with a filter box.
    /// The list is virtual (it holds no items of its own), so it stays quick on contexts with many entries. It
    /// shows original sensitive values, so nothing here may be logged or written to a file.
    /// </summary>
    public sealed class ContextEntriesForm : Form
    {
        internal const string WhatIsSaved =
            "Only replacements made with \"Replace consistently across document contexts\" ticked are saved in a context.";

        private static readonly string[] ColumnNames = { "Original value", "Replacement value" };

        private readonly TextBox _filter = new()
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Original or replacement value…",
            AccessibleName = "Filter the entries",
            Margin = new Padding(0)
        };
        private readonly ListView _list = new()
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            VirtualMode = true,
            MultiSelect = false,
            AccessibleName = "Context entries"
        };
        private readonly Label _empty = new()
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Padding = new Padding(24),
            UseMnemonic = false,
            Visible = false
        };
        private readonly Label _count = new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
        private readonly Button _close = new() { Text = "&Close", DialogResult = DialogResult.OK, Size = new Size(110, 34), Anchor = AnchorStyles.Right, Margin = new Padding(0) };

        // The values as the list shows them, so that filtering and sorting go by what the user sees.
        private sealed record Entry(string Original, string Replacement);

        private readonly List<Entry> _all;            // sorted
        private List<Entry> _shown = new();           // the ones that match the filter, in the same order
        private int _sortColumn;
        private bool _descending;

        /// <summary>An empty window (for the designer and smoke tests).</summary>
        public ContextEntriesForm() : this(string.Empty, Array.Empty<ContextEntryEntity>())
        {
        }

        public ContextEntriesForm(ContextEntryRepository repository, string contextName)
            : this(contextName, repository.FindByContext(contextName))
        {
        }

        private ContextEntriesForm(string contextName, IEnumerable<ContextEntryEntity> entries)
        {
            _all = entries.Select(e => new Entry(OneLine(e.Token), OneLine(e.Replacement))).ToList();

            Text = $"Context Entries — {contextName}";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            ClientSize = new Size(700, 480);
            MinimumSize = new Size(440, 320);
            CancelButton = _close;

            foreach (string name in ColumnNames)
            {
                _list.Columns.Add(name);
            }

            var heading = new Label
            {
                Text = $"Original values and their replacements in the context \"{contextName}\":",
                Dock = DockStyle.Fill,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 0, 0, 8)
            };
            // The message for an empty context already says this.
            var note = new Label { Text = WhatIsSaved, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 0, 0, 10), Visible = _all.Count > 0 };

            var filterRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 10) };
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            filterRow.Controls.Add(new Label { Text = "&Filter:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 6, 0) }, 0, 0);
            filterRow.Controls.Add(_filter, 1, 0);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16, 14, 16, 14) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            // The message takes the list's place when there's nothing to list.
            var listArea = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8) };
            listArea.Controls.Add(_list);
            listArea.Controls.Add(_empty);

            Control[] rows = { heading, filterRow, listArea, note, _count };
            for (int row = 0; row < rows.Length; row++)
            {
                layout.RowStyles.Add(rows[row] == listArea ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(rows[row], 0, row);
                if (rows[row] != _count)
                {
                    layout.SetColumnSpan(rows[row], 2);
                }
            }
            layout.Controls.Add(_close, 1, rows.Length - 1);

            Controls.Add(layout);

            _filter.TextChanged += (_, _) => ApplyFilter();
            _list.ColumnClick += (_, e) => SortBy(e.Column);
            _list.RetrieveVirtualItem += (_, e) => e.Item = new ListViewItem(new[] { _shown[e.ItemIndex].Original, _shown[e.ItemIndex].Replacement });
            _list.SearchForVirtualItem += FindTyped;
            _list.Resize += (_, _) => FitColumns();

            ModernTheme.Apply(this);
            _list.HeaderStyle = ColumnHeaderStyle.Clickable; // the theme turns this off
            note.ForeColor = ModernTheme.SubtleText;
            _empty.ForeColor = ModernTheme.SubtleText;
            _empty.BackColor = ModernTheme.Surface;

            Sort();
        }

        private void SortBy(int column)
        {
            _descending = column == _sortColumn && !_descending;
            _sortColumn = column;
            Sort();
        }

        // Sorts every entry once, so filtering only has to pick from them in order.
        private void Sort()
        {
            Func<Entry, string> value = _sortColumn == 0 ? e => e.Original : e => e.Replacement;
            _all.Sort((a, b) =>
            {
                int order = StringComparer.CurrentCultureIgnoreCase.Compare(value(a), value(b));
                return _descending ? -order : order;
            });
            for (int i = 0; i < ColumnNames.Length; i++)
            {
                _list.Columns[i].Text = i == _sortColumn ? ColumnNames[i] + (_descending ? "  ▼" : "  ▲") : ColumnNames[i];
            }
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string text = OneLine(_filter.Text);
            List<Entry> shown = text.Length == 0
                ? _all
                : _all.Where(e => Contains(e.Original, text) || Contains(e.Replacement, text)).ToList();

            _list.BeginUpdate();
            _list.SelectedIndices.Clear();
            _list.VirtualListSize = 0; // back to the top, so a shorter list is never left scrolled past its end
            _shown = shown;
            _list.VirtualListSize = shown.Count;
            _list.EndUpdate();

            _empty.Text = _all.Count == 0
                ? "This context has no saved replacements yet. " + WhatIsSaved
                : "No entries match the filter.";
            _empty.Visible = shown.Count == 0;
            _list.Visible = shown.Count > 0;
            _count.Text = $"Showing {shown.Count:N0} of {_all.Count:N0} {(_all.Count == 1 ? "entry" : "entries")}";
        }

        private static bool Contains(string value, string text) => value.Contains(text, StringComparison.OrdinalIgnoreCase);

        // A value can span lines in the document. The database reads an empty one back as null.
        private static string OneLine(string? value) => Regex.Replace(value ?? string.Empty, @"\s+", " ");

        // Typing in the list jumps to the next entry that starts with it. A virtual list has to look for itself.
        private void FindTyped(object? sender, SearchForVirtualItemEventArgs e)
        {
            for (int i = 0; i < _shown.Count; i++)
            {
                int index = (e.StartIndex + i) % _shown.Count;
                if (_shown[index].Original.StartsWith(e.Text ?? string.Empty, StringComparison.CurrentCultureIgnoreCase))
                {
                    e.Index = index;
                    return;
                }
            }
        }

        private void FitColumns()
        {
            int width = _list.ClientSize.Width / ColumnNames.Length;
            foreach (ColumnHeader column in _list.Columns)
            {
                column.Width = width;
            }
        }

        // Esc clears the filter first, as on the main window, and closes the window when there is none.
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape && _filter.TextLength > 0)
            {
                _filter.Clear();
                _filter.Focus();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }
    }
}
