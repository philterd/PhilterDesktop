# Release Notes

All notable changes to Philter Desktop are recorded here, newest first.

## 1.6.0 — Unreleased

## 1.5.0 — 2026-12-31

**Review your policies.** Some changes affect what your existing policies redact. The details are below. Check
any policy that:

- uses the **State Abbreviation** filter, which was removed. State codes such as *TX* are no longer redacted.
- looks for **first names, surnames, cities, or counties**. Ones that are also common words, such as *Brown* or
  *Phoenix*, are redacted only where they're used as a name or place. In a spreadsheet, check city columns.
- looks for **driver's licenses**. One with only digits needs a word such as *License* nearby.
- looks for **street addresses** or **zip codes**. An address split across two lines, or a zip code joined by a
  hyphen to what comes before it, is no longer redacted.
- looks for **passport numbers**. Those that aren't nine digits need a word such as *Passport* nearby.
- has **strategy conditions**. Upper and lower case can matter now, and redaction fails for a policy with a
  condition that is no longer accepted. **Population** works only on **Zip Code**.
- uses **random replacements** or date shifts with **Replace consistently across document contexts** off. A
  value now gets the same replacement everywhere in a document.
- has **custom identifiers**. The default replacement is now `{{{REDACTED-id}}}`, and redaction fails if a
  pattern takes too long.
- was made from the **Legal court filing** template. Turn on **EIN** and **ITIN** in it.
- was **imported or edited by hand**. Open it in the Policy Editor, which lists settings that are ignored. A
  pattern for values to ignore must now match the whole value.
- should find **medical record numbers** or the other new medical filters, which are off in existing policies.

- **New:** **Find & Redact** and **Redact Spreadsheet** have a box that says **Or drag a file here**.
  Drop a document on it instead of using **Browse…**.
- **New:** **View Entries** in the **Contexts** window lists each original value saved in a context and what
  replaced it, with a filter box.
- **New:** **Edit JSON** in the Policy Editor opens the policy's JSON for editing. **Save** checks the
  JSON and the policy before saving, and points to any problem so it can be fixed.
