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
    /// Asks which policy to use for a new redacted copy when the document's own policy was deleted. Only the
    /// last choice is preselected, so a policy that looks for the wrong things isn't used by accident.
    /// </summary>
    internal sealed class ReplacementPolicyForm : Form
    {
        private readonly ComboBox _policy = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, AccessibleName = "Policy" };
        private readonly Button _ok = new() { Text = "OK", DialogResult = DialogResult.OK, Size = ModernTheme.StandardButtonSize, Enabled = false };
        private readonly Button _cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = ModernTheme.StandardButtonSize };

        internal ComboBox PolicyChoice => _policy;
        internal bool CanAccept => _ok.Enabled;

        /// <summary>The chosen policy's name, or null when none was chosen.</summary>
        public string? SelectedPolicy => _policy.SelectedItem as string;

        public ReplacementPolicyForm(string missingPolicy, string fileType, IEnumerable<string> policies, string lastChoice = "")
        {
            Text = "Choose a Policy";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            AcceptButton = _ok;
            CancelButton = _cancel;

            _policy.Items.AddRange(policies.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
            _policy.SelectedIndexChanged += (_, _) => _ok.Enabled = _policy.SelectedIndex >= 0;
            _policy.SelectedIndex = _policy.Items.IndexOf(lastChoice); // -1, nothing selected, when it's not there

            var root = new TableLayoutPanel
            {
                ColumnCount = 1,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(16)
            };
            root.Controls.Add(new Label
            {
                Text = Message(missingPolicy, fileType),
                AutoSize = true,
                MaximumSize = new Size(440, 0),
                Margin = new Padding(0, 0, 0, 12)
            });
            root.Controls.Add(new Label { Text = "Policy to use instead:", AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
            _policy.Margin = new Padding(0, 0, 0, 16);
            root.Controls.Add(_policy);

            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty
            };
            _cancel.Margin = new Padding(8, 0, 0, 0);
            _ok.Margin = Padding.Empty;
            buttons.Controls.Add(_cancel);
            buttons.Controls.Add(_ok);
            root.Controls.Add(buttons);
            Controls.Add(root);

            ModernTheme.Apply(this);
            ModernTheme.MakePrimary(_ok);
        }

        internal static string Message(string missingPolicy, string fileType)
        {
            string needs = fileType.ToLowerInvariant() switch
            {
                ".xlsx" => "Text in comments, headers, footers, and charts is checked again with a policy each time a copy is made.",
                ".pdf" => "A policy can also have areas of the page that are always redacted.",
                _ => "Text in shapes and charts is checked again with a policy each time a copy is made."
            };
            return $"This document was redacted with the policy '{missingPolicy}', which no longer exists." +
                   Environment.NewLine + Environment.NewLine + needs +
                   " Choose a policy that looks for the same kinds of information. The redactions in the list are still applied.";
        }
    }
}
