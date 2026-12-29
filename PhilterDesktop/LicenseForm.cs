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

using System.Globalization;
using System.Reflection;

namespace PhilterDesktop
{
    /// <summary>
    /// The license dialog. At the gate it links the <b>Philterd Commercial License Agreement</b> (the EULA
    /// governing the official build), which opens on philterd.ai so users always read the current terms, behind
    /// an "I Agree" / "I Disagree" choice (I Agree is enabled once the link has been clicked), with a link to the <b>Apache License 2.0</b> that covers the source
    /// code. Acceptance is asked for once per app version, and again when philterd.ai publishes a newer
    /// agreement (see <see cref="EulaTerms"/>); the time is recorded too. From the About box's View licenses link (see
    /// <paramref name="viewOnly"/>) it shows the Apache text (offline) and the EULA link.
    /// </summary>
    public partial class LicenseForm : Form
    {
        private const string ApacheResource = "PhilterDesktop.ApacheLicense.txt";

        /// <summary>The Apache License 2.0 for Philter Desktop's source code, in the GitHub repository.</summary>
        internal const string ApacheLicenseUrl = "https://github.com/philterd/PhilterDesktop/blob/main/LICENSE";

        /// <summary>The Philterd Commercial License Agreement, published on philterd.ai.</summary>
        internal const string EulaUrl = "https://philterd.ai/philterd-eula/";

        internal const string ApacheLinkText = "Philter Desktop's source code is open source under the Apache License 2.0.";
        private const string ApacheLinkWords = "Apache License 2.0";

        internal const string GateTitle = "License Agreement";
        internal const string GateSubtitle = "Open and read the license agreement, then click I Agree.";
        internal const string ChangedSubtitle = "The license agreement has changed. Open and read it, then click I Agree.";
        internal const string ViewTitle = "Licenses";
        internal const string ViewSubtitle =
            "The open-source license for Philter Desktop's source code, and the license agreement for the official build.";

        internal const string GateIntro =
            "Philter Desktop is licensed under the Philterd Commercial License Agreement. " +
            "By clicking I Agree, you accept its terms.";
        internal const string ViewIntro = "The official build of Philter Desktop is licensed under this agreement.";

        // The URL is the link text, so it can still be typed in if no browser opens.
        internal const string EulaLinkText = "Read the agreement at " + EulaUrl;

        public LicenseForm() : this(viewOnly: false)
        {
        }

        /// <summary>The gate, saying the agreement has changed when <paramref name="termsChanged"/>.</summary>
        internal LicenseForm(bool viewOnly, bool termsChanged) : this(viewOnly)
        {
            if (!viewOnly && termsChanged)
            {
                _subtitle.Text = ChangedSubtitle;
            }
        }

        /// <param name="viewOnly">
        /// When true, the dialog is shown for reference (from the About box) rather than as the
        /// first-run gate: the Agree/Disagree choice is replaced with a single Close button, since the
        /// user has already accepted.
        /// </param>
        public LicenseForm(bool viewOnly)
        {
            InitializeComponent();
            ModernTheme.Apply(this);
            ModernTheme.MakePrimary(_agree);
            StyleChrome();

            // The EULA is read on philterd.ai, so changes to it reach users without a new release.
            _eulaLink.Text = EulaLinkText;
            _eulaLink.LinkArea = new LinkArea(EulaLinkText.IndexOf(EulaUrl, StringComparison.Ordinal), EulaUrl.Length);
            _eulaIntro.Text = viewOnly ? ViewIntro : GateIntro;

            // The Apache License (a grant of permissions, nothing to accept) is a link at the gate; the view
            // from About shows its text offline.
            _apacheLink.Text = ApacheLinkText;
            _apacheLink.LinkArea = new LinkArea(ApacheLinkText.IndexOf(ApacheLinkWords, StringComparison.Ordinal), ApacheLinkWords.Length);
            ShowsApacheText = viewOnly;
            _title.Text = viewOnly ? ViewTitle : GateTitle;
            _subtitle.Text = viewOnly ? ViewSubtitle : GateSubtitle;
            if (viewOnly)
            {
                _licenseBody.Text = ForTextBox(ReadResource(ApacheResource));
                _licenseBody.Select(0, 0); // keep the view scrolled to the top
                _apacheLink.Visible = false;
            }
            else
            {
                // The header and intro name the agreement, so it needs no heading of its own.
                _licenseHeading.Visible = false;
                _licenseFrame.Visible = false;
                _eulaHeading.Visible = false;
                _body.RowStyles[1] = new RowStyle(SizeType.Absolute, 0F);
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MinimumSize = Size.Empty;
            }

            if (viewOnly)
            {
                _disagree.Visible = false;
                _agree.Text = "&Close";
                _agree.DialogResult = DialogResult.OK;
                CancelButton = _agree; // Esc / the window close button just closes
            }
            else
            {
                // Agreeing takes a deliberate click (or Alt+A), so a stray Enter can't accept the terms.
                // Focus starts on the agreement's link, not on a button Enter or Space would press.
                // I Agree stays disabled until the agreement has been opened.
                AcceptButton = null;
                _agree.Enabled = false;
                ActiveControl = _eulaLink;
            }
        }

        /// <summary>Fits the gate to its content and keeps the dialog on screen at high display scaling.</summary>
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (!ShowsApacheText)
            {
                FitHeightToContent();
            }
            UiState.FitToScreen(this);
        }

        // The gate has no reading pane to stretch, so it is only as tall as its content.
        private void FitHeightToContent()
        {
            int height = _root.GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
            if (height > 0)
            {
                ClientSize = new Size(ClientSize.Width, height);
            }
        }