- **New:** an administrator can license Philter Desktop for everyone on a computer with one license file. See
  [Licensing many computers at once](https://philterd.github.io/PhilterDesktop/licensing/#licensing-many-computers-at-once).

- **Changed:** **Redact with Preview** now opens a small window for choosing the document: click
  **Browse…** or drop a file on it.
- **Changed:** the license screen links to the Philterd Commercial License Agreement on philterd.ai
  instead of showing a copy, so the link always opens the current agreement in your web browser.
  **I Agree** becomes available once you've opened the link.
- **New:** when Philterd publishes a new version of the license agreement, Philter Desktop asks you to
  accept it again, without waiting for a new release. It learns of the new version from the update check.
  **Help → About → View licenses** links to it too.

- **Removed:** the **State Abbreviation** filter, which also matched common words such as *or* and *in*.
  Policies that use it keep working without it, so two-letter state codes such as *TX* are no longer
  redacted. If you relied on it, review those policies; a policy that used only this filter now redacts
  nothing. To redact the codes, add a custom identifier for them. The Policy Editor
  tells you when you open a policy that used it.
- **New:** medical filters for **Medical Record Number**, **Health Plan Member ID**, **MBI**, **NPI**,
  **DEA Number**, and **Device Identifier**. They are off in existing policies, and on in new ones made from
  the **HIPAA Safe Harbor** template or the wizard's healthcare option. **Configure…** sets the words
  that must come before a medical record number, member ID, or device serial number, and its pattern.
- **Changed:** with **Replace consistently across document contexts** off, a value now gets the same random
  replacement everywhere in a document, instead of a different one each time, and a random date shift moves
  every date in it by the same number of days. A reader can now tell that two mentions are the same person or
  number. Review policies that use random replacements with this option off.
- **Changed:** the **First Name**, **Surname**, **City**, and **County** filters redact a name that is also a
  common word only where it is used as a name or place, so *May* in *She may pay* is no longer redacted.
  *Mr. Brown called* and *He lives in Phoenix* still are, but *Brown was seen today* and *The Phoenix office*
  aren't. A city such as *Phoenix* alone in a spreadsheet cell, or after *City:*, isn't either. To always redact
  a name, add it to an **Always Redact** list.
- **Changed:** a driver's license number with only digits is redacted only near a word such as *License* or *DL*,
  so other nine-digit numbers are left alone. More states' formats are found.
- **Changed:** a street address split in the middle across two lines is no longer redacted, and neither are five
  digits joined by a hyphen to a letter or digit before them, such as *90210* in *A-90210*, as a zip code.
- **Changed:** a pattern for values to ignore, from an imported policy or edited JSON, must match the whole
  value. Before, *123* also ignored *123-45-6789*. Add `.*` where the rest can be anything.
- **Changed:** **Keep the last 4 characters** redacts dates, zip codes, and names found by name detection
  completely. Before, it left the year of a date, and most of a zip code or name, readable.
- **Improved:** more amounts of money are redacted, such as *€1,234.56* and *5,000 euros*, and dates before 1900.
  Numbers shaped like a date, such as *20.30.40*, are now redacted as dates. *500 CHF* no longer is, but
  *500.00 CHF* is.
- **Changed:** passport numbers other than nine-digit ones are redacted only near a word such as
  *Passport*.
- **Changed:** custom identifiers are replaced with `{{{REDACTED-id}}}` by default instead of
  `{{{REDACTED-identifier}}}`.
- **Changed:** strategy conditions on the matched text or context treat upper and lower case differently,
  so a policy that uses them can redact different values than before. *Starts with* is now case-sensitive:
  `starts with "CASE-"` no longer matches *case-1234*. *Equals* and *does not equal* now ignore case.
  Review policies with these conditions.
- **Changed:** some strategy conditions are no longer accepted, such as `token == 90210` on **Zip Code**
  (a number without quotation marks) or `token > "89"`. They can only come from an imported policy or
  edited JSON. Redaction fails for a policy that has one. The Policy Editor opens it and lists
  each condition to correct, and no longer removes them for you.
- **New:** a strategy condition on the **Age** filter can compare the **Age in years**, for example to
  replace ages over 89 with *90 or older*.
- **Changed:** **Population** is offered in strategy conditions only for **Zip Code**. On other filters it
  never matched, so the strategy left every value unredacted. Review policies that use it elsewhere.

- **Changed:** the installer includes .NET runtime 10.0.16, which has
  [security fixes](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.16/10.0.16.md), some for
  high-severity vulnerabilities. Updating .NET on the computer doesn't update the copy Philter Desktop uses,
  so install this version to get them.
- **Improved:** document path fields show the end of a long path, so the file name stays visible.

- **Fixed:** with OCR on, redaction boxes on scanned PDFs could leave part of the text visible. A
  character next to punctuation, such as the last digit of *987654321012;*, could stay uncovered, and on
  a slightly tilted scan boxes could land beside the text. Boxes now cover the text with a small margin.
- **Fixed:** with OCR on, a PDF page with only a few lines of text, such as a short letter, was read only with
  OCR. A misread character, such as a zero for the letter *O*, could leave a value readable. The page's own
  text is now used too. Redact short PDFs you did with an earlier version again.
- **Changed:** a policy's **Description** is now part of the policy, so **Export** includes it and **Import**
  brings it back. Before, exported files left it out. If you share policies, check their descriptions first.
- **Changed:** when the leftover check finds nothing, the redaction report says that this isn't a guarantee,
  as the result window does.
- **Fixed:** email headers that stay in the redacted copy, such as `Delivered-To`, `References`, and
  `Thread-Topic`, are now redacted. They could hold the recipient's address or the subject, and the leftover
  check didn't read them. Redact emails you did with an earlier version again.
- **New:** the file names and descriptions of attachments and images in an email are redacted. Their content
  still isn't. Text that mail programs don't show, before the first part or after the last, is removed.
  Redact emails you did with an earlier version again.
- **Fixed:** the delivery report in a bounce message, which names the recipient, is now redacted. So are the
  reports in read receipts and abuse reports. Redact any you did with an earlier version again.
- **Fixed:** Modify Redaction no longer redacts the wrong text in a plain text (`.txt`) or CSV file that
  has changed since it was redacted, which left the original values readable. As for Word documents, it
  lists the redactions that no longer match and writes no new copy.
- **Fixed:** Modify Redaction no longer writes a new Word, Excel, or PDF copy when the policy can't be
  used, which could leave some text unredacted. It shows the reason instead.
- **Fixed:** Modify Redaction could try to send text from Word shapes and charts, or Excel comments,
  headers, footers, and charts, to port 8080 on the same computer. Name detection now stays on-device, and
  you're warned if its model is missing.
- **Fixed:** after **New Version** in Modify Redaction, redacting one worksheet of an Excel workbook that
  has several could leave the listed values readable. The new version didn't remember which worksheet was
  redacted. Copies written that way before this release may still show those values: open the version,
  click **Redact** again, and delete the old copy.
- **Fixed:** redacting a worksheet that was renamed or deleted since it was chosen stops with an error.
  Before, it wrote a copy with nothing redacted.
- **Fixed:** the leftover check, when it used the redaction's own policy, saved stand-in values in the context
  as if they were original values. Ones already saved stay until you **Empty** the context.
- **Fixed:** **Check for Leftover PII**, **Using the same policy**, shows an error when that policy was
  deleted. Before, it looked for nothing and could report that nothing was found. If Modify Redaction made the
  copy with a replacement policy, the check uses that one.
- **Fixed:** the warning that name detection is unavailable showed as an empty gray bar in the main window
  and the previews. Its text is now visible.
- **Fixed:** an imported or hand-edited policy could send text from your documents to a server it named.
  Philter Desktop now ignores those settings, and the Policy Editor lists them.
- **Fixed:** Modify Redaction asks for another policy when the one a Word, Excel, or PDF document was
  redacted with has been deleted. Before, it wrote a new copy without a policy, which could leave text
  unredacted in Word shapes and charts and in Excel comments, headers, footers, and charts, and drop a
  PDF's always-redacted areas. Reports show both policies.
- **Fixed:** Modify Redaction applies the listed redactions in Word shapes and charts and in Excel
  comments, headers, footers, and charts even when the policy no longer looks for them. Before, they were
  left readable in the new copy.
- **Changed:** the Policy Editor names strategy options it doesn't recognize, such as `maskChar` for
  `maskCharacter`, when you open or import a policy, and **Edit JSON** doesn't save them. They never had an
  effect, which can leave more text visible than intended. Policies that have them keep working as before.
- **New:** a custom identifier can have a **validator**, such as the Luhn check, so numbers that only look
  like it aren't redacted. A value that is mistyped, or written in a form the check doesn't accept, isn't
  redacted either. The default is none.
- **Fixed:** clicking **OK** in the **Custom Identifiers** window no longer removes settings it didn't
  show, such as validators, ignore lists, and priority. They come from an imported policy or edited JSON. If
  you've used that window with such a policy, import it again. If you change the pattern of an identifier
  that has them, it asks whether to keep them.
- **Fixed:** when a detection pattern takes too long, such as an inefficient custom identifier, redaction fails
  and says so. Before, the pattern was skipped, which left what it would have found readable, and the
  redaction still reported success.
- **Removed:** the **Maximum time for one detection pattern** setting, which had no effect on detection. The
  limit is always 1 second.
- **Fixed:** **Redact with Preview** no longer lets you save a text, RTF, Word, or email file after its redaction
  failed, which wrote an unredacted copy.
- **Improved:** **View Details** shows the full reason a document, or its leftover check, failed.
- **Fixed:** a strategy condition on the matched text or context needs a value. An empty *equals* value
  never matched, so the strategy left every value unredacted.
- **Fixed:** the **Legal court filing** template now turns on the EIN and ITIN detectors, so a new
  policy created from it redacts taxpayer identification numbers, not only Social Security numbers.
  Policies already created from the template are unchanged — if you use one for court filings, turn
  on the **EIN** and **ITIN** detectors in it.

- **Internal:** updated to the Phileas 1.9.0 redaction engine.

## 1.4.0 — 2026-11-17

- **New:** work-use licenses. Philter Desktop is free for personal use and for trying it out; using it
  for work needs a license. Choose **Help → Manage License…**, enter the email address you bought it
  with, and type in the code we email you. A computer that's never online can import a license file
  instead. The license is checked again about once a month, and nothing in the app is ever locked.
- **New:** when the main window opens, a short screen asks whether you're using Philter Desktop for
  **Personal Use** or **Work Use**, alongside the reminder to review every redacted document. It stops
  appearing once a work license is entered.
- **New:** automatic update checks. Philter Desktop checks philterd.ai for a newer version when you open
  it and about once a day, sending only its version number, and points you to the download page when
  there is one. Turn this off in Settings, or for every user with the `DisableAutoUpdateCheck` policy.
  **Help → Check for Updates…** checks at any time.
- **New:** custom PhEye models can use any redaction strategy, such as abbreviating names to initials.
  Select the model on the Policy Editor's **PhEye** tab and click **Strategies…**; a new **Strategy**
  column shows what each model uses.
- **New:** a **Leniency** option for the Phone Number filter, in its **Configure…** dialog in the Policy
  Editor. A stricter level avoids false matches, such as years in policies that check several regions,
  but skips local numbers with no area code, such as *555-1234*. The default is unchanged.
- **New:** the license, notices, and full third-party license texts are installed alongside the app, and
  **Help → About** links to them.

- **Improved:** in **Redact with Preview** for PDFs, **Remove Selected** now removes any redaction,
  including detected ones, as the other previews do. A new **Source** column shows whether each
  redaction was **Detected** or **Added**.
- **Improved:** the setup wizard shows Philter Desktop artwork and opens on a Welcome page.
- **Improved:** the leftover check's result window is clearer and fits its content; a caveat about parts
  that weren't checked is no longer cut off.

- **Changed:** the check that re-scans redacted output for anything still detectable is now called the
  **leftover check**, so it no longer sounds like a guarantee. Right-click a document and choose
  **Check for Leftover PII** (formerly **Verify Redaction**); results appear in the **Leftovers** column
  (formerly **Verification**) as **None found** (formerly **Clean**) or **N found**. It works as before,
  and earlier results are kept.
- **Changed:** each new version of Philter Desktop asks you to accept the license agreement once, the
  first time you open it after updating. The setup program no longer shows the license; it's accepted in
  the app.
- **Changed:** pressing Enter on the license screen no longer accepts the license. Accepting takes a
  click on **I Agree** (or Alt+A).
- **Changed:** the setup wizard's **Create a desktop icon** option is ticked by default. Silent installs
  still add no desktop icon unless asked for one with `/TASKS` or `/MERGETASKS`.
- **Changed:** the setup wizard no longer offers to start Philter Desktop at sign-in. Turn on **Start
  Philter Desktop at sign-in** in Settings instead; existing installs that use it keep it.

- **Fixed:** on-device name detection now works on PCs that lack the Microsoft Visual C++ Runtime, such
  as a fresh Windows install or Windows on ARM in Parallels. The installer adds the runtime when it's
  missing or too old, asking for administrator approval only then.
- **Fixed:** redacted PDFs are no longer reported as having no leftover PII. Their pages are flattened
  images with no text, so the check couldn't read them and always found nothing. PDFs now show **Not
  checked (PDF)** and their reports say so; review redacted PDFs by eye. Text that leaked into a
  redacted PDF would still be reported.
- **Fixed:** in **Redact with Preview** for PDFs, saving right after drawing a box could save the PDF
  without that box, and quick successive changes could be dropped. **Save** now waits until the preview
  has caught up.
- **Fixed:** findings are named properly in the leftover check, the PDF preview, and reports: for
  example **City**, **State Abbreviation**, and **SSN** instead of *Locationcity*, *Stateabbreviation*,
  and *Ssn*. A name found by on-device detection shows as **Name** rather than *Other*, and a custom
  identifier shows its own label.
- **Fixed:** **Clear Log File** (in Settings) now deletes the log's older backups too, which also record
  the names of processed files. If a log file can't be deleted, you're told which one instead of being
  told the log was cleared.
- **Fixed:** the update notice now links to the public download page.

## 1.3.1 — 2026-11-12

- **Fixed:** Philter Desktop no longer fails to start with "An application control policy has blocked
  this file" on PCs with Smart App Control or App Control for Business. All of the app's files are now
  digitally signed, not just the main program.

## 1.3.0 — 2026-10-30

- **Improved:** redacted PDFs are about half the size by default, with no visible change to text. A new
  **Redacted PDF quality** setting on the PDF tab offers smaller files (150 DPI) or the previous full
  quality.
- **Fixed:** PDF pages whose text can't be read (fonts with no character mapping, common in files printed
  through the Windows XPS driver) are no longer passed through unredacted. They are read with OCR, or,
  when OCR is off, the redaction is flagged for review with the pages that weren't checked.
