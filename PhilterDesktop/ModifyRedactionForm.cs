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

using System.Collections;
using System.Diagnostics;
using LiteDB;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Phileas.Services.Office;
using PhilterData;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop
{
    /// <summary>
    /// Reviews and modifies a document's redactions. A TreeView lists the document's versions; the
    /// selected version's spans appear in an editable ListView (add/edit/remove, saved to that
    /// version). <b>New Version</b> creates a copy of the latest version's spans to work on, and
    /// <b>Redact</b> applies the selected version's spans to the original source to (re)produce its
    /// output file. Version 1 (the initial redaction) cannot be deleted or edited.
    /// </summary>
    public partial class ModifyRedactionForm : Form
    {
        private readonly ObjectId _documentId = null!;
        private readonly RedactionVersionRepository _versions = null!;
        private readonly RedactionSpanRepository _spans = null!;
        private readonly PolicyRepository _policies = null!;

        private List<RedactionSpanEntity> _working = new();
        private RedactionVersionEntity? _selectedVersion;

        // Detections the policy found but did NOT redact because their confidence was below the threshold
        // (shown greyed and read-only when "Show low-confidence" is on). Populated by re-scanning the
        // source with the PhEye threshold lowered; empty when the toggle is off.
        private List<RedactionSpanEntity> _lowConfidence = new();
        private HashSet<RedactionSpanEntity> _lowConfidenceSet = new();
        private bool _suppressLowConfidenceScan;

        // How far below each PhEye filter's own threshold to scan for not-redacted candidates, so the band
        // adapts per policy rather than using one fixed value. Clamped to a safety floor so a near-0
        // threshold can't make the model return a candidate for almost every span (which floods the UI).
        private const double LowConfidenceMargin = 0.25;
        private const double MinLowConfidenceScanThreshold = 0.1;
        // Backstop so a busy page can't flood the list; the highest-confidence candidates are kept.
        private const int MaxLowConfidenceRows = 500;
        private readonly string _redactedSuffix = RedactionService.DefaultSuffix;
        private readonly WordScrubOptions _wordScrub = WordScrubOptions.None;
        private readonly bool _scrubEmailHeaders;
        private readonly bool _removeCommonEmailHeaders;
        private readonly bool _removeEmailDateHeader;
        private readonly bool _removeEmailAttachments;
        private readonly bool _removeEmailInlineImages;
        private readonly bool _redactOfficeHeadersFooters = true;
        private readonly bool _redactOfficeCharts = true;
        private readonly bool _redactCachedFormulaValues = true;
        private readonly bool _redactPivotCaches = true;
        private readonly bool _removeUninspectableEmbeddedObjects = true;
        private readonly bool _redactRecurringImages;
        private readonly PdfOutputQuality _pdfOutputQuality;
        private readonly bool _outputToOriginalLocation = true;
        private readonly string _customOutputFolder = string.Empty;
        private readonly string _globalAlwaysRedact = string.Empty;
        private readonly string _globalAlwaysIgnore = string.Empty;

        // Click-a-header column sorting for the span list, plus the original header captions so the
        // active column's sort-direction arrow can be appended and stripped cleanly.
        private readonly SpanColumnSorter _sorter = new();
        private readonly string[] _baseColumnText;

        /// <summary>Parameterless constructor (required by the Windows Forms designer).</summary>
        public ModifyRedactionForm()
        {
            InitializeComponent();
            _baseColumnText = _spanList.Columns.Cast<ColumnHeader>().Select(c => c.Text).ToArray();
            ModernTheme.Apply(this);
            ModernTheme.MakePrimary(_redact);
            // ModernTheme makes list headers non-clickable for a flat look; this list sorts on header
            // click, so opt back into clickable headers here.
            _spanList.HeaderStyle = ColumnHeaderStyle.Clickable;
        }

        public ModifyRedactionForm(
            ObjectId documentId,
            RedactionVersionRepository versions,
            RedactionSpanRepository spans,
            PolicyRepository policies,
            string? redactedSuffix = null,
            WordScrubOptions wordScrub = WordScrubOptions.None,
            bool scrubEmailHeaders = false,
            bool removeCommonEmailHeaders = false,
            bool removeEmailDateHeader = false,
            bool removeEmailAttachments = false,
            bool removeEmailInlineImages = false,
            bool redactOfficeHeadersFooters = true,
            bool redactOfficeCharts = true,
            bool redactCachedFormulaValues = true,
            bool redactPivotCaches = true,
            bool removeUninspectableEmbeddedObjects = true,
            bool redactRecurringImages = false,
            bool outputToOriginalLocation = true,
            string? customOutputFolder = null,
            string? globalAlwaysRedact = null,
            string? globalAlwaysIgnore = null,
            PdfOutputQuality pdfOutputQuality = PdfOutputQuality.Balanced)
            : this()
        {
            _documentId = documentId;
            _versions = versions;
            _spans = spans;
            _policies = policies;
            _redactedSuffix = RedactionService.NormalizeSuffix(redactedSuffix);
            _wordScrub = wordScrub;
            _scrubEmailHeaders = scrubEmailHeaders;
            _removeCommonEmailHeaders = removeCommonEmailHeaders;
            _removeEmailDateHeader = removeEmailDateHeader;
            _removeEmailAttachments = removeEmailAttachments;
            _removeEmailInlineImages = removeEmailInlineImages;
            _redactOfficeHeadersFooters = redactOfficeHeadersFooters;
            _redactOfficeCharts = redactOfficeCharts;
            _redactCachedFormulaValues = redactCachedFormulaValues;
            _redactPivotCaches = redactPivotCaches;
            _removeUninspectableEmbeddedObjects = removeUninspectableEmbeddedObjects;
            _redactRecurringImages = redactRecurringImages;
            _pdfOutputQuality = pdfOutputQuality;
            _outputToOriginalLocation = outputToOriginalLocation;
            _customOutputFolder = customOutputFolder ?? string.Empty;
            _globalAlwaysRedact = globalAlwaysRedact ?? string.Empty;
            _globalAlwaysIgnore = globalAlwaysIgnore ?? string.Empty;

            ReloadVersions(selectLatest: true);
        }

        // --- Designer-wired event handlers ------------------------------------

        private void VersionTree_AfterSelect(object? sender, TreeViewEventArgs e) =>
            OnVersionSelected(e.Node?.Tag as RedactionVersionEntity);

        private void SpanList_SelectedIndexChanged(object? sender, EventArgs e) => UpdateButtons();

        // --- Versions ---------------------------------------------------------

        private void ReloadVersions(bool selectLatest, ObjectId? select = null)
        {
            IReadOnlyList<RedactionVersionEntity> versions = _versions.GetForDocument(_documentId);

            _versionTree.BeginUpdate();
            _versionTree.Nodes.Clear();
            TreeNode? toSelect = null;
            foreach (RedactionVersionEntity v in versions)
            {
                string label = $"Version {v.Version}  ({v.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm})";
                if (string.IsNullOrEmpty(v.OutputPath))
                {
                    label += "  — not redacted";
                }
                var node = new TreeNode(label) { Tag = v };
                _versionTree.Nodes.Add(node);
                if ((select is not null && v.Id == select) || (select is null && selectLatest))
                {
                    toSelect = node; // last matching node (latest, when selectLatest)
                }
            }
            _versionTree.EndUpdate();

            if (toSelect is not null)
            {
                _versionTree.SelectedNode = toSelect;
                OnVersionSelected(toSelect.Tag as RedactionVersionEntity);
            }
            else
            {
                _selectedVersion = null;
                _working = new List<RedactionSpanEntity>();
                RefreshSpanList();
            }
        }

        private void OnVersionSelected(RedactionVersionEntity? version)
        {
            _selectedVersion = version;
            _working = version is null
                ? new List<RedactionSpanEntity>()
                : _spans.GetForVersion(version.Id).Select(Clone).ToList();

            // Low-confidence candidates are per-version and costly to compute, so reset the toggle on a
            // version switch rather than silently re-scanning; the user re-enables it when they want it.
            _lowConfidence = new List<RedactionSpanEntity>();
            _lowConfidenceSet = new HashSet<RedactionSpanEntity>();
            _suppressLowConfidenceScan = true;
            _showLowConfidence.Checked = false;
            _suppressLowConfidenceScan = false;

            RefreshSpanList();
        }

        private void RefreshSpanList()
        {
            _spanList.BeginUpdate();
            // Add in natural (stored) order without the sorter re-running on every insert; re-apply the
            // active column sort once at the end. Items are laid out in _working order when unsorted.
            IComparer? sorter = _spanList.ListViewItemSorter;
            _spanList.ListViewItemSorter = null;
            _spanList.Items.Clear();
            foreach (RedactionSpanEntity s in _working)
            {
                var item = new ListViewItem(s.UserAdded ? "Added" : SpanTypeLabel.For(s)) { Tag = s };
                item.SubItems.Add(ConfidenceText(s));
                item.SubItems.Add(s.Text);
                item.SubItems.Add(s.Replacement);
                item.SubItems.Add(StartText(s));
                item.SubItems.Add(StopText(s));
                item.SubItems.Add(DescribeLocation(s));
                _spanList.Items.Add(item);
            }

            // Low-confidence (not-redacted) candidates: greyed and read-only, with "(not redacted)" in the
            // Replacement column so it's clear they were detected but left in.
            foreach (RedactionSpanEntity s in _lowConfidence)
            {
                var item = new ListViewItem(SpanTypeLabel.For(s)) { Tag = s, ForeColor = ModernTheme.SubtleText };
                item.SubItems.Add(ConfidenceText(s));
                item.SubItems.Add(s.Text);
                item.SubItems.Add("(not redacted)");
                item.SubItems.Add(StartText(s));
                item.SubItems.Add(StopText(s));
                item.SubItems.Add(DescribeLocation(s));
                _spanList.Items.Add(item);
            }

            _spanList.ListViewItemSorter = sorter;
            if (sorter is not null)
            {
                _spanList.Sort();
            }
            _spanList.EndUpdate();
            UpdateButtons();
        }

        // Click a column header to sort by it; click again to reverse. The clicked header shows a
        // direction arrow. Sorting is by the span's underlying value (confidence, offsets) where the
        // displayed text wouldn't order correctly.
        private void SpanList_ColumnClick(object? sender, ColumnClickEventArgs e)
        {
            if (_sorter.Column == e.Column)
            {
                _sorter.Descending = !_sorter.Descending;
            }
            else
            {
                _sorter.Column = e.Column;
                _sorter.Descending = false;
            }

            _spanList.ListViewItemSorter = _sorter;
            _spanList.Sort();
            UpdateSortIndicators();
        }

        // Appends a ▲/▼ arrow to the active column's caption and restores the others.
        private void UpdateSortIndicators()
        {
            for (int i = 0; i < _spanList.Columns.Count && i < _baseColumnText.Length; i++)
            {
                _spanList.Columns[i].Text = i == _sorter.Column
                    ? _baseColumnText[i] + (_sorter.Descending ? "  ▼" : "  ▲")
                    : _baseColumnText[i];
            }
        }

        private void UpdateButtons()
        {
            bool hasVersion = _selectedVersion is not null;
            bool hasSpan = _spanList.SelectedItems.Count > 0;

            // Version 1 (the original redaction) is read-only: its spans can't be added/edited/removed,
            // and the version itself can't be deleted. Make a new version to change anything.
            bool editable = hasVersion && _selectedVersion!.Version != 1;

            // Cell/field-indexed formats (spreadsheets, email) address spans by an ordinal, not by a
            // user-pickable position, so there's no coherent way to *add* a redaction by hand — only
            // to remove one or change its replacement. Disable Add for them (it would otherwise be a
            // silent no-op, since a hand-placed span can't be matched back to a cell/field).
            bool indexed = hasVersion && RedactionService.UsesOrdinalSpanAddressing(_selectedVersion!.FileType);

            // A low-confidence (not-redacted) candidate is display-only — it can't be edited or removed.
            bool lowConfSelected = hasSpan
                && _spanList.SelectedItems[0].Tag is RedactionSpanEntity sel
                && _lowConfidenceSet.Contains(sel);

            _add.Enabled = editable && !indexed;
            _edit.Enabled = hasSpan && editable && !lowConfSelected;
            _remove.Enabled = hasSpan && editable && !lowConfSelected;
            _redact.Enabled = hasVersion;
            _deleteVersion.Enabled = editable;
        }

        private bool IsReadOnlyVersion => _selectedVersion is null || _selectedVersion.Version == 1;

        // Persist the in-memory working spans back to the selected version.
        private void SaveWorking()
        {
            if (_selectedVersion is null)
            {
                return;
            }
            _spans.DeleteForVersion(_selectedVersion.Id);
            int order = 0;
            var stored = _working.Select(s => { RedactionSpanEntity c = Clone(s); c.VersionId = _selectedVersion.Id; c.Order = order++; return c; }).ToList();
            if (stored.Count > 0)
            {
                _spans.InsertBulk(stored);
            }
        }

        private void OnNewVersion(object? sender, EventArgs e)
        {
            IReadOnlyList<RedactionVersionEntity> versions = _versions.GetForDocument(_documentId);
            if (versions.Count == 0)
            {
                return;
            }
            RedactionVersionEntity latest = versions[^1]; // highest version number

            var created = new RedactionVersionEntity
            {
                DocumentId = _documentId,
                Version = _versions.NextVersionNumber(_documentId),
                SourcePath = latest.SourcePath,
                OutputPath = string.Empty, // produced when the user clicks Redact
                FileType = latest.FileType,
                Policy = latest.Policy,
                ReplacementPolicy = latest.ReplacementPolicy,
                Context = latest.Context,
                Highlight = latest.Highlight,
                Worksheet = _versions.WorksheetFor(latest)
            };
            _versions.Insert(created);

            int order = 0;
            var copied = _spans.GetForVersion(latest.Id)
                .Select(s => { RedactionSpanEntity c = Clone(s); c.VersionId = created.Id; c.Order = order++; return c; })
                .ToList();
            if (copied.Count > 0)
            {
                _spans.InsertBulk(copied);
            }

            ReloadVersions(selectLatest: false, select: created.Id);
        }

        private void OnDeleteVersion(object? sender, EventArgs e)
        {
            if (_selectedVersion is null || _selectedVersion.Version == 1)
            {
                return;
            }
            if (MessageBox.Show(
                    $"Delete version {_selectedVersion.Version}? Its output file is left on disk.",
                    "Modify Redaction", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            _spans.DeleteForVersion(_selectedVersion.Id);
            _versions.Delete(_selectedVersion.Id);
            ReloadVersions(selectLatest: true);
        }

        private void OnAdd(object? sender, EventArgs e)
        {
            if (IsReadOnlyVersion || RedactionService.UsesOrdinalSpanAddressing(_selectedVersion!.FileType))
            {
                return; // no per-cell/field add UI (the button is disabled for these formats)
            }
            SpanPositionKind kind = KindFor(_selectedVersion!.FileType);
            var template = new RedactionSpanEntity
            {
                UserAdded = true,
                Replacement = RedactionService.DefaultReplacement,
                ParagraphIndex = kind == SpanPositionKind.Paragraph ? 0 : -1
            };
            IReadOnlyList<string>? paragraphs = kind == SpanPositionKind.Paragraph ? SourceParagraphs() : null;
            string? sourceText = kind == SpanPositionKind.TextOffset ? SourceText() : null;
            using var dlg = new SpanEditForm("Add Redaction", kind, template, positionEditable: true,
                maxOffset: sourceText?.Length ?? 0,
                paragraphLengths: paragraphs?.Select(p => p.Length).ToList());
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _working.Add(FromDialog(new RedactionSpanEntity { UserAdded = true }, kind, dlg, paragraphs, sourceText));
                SaveWorking();
                RefreshSpanList();
            }
        }

        private void OnEdit(object? sender, EventArgs e)
        {
            if (IsReadOnlyVersion || _spanList.SelectedItems.Count == 0 || _spanList.SelectedItems[0].Tag is not RedactionSpanEntity span)
            {
                return;
            }
            if (_lowConfidenceSet.Contains(span))
            {
                return; // low-confidence candidates are display-only; they were never redacted
            }
            SpanPositionKind kind = KindFor(_selectedVersion!.FileType);
            // A detected span's position is fixed (anchored to where it was found); only user-added
            // spans can have their position changed. Cell/field-indexed formats have no positional UI,
            // so there the replacement is the only editable part. The replacement is always editable.
            bool positionEditable = span.UserAdded && !RedactionService.UsesOrdinalSpanAddressing(_selectedVersion!.FileType);
            IReadOnlyList<string>? paragraphs = kind == SpanPositionKind.Paragraph ? SourceParagraphs() : null;
            string? sourceText = kind == SpanPositionKind.TextOffset ? SourceText() : null;
            if (kind == SpanPositionKind.TextOffset && sourceText is null)
            {
                positionEditable = false; // can't record the text a new position covers
            }
            using var dlg = new SpanEditForm("Edit Redaction", kind, span, positionEditable,
                maxOffset: sourceText?.Length ?? 0,
                paragraphLengths: paragraphs?.Select(p => p.Length).ToList());
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                ApplyEdit(span, kind, dlg, positionEditable, paragraphs, sourceText);
                SaveWorking();
                RefreshSpanList();
            }
        }

        // Applies an edit to the span. A text span whose offsets weren't changed keeps its position and saved
        // text: taking the text from the source again would hide that the source has changed since.
        internal static void ApplyEdit(RedactionSpanEntity span, SpanPositionKind kind, SpanEditForm dlg, bool positionEditable,
            IReadOnlyList<string>? paragraphs, string? sourceText)
        {
            if (positionEditable && (kind != SpanPositionKind.TextOffset || dlg.OffsetsChanged))
            {
                FromDialog(span, kind, dlg, paragraphs, sourceText);
            }
            else
            {
                span.Replacement = dlg.Replacement;
            }
        }

        private static SpanPositionKind KindFor(string fileType) => fileType.ToLowerInvariant() switch
        {
            ".docx" => SpanPositionKind.Paragraph,
            ".pdf" => SpanPositionKind.Pdf,
            _ => SpanPositionKind.TextOffset
        };

        // The redactable text of the source (for plain-text/RTF span offsets): its length bounds a manually
        // added span so it can't point past the end and then be silently dropped when applied, and the span
        // records the text it covers so re-applying it can check it still lines up.
        private string? SourceText()
        {
            try
            {
                string path = _selectedVersion!.SourcePath;
                return _selectedVersion.FileType.ToLowerInvariant() == ".rtf"
                    ? RtfRedactor.ReadText(path)
                    : File.ReadAllText(path);
            }
            catch
            {
                return null; // source unreadable — fall back to no cap rather than blocking edits
            }
        }

        // Each Word paragraph's text (by paragraph index): bounds the dialog's offsets and records the text
        // a manual span covers.
        private IReadOnlyList<string>? SourceParagraphs()
        {
            try
            {
                return WordDocumentRedactor.ReadParagraphs(_selectedVersion!.SourcePath);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// The text a paragraph span covers, so re-applying it can check it still lines up with the source;
        /// empty when the paragraphs are unavailable or the range is outside them.
        /// </summary>
        internal static string ParagraphSlice(IReadOnlyList<string>? paragraphs, int paragraph, int start, int stop) =>
            paragraphs is not null && paragraph >= 0 && paragraph < paragraphs.Count
                && start >= 0 && stop > start && stop <= paragraphs[paragraph].Length
                ? paragraphs[paragraph][start..stop]
                : string.Empty;

        // Copies the dialog's position + replacement onto the span according to the document type.
        private static RedactionSpanEntity FromDialog(RedactionSpanEntity span, SpanPositionKind kind, SpanEditForm dlg,
            IReadOnlyList<string>? paragraphs = null, string? sourceText = null)
        {
            span.Replacement = dlg.Replacement;
            switch (kind)
            {
                case SpanPositionKind.Paragraph:
                    span.ParagraphIndex = dlg.Paragraph;
                    span.CharacterStart = dlg.Start;
                    span.CharacterEnd = dlg.Stop;
                    span.Text = ParagraphSlice(paragraphs, dlg.Paragraph, dlg.Start, dlg.Stop);
                    break;
                case SpanPositionKind.Pdf:
                    span.PageNumber = dlg.Page;
                    span.LowerLeftX = dlg.LowerLeftX;
                    span.LowerLeftY = dlg.LowerLeftY;
                    span.UpperRightX = dlg.UpperRightX;
                    span.UpperRightY = dlg.UpperRightY;
                    break;
                default:
                    span.ParagraphIndex = -1;
                    span.CharacterStart = dlg.Start;
                    span.CharacterEnd = dlg.Stop;
                    span.Text = TextSpanAnchoring.Slice(sourceText, dlg.Start, dlg.Stop);
                    break;
            }
            return span;
        }

        private void OnRemove(object? sender, EventArgs e)
        {
            if (IsReadOnlyVersion || _spanList.SelectedItems.Count == 0 || _spanList.SelectedItems[0].Tag is not RedactionSpanEntity span)
            {
                return;
            }
            if (_lowConfidenceSet.Contains(span))
            {
                return; // not a redaction — nothing to remove
            }
            _working.Remove(span);
            SaveWorking();
            RefreshSpanList();
        }

        // Enables/disables all interactive controls around the async re-redaction. On finishing, the
        // per-control enabled states are restored via UpdateButtons() (which respects the selection).
        private void SetBusy(bool busy)
        {
            UseWaitCursor = busy;
            _versionTree.Enabled = !busy;
            _spanList.Enabled = !busy;
            _showLowConfidence.Enabled = !busy;
            _newVersion.Enabled = !busy;
            _close.Enabled = !busy;
            if (busy)
            {
                _add.Enabled = _edit.Enabled = _remove.Enabled = _redact.Enabled = _deleteVersion.Enabled = false;
            }
            else
            {
                UpdateButtons();
            }
        }

        /// <summary>
        /// True once the user re-redacted to a new output during this session. The caller uses it to
        /// reset the document's (now stale) verification verdict, since the new output is unverified.
        /// </summary>
        public bool RedactionChanged { get; private set; }

        private async void OnRedact(object? sender, EventArgs e) => await RedactAsync();

        internal async Task RedactAsync()
        {
            if (_selectedVersion is null)
            {
                return;
            }
            RedactionVersionEntity version = _selectedVersion;

            if (!File.Exists(version.SourcePath))
            {
                MessageBox.Show(
                    $"The original document was not found:\n{version.SourcePath}\n\nIt is required to create a redaction.",
                    "Modify Redaction", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            string replacementPolicy = string.Empty;
            PhileasPolicy? policy;
            try
            {
                policy = LoadPolicyOrThrow(version.Policy);
                if (policy is null && UsesPolicy(version.FileType))
                {
                    // The policy was deleted. Without one, text that isn't saved as a redaction would be left
                    // in. Asked each time, with the last choice selected, so a wrong choice can be changed.
                    if (ChooseReplacementPolicy(version.Policy, version.FileType, _policies.GetAll().Select(p => p.Name),
                            version.ReplacementPolicy ?? string.Empty) is not { } chosen)
                    {
                        return;
                    }
                    replacementPolicy = chosen;
                    policy = LoadPolicyOrThrow(chosen)
                        ?? throw new InvalidOperationException($"The policy '{chosen}' no longer exists.");
                }
            }
            catch (Exception ex) when (UsesPolicy(version.FileType))
            {
                ShowPolicyError(ex.Message + Environment.NewLine + Environment.NewLine +
                    "No new redacted copy was written, because some text could be left unredacted without the policy.");
                return;
            }
            catch
            {
                policy = null; // this file type is redacted from the saved redactions alone
            }

            // Only these are checked for names again; a PDF is redacted from its saved redactions.
            if (policy is not null && version.FileType.ToLowerInvariant() is ".docx" or ".xlsx" &&
                NamesUnavailable(policy!) && !ConfirmWithoutNames(NamesUnavailableMessage(version.FileType)))
            {
                return;
            }

            // Resolve the output the same way the main redaction paths do — honoring the configured
            // output location (original folder vs. custom folder) and the suffix — then make it unique so
            // re-redacting never silently overwrites an earlier output (e.g. version 1's original file).
            // Done after any question, since another redaction could write the same name in the meantime.
            string NextOutput() => RedactionService.GetUniqueOutputPath(
                RedactionService.GetOutputPath(version.SourcePath, _outputToOriginalLocation, _customOutputFolder, _redactedSuffix));
            string output = NextOutput();
            string worksheet = _versions.WorksheetFor(version);

            // Lock the form while the re-redaction runs so the user can't edit spans, switch versions,
            // or close mid-write (which would race the async output).
            SetBusy(true);
            Task ApplyAsync(IReadOnlyList<RedactionSpanEntity> spans) =>
                RedactionService.ApplySpansAsync(version.SourcePath, output, version.FileType, version.Highlight, spans, policy,
                    wordScrub: _wordScrub,
                    scrubEmailHeaders: _scrubEmailHeaders,
                    removeCommonEmailHeaders: _removeCommonEmailHeaders,
                    removeEmailDateHeader: _removeEmailDateHeader,
                    removeEmailAttachments: _removeEmailAttachments,
                    removeEmailInlineImages: _removeEmailInlineImages,
                    redactOfficeHeadersFooters: _redactOfficeHeadersFooters,
                    redactOfficeCharts: _redactOfficeCharts,
                    redactCachedFormulaValues: _redactCachedFormulaValues,
                    redactPivotCaches: _redactPivotCaches,
                    removeUninspectableEmbeddedObjects: _removeUninspectableEmbeddedObjects,
                    worksheet: worksheet,
                    redactRecurringImages: _redactRecurringImages,
                    pdfOutputQuality: _pdfOutputQuality);
            try
            {
                try
                {
                    await ApplyAsync(_working);
                }
                catch (StaleRedactionSpansException) when (ConfirmableSpans(SourceText()) is { Count: > 0 } unconfirmed)
                {
                    if (MessageBox.Show(ConfirmSpansMessage(unconfirmed), "Modify Redaction", MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    {
                        return;
                    }
                    // Checked again with the confirmed text, in case the source changed in the meantime.
                    List<RedactionSpanEntity> confirmed = _working
                        .Select(s => unconfirmed.FirstOrDefault(u => u.Span == s).Confirmed ?? s).ToList();
                    output = NextOutput();
                    await ApplyAsync(confirmed);
                    if (!IsReadOnlyVersion)
                    {
                        foreach ((RedactionSpanEntity span, RedactionSpanEntity update) in unconfirmed)
                        {
                            span.Text = update.Text;
                        }
                        SaveWorking(); // so it isn't asked again
                    }
                }
            }
            catch (StaleRedactionSpansException stale)
            {
                MessageBox.Show(StaleSpansMessage(stale), "Modify Redaction", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show(UserError.Describe(ex, output, writing: true), "Modify Redaction", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            finally
            {
                SetBusy(false);
            }

            version.OutputPath = output;
            version.ReplacementPolicy = replacementPolicy;
            _versions.Update(version);
            RedactionChanged = true; // the new output is unverified; the caller resets the stale verdict
            ReloadVersions(selectLatest: false, select: version.Id);

            // Open the freshly redacted document in the system default application.
            OpenOutput(output);
        }

        // The plain-text spans whose position the user has to confirm (see NeedsConfirmation), each with a
        // copy holding the text it covers now. Empty when any other span doesn't line up, since confirming
        // these wouldn't be enough.
        private List<(RedactionSpanEntity Span, RedactionSpanEntity Confirmed)> ConfirmableSpans(string? sourceText) =>
            _selectedVersion?.FileType.ToLowerInvariant() is ".docx" or ".pdf" || RedactionService.UsesOrdinalSpanAddressing(_selectedVersion!.FileType)
                ? new()
                : ConfirmableSpans(sourceText, _working);

        internal static List<(RedactionSpanEntity Span, RedactionSpanEntity Confirmed)> ConfirmableSpans(
            string? sourceText, IReadOnlyList<RedactionSpanEntity> spans)
        {
            var result = new List<(RedactionSpanEntity, RedactionSpanEntity)>();
            if (sourceText is null)
            {
                return result;
            }
            foreach (RedactionSpanEntity span in TextSpanAnchoring.Unmatched(sourceText, spans))
            {
                if (!TextSpanAnchoring.NeedsConfirmation(sourceText, span))
                {
                    return new();
                }
                RedactionSpanEntity confirmed = Clone(span);
                confirmed.Text = TextSpanAnchoring.Slice(sourceText, span.CharacterStart, span.CharacterEnd);
                result.Add((span, confirmed));
            }
            return result;
        }

        // Shows the text each redaction would cover, all of them, since the user is vouching for every one.
        internal static string ConfirmSpansMessage(IReadOnlyList<(RedactionSpanEntity Span, RedactionSpanEntity Confirmed)> spans) =>
            "The text saved with these redactions doesn't match their position. This happens when a position was edited in " +
            "version 1.4.0 or earlier, or when the document has changed since. They will redact:" +
            Environment.NewLine + Environment.NewLine +
            string.Join(Environment.NewLine, spans.Select(s =>
                $"  Characters {s.Confirmed.CharacterStart}-{s.Confirmed.CharacterEnd}: \"{s.Confirmed.Text}\"")) +
            Environment.NewLine + Environment.NewLine +
            "Is this the text you want to redact?";

        // Explains why nothing was written when saved redactions no longer line up with the source.
        internal static string StaleSpansMessage(StaleRedactionSpansException stale)
        {
            const int Shown = 5;
            // Plain-text and CSV spans have no paragraph, so only their text (or position) is shown.
            var lines = stale.Unmatched.Take(Shown).Select(s => (s.ParagraphIndex >= 0, string.IsNullOrEmpty(s.Text)) switch
            {
                (true, true) => $"  Paragraph {s.ParagraphIndex + 1}, characters {s.CharacterStart}-{s.CharacterEnd}",
                (true, false) => $"  Paragraph {s.ParagraphIndex + 1}: \"{s.Text}\"",
                (false, true) => $"  Characters {s.CharacterStart}-{s.CharacterEnd}",
                (false, false) => $"  \"{s.Text}\""
            });
            string more = stale.Unmatched.Count > Shown ? $"{Environment.NewLine}  and {stale.Unmatched.Count - Shown} more" : string.Empty;
            return stale.Message + " No new redacted copy was written." +
                   Environment.NewLine + Environment.NewLine +
                   string.Join(Environment.NewLine, lines) + more +
                   Environment.NewLine + Environment.NewLine +
                   "The document may have changed since it was redacted. Redact it again from the main window " +
                   "to detect its current text, or edit or remove these redactions here.";
        }

        private static void OpenInDefaultApp(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not open the file: {ex.Message}", "Modify Redaction", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>Opens the new copy; tests replace it so nothing is launched.</summary>
        internal Action<string> OpenOutput = OpenInDefaultApp;

        /// <summary>
        /// Asks for a policy to use in place of a deleted one, given its name, the file type, the policies to
        /// choose from, and the last choice (or empty). Null cancels. Tests replace it to answer without a dialog.
        /// </summary>
        internal Func<string, string, IEnumerable<string>, string, string?> ChooseReplacementPolicy = (missing, fileType, policies, last) =>
        {
            using var form = new ReplacementPolicyForm(missing, fileType, policies, last);
            return form.ShowDialog(ActiveForm) == DialogResult.OK ? form.SelectedPolicy : null;
        };

        /// <summary>Whether a policy looks for names but the on-device model is missing; tests replace it.</summary>
        internal Func<PhileasPolicy, bool> NamesUnavailable = PhEyeModel.RequestedButUnavailable;

        /// <summary>Asks whether to write a copy without checking for names; tests replace it to answer.</summary>
        internal Func<string, bool> ConfirmWithoutNames = text =>
            MessageBox.Show(text, "Modify Redaction", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        private static string NamesUnavailableMessage(string fileType) =>
            "On-device name detection is unavailable, so names can't be checked for in this document's " +
            (string.Equals(fileType, ".xlsx", StringComparison.OrdinalIgnoreCase)
                ? "comments, headers, footers, and charts"
                : "shapes and charts") +
            ". Any that aren't in the list will be left readable. Reinstall Philter Desktop to restore name detection." +
            Environment.NewLine + Environment.NewLine + "Write the new copy anyway?";

        /// <summary>Shows why a version's policy can't be used; tests replace it to read the message.</summary>
        internal Action<string> ShowPolicyError = text =>
            MessageBox.Show(text, "Modify Redaction", MessageBoxButtons.OK, MessageBoxIcon.Error);

        // File types where re-redacting also filters text that isn't saved as a redaction (shapes, charts,
        // comments, headers and footers) or applies the policy's own settings (a PDF's always-redacted areas).
        internal static bool UsesPolicy(string fileType) => fileType.ToLowerInvariant() is ".docx" or ".xlsx" or ".pdf";

        // The named policy, or null when it no longer exists. Throws when it exists but can't be used.
        private PhileasPolicy? LoadPolicyOrThrow(string name)
        {
            PolicyEntity? entity = _policies.FindByName(name);
            if (entity is null)
            {
                return null;
            }
            PhileasPolicy policy = PolicyLoader.LoadSaved(name, entity.Json);
            // Merge the global always-redact/ignore lists like every other redaction path, so a
            // re-render (e.g. of docx drawings) still enforces them instead of letting terms reappear.
            GlobalLists.ApplyTerms(policy, GlobalLists.ParseTerms(_globalAlwaysRedact), GlobalLists.ParseTerms(_globalAlwaysIgnore));
            return policy;
        }

        private PhileasPolicy? LoadPolicy(string name)
        {
            try
            {
                return LoadPolicyOrThrow(name);
            }
            catch
            {
                return null;
            }
        }

        // --- Low-confidence (not-redacted) candidates -------------------------

        // Toggling on re-scans the source with the PhEye threshold lowered and lists the detections that
        // were found but fell below the threshold (so weren't redacted). Off clears them.
        private async void OnToggleLowConfidence(object? sender, EventArgs e)
        {
            if (_suppressLowConfidenceScan)
            {
                return;
            }
            if (!_showLowConfidence.Checked)
            {
                _lowConfidence = new List<RedactionSpanEntity>();
                _lowConfidenceSet = new HashSet<RedactionSpanEntity>();
                RefreshSpanList();
                return;
            }

            RedactionVersionEntity? version = _selectedVersion;
            if (version is null)
            {
                return;
            }
            if (!File.Exists(version.SourcePath))
            {
                MessageBox.Show(this,
                    "The original document was not found, so low-confidence candidates can't be shown:\n" + version.SourcePath,
                    "Modify Redaction", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UncheckLowConfidence();
                return;
            }

            SetBusy(true);
            try
            {
                List<RedactionSpanEntity> low = await Task.Run(() => DetectLowConfidence(version));

                // The user may have switched versions or toggled off while the scan ran.
                if (!ReferenceEquals(_selectedVersion, version) || !_showLowConfidence.Checked)
                {
                    return;
                }

                // Cap the list so a busy document can't flood it; keep the highest-confidence candidates.
                bool truncated = low.Count > MaxLowConfidenceRows;
                _lowConfidence = truncated ? low.Take(MaxLowConfidenceRows).ToList() : low;
                _lowConfidenceSet = new HashSet<RedactionSpanEntity>(_lowConfidence);
                RefreshSpanList();

                if (low.Count == 0)
                {
                    MessageBox.Show(this,
                        "No additional low-confidence candidates were found for this document.",
                        "Modify Redaction", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else if (truncated)
                {
                    MessageBox.Show(this,
                        $"Found {low.Count} low-confidence candidates; showing the {MaxLowConfidenceRows} highest-confidence.",
                        "Modify Redaction", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not scan for low-confidence candidates: " + ex.Message,
                    "Modify Redaction", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UncheckLowConfidence();
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void UncheckLowConfidence()
        {
            _suppressLowConfidenceScan = true;
            _showLowConfidence.Checked = false;
            _suppressLowConfidenceScan = false;
        }

        // Re-detects on the source with the PhEye threshold lowered, and returns the detections that the
        // policy's real threshold would NOT redact (everything found by the lowered scan that the normal
        // scan doesn't). Runs off the UI thread. Empty when the policy uses no PhEye (AI) detection —
        // pattern/dictionary filters use a fixed confidence, so they have no sub-threshold candidates.
        private List<RedactionSpanEntity> DetectLowConfidence(RedactionVersionEntity version)
        {
            PhileasPolicy? normalPolicy = LoadPolicy(version.Policy);
            PhileasPolicy? loweredPolicy = LoadPolicy(version.Policy);
            if (normalPolicy is null || loweredPolicy is null
                || loweredPolicy.Identifiers?.PhEyes is not { Count: > 0 })
            {
                return new List<RedactionSpanEntity>();
            }

            LowerPhEyeThresholds(loweredPolicy);

            string ctx = string.IsNullOrWhiteSpace(version.Context) ? "context" : version.Context;
            FilterService filterService = SharedFilterService.Instance;
            string source = version.SourcePath;
            string worksheet = _versions.WorksheetFor(version);

            // Verify() mutates the policy it's given (PhEyeModel.Prepare), so each pass gets its own copy.
            IReadOnlyList<RedactionSpanEntity> Detect(PhileasPolicy policy)
            {
                VerificationOutcome outcome = RedactionVerifier.Verify(source, policy, ctx, filterService,
                    sourcePath: source, worksheet: worksheet);
                // Otherwise a scan that couldn't finish would say there are no candidates.
                return outcome.Status == VerificationStatus.Error ? throw new InvalidOperationException(outcome.Error) : outcome.Residuals;
            }
            var redacted = Detect(normalPolicy);
            var everything = Detect(loweredPolicy);

            var redactedKeys = redacted.Select(SpanKey).ToHashSet();
            return everything
                .Where(r => !redactedKeys.Contains(SpanKey(r)))
                .OrderByDescending(r => r.Confidence)
                .ToList();
        }

        private static void LowerPhEyeThresholds(PhileasPolicy policy)
        {
            foreach (PhEye phEye in policy.Identifiers!.PhEyes!)
            {
                if (phEye.PhEyeConfiguration is { } config)
                {
                    // Scan a margin below this filter's own threshold — never below the safety floor, and
                    // never stricter than the real threshold — so the band adapts to each policy.
                    double original = config.Threshold;
                    config.Threshold = Math.Min(original, Math.Max(MinLowConfidenceScanThreshold, original - LowConfidenceMargin));
                }
                phEye.Thresholds = new Dictionary<string, double>(); // drop any per-label confidence gates
            }
        }

        // Identity of a detection independent of which run produced it, for diffing the two scans.
        private static string SpanKey(RedactionSpanEntity s) =>
            $"{s.PageNumber}|{s.ParagraphIndex}|{s.CharacterStart}|{s.CharacterEnd}|{s.Text}";

        // The engine's confidence in a detection, shown as a percentage. Blank for user-added spans
        // (which carry no detection) and any span with no recorded confidence.
        private static string ConfidenceText(RedactionSpanEntity s) =>
            s.UserAdded || s.Confidence <= 0 ? string.Empty : $"{s.Confidence * 100:0}%";

        private string DescribeLocation(RedactionSpanEntity s)
        {
            if (s.PageNumber > 0)
            {
                return $"Page {s.PageNumber}";
            }
            if (s.ParagraphIndex < 0)
            {
                return string.Empty;
            }
            // The "paragraph index" doubles as a cell ordinal (spreadsheets) or field ordinal (email);
            // label it for what it actually is so the location isn't misleading.
            return _selectedVersion?.FileType.ToLowerInvariant() switch
            {
                ".xlsx" or ".csv" => $"Cell {s.ParagraphIndex + 1}",
                ".eml" or ".msg" => $"Field {s.ParagraphIndex + 1}",
                _ => $"¶ {s.ParagraphIndex + 1}"
            };
        }

        // PDF spans are located by page + coordinates, not character offsets, so leave start/stop blank.
        private static string StartText(RedactionSpanEntity s) =>
            s.PageNumber > 0 ? string.Empty : s.CharacterStart.ToString();

        private static string StopText(RedactionSpanEntity s) =>
            s.PageNumber > 0 ? string.Empty : s.CharacterEnd.ToString();

        private static RedactionSpanEntity Clone(RedactionSpanEntity s) => new()
        {
            VersionId = s.VersionId,
            Order = s.Order,
            Text = s.Text,
            Replacement = s.Replacement,
            Classification = s.Classification,
            // Carry the explanation detail too — the Type column reads FilterType when there's no
            // classification, and a re-saved version must keep the "why was this flagged" data.
            FilterType = s.FilterType,
            Confidence = s.Confidence,
            Pattern = s.Pattern,
            Window = new List<string>(s.Window),
            UserAdded = s.UserAdded,
            CharacterStart = s.CharacterStart,
            CharacterEnd = s.CharacterEnd,
            ParagraphIndex = s.ParagraphIndex,
            PageNumber = s.PageNumber,
            LowerLeftX = s.LowerLeftX,
            LowerLeftY = s.LowerLeftY,
            UpperRightX = s.UpperRightX,
            UpperRightY = s.UpperRightY
        };

        // Sorts span-list rows by a chosen column. Numeric columns (confidence, character offsets, the
        // location ordinal) compare by the row's underlying RedactionSpanEntity value so they order
        // numerically; the rest compare by displayed text. Equal keys keep their natural (stored) order.
        private sealed class SpanColumnSorter : IComparer
        {
            public int Column { get; set; } = -1;
            public bool Descending { get; set; }

            public int Compare(object? a, object? b)
            {
                var xi = (ListViewItem)a!;
                var yi = (ListViewItem)b!;
                int cmp = CompareCore(xi, yi);
                if (cmp == 0 && xi.Tag is RedactionSpanEntity xs && yi.Tag is RedactionSpanEntity ys)
                {
                    cmp = xs.Order.CompareTo(ys.Order);
                }
                return Descending ? -cmp : cmp;
            }

            private int CompareCore(ListViewItem xi, ListViewItem yi)
            {
                if (xi.Tag is not RedactionSpanEntity x || yi.Tag is not RedactionSpanEntity y)
                {
                    return CompareText(xi, yi);
                }
                return Column switch
                {
                    1 => x.Confidence.CompareTo(y.Confidence),          // Confidence
                    4 => x.CharacterStart.CompareTo(y.CharacterStart),  // Start
                    5 => x.CharacterEnd.CompareTo(y.CharacterEnd),      // Stop
                    6 => LocationKey(x).CompareTo(LocationKey(y)),      // Location
                    _ => CompareText(xi, yi)                            // Type, Text, Replacement
                };
            }

            private int CompareText(ListViewItem xi, ListViewItem yi) =>
                string.Compare(CellText(xi), CellText(yi), StringComparison.CurrentCultureIgnoreCase);

            private string CellText(ListViewItem item) =>
                Column >= 0 && Column < item.SubItems.Count ? item.SubItems[Column].Text : string.Empty;

            // Location shows a PDF page or a paragraph/cell/field ordinal; order by that number.
            private static long LocationKey(RedactionSpanEntity s) =>
                s.PageNumber > 0 ? s.PageNumber : s.ParagraphIndex;
        }
    }
}
