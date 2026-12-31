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

using System.Text;
using Phileas.Model;
using Phileas.Services;
using Phileas.Services.Pdf;
using Phileas.Services.Office;
using PhilterData;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop
{
    /// <summary>
    /// Core (UI-independent) redaction logic: resolving output paths, redacting a single file by
    /// type (capturing the applied spans), and re-applying an edited span set to the source.
    /// </summary>
    internal static class RedactionService
    {
        /// <summary>Default replacement used for user-added spans that don't specify one.</summary>
        public const string DefaultReplacement = "{{{REDACTED-custom}}}";

        /// <summary>
        /// Default output file-name suffix. Deliberately "_redacted-draft" rather than "_redacted" so
        /// the name doesn't imply the output is verified safe — redaction is statistical and must be
        /// reviewed by a person before the file is shared.
        /// </summary>
        public const string DefaultSuffix = "_redacted-draft";

        /// <summary>
        /// Returns a usable file-name suffix: the configured value with invalid file-name characters
        /// removed, or <see cref="DefaultSuffix"/> when it is empty/whitespace.
        /// </summary>
        public static string NormalizeSuffix(string? suffix)
        {
            if (string.IsNullOrWhiteSpace(suffix))
            {
                return DefaultSuffix;
            }
            string cleaned = string.Concat(suffix.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
            return cleaned.Length == 0 ? DefaultSuffix : cleaned;
        }

        /// <summary>Builds the redacted output file name (<c>name + suffix + ext</c>) for a source path.</summary>
        public static string ApplySuffix(string sourcePath, string? suffix) =>
            $"{Path.GetFileNameWithoutExtension(sourcePath)}{NormalizeSuffix(suffix)}{OutputExtension(sourcePath)}";

        /// <summary>
        /// The extension the redacted output takes for a given source. It matches the input except for
        /// Outlook <c>.msg</c> files, which are written back as standard <c>.eml</c> — the proprietary
        /// <c>.msg</c> container is read, but not faithfully rewritten.
        /// </summary>
        public static string OutputExtension(string sourcePath)
        {
            string ext = Path.GetExtension(sourcePath);
            return ext.Equals(".msg", StringComparison.OrdinalIgnoreCase) ? ".eml" : ext;
        }

        /// <summary>
        /// The file extensions Philter Desktop can redact (legacy binary Word .doc is not supported).
        /// This is the single source of truth used by the UI file pickers/drag-drop. Email files
        /// (<c>.eml</c>, <c>.msg</c>) are redacted to <c>.eml</c> (see <see cref="OutputExtension"/>).
        /// </summary>
        public static readonly string[] SupportedExtensions = { ".txt", ".docx", ".pdf", ".rtf", ".xlsx", ".csv", ".eml", ".msg" };

        /// <summary>Returns true if the file's extension is a supported, redactable type.</summary>
        public static bool IsSupported(string path) =>
            SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// True for formats whose redaction spans are located by an <b>ordinal</b> — a spreadsheet cell
        /// (<c>.xlsx</c>, <c>.csv</c>) or an email field (<c>.eml</c>, <c>.msg</c>) — rather than a
        /// user-addressable position. For these, Modify Redaction can review, remove, or change the
        /// replacement of a span, but a span cannot be <i>added</i> by hand (there's no position to pick,
        /// and a hand-placed span couldn't be matched back to a cell/field). Accepts a path or a bare
        /// extension (e.g. <c>".csv"</c>).
        /// </summary>
        public static bool UsesOrdinalSpanAddressing(string pathOrExtension)
        {
            string ext = pathOrExtension.StartsWith('.') ? pathOrExtension : Path.GetExtension(pathOrExtension);
            return ext.ToLowerInvariant() is ".xlsx" or ".csv" or ".eml" or ".msg";
        }

        /// <summary>
        /// Computes the redacted output path for an input file, honoring the output-location
        /// setting and appending the configured suffix (default "_redacted-draft") while preserving
        /// the extension.
        /// </summary>
        public static string GetOutputPath(string inputPath, SettingsEntity settings) =>
            GetOutputPath(inputPath, settings.OutputToOriginalLocation, settings.CustomOutputFolder, settings.RedactedSuffix);

        /// <summary>
        /// The redacted output path from the output-location pieces (rather than a whole
        /// <see cref="SettingsEntity"/>), so callers that only carry those options — e.g. Modify
        /// Redaction — resolve the path exactly the same way as the main redaction paths.
        /// </summary>
        public static string GetOutputPath(string inputPath, bool outputToOriginalLocation, string? customOutputFolder, string? suffix)
        {
            string directory = outputToOriginalLocation
                ? Path.GetDirectoryName(inputPath) ?? string.Empty
                : customOutputFolder ?? string.Empty;

            return Path.Combine(directory, ApplySuffix(inputPath, suffix));
        }

        /// <summary>
        /// Returns <paramref name="desiredPath"/> if no file is already there, otherwise the next free
        /// name with a counter suffix — <c>name (2).ext</c>, <c>name (3).ext</c>, … — so two source
        /// files with the same name (from different folders) don't silently overwrite each other in a
        /// shared output folder. Used by the direct-write paths (queue, CLI, Find &amp; Redact);
        /// the preview forms' Save dialog handles overwrites itself.
        /// </summary>
        public static string GetUniqueOutputPath(string desiredPath)
        {
            if (!File.Exists(desiredPath))
            {
                return desiredPath;
            }

            string dir = Path.GetDirectoryName(desiredPath) ?? string.Empty;
            string name = Path.GetFileNameWithoutExtension(desiredPath);
            string ext = Path.GetExtension(desiredPath); // includes the leading dot (or empty)

            for (int counter = 2; counter < 100_000; counter++)
            {
                string candidate = Path.Combine(dir, $"{name} ({counter}){ext}");
                if (!File.Exists(candidate))
                {
                    return candidate;
                }
            }

            // Pathological fallback (should never happen): a name that can't collide.
            return Path.Combine(dir, $"{name} ({Guid.NewGuid():N}){ext}");
        }

        /// <summary>
        /// The actual redacted-output path for a document: the latest version whose stored output
        /// still exists on disk (honoring a custom Save-As location or a later Modify-Redaction
        /// output), falling back to <paramref name="defaultPath"/>.
        /// </summary>
        /// <param name="versionsOldestFirst">The document's versions, ordered oldest-to-newest.</param>
        public static string ResolveOutputPath(IEnumerable<RedactionVersionEntity> versionsOldestFirst, string defaultPath)
        {
            string? stored = versionsOldestFirst
                .Where(v => !string.IsNullOrEmpty(v.OutputPath) && File.Exists(v.OutputPath))
                .Select(v => v.OutputPath)
                .LastOrDefault();
            return stored ?? defaultPath;
        }

        /// <summary>
        /// The folder to open a "Save redacted file" dialog in: the folder the user last saved a
        /// preview to (if it still exists), otherwise the suggested output folder, otherwise the
        /// source file's folder.
        /// </summary>
        public static string InitialSaveDirectory(SettingsEntity settings, string suggestedPath, string sourcePath)
        {
            if (!string.IsNullOrEmpty(settings.LastSaveFolder) && Directory.Exists(settings.LastSaveFolder))
            {
                return settings.LastSaveFolder;
            }
            string? dir = Path.GetDirectoryName(suggestedPath);
            return !string.IsNullOrEmpty(dir) ? dir : (Path.GetDirectoryName(sourcePath) ?? string.Empty);
        }

        /// <summary>
        /// Redacts using all the per-run options carried by <paramref name="settings"/> (OCR, Word/Excel
        /// metadata scrubbing, email-header handling). Every entry point (queue, watched folders, CLI,
        /// Find &amp; Redact) goes through here so they redact identically — no call site can forget an
        /// option (the cause of).
        /// </summary>
        public static Task<List<RedactionSpanEntity>> RedactFileAsync(
            string inputPath,
            string outputPath,
            PhileasPolicy policy,
            string context,
            SettingsEntity settings,
            FilterService? filterService = null,
            bool highlight = false,
            IReadOnlyCollection<int>? fullyRedactedColumns = null,
            string? worksheet = null) =>
            RedactFileAsync(
                inputPath, outputPath, policy, context, filterService, highlight, fullyRedactedColumns,
                worksheet: worksheet,
                wordScrub: DocumentMetadata.OptionsFor(settings),
                ocrScannedPdfs: settings.OcrScannedPdfs,
                ocrTextCoverage: settings.OcrTextCoverageThreshold,
                ocrImageCoverage: settings.OcrImageCoverageThreshold,
                ocrMaxPages: settings.OcrMaxPages,
                scrubEmailHeaders: settings.ScrubEmailHeaders,
                removeCommonEmailHeaders: settings.RemoveCommonEmailHeaders,
                removeEmailDateHeader: settings.RemoveEmailDateHeader,
                removeEmailAttachments: settings.RemoveEmailAttachments,
                // Inline-image removal is a dependent option: only when the parent (remove attachments) is on.
                removeEmailInlineImages: settings.RemoveEmailAttachments && settings.RemoveEmailInlineImages,
                redactOfficeHeadersFooters: settings.RedactOfficeHeadersFooters,
                redactOfficeCharts: settings.RedactOfficeCharts,
                redactCachedFormulaValues: settings.RedactCachedFormulaValues,
                redactPivotCaches: settings.RedactPivotCaches,
                removeUninspectableEmbeddedObjects: settings.RemoveUninspectableEmbeddedObjects,
                redactRecurringImages: settings.RedactRecurringImages,
                pdfOutputQuality: settings.PdfOutputQuality);

        /// <summary>
        /// Throws a <see cref="DocumentLoadException"/> naming the file when another program (such as Word)
        /// has it open in a way that stops the redactors reading it.
        /// </summary>
        internal static void EnsureInputNotInUse(string inputPath)
        {
            try
            {
                // The same access the redactors use (File.ReadAllBytes and similar).
                using FileStream stream = new(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (IOException ex) when (UserError.IsFileInUse(ex))
            {
                throw new DocumentLoadException(
                    $"\"{Path.GetFileName(inputPath)}\" is open in another program (such as Microsoft Word), " +
                    "so it can't be redacted. Close it and try again.");
            }
        }

        /// <summary>
        /// Redacts <paramref name="inputPath"/> to <paramref name="outputPath"/> using
        /// <paramref name="policy"/>, dispatching by file type, and returns the spans it applied
        /// (so they can be stored and later edited / re-applied).
        /// </summary>
        public static async Task<List<RedactionSpanEntity>> RedactFileAsync(
            string inputPath,
            string outputPath,
            PhileasPolicy policy,
            string context,
            FilterService? filterService = null,
            bool highlight = false,
            IReadOnlyCollection<int>? fullyRedactedColumns = null,
            string? worksheet = null,
            WordScrubOptions wordScrub = WordScrubOptions.None,
            bool ocrScannedPdfs = false,
            double ocrTextCoverage = 0.01,
            double ocrImageCoverage = 0.5,
            int ocrMaxPages = 0,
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
            PdfOutputQuality pdfOutputQuality = PdfOutputQuality.Balanced)
        {
            filterService ??= new FilterService();

            // Inject the bundled on-device PhEye model path into any PhEye filters the policy
            // enables (or strip them if no model is bundled), so name detection runs locally.
            PhEyeModel.Prepare(policy);
            DocumentFilter document = filterService.ForDocument(policy, context);

            string extension = Path.GetExtension(inputPath).ToLowerInvariant();

            EnsureInputNotInUse(inputPath);

            // Word/Excel files that are password-protected or corrupt fail deep inside the Open XML SDK
            // with an opaque "corrupt data" error. Detect those up front and surface a clear message.
            if (extension == ".docx" || extension == ".xlsx")
            {
                string app = extension == ".docx" ? "Word" : "Excel";
                switch (OfficeDocument.Inspect(inputPath))
                {
                    case OfficeFileState.PasswordProtected:
                        throw new DocumentLoadException(
                            $"\"{Path.GetFileName(inputPath)}\" is password-protected, so it can't be redacted. " +
                            $"Open it in {app}, remove the password (File → Info → Protect Document), save it, and try again.");
                    case OfficeFileState.NotReadable:
                        throw new DocumentLoadException(
                            $"\"{Path.GetFileName(inputPath)}\" could not be opened. It may be corrupted, or it may not be a real {app} file.");
                }
            }

            if (extension == ".docx")
            {
                // Word redaction is synchronous; run it off the calling thread. highlight applies
                // only to Word documents. Returns the paragraph-indexed spans it applied.
                (byte[] docx, List<OfficeRedactionSpan> docxSpans) = await Task.Run(() => document.Complete(filter => WordDocumentRedactor.Redact(
                    File.ReadAllBytes(inputPath),
                    filter,
                    highlight,
                    redactOfficeHeadersFooters,
                    redactOfficeCharts,
                    removeUninspectableEmbeddedObjects)));
                await SafeOutput.WriteAsync(outputPath, docx);
                if (wordScrub != WordScrubOptions.None)
                {
                    await Task.Run(() => DocumentMetadata.ScrubDocx(outputPath, wordScrub));
                }
                return OfficeSpanMapping.ToEntities(docxSpans);
            }

            if (extension == ".eml" || extension == ".msg")
            {
                // Email (.eml round-trips; .msg is read and written back as .eml). Field-indexed spans.
                return await Task.Run(() => EmailRedactor.Redact(
                    inputPath,
                    outputPath,
                    document.Filter,
                    scrubEmailHeaders,
                    removeCommonEmailHeaders,
                    removeEmailDateHeader,
                    removeEmailAttachments,
                    removeEmailInlineImages));
            }

            if (extension == ".rtf")
            {
                // RTF is redacted via the RichTextBox engine (preserves control words/formatting).
                return await Task.Run(() => RtfRedactor.Redact(
                    inputPath,
                    outputPath,
                    document.Filter));
            }

            if (extension == ".xlsx")
            {
                // Spreadsheet: redact per cell; optionally fully redact selected columns.
                await Task.Run(() => EnsureWorksheetExists(inputPath, worksheet));
                (byte[] xlsx, List<OfficeRedactionSpan> xlsxSpans) = await Task.Run(() => document.Complete(filter => XlsxRedactor.Redact(
                    File.ReadAllBytes(inputPath),
                    filter,
                    fullyRedactedColumns,
                    worksheet,
                    redactOfficeHeadersFooters,
                    redactOfficeCharts,
                    redactCachedFormulaValues,
                    redactPivotCaches,
                    removeUninspectableEmbeddedObjects)));
                await SafeOutput.WriteAsync(outputPath, xlsx);
                // Strip identifying document properties so the redacted spreadsheet doesn't leak them
                // (same "Remove document metadata" setting that governs Word).
                if (wordScrub.HasFlag(WordScrubOptions.Metadata))
                {
                    await Task.Run(() => DocumentMetadata.ScrubXlsx(outputPath));
                }
                return OfficeSpanMapping.ToEntities(xlsxSpans);
            }

            if (extension == ".csv")
            {
                // CSV: redact per field; optionally fully redact selected columns.
                return await Task.Run(() => CsvRedactor.Redact(
                    inputPath,
                    outputPath,
                    document.Filter,
                    fullyRedactedColumns));
            }

            if (extension == ".pdf")
            {
                byte[] input = await File.ReadAllBytesAsync(inputPath);
                (byte[] pdf, List<RedactionSpanEntity> pdfSpans) = await RedactPdfBytesAsync(
                    input, policy, context, filterService, ocrScannedPdfs, ocrTextCoverage, ocrImageCoverage, ocrMaxPages,
                    redactRecurringImages, pdfOutputQuality);
                await SafeOutput.WriteAsync(outputPath, pdf);
                return pdfSpans;
            }

            // Plain text. Run the filter off the calling thread too (consistent with the other
            // formats), so a large .txt — especially with on-device name detection — never blocks the
            // UI thread that drives the queue/preview.
            Encoding textEncoding = TextEncodingDetector.Detect(inputPath); // preserve the source encoding/BOM

            // A very large .txt is streamed in overlapping windows so neither the whole input nor the whole
            // filtered output is ever resident (avoids a memory spike / OutOfMemoryException). Normal-sized
            // files take the simpler whole-string path, which is byte-for-byte identical.
            if (new FileInfo(inputPath).Length > TextStreamRedactor.StreamAboveBytes)
            {
                List<Span> streamed = await Task.Run(() =>
                    TextStreamRedactor.Redact(inputPath, outputPath, document.Filter, textEncoding));
                return MapTextSpans(streamed);
            }

            string text = await File.ReadAllTextAsync(inputPath);
            TextFilterResult textResult = await Task.Run(() => document.Filter(text));
            await SafeOutput.WriteTextAsync(outputPath, textResult.FilteredText, textEncoding);
            return MapTextSpans(textResult.Spans);
        }

        /// <summary>
        /// Re-applies an explicit (edited) span set to the original source, writing a new redacted
        /// document at <paramref name="outputPath"/>. Used by the Modify Redaction feature.
        /// </summary>
        public static async Task ApplySpansAsync(
            string sourcePath,
            string outputPath,
            string fileType,
            bool highlight,
            IReadOnlyList<RedactionSpanEntity> spans,
            PhileasPolicy? policy = null,
            FilterService? filterService = null,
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
            string? worksheet = null,
            bool redactRecurringImages = false,
            PdfOutputQuality pdfOutputQuality = PdfOutputQuality.Balanced)
        {
            filterService ??= new FilterService();
            if (policy is not null)
            {
                // Point name detection at the on-device model. Without a model path the engine would send
                // the text to a web service instead.
                PhEyeModel.Prepare(policy);
            }
            switch (fileType.ToLowerInvariant())
            {
                case ".docx":
                    DocumentFilter? docxFilter = policy is null ? null : filterService.ForDocument(policy, string.Empty);
                    Func<string, TextFilterResult>? docxDrawingFilter = SavedRedactionFilter.Wrap(docxFilter is null ? null : docxFilter.Filter, spans);
                    await Task.Run(() =>
                    {
                        // Re-anchor saved spans to the source's current text, and refuse (before writing
                        // anything) rather than redact the wrong characters when one can't be placed.
                        List<OfficeRedactionSpan> officeSpans = OfficeSpanMapping.ToOfficeSpans(spans);
                        WordSpanAnchoring.Result anchored = WordSpanAnchoring.Anchor(WordDocumentRedactor.ReadParagraphs(sourcePath), officeSpans);
                        if (anchored.Unmatched.Count > 0)
                        {
                            throw new StaleRedactionSpansException(anchored.Unmatched);
                        }
                        byte[] Apply() => WordDocumentRedactor.ApplySpans(File.ReadAllBytes(sourcePath), officeSpans, highlight, docxDrawingFilter, redactOfficeCharts, removeUninspectableEmbeddedObjects);
                        SafeOutput.Write(outputPath, docxFilter is null ? Apply() : docxFilter.Complete(_ => Apply()));
                    });
                    if (wordScrub != WordScrubOptions.None)
                    {
                        await Task.Run(() => DocumentMetadata.ScrubDocx(outputPath, wordScrub));
                    }
                    break;
                case ".pdf":
                    await ApplyPdfSpansAsync(sourcePath, outputPath, spans, policy, filterService, redactRecurringImages, pdfOutputQuality);
                    break;
                case ".eml":
                case ".msg":
                    await Task.Run(() => EmailRedactor.ApplySpans(sourcePath, outputPath, spans, scrubEmailHeaders, removeCommonEmailHeaders, removeEmailDateHeader, removeEmailAttachments, removeEmailInlineImages));
                    break;
                case ".rtf":
                    await Task.Run(() => RtfRedactor.ApplySpans(sourcePath, outputPath, spans));
                    break;
                case ".xlsx":
                    // Comments and (optionally) header/footer text aren't stored by position, so re-redact
                    // them via the policy filter as Modify re-renders the output.
                    DocumentFilter? workbookFilter = policy is null ? null : filterService.ForDocument(policy, string.Empty);
                    Func<string, TextFilterResult>? xlsxFilter = SavedRedactionFilter.Wrap(workbookFilter is null ? null : workbookFilter.Filter, spans);
                    await Task.Run(() => EnsureWorksheetExists(sourcePath, worksheet));
                    await Task.Run(() =>
                    {
                        byte[] Apply() => XlsxRedactor.ApplySpans(File.ReadAllBytes(sourcePath), OfficeSpanMapping.ToOfficeSpans(spans), worksheet, xlsxFilter, redactOfficeHeadersFooters, redactOfficeCharts, redactCachedFormulaValues, redactPivotCaches, removeUninspectableEmbeddedObjects);
                        SafeOutput.Write(outputPath, workbookFilter is null ? Apply() : workbookFilter.Complete(_ => Apply()));
                    });
                    if (wordScrub.HasFlag(WordScrubOptions.Metadata))
                    {
                        await Task.Run(() => DocumentMetadata.ScrubXlsx(outputPath));
                    }
                    break;
                case ".csv":
                    await Task.Run(() =>
                    {
                        // Spans are applied by field ordinal and offsets, so refuse (before writing anything)
                        // rather than redact the wrong fields when the source has changed.
                        List<RedactionSpanEntity> unmatched = CsvRedactor.FindUnmatched(sourcePath, spans);
                        if (unmatched.Count > 0)
                        {
                            throw new StaleRedactionSpansException(unmatched);
                        }
                        CsvRedactor.ApplySpans(sourcePath, outputPath, spans);
                    });
                    break;
                default:
                    await ApplyTextSpansAsync(sourcePath, outputPath, spans);
                    break;
            }
        }

        // --- Capture mapping --------------------------------------------------

        private static List<RedactionSpanEntity> MapTextSpans(IList<Span> spans)
        {
            var list = new List<RedactionSpanEntity>();
            int order = 0;
            foreach (Span s in spans.OrderBy(s => s.CharacterStart))
            {
                var entity = new RedactionSpanEntity
                {
                    Order = order++,
                    ParagraphIndex = -1,
                    CharacterStart = s.CharacterStart,
                    CharacterEnd = s.CharacterEnd,
                    Text = s.Text ?? string.Empty,
                    Replacement = s.Replacement ?? string.Empty,
                    Classification = s.Classification ?? string.Empty
                };
                SpanExplanation.Populate(entity, s);
                list.Add(entity);
            }
            return list;
        }

        /// <summary>
        /// Maps the engine's PDF spans to list entries. A page read both from its own text and with OCR gives the
        /// same value twice, and OCR can misread it or find more or less of it. Those are listed once, with a box
        /// that covers both, so that removing the entry in the preview or Modify Redaction uncovers the value.
        /// Matches from the same reading are different values, so they always stay separate.
        /// </summary>
        /// <param name="ownText">The lines of the page's own text, on the pages that were read both ways.</param>
        internal static List<RedactionSpanEntity> MapPdfSpans(IList<Span> spans, IReadOnlyList<PdfLine>? ownText = null)
        {
            var list = new List<RedactionSpanEntity>();
            var own = new HashSet<RedactionSpanEntity>();
            foreach (Span s in spans)
            {
                var entity = new RedactionSpanEntity
                {
                    ParagraphIndex = -1,
                    Text = s.Text ?? string.Empty,
                    Replacement = s.Replacement ?? string.Empty,
                    Classification = s.Classification ?? string.Empty,
                    PageNumber = s.PageNumber,
                    LowerLeftX = s.LowerLeftX,
                    LowerLeftY = s.LowerLeftY,
                    UpperRightX = s.UpperRightX,
                    UpperRightY = s.UpperRightY
                };
                SpanExplanation.Populate(entity, s);
                list.Add(entity);
                if (ownText?.Any(line => IsFrom(line, s)) == true)
                {
                    own.Add(entity);
                }
            }

            foreach (RedactionSpanEntity ocr in own.Count == 0 ? new() : list.Where(e => !own.Contains(e)).ToList())
            {
                List<RedactionSpanEntity> same = list.FindAll(e => own.Contains(e) && IsSamePlace(e, ocr));
                if (same.Count == 0)
                {
                    continue;
                }
                // The page's own text is exact, so it is the one listed unless OCR's match covers more: several
                // matches, or text beyond the only one. OCR boxes have a margin, which is less than their height.
                double height = ocr.UpperRightY - ocr.LowerLeftY;
                bool ocrHasMore = same.Count > 1
                    || ocr.LowerLeftX < same[0].LowerLeftX - height || ocr.UpperRightX > same[0].UpperRightX + height;
                RedactionSpanEntity kept = ocrHasMore ? ocr : same[0];

                same.Add(ocr);
                (kept.LowerLeftX, kept.LowerLeftY, kept.UpperRightX, kept.UpperRightY) = (
                    same.Min(e => e.LowerLeftX), same.Min(e => e.LowerLeftY),
                    same.Max(e => e.UpperRightX), same.Max(e => e.UpperRightY));
                int at = list.FindIndex(same.Contains);
                list.RemoveAll(same.Contains);
                list.Insert(at, kept);
                own.Add(kept);
            }

            for (int i = 0; i < list.Count; i++)
            {
                list[i].Order = i;
            }
            return list;
        }

        // Whether a span is a match in this line: it has the line's text and position.
        private static bool IsFrom(PdfLine line, Span s)
        {
            if (line.PageNumber != s.PageNumber || s.CharacterStart < 0 || s.CharacterEnd > line.Text.Length
                || s.CharacterEnd <= s.CharacterStart || line.Text[s.CharacterStart..s.CharacterEnd] != s.Text)
            {
                return false;
            }
            List<CharBox> boxes = line.CharBoxes.Skip(s.CharacterStart).Take(s.CharacterEnd - s.CharacterStart).OfType<CharBox>().ToList();
            return boxes.Count > 0 && boxes.Min(b => b.Left) == s.LowerLeftX && boxes.Min(b => b.Bottom) == s.LowerLeftY;
        }

        // On the same page and the same line, sharing more than half of the narrower one. The heights must agree
        // too: on a tilted scan a long match has a tall box, which can cover a short value on the next line.
        private static bool IsSamePlace(RedactionSpanEntity a, RedactionSpanEntity b)
        {
            double width = Math.Min(a.UpperRightX, b.UpperRightX) - Math.Max(a.LowerLeftX, b.LowerLeftX);
            double height = Math.Min(a.UpperRightY, b.UpperRightY) - Math.Max(a.LowerLeftY, b.LowerLeftY);
            return a.PageNumber == b.PageNumber && width > 0 && height > 0
                && width > Math.Min(a.UpperRightX - a.LowerLeftX, b.UpperRightX - b.LowerLeftX) / 2
                && height > Math.Max(a.UpperRightY - a.LowerLeftY, b.UpperRightY - b.LowerLeftY) / 2;
        }

        // --- Re-apply ---------------------------------------------------------

        private static async Task ApplyTextSpansAsync(string sourcePath, string outputPath, IReadOnlyList<RedactionSpanEntity> spans)
        {
            Encoding textEncoding = TextEncodingDetector.Detect(sourcePath); // preserve the source encoding/BOM
            string text = await File.ReadAllTextAsync(sourcePath);

            // Spans are applied by character position (start/stop), regardless of how they originated, so
            // refuse (before writing anything) rather than redact the wrong characters when the source has
            // changed since they were saved.
            List<RedactionSpanEntity> unmatched = TextSpanAnchoring.Unmatched(text, spans);
            if (unmatched.Count > 0)
            {
                throw new StaleRedactionSpansException(unmatched);
            }

            var ranges = new List<ReplacementRange>();
            foreach (RedactionSpanEntity s in spans)
            {
                if (s.CharacterStart >= 0 && s.CharacterEnd <= text.Length && s.CharacterEnd > s.CharacterStart)
                {
                    string repl = string.IsNullOrEmpty(s.Replacement) ? DefaultReplacement : s.Replacement;
                    ranges.Add(new ReplacementRange(s.CharacterStart, s.CharacterEnd, repl));
                }
            }

            var sb = new StringBuilder(text);
            foreach (ReplacementRange r in RedactionSpanMath.ResolveNonOverlapping(ranges).OrderByDescending(r => r.Start))
            {
                sb.Remove(r.Start, r.End - r.Start);
                sb.Insert(r.Start, r.Replacement ?? string.Empty);
            }
            await SafeOutput.WriteTextAsync(outputPath, sb.ToString(), textEncoding);
        }

        // The engine skips every worksheet with another name, so a missing one would give a copy with nothing
        // redacted that looks like a success.
        private static void EnsureWorksheetExists(string path, string? worksheet)
        {
            if (!string.IsNullOrEmpty(worksheet) && !XlsxRedactor.ReadSheetNames(path).Contains(worksheet, StringComparer.Ordinal))
            {
                throw new DocumentLoadException(
                    $"No redacted copy was written, because the worksheet '{worksheet}' is no longer in " +
                    $"\"{Path.GetFileName(path)}\". It may have been renamed or deleted. Change its name back, or use " +
                    "Redact Spreadsheet to choose a worksheet and redact the workbook again.");
            }
        }

        private static async Task ApplyPdfSpansAsync(
            string sourcePath, string outputPath, IReadOnlyList<RedactionSpanEntity> spans,
            PhileasPolicy? policy, FilterService filterService, bool redactRecurringImages = false,
            PdfOutputQuality pdfOutputQuality = PdfOutputQuality.Balanced)
        {
            byte[] bytes = await File.ReadAllBytesAsync(sourcePath);
            byte[] outBytes = await ApplyPdfSpansToBytesAsync(bytes, spans, policy, filterService, redactRecurringImages, pdfOutputQuality);
            await SafeOutput.WriteAsync(outputPath, outBytes);
        }

        /// <summary>
        /// Redacts a PDF in memory using every PDF option in <paramref name="settings"/> (OCR, recurring
        /// images, output quality), so the preview redacts exactly as the queue does.
        /// </summary>
        public static Task<(byte[] Document, List<RedactionSpanEntity> Spans)> RedactPdfBytesAsync(
            byte[] input, PhileasPolicy policy, string context, SettingsEntity settings, FilterService? filterService = null) =>
            RedactPdfBytesAsync(input, policy, context, filterService,
                ocrScannedPdfs: settings.OcrScannedPdfs,
                ocrTextCoverage: settings.OcrTextCoverageThreshold,
                ocrImageCoverage: settings.OcrImageCoverageThreshold,
                ocrMaxPages: settings.OcrMaxPages,
                redactRecurringImages: settings.RedactRecurringImages,
                pdfOutputQuality: settings.PdfOutputQuality);

        /// <summary>
        /// Re-applies PDF spans in memory using the PDF output options in <paramref name="settings"/>
        /// (recurring images, output quality).
        /// </summary>
        public static Task<byte[]> ApplyPdfSpansToBytesAsync(
            byte[] input, IReadOnlyList<RedactionSpanEntity> spans, PhileasPolicy? policy, SettingsEntity settings,
            FilterService? filterService = null) =>
            ApplyPdfSpansToBytesAsync(input, spans, policy, filterService,
                redactRecurringImages: settings.RedactRecurringImages,
                pdfOutputQuality: settings.PdfOutputQuality);

        /// <summary>
        /// Redacts a PDF entirely in memory (bytes in, bytes out) and returns the detected spans.
        /// Used by the PDF preview so no redacted PII is ever written to disk until the user saves.
        /// </summary>
        public static async Task<(byte[] Document, List<RedactionSpanEntity> Spans)> RedactPdfBytesAsync(
            byte[] input, PhileasPolicy policy, string context, FilterService? filterService = null,
            bool ocrScannedPdfs = false, double ocrTextCoverage = 0.01, double ocrImageCoverage = 0.5,
            int ocrMaxPages = 0, bool redactRecurringImages = false,
            PdfOutputQuality pdfOutputQuality = PdfOutputQuality.Balanced)
        {
            filterService ??= new FilterService();
            PhEyeModel.Prepare(policy);
            PreparePdfPolicy(policy, input, redactRecurringImages, pdfOutputQuality);

            // When the OCR setting is on, use a hybrid extractor that OCRs scanned (text-layer-less)
            // pages so their PII is detected; otherwise the default text-layer extractor is used.
            HybridTextExtractor? pdfExtractor = null;
            if (ocrScannedPdfs)
            {
                var hybrid = new HybridTextExtractor(ocrTextCoverage, ocrImageCoverage);

                // Pre-flight the OCR page cap here (a cheap count, no OCR) and fail loud before doing any
                // work, rather than throwing from deep inside the extractor on a background thread. The
                // throw happens on this async method's own context, so the caller's catch handles it
                // cleanly (and the debugger doesn't flag it as user-unhandled across a Task boundary).
                if (ocrMaxPages > 0)
                {
                    int pagesNeedingOcr = await Task.Run(() => hybrid.CountPagesNeedingOcr(input));
                    if (pagesNeedingOcr > ocrMaxPages)
                    {
                        throw new OcrPageLimitExceededException(pagesNeedingOcr, ocrMaxPages);
                    }
                }

                pdfExtractor = hybrid;
            }

            BinaryDocumentFilterResult result = await Task.Run(() =>
                filterService.FilterPdf(policy, context, input, pdfExtractor));
            List<RedactionSpanEntity> mapped = MapPdfSpans(result.Spans, pdfExtractor?.TextReadBothWays);

            // The engine has drawn a box for each reading, which is fine for plain boxes. One that shows its
            // replacement could show OCR's instead of the listed one, so draw it again from the list.
            byte[] redacted = policy.Config.Pdf.ShowReplacement && mapped.Count < result.Spans.Count
                ? await ApplyPdfSpansToBytesAsync(input, mapped, policy, filterService, pdfOutputQuality: pdfOutputQuality)
                : result.Document;
            return (redacted, mapped);
        }

        /// <summary>
        /// Re-applies a set of position-based PDF spans to the original bytes in memory (bytes in,
        /// bytes out). Used by the PDF preview when the reviewer edits/adds/removes redactions.
        /// </summary>
        public static async Task<byte[]> ApplyPdfSpansToBytesAsync(
            byte[] input, IReadOnlyList<RedactionSpanEntity> spans,
            PhileasPolicy? policy = null, FilterService? filterService = null, bool redactRecurringImages = false,
            PdfOutputQuality pdfOutputQuality = PdfOutputQuality.Balanced)
        {
            filterService ??= new FilterService();

            // PDF spans are applied by page + bounding box (position), regardless of origin.
            var spanList = new List<Span>();
            foreach (RedactionSpanEntity s in spans.Where(s => s.PageNumber > 0))
            {
                spanList.Add(new Span
                {
                    PageNumber = s.PageNumber,
                    LowerLeftX = s.LowerLeftX,
                    LowerLeftY = s.LowerLeftY,
                    UpperRightX = s.UpperRightX,
                    UpperRightY = s.UpperRightY,
                    Text = s.Text,
                    Replacement = string.IsNullOrEmpty(s.Replacement) ? DefaultReplacement : s.Replacement,
                    Classification = s.Classification,
                    Applied = true
                });
            }

            PhileasPolicy applyPolicy = policy ?? new PhileasPolicy { Name = "reapply" };
            PreparePdfPolicy(applyPolicy, input, redactRecurringImages, pdfOutputQuality);

            return await Task.Run(() =>
                new PdfFilterService(filterService).Apply(applyPolicy, input, spanList, MimeType.ApplicationPdf));
        }

        /// <summary>The render DPI and JPEG quality (0-1) for a <see cref="PdfOutputQuality"/> preset.</summary>
        internal static (int Dpi, float JpegQuality) PdfOutputProfile(PdfOutputQuality quality) => quality switch
        {
            PdfOutputQuality.Smaller => (150, 0.75f),
            PdfOutputQuality.Best => (200, 1.0f),
            _ => (200, 0.85f)
        };

        // The engine renders the output PDF at 25% scale by default (forcing ~400% zoom to read);
        // render at full size, at the preset's DPI (or the policy's, if higher) and JPEG quality.
        internal static void PreparePdfPolicy(PhileasPolicy policy, byte[] input, bool redactRecurringImages = false,
            PdfOutputQuality pdfOutputQuality = PdfOutputQuality.Balanced)
        {
            (int dpi, float jpegQuality) = PdfOutputProfile(pdfOutputQuality);
            policy.Config.Pdf.Scale = 1.0f;
            policy.Config.Pdf.Dpi = Math.Max(policy.Config.Pdf.Dpi, dpi);
            policy.Config.Pdf.CompressionQuality = jpegQuality;

            // Bounding boxes with an open-ended page (0 = all pages, -N = from page N on) are honored by the
            // engine's PdfRedactor directly, so no expansion is needed here.

            // Optionally black out logos/watermarks: images that repeat across pages, wherever they sit.
            if (redactRecurringImages)
            {
                policy.Graphical.BoundingBoxes.AddRange(RecurringImageDetector.Detect(input));
            }
        }
    }
}