- **Fixed:** the PDF preview now applies the **Redact recurring images** setting, so saving from the
  preview gives the same result as redacting from the queue.
- **Fixed:** detection now finds SSNs written with no separators, phone numbers like `1-123-555-0100`
  whose area code begins with 1, and dates written day-first with a comma or ordinal, such as
  `21st October, 2026`. ZIP+4 codes are no longer mistaken for SSNs.
- **Fixed:** Outlook `.msg` files with RTF bodies no longer fail to redact with "The type initializer for
  'MsgReader.Rtf.Font' threw an exception".
- **Internal:** updated to the Phileas 1.8.0 redaction engine.

## 1.2.0 — 2026-10-08

- **New:** more redaction strategies in the Policy Editor, including Mask, Keep the last 4 characters,
  hashing, encryption, and date shifting. Truncate can now keep characters at either end, for example
  `************1111`.
- **New:** ITIN and Canadian SIN identifiers, each with an option to match only numbers that are
  actually issued.
- **Improved:** Find & Redact terms accept a `*` wildcard, as in Always Redact.
- **Fixed:** redaction no longer misses values next to line breaks or tabs in Word, PowerPoint, and text
  files. Redact again any such Word documents redacted with an earlier version.
- **Fixed:** at display scaling above 100%, dialogs no longer have overlapping or cut-off controls, and
  the license and notice windows can be resized.
