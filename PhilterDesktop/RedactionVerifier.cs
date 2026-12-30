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

using Phileas.Model;
using Phileas.Services;
using Phileas.Services.Pdf;
using Phileas.Services.Office;
using PhilterData;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop
{
    /// <summary>The outcome category of a verification pass, persisted on the queue item.</summary>
    internal enum VerificationStatus
    {
        NotRun,
        Clean,
        ResidualsFound,
        Error
    }

    /// <summary>The result of scanning a redacted output for residual detectable PII.</summary>
    internal sealed class VerificationOutcome
    {
        public VerificationStatus Status { get; init; }

        /// <summary>What the detector still found in the output (empty when clean).</summary>
        public IReadOnlyList<RedactionSpanEntity> Residuals { get; init; } = Array.Empty<RedactionSpanEntity>();

        /// <summary>A plain-language reason when <see cref="Status"/> is <see cref="VerificationStatus.Error"/>.</summary>
        public string? Error { get; init; }

        /// <summary>
        /// A fidelity caveat (or null) noting a scope the verification could not cover — e.g. for an RTF
        /// that had headers/footers/footnotes, the verifier re-scans the body only, so a clean result must
        /// not be read as confirming those parts came through.
        /// </summary>
        public string? FidelityNote { get; init; }

        public int Count => Residuals.Count;
    }

    /// <summary>
    /// The post-redaction verification pass: re-reads a <b>written redacted output</b> and runs the
    /// detector over it to surface any residual PII the policy missed (the false-negative case that
    /// matters most to a redaction user). It reuses each format's existing detection path, so it reads
    /// the output exactly as the redactor would, and runs entirely on-device.
    ///
    /// UI-independent and testable: it returns findings; the caller decides how to surface and store them.
    /// </summary>
    internal static class RedactionVerifier
    {
        /// <summary>
        /// Whether a clean result for <paramref name="path"/>'s redacted output means anything. A redacted PDF's
        /// pages are flattened images with no text, so a re-scan finds nothing whatever is on the page. (Finding
        /// something in one still matters: it means text leaked into the output.)
        /// </summary>
        public static bool CanCheck(string? path) =>
            !string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

        /// <summary>Shown with a result, in the result window and the redaction report.</summary>
        public const string NotAGuarantee =
            "This check isn't a guarantee. It finds only what its policy can detect, so review the file before sharing it.";

        /// <summary>What the queue and View Details show for an output the check can't read.</summary>
        public const string CannotCheckDisplay = "Not checked (PDF)";

        /// <summary>
        /// Scans <paramref name="outputPath"/> (the redacted file) with <paramref name="policy"/> and
        /// reports residual detections. The format is taken from the output extension, so an Outlook
        /// <c>.msg</c> redacted to <c>.eml</c> verifies as email.
        /// </summary>
        public static VerificationOutcome Verify(
            string outputPath, PhileasPolicy policy, string context, FilterService filterService,
            IReadOnlySet<string>? knownReplacements = null, string? sourcePath = null, string? worksheet = null)
        {
            if (string.IsNullOrEmpty(outputPath) || !File.Exists(outputPath))
            {
                return new VerificationOutcome { Status = VerificationStatus.Error, Error = "The redacted output file was not found." };
            }

            try
            {
                // Match the redaction detection setup (e.g. inject the on-device name-detection model).
                PhEyeModel.Prepare(policy);

                string ext = Path.GetExtension(outputPath).ToLowerInvariant();
                List<RedactionSpanEntity> residuals = LiteDbContextService.WithoutSaving(() => filterService.ForDocument(policy, context).Complete(filter => ext switch
                {
                    ".docx" => OfficeSpanMapping.ToEntities(WordDocumentRedactor.Detect(outputPath, filter)),
                    ".eml" or ".msg" => EmailRedactor.Detect(outputPath, filter),
                    ".xlsx" => OfficeSpanMapping.ToEntities(XlsxRedactor.Detect(outputPath, filter, worksheet)),
                    ".csv" => CsvRedactor.Detect(outputPath, filter), // per-field, matching how CSV is redacted
                    ".rtf" => MapTextSpans(filter(RtfRedactor.ReadText(outputPath)).Spans),
                    ".pdf" => DetectPdf(outputPath, policy, context, filterService),
                    _ => MapTextSpans(filter(File.ReadAllText(outputPath)).Spans) // .txt
                }));

                // Don't report the document's own inserted replacements (e.g. RANDOM_REPLACE realistic
                // stand-ins, which are PII-shaped by design) as residual PII.
                if (knownReplacements is { Count: > 0 })
                {
                    residuals = residuals.Where(r => !knownReplacements.Contains(r.Text)).ToList();
                }

                // A fidelity caveat notes a scope this pass couldn't cover, so a "clean" result isn't
                // over-read. For RTF: the body only was re-scanned (headers/footers/footnotes may not have
                // carried over). For email: attachments are never inspected or redacted, so if the redacted
                // output still has any, warn — their content wasn't checked.
                string? fidelityNote = ext switch
                {
                    ".rtf" when sourcePath is not null && RtfFidelity.HasDroppedContent(sourcePath) => RtfFidelity.VerificationCaveat,
                    ".pdf" when sourcePath is not null && PdfFidelity.HasDroppedContent(sourcePath) => PdfFidelity.VerificationCaveat,
                    ".eml" or ".msg" => EmailRedactor.FidelityCaveat(outputPath),
                    ".docx" when EmbeddedObjectRedactor.DocxHasUninspectable(outputPath) => EmbeddedObjectRedactor.KeptCaveat,
                    ".xlsx" when EmbeddedObjectRedactor.XlsxHasUninspectable(outputPath) => EmbeddedObjectRedactor.KeptCaveat,
                    _ => null
                };

                return new VerificationOutcome
                {
                    Status = residuals.Count == 0 ? VerificationStatus.Clean : VerificationStatus.ResidualsFound,
                    Residuals = residuals,
                    FidelityNote = fidelityNote
                };
            }
            catch (Exception ex)
            {
                return new VerificationOutcome { Status = VerificationStatus.Error, Error = ex.Message };
            }
        }

        /// <summary>The distinct, non-empty replacement strings a redaction inserted — passed to
        /// <see cref="Verify"/> so its own stand-ins aren't reported as residual PII.</summary>
        public static IReadOnlySet<string> ReplacementsOf(IEnumerable<RedactionSpanEntity> spans) =>
            spans.Select(s => s.Replacement).Where(r => !string.IsNullOrEmpty(r)).ToHashSet(StringComparer.Ordinal);

        /// <summary>
        /// Runs the post-redaction self-check when <see cref="SettingsEntity.VerifyAfterRedaction"/> is on
        /// (returns null when off), choosing the broad "all detectors" policy or the redaction policy per
        /// settings and excluding this redaction's own replacements. Centralizes the check so <b>every</b>
        /// redaction path — queue, CLI, and watched folders — verifies identically. PDFs are checked too: a
        /// clean result proves nothing for them (it's shown as not checked), but a finding means text leaked.
        /// </summary>
        public static VerificationOutcome? VerifyIfEnabled(
            SettingsEntity settings, string outputPath, PhileasPolicy policy, string context,
            FilterService filterService, IReadOnlyList<RedactionSpanEntity> spans,
            string? sourcePath = null, string? worksheet = null)
        {
            if (!settings.VerifyAfterRedaction)
            {
                return null;
            }
            PhileasPolicy verifyPolicy = policy;
            if (settings.VerificationUseBroadPolicy)
            {
                verifyPolicy = VerificationPolicy.Broad();
                GlobalLists.Apply(verifyPolicy, settings);
            }
            IReadOnlySet<string> knownReplacements = ReplacementsOf(spans);
            return Verify(outputPath, verifyPolicy, context, filterService, knownReplacements, sourcePath, worksheet);
        }

        /// <summary>
        /// A short, user-facing warning for a verification outcome, or null when there's nothing to flag
        /// (clean with no caveat, or verification didn't run). Used by the headless paths (CLI, watched
        /// folders), which surface it in their log/output rather than a dialog.
        /// </summary>
        public static string? WarningFor(VerificationOutcome? outcome)
        {
            if (outcome is null)
            {
                return null;
            }
            switch (outcome.Status)
            {
                case VerificationStatus.ResidualsFound:
                    string plural = outcome.Count == 1 ? "" : "s";
                    string note = outcome.FidelityNote is null ? "" : " " + outcome.FidelityNote;
                    return $"The leftover check found {outcome.Count} possible item{plural} that may still be in the output. Review before sharing.{note}";
                case VerificationStatus.Error:
                    return "The leftover check could not be completed on the redacted output. Review it before sharing.";
                case VerificationStatus.Clean when outcome.FidelityNote is not null:
                    return outcome.FidelityNote;
                default:
                    return null;
            }
        }

        // Runs the engine's PDF detection over the output bytes (it extracts the text layer internally),
        // collecting any residual detections. The redacted document the engine also produces is ignored.
        private static List<RedactionSpanEntity> DetectPdf(
            string outputPath, PhileasPolicy policy, string context, FilterService filterService)
        {
            byte[] bytes = File.ReadAllBytes(outputPath);
            BinaryDocumentFilterResult result = filterService.FilterPdf(policy, context, bytes);
            return MapPdfSpans(result.Spans);
        }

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

        private static List<RedactionSpanEntity> MapPdfSpans(IList<Span> spans)
        {
            var list = new List<RedactionSpanEntity>();
            int order = 0;
            foreach (Span s in spans)
            {
                var entity = new RedactionSpanEntity
                {
                    Order = order++,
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
            }
            return list;
        }
    }
}
