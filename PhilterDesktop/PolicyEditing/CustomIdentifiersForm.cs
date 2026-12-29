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
using Phileas.Policy.Filters;

namespace PhilterDesktop.PolicyEditing
{
    /// <summary>
    /// Lists and edits custom regex identifiers (Phileas <see cref="Identifier"/>).
    /// </summary>
    internal sealed class CustomIdentifiersForm : Form
    {
        private readonly List<Identifier> _items;
        private readonly ListView _list = new()
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false
        };
        private static readonly Size ButtonSize = new(90, 34);

        private readonly Button _add = new() { Text = "Add…", Size = ButtonSize };
        private readonly Button _edit = new() { Text = "Edit…", Size = ButtonSize, Enabled = false };
        private readonly Button _remove = new() { Text = "Remove", Size = ButtonSize, Enabled = false };
        private readonly Button _ok = new() { Text = "OK", DialogResult = DialogResult.OK, Size = ButtonSize };
        private readonly Button _cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = ButtonSize };

        public List<Identifier> Identifiers => _items;

        public CustomIdentifiersForm(IEnumerable<Identifier> existing)
        {
            _items = existing.Select(Clone).ToList();

            Text = "Custom Identifiers";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(540, 340);
            MinimumSize = new Size(420, 300);
            AcceptButton = _ok;
            CancelButton = _cancel;

            // Column widths aren't scaled with the form, so scale them here.
            _list.Columns.Add("Classification", LogicalToDeviceUnits(200));
            _list.Columns.Add("Pattern", LogicalToDeviceUnits(300));

            BuildLayout();
            RefreshList();

            _list.SelectedIndexChanged += (_, _) => UpdateButtons();
            _add.Click += OnAdd;
            _edit.Click += OnEdit;
            _remove.Click += OnRemove;

            ModernTheme.Apply(this);
            ModernTheme.MakePrimary(_ok);
        }

        private void BuildLayout()
        {
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.TopDown, Width = 112, Padding = new Padding(8) };
            buttons.Controls.AddRange(new Control[] { _add, _edit, _remove });

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 58, Padding = new Padding(8) };
            bottom.Controls.AddRange(new Control[] { _cancel, _ok });

            var listPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
            listPanel.Controls.Add(_list);

            Controls.Add(listPanel);
            Controls.Add(buttons);
            Controls.Add(bottom);
        }

        private void RefreshList()
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (Identifier id in _items)
            {
                var item = new ListViewItem(id.Classification ?? string.Empty);
                item.SubItems.Add(id.Pattern ?? string.Empty);
                _list.Items.Add(item);
            }
            _list.EndUpdate();
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            _edit.Enabled = _list.SelectedItems.Count > 0;
            _remove.Enabled = _list.SelectedItems.Count > 0;
        }

        private void OnAdd(object? sender, EventArgs e)
        {
            var identifier = new Identifier();
            using var dlg = new CustomIdentifierForm(identifier);
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _items.Add(identifier);
                RefreshList();
            }
        }

        private void OnEdit(object? sender, EventArgs e)
        {
            if (_list.SelectedIndices.Count == 0)
            {
                return;
            }
            int i = _list.SelectedIndices[0];
            using var dlg = new CustomIdentifierForm(_items[i]);
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                RefreshList();
            }
        }

        private void OnRemove(object? sender, EventArgs e)
        {
            if (_list.SelectedIndices.Count == 0)
            {
                return;
            }
            if (MessageBox.Show("Remove the selected custom identifier?", "Custom Identifiers",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _items.RemoveAt(_list.SelectedIndices[0]);
                RefreshList();
            }
        }

        // Copies every property, so settings this form doesn't show (ignore lists, priority) are kept,
        // including any a later Phileas adds. Lists are shared, which is safe because the form never
        // changes what's in them.
        private static Identifier Clone(Identifier source)
        {
            var copy = new Identifier();
            foreach (PropertyInfo property in typeof(Identifier).GetProperties().Where(p => p.CanRead && p.CanWrite))
            {
                property.SetValue(copy, property.GetValue(source));
            }
            return copy;
        }
    }

    /// <summary>Edits a single custom <see cref="Identifier"/>.</summary>
    internal sealed class CustomIdentifierForm : Form
    {
        private readonly Identifier _identifier;
        private readonly TextBox _classification = new();
        private readonly TextBox _pattern = new();
        private readonly CheckBox _caseSensitive = new() { Text = "Case sensitive", AutoSize = true };
        private readonly ComboBox _validator = new() { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Label _validatorHint = new();
        private readonly Button _ok = new() { Text = "OK", DialogResult = DialogResult.OK };
        private readonly Button _cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel };

        /// <summary>
        /// Asks what to do with settings made for the old pattern, given their descriptions: true keeps them,
        /// false removes them, null goes back to editing. Tests replace it to answer without a dialog.
        /// </summary>
        internal Func<IReadOnlyList<string>, bool?> AskAboutPatternSettings;

        public CustomIdentifierForm(Identifier identifier)
        {
            AskAboutPatternSettings = AskWithDialog;
            _identifier = identifier;

            Text = "Custom Identifier";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(420, 332);
            AcceptButton = _ok;
            CancelButton = _cancel;

            var classLabel = new Label { Text = "Classification:", AutoSize = true, Location = new Point(12, 18) };
            _classification.SetBounds(120, 15, 285, 23);
            var patternLabel = new Label { Text = "Pattern (regex):", AutoSize = true, Location = new Point(12, 50) };
            _pattern.SetBounds(120, 47, 285, 23);
            _caseSensitive.Location = new Point(120, 80);
            var validatorLabel = new Label { Text = "Validator:", AutoSize = true, Location = new Point(12, 115) };
            _validator.SetBounds(120, 112, 285, 23);
            _validatorHint.SetBounds(120, 142, 285, 126);
            _ok.SetBounds(222, 283, 90, 34);
            _cancel.SetBounds(318, 283, 90, 34);

            Controls.AddRange(new Control[] { classLabel, _classification, patternLabel, _pattern, _caseSensitive,
                validatorLabel, _validator, _validatorHint, _ok, _cancel });

            _classification.Text = identifier.Classification ?? string.Empty;
            _pattern.Text = identifier.Pattern ?? string.Empty;
            _caseSensitive.Checked = identifier.CaseSensitive;

            _validator.Items.AddRange(ValidatorChoices.All.ToArray<object>());
            ValidatorChoice? original = ValidatorChoices.Find(identifier.Validator);
            if (original is null)
            {
                original = new ValidatorChoice($"{identifier.Validator!.Name}, as set in the policy's JSON", identifier.Validator);
                _validator.Items.Add(original);
            }
            _validator.SelectedIndexChanged += (_, _) => _validatorHint.Text = ValidatorHint((ValidatorChoice)_validator.SelectedItem!);
            _validator.SelectedItem = original;

            _ok.Click += (_, _) =>
            {
                if (!RegexSafety.IsValidPattern(_pattern.Text, out string? error))
                {
                    MessageBox.Show(this,
                        "That pattern isn't a valid regular expression:" + Environment.NewLine + Environment.NewLine + error,
                        "Custom Identifier", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.None; // keep the dialog open so the pattern can be fixed
                    return;
                }
                // One just chosen here is for the new pattern, so there's nothing to ask about it.
                bool validatorChanged = !ReferenceEquals(_validator.SelectedItem, original);
                IReadOnlyList<string> settings = PatternSettings(_identifier, includeValidator: !validatorChanged);
                if (settings.Count > 0 && _pattern.Text != (_identifier.Pattern ?? string.Empty))
                {
                    bool? keep = AskAboutPatternSettings(settings);
                    if (keep is null)
                    {
                        DialogResult = DialogResult.None;
                        return;
                    }
                    if (keep == false)
                    {
                        RemovePatternSettings(_identifier);
                    }
                }
                _identifier.Classification = _classification.Text;
                _identifier.Pattern = _pattern.Text;
                _identifier.CaseSensitive = _caseSensitive.Checked;
                if (validatorChanged)
                {
                    _identifier.Validator = ((ValidatorChoice)_validator.SelectedItem!).Validator;
                }
            };

            ModernTheme.Apply(this);
            ModernTheme.MakePrimary(_ok);
        }

        private static string ValidatorHint(ValidatorChoice choice) => choice.Validator is null
            ? "Matches aren't checked."
            : (choice.Accepts is null ? string.Empty : choice.Accepts + Environment.NewLine + Environment.NewLine) +
              "Matches that fail stay readable, including mistyped values. The pattern must match only the value, " +
              "not a label before it.";

        // The settings that decide which matches of the pattern are redacted. Made for one pattern, they can
        // leave most matches of another readable.
        private static List<string> PatternSettings(Identifier identifier, bool includeValidator)
        {
            var settings = new List<string>();
            if (includeValidator && identifier.Validator is { } validator)
            {
                settings.Add($"Validator \"{validator.Name}\": values that fail its check aren't redacted");
            }
            if (identifier.GroupNumber != 0)
            {
                settings.Add($"Capture group {identifier.GroupNumber}: only that part of the match is redacted");
            }
            if (identifier.CueWords is not null)
            {
                settings.Add("Cue words: values without one before them aren't redacted");
            }
            if (identifier.Ignored is { Count: > 0 } || identifier.IgnoredFiles is { Count: > 0 } || identifier.IgnoredPatterns is { Count: > 0 })
            {
                settings.Add("Ignore lists: values they contain aren't redacted");
            }
            return settings;
        }

        private static void RemovePatternSettings(Identifier identifier)
        {
            identifier.Validator = null;
            identifier.GroupNumber = 0;
            identifier.CueWords = null;
            identifier.Ignored = null; // replaced, not cleared: the lists are shared with the policy until the list is accepted
            identifier.IgnoredFiles = null;
            identifier.IgnoredPatterns = null;
        }

        private bool? AskWithDialog(IReadOnlyList<string> settings)
        {
            var keep = new TaskDialogButton("&Keep them");
            var remove = new TaskDialogButton("&Remove them");
            TaskDialogButton answer = TaskDialog.ShowDialog(this, new TaskDialogPage
            {
                Caption = "Custom Identifier",
                Heading = "Keep the settings made for the old pattern?",
                Text = "You changed the pattern, and this identifier has these settings:" + Environment.NewLine + Environment.NewLine +
                       "  • " + string.Join(Environment.NewLine + "  • ", settings) + Environment.NewLine + Environment.NewLine +
                       "If they don't suit the new pattern, values that match it could be left unredacted.",
                Icon = TaskDialogIcon.Warning,
                AllowCancel = true,
                Buttons = { keep, remove, TaskDialogButton.Cancel },
                DefaultButton = TaskDialogButton.Cancel
            });
            return answer == keep ? true : answer == remove ? false : null;
        }
    }
}