- **Fixed:** the license text and the text, email, and Word previews no longer run lines together.
- **Fixed:** Modify Redaction no longer redacts the wrong text when the original document has changed.
- **Fixed:** redacting a file that is open in another program now says to close it.
- **Changed:** strategy conditions no longer offer "Detected type", which never matched the built-in
  filters, and opening a policy removes conditions that can't be read. Neither changes how existing
  policies redact.
- **Internal:** updated to the Phileas 1.7.0 redaction engine.

## 1.1.1 — 2026-09-08

- **Changed:** there is now **one installer for every PC**. The separate Intel/AMD (x64) and ARM64
  downloads introduced in 1.1.0 are gone; a single `PhilterDesktop-Setup-<version>.exe` contains both
  native builds and installs the one that matches your PC, so there is nothing to choose based on your
  hardware. Installing it over an existing copy switches architecture cleanly if you have moved to an
  ARM PC.
- **Changed:** Philter Desktop now appears in **Add/Remove Programs** as just *Philter Desktop* rather
  than *Philter Desktop version x.y.z*. The version still shows in that list's own Version column.
- **Fixed:** an **unattended uninstall** (`/VERYSILENT`) no longer stops on the "also remove your saved
  data?" question and waits for someone to click it. It now skips the question entirely and **always
  keeps** your policies, contexts, settings, and history. Previously a scripted uninstall could hang,
  or delete that data if the dialog was answered Yes.
