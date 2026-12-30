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

namespace PhilterDesktop
{
    /// <summary>
    /// Shows details about a redacted document (source/redacted file, policy, context, redaction
    /// count, timestamp, …) in a simple two-column property/value list.
    /// </summary>
    public partial class RedactionDetailsForm : Form
    {
        private readonly ToolStripMenuItem _copyItem;
        private Action<IWin32Window>? _exportExplanation;
        private IReadOnlyList<(string Heading, string Text)> _reasons = Array.Empty<(string, string)>();

        /// <summary>Parameterless constructor (required by the Windows Forms designer).</summary>
        public RedactionDetailsForm()
        {
            InitializeComponent();
            ModernTheme.Apply(this);
            _list.Resize += (_, _) => SizeValueColumn();
            _export.Click += (_, _) => _exportExplanation?.Invoke(this);

            // Right-click a row to copy its value (e.g. the redacted file path) to the clipboard.
            var menu = new ContextMenuStrip();
            _copyItem = new ToolStripMenuItem("Copy", null, (_, _) => CopySelectedValue())
            {
                ShortcutKeyDisplayString = "Ctrl+C"
            };
            menu.Items.Add(_copyItem);
            menu.Opening += (_, e) =>
            {
                if (_list.SelectedItems.Count == 0)
                {
                    e.Cancel = true;
                }
            };
            _list.ContextMenuStrip = menu;
            _list.KeyDown += (_, e) =>
            {
                if (e.Control && e.KeyCode == Keys.C)
                {
                    CopySelectedValue();
                    e.Handled = true;
                }
            };
        }

        // Copy the Value column of the selected row to the clipboard.
        private void CopySelectedValue()
        {
            if (_list.SelectedItems.Count == 0)
            {
                return;
            }

            ListViewItem item = _list.SelectedItems[0];
            string value = item.SubItems.Count > 1 ? item.SubItems[1].Text : string.Empty;
            try
            {
                if (string.IsNullOrEmpty(value))
                {
                    Clipboard.Clear();
                }
                else
                {
                    Clipboard.SetText(value);
                }
            }
            catch
            {
                // The clipboard can be transiently locked by another process; ignore.
            }
        }

        /// <param name="exportExplanation">
        /// When supplied, an "Export Explanation (JSON)…" button is shown; the action is invoked with
        /// this dialog as the owner so its save/confirm dialogs are modal over it.
        /// </param>
        /// <param name="relatedLink">
        /// When supplied, a single quiet link line is shown above the buttons (used to point at a
        /// related Philterd offering). The caller decides the text and the (already-tagged) URL.
        /// </param>
        /// <param name="reasons">Why something failed, each shown in full below the list.</param>
        public RedactionDetailsForm(string title, IReadOnlyList<(string Label, string Value)> rows,
            Action<IWin32Window>? exportExplanation = null,
            (string Text, string Url)? relatedLink = null,
            IReadOnlyList<(string Heading, string Text)>? reasons = null)
            : this()
        {
            _reasons = reasons ?? _reasons;
            Text = title;
            _exportExplanation = exportExplanation;
            _export.Visible = exportExplanation is not null;
            _list.BeginUpdate();
            foreach ((string label, string value) in rows)
            {
                var item = new ListViewItem(label);
                item.SubItems.Add(value);
                _list.Items.Add(item);
            }
            _list.EndUpdate();

            if (relatedLink is { } rl)
            {
                AddRelatedLink(rl.Text, rl.Url);
            }
        }

        // Adds a single link line on its own row above the button row, carving the space from the list
        // (grow the form, then return the list to its height so a strip opens up below it). Anchored to
        // the bottom-left so it tracks with the buttons when the dialog is resized.
        private void AddRelatedLink(string text, string url)
        {
            var link = Links.CreateLink(text, url);
            link.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;

            SuspendLayout();
            int strip = link.PreferredHeight + 12;
            Height += strip;
            _list.Height -= strip; // undo the growth the list's bottom anchor just absorbed
            link.Location = new Point(12, _list.Bottom + 8);
            Controls.Add(link);
            link.BringToFront();
            ResumeLayout();
        }

        /// <summary>Why the document failed, or its leftover check did, so the user isn't left guessing.</summary>
        internal static IReadOnlyList<(string Heading, string Text)> ReasonsFor(PhilterData.RedactionQueueEntity entity)
        {
            var reasons = new List<(string, string)>();
            if (!string.IsNullOrEmpty(entity.ErrorMessage))
            {
                reasons.Add(("Why it failed", entity.ErrorMessage));
            }
            if (entity.VerificationStatus == nameof(VerificationStatus.Error) && !string.IsNullOrEmpty(entity.VerificationError))
            {
                reasons.Add(("Why the leftover check failed", entity.VerificationError));
            }
            return reasons;
        }

        // Adds the reasons below the list, making the window taller. They're too long for a list row, which
        // shows one line. Done on load, when the font and scaling that decide their height are final.
        private void AddReasons()
        {
            int gap = LogicalToDeviceUnits(8);
            int top = _list.Bottom;
            var added = new List<Control>();
            foreach ((string heading, string text) in _reasons)
            {
                var label = new Label
                {
                    Text = heading,
                    AutoSize = true,
                    Font = new Font(Font, FontStyle.Bold),
                    Location = new Point(_list.Left, top + gap),
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Left
                };
                Size wrapped = TextRenderer.MeasureText(text, Font, new Size(_list.Width - SystemInformation.VerticalScrollBarWidth - gap, 0),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                var box = new TextBox
                {
                    Text = text,
                    AccessibleName = heading,
                    Multiline = true,
                    ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical, // for a very long reason, or a narrower window
                    BackColor = _list.BackColor,
                    Bounds = new Rectangle(_list.Left, label.Top + label.PreferredHeight + gap / 2, _list.Width,
                        Math.Min(wrapped.Height, Font.Height * 6) + gap),
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                    TabIndex = _export.TabIndex + 1
                };
                added.Add(label);
                added.Add(box);
                top = box.Bottom;
            }

            int strip = top - _list.Bottom;
            if (strip == 0)
            {
                return;
            }
            Height += strip;
            _list.Height -= strip; // undo the growth its bottom anchor just absorbed
            MinimumSize = new Size(MinimumSize.Width, MinimumSize.Height + strip); // after, as it can resize the window
            Controls.AddRange(added.ToArray());
        }

        protected override void OnLoad(EventArgs e)
        {
            AddReasons();
            base.OnLoad(e);
            SizeValueColumn();
        }

        // Let the value column fill the remaining width.
        private void SizeValueColumn()
        {
            if (_list.Columns.Count < 2)
            {
                return;
            }
            int width = _list.ClientSize.Width - _list.Columns[0].Width - 4;
            if (width > 80)
            {
                _list.Columns[1].Width = width;
            }
        }
    }
}