        /// <summary>Whether the Apache License text is shown (the view from About) rather than linked (the gate).</summary>
        internal bool ShowsApacheText { get; }

        /// <summary>Opens a URL in the default browser; false if it couldn't. Swappable so tests open nothing.</summary>
        internal static Func<string, bool> OpenInBrowser { get; set; } = OpenWithShell;

        private static bool OpenWithShell(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = url, UseShellExecute = true });
                return true;
            }
            catch
            {
                return false; // best effort: the URL is on screen to type in
            }
        }

        private void EulaLink_LinkClicked(object? sender, LinkLabelLinkClickedEventArgs e)
        {
            Open(_eulaLink, EulaUrl);
            // Enabled even if no browser opened: the URL is on screen, and offline PCs must still be able to agree.
            _agree.Enabled = true;
        }

        private void ApacheLink_LinkClicked(object? sender, LinkLabelLinkClickedEventArgs e) => Open(_apacheLink, ApacheLicenseUrl);

        private static void Open(LinkLabel link, string url)
        {
            if (OpenInBrowser(url))
            {
                link.LinkVisited = true;
            }
        }

        // ModernTheme.Apply paints every panel the window colour and gives text boxes a border, so the
        // header band, hairlines, and borderless reading panes are coloured after it.
        private void StyleChrome()
        {
            _header.BackColor = ModernTheme.Surface;
            _subtitle.ForeColor = ModernTheme.SubtleText;
            _headerDivider.BackColor = ModernTheme.Border;
            _footerDivider.BackColor = ModernTheme.Border;
            _apacheLink.ForeColor = ModernTheme.SubtleText;
            foreach (LinkLabel link in new[] { _apacheLink, _eulaLink })
            {
                link.LinkColor = ModernTheme.Accent;
                link.ActiveLinkColor = ModernTheme.Accent;
            }
            _licenseFrame.BackColor = ModernTheme.Border;
            _licenseInner.BackColor = ModernTheme.Surface;
            _licenseBody.BorderStyle = BorderStyle.None;
            _licenseBody.BackColor = ModernTheme.Surface;

            if (Icon is not null)
            {
                using var sized = new Icon(Icon, 48, 48);
                Bitmap image = sized.ToBitmap();
                _headerIcon.Image = image;
                Disposed += (_, _) => image.Dispose();
            }
        }

        /// <summary>Whether the license dialog should be shown on this launch.</summary>
        public static bool ShouldShow() => ShouldShow(UpdateChecker.CurrentVersion());

        /// <summary>
        /// Every release asks once: shown when never accepted, when accepted at any app version other than
        /// <paramref name="appVersion"/> (including acceptances recorded before this was tracked), or when
        /// philterd.ai has published a newer agreement since.
        /// </summary>
        internal static bool ShouldShow(Version appVersion) =>
            !Acknowledgements.Store.HasAccepted(Acknowledgements.LicenseKey) || AcceptedAppVersion() != ThreeParts(appVersion) ||
            EulaTerms.HaveChanged();

        /// <summary>The app version at which the user last accepted, or null (never, or before it was recorded).</summary>
        internal static Version? AcceptedAppVersion() =>
            Version.TryParse(Acknowledgements.Store.GetValue(Acknowledgements.LicenseAppVersionKey), out Version? v) ? ThreeParts(v) : null;

        // 1.4 and 1.4.0 are the same release.
        private static Version ThreeParts(Version v) => new(Math.Max(v.Major, 0), Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

        /// <summary>
        /// Shows the license screen if acceptance is owed. On Agree, records the acceptance and returns true;
        /// returns false if the user disagrees. Returns true when nothing is owed.
        /// </summary>
        public static bool RunGateIfNeeded()
        {
            if (!ShouldShow())
            {
                return true;
            }
            using var form = new LicenseForm(viewOnly: false, termsChanged: OnlyTheTermsChanged());
            if (form.ShowDialog() != DialogResult.OK)
            {
                return false;
            }
            RememberAccepted();
            return true;
        }

        // Already accepted at this version, so the only reason to ask is a newer agreement.
        internal static bool OnlyTheTermsChanged() =>
            Acknowledgements.Store.HasAccepted(Acknowledgements.LicenseKey) &&
            AcceptedAppVersion() == UpdateChecker.CurrentVersion() && EulaTerms.HaveChanged();

        /// <summary>
        /// Persists that the user accepted, at this app version, and when (the terms in force then are the ones
        /// on philterd.ai at that time).
        /// </summary>
        public static void RememberAccepted() => RememberAccepted(UpdateChecker.CurrentVersion(), DateTime.UtcNow);

        internal static void RememberAccepted(Version appVersion, DateTime nowUtc)
        {
            Acknowledgements.Store.RememberAccepted(Acknowledgements.LicenseKey);
            Acknowledgements.Store.SetValue(Acknowledgements.LicenseAppVersionKey, ThreeParts(appVersion).ToString());
            Acknowledgements.Store.SetValue(Acknowledgements.LicenseTimeKey,
                nowUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
            EulaTerms.RememberAccepted();
        }

        // A Windows TextBox only breaks lines on CRLF; bare LFs (as in a file checked out with Unix line
        // endings) are dropped, running the words on either side together.
        internal static string ForTextBox(string text) => text.ReplaceLineEndings("\r\n");

        // Reads an embedded license text (the Apache license). Returns a short fallback rather than throwing
        // if a resource is somehow missing, so the acceptance gate always renders.
        private static string ReadResource(string logicalName)
        {
            try
            {
                using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(logicalName);
                if (stream is null)
                {
                    return "(license text unavailable)";
                }
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch
            {
                return "(license text unavailable)";
            }
        }
    }
}