- **Fixed:** a rare failure reading the encrypted database's key when several Philter Desktop
  processes touched it at once (for example the app, a command-line redaction, and an Explorer
  right-click starting together). Changing your passphrase while another process was reading the key
  could also fail, and in the worst case a process could conclude no key existed and generate a
  second one, leaving the database unreadable. Key-file reads and writes are now contention-safe.
- **New:** Philter Desktop can be **installed without the wizard**, for setting up several PCs or
  installing from a script: `PhilterDesktop-Setup-<version>.exe /VERYSILENT /SUPPRESSMSGBOXES
  /CURRENTUSER`. See *Getting Started* in the documentation for the full list of options.

## 1.1.0 — 2026-08-05

- **New:** a **native Windows on ARM (ARM64)** build. Philter Desktop now ships **separate Intel/AMD (x64)
  and ARM64 installers**; the ARM64 build runs natively on ARM PCs (such as Copilot+ / Snapdragon
  laptops) instead of under x64 emulation, which is what lets on-device name detection work there.
- **New:** the **Policy Editor** now offers the **EIN (Employer Identification Number)** identifier, the
  U.S. federal business tax ID (format *NN-NNNNNNN*). An option restricts matches to prefixes the IRS
  actually issues (off by default, so any correctly formatted value matches).
- **New:** a **PhEye** tab in the Policy Editor for on-device AI models. The built-in person-names model
  now lives here, and you can **add your own local (GLiNER) models** — point Philter Desktop at a model
  folder and list the entity types it should detect.
- **New:** in **Modify Redaction**, a **Show low-confidence (not redacted)** option lists entities the
  on-device AI detected but left in because their confidence fell below the threshold, so you can review
  the near-misses.
- **New (experimental):** a **Redact recurring images** option on the Settings → PDF tab blacks out images
  that repeat across a PDF's pages — logos, watermarks, and similar recurring graphics — wherever they
  appear, without a fixed region. Off by default; covers raster images only and may over- or under-cover,
  so review the output.
- **New:** PDF fixed regions now accept an **all-but-the-first-page** range — enter `2-` (page 2 to the
  end) to cover a logo or footer that appears on every page except the cover.
- **Improved:** the **Modify Redaction** list now shows each item's detection **confidence** and lets you
  **sort by any column** (click a heading; click again to reverse).
- **Improved:** the Policy Editor window is now resizable and opens larger.
- **Fixed:** the main window now always opens **centered** instead of reappearing in a stale, possibly
  off-screen position.
- **Fixed:** the Modify Redaction window's **Type** column now shows each redaction's entity type
  (e.g. *First Name*, *Email Address*) instead of a generic "Detected".
- **Fixed:** the **Save** and **Cancel** buttons on the Settings window no longer overlap the tab
  control — they now sit below it.
- **Fixed:** a rare error while creating the encrypted local database key if several Philter Desktop
  processes started for the very first time at exactly the same moment.
- **Internal:** Word (`.docx`) and Excel (`.xlsx`) redaction now runs from the shared Phileas library
  (`Phileas.Services.Office`) instead of app-local code. No change to redaction behavior or output.

## 1.0.0 — 2026-07-04

Initial release of Philter Desktop — an offline Windows application for finding and redacting personally
identifiable information (PII) in PDF, Word (`.docx`), Excel (`.xlsx`), text, CSV, RTF, and email
(`.eml`/`.msg`) files, entirely on your own machine with nothing sent to the cloud. Detection is driven by
configurable policies (powered by the Philterd Phileas engine), and redaction runs one file at a time, in
batches, from a watched folder, at the command line, or from the Windows Explorer right-click menu.

**Highlights**

- **Offline, on-device redaction** across PDF, Word, Excel, text, CSV, RTF, and email — no cloud, no data
  leaves your machine.
- **Configurable detection** through redaction policies and contexts, with on-device name detection
  (bundled model) and OCR for scanned PDFs.
- **Flexible workflows** — single file, batch queue, watched folders, command line, and an Explorer
  right-click menu, backed by an **encrypted local history** you can review, modify, and re-apply.
- **Hidden-data scrubbing** in Office and PDF files: document metadata, comments, tracked changes, hidden
  text, print headers and footers, charts and their cached values, formula and pivot caches, text boxes
  and shapes, Word field codes, and embedded workbooks/objects — and it **warns when a file contains
  content it could not inspect** (such as an image or an opaque embedded object).
- **Verification pass** re-scans redacted output for residual detectable PII.
- **Self-contained installer** — bundles the .NET 10 runtime, so no separate runtime install is required.

**Important:** redaction relies on your policy detecting the sensitive values, and uses statistical and
machine-learning methods that can miss information or over-flag it. Always have a qualified person review
every redacted document before sharing or relying on it.
