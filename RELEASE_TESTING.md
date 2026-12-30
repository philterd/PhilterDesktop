# Release Testing

A short, repeatable manual checklist to run before publishing a Philter Desktop release. It is
deliberately lightweight: it confirms the **installer works on a clean Windows machine** and that the
**app redacts and verifies documents correctly**. Copy this list into the release checklist (or a release
issue) and check the boxes off for each release.

Most of the functional verification is automated by the built-in self-test (`PhilterDesktop.exe
--selftest`), so the manual steps focus on the parts a human has to judge: a clean install, the first-run
experience, a real PDF, and a couple of GUI interactions.

## Prerequisites

- A **clean** Windows 10 or 11 (x64) environment — a fresh VM snapshot, or a Windows Sandbox — with no
  prior Philter Desktop install and no development tools. (The "clean" part matters: it's what catches a
  missing runtime or bundled dependency.)
- **The latest .NET 10 patch**, set before building. Look up the newest runtime at
  https://dotnet.microsoft.com/download/dotnet/10.0, set `$minimumRuntime` in `Installer\build-setup.ps1`
  to it, and update the .NET SDK on the build machine. The build prints the runtime it bundles for x64 and
  ARM64, and stops if either is older.
- The release installer, **`PhilterDesktop-Setup-<version>.exe`**, built with
  `Installer\build-setup.ps1`. One installer covers both architectures and installs the native build
  for the machine, so the same file is used on x64 and on Windows-on-ARM. Use the **default
  self-contained** build — do **not** pass `-FrameworkDependent` for a release, so the installer
  bundles .NET 10 and does not require the user to install the .NET runtime (Windows does not ship
  modern .NET). Run this whole checklist on an **x64** machine; then run the short **ARM64** section
  below on a Windows-on-ARM machine, using the same installer.
- One real **PDF** with obvious PII in it (an email address and/or an SSN) for the manual PDF check. The
  self-test redacts a PDF too, but it flattens the page to an image and can't eyeball the result, so a
  human still confirms one real PDF looks right.

---

## Part 1 — Installer (on the clean VM)

- [ ] Copy `PhilterDesktop-Setup-<version>.exe` to the VM and run it; the installer opens without a
      SmartScreen block that can't be bypassed (if it's code-signed) and shows the correct version.
- [ ] Accept the defaults and install. It installs to `C:\Program Files\Philter Desktop` and creates a
      **Start menu** entry "Philter Desktop".
- [ ] The **desktop icon** task is ticked by default; leave it ticked and confirm the shortcut is created.
- [ ] Finish the installer with "Launch Philter Desktop" checked — the app starts.
- [ ] **Everything installed is signed.** Copy `Installer\test-signatures.ps1` to the VM and run
      `powershell -ExecutionPolicy Bypass -File test-signatures.ps1 -SetupFile <setup file> -InstallDir "C:\Program Files\Philter Desktop"`
      (use the folder you installed to). It ends with `Result: PASSED`.
- [ ] **Silent install works** (on a second clean snapshot, or after uninstalling): running the setup
      file with `/VERYSILENT /SUPPRESSMSGBOXES /CURRENTUSER` installs with no wizard, no elevation
      prompt, and no desktop icon, and the app launches from the Start menu afterwards.
- [ ] **Visual C++ Runtime installs only when needed.** On a clean snapshot with no Visual C++
      Runtime (`HKLM\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64` absent; `ARM64` on
      Windows on ARM), a per-user wizard install shows one UAC prompt near the end; approve it and
      the key appears with `Installed` = 1. Install again over it: no UAC prompt, and an install log
      (`/LOG="%TEMP%\setup.log"`) says `VC++ Runtime is already installed and current.` On another
      clean snapshot, decline the prompt: the app still installs and a message explains name
      detection needs the runtime.
- [ ] **Silent all-users install brings the runtime.** On a clean snapshot, from an elevated prompt,
      `/VERYSILENT /SUPPRESSMSGBOXES /ALLUSERS /NORESTART` completes with no prompts and installs the
      runtime, and `--selftest` (Part 2) shows name detection **ENABLED**.
- [ ] On first launch, the **welcome / license (EULA)** screen appears. Decline once → the app exits.
      Launch again, accept → the main window opens and the EULA is not shown again on the next launch.
- [ ] The main window renders correctly (no missing-font or missing-DLL errors).

## Part 2 — Functional smoke (automated self-test)

- [ ] Open a terminal (PowerShell or cmd) and run the self-test from the install directory:

      cd "C:\Program Files\Philter Desktop"
      .\PhilterDesktop.exe --selftest

- [ ] It prints a PASS line for each format, a **`NOT CHECKED  pdf`** line, and ends with
      **`Result: PASS (6/6, pdf not checked)`**, and the process exit code is `0`. (Covers txt, csv, rtf,
      eml, docx, xlsx end-to-end: redact + check for leftover PII. PDF is redacted but can't be
      re-scanned; Part 3 checks a real PDF by eye.)
- [ ] The header shows **`On-device name detection (ONNX): ENABLED`** and the result line ends with
      **`incl. name detection`**. This proves the bundled name model and its native ONNX runtime actually
      load and redact on the clean machine. If it says `UNAVAILABLE` / `name detection NOT tested`, the
      packaged build is missing the model — fail the release and rebuild.
- [ ] **Upgrading keeps the user's data.** On a clean snapshot, from an elevated prompt, run
      `Installer\test-upgrade.ps1` with the previous release's setup file and this one's (see
      [Check an upgrade](Installer/README.md#check-an-upgrade)). It ends with `Result: PASSED`.
- [ ] **Upgrading asks for the license once.** Install this release over the previous one: opening the
      upgraded app shows the license screen, and after **I Agree** it doesn't show again. (Every release
      asks once, whether or not the terms changed.)
- [ ] On the license screen, the **https://philterd.ai/philterd-eula/** link opens the current agreement
      in the default browser. (The app ships no copy of the EULA, so changes to it on the website need no
      new release.) **I Agree** is greyed out until the link is clicked, then becomes clickable.
- [ ] `https://philterd.ai/philterdesktop.json` has an `eulaVersion` matching the **Version** line of the
      agreement at https://philterd.ai/philterd-eula/. Bumping it asks every user to accept again, so
      change it only together with the agreement.

## Part 3 — Functional smoke (manual GUI + PDF)

- [ ] Drag the real **PDF** onto the main window (or use *Redact Files…*), pick the default policy, and run
      it. A redacted copy (e.g. `<name>_redacted-draft.pdf`) is produced; open it and confirm the PII is
      blacked out / removed.
      In the queue, its **Leftovers** column reads **Not checked (PDF)**, and right-clicking it shows
      **Check for Leftover PII** greyed out.
- [ ] Redact one more document through the UI (a `.docx` or `.xlsx`) and confirm the redacted output has
      the sensitive values removed.
- [ ] Open the redaction history / **Modify** view for a redacted item and confirm it loads (spans list
      shows), then close it.
- [ ] *(Optional)* Right-click a file in **Windows Explorer** → **Redact with Philter Desktop** and confirm
      it queues and redacts.
- [ ] *(Optional)* Add a **watched folder** in Settings, drop a file into it, and confirm it is redacted
      automatically to the configured output location.

## Part 4 — Uninstall

- [ ] In **Settings → Apps**, the entry is named just **Philter Desktop** (no "version x.y.z" in the
      name), and the **Version** column shows the release version.
- [ ] **Unattended uninstall keeps saved data.** With `%LocalAppData%\PhilterDesktop\` present, run
      `unins000.exe /VERYSILENT` from the install folder. It completes **without showing any dialog**
      (a prompt here means an automated uninstall would hang), and that folder still exists afterwards.
- [ ] Uninstall via **Settings → Apps** (or the Start menu uninstaller). It removes the program files and
      shortcuts.
- [ ] Confirm the install directory is gone. (User data — the encrypted database and settings under the
      user profile — is intentionally left in place; note it if the release is meant to remove it.)

---

## Part 5 — ARM64 smoke test (Windows on ARM)

Run this on a **Windows 11 on ARM** machine (for example a Copilot+ PC, or Windows on ARM in a VM on
Apple Silicon) using the **same `PhilterDesktop-Setup-<version>.exe`** used on x64. It confirms the
installer picks the native ARM64 build, and that it runs without x64 emulation — the reason the ARM
build exists is that the emulated x64 build fails to initialize the native ONNX Runtime.

- [ ] Install with the standard installer; it installs and launches without asking about architecture.
      On a machine without the ARM64 Visual C++ Runtime, approve the UAC prompt; afterwards
      `HKLM\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\ARM64` has `Installed` = 1.
- [ ] Confirm it installed the **arm64** build rather than the emulated x64 one: in Task Manager's
      Details tab, the `PhilterDesktop.exe` **Architecture** column reads **ARM64** (not "x64
      (emulated)"), and `HKCU\Software\Philterd\Philter Desktop` (`HKLM` for an all-users install) has
      `InstalledArch` = `arm64`.
- [ ] Run the self-test from the install directory and confirm on-device name detection loads
      **natively** (no `NativeMethods` type-initializer error):

      cd "C:\Program Files\Philter Desktop"
      .\PhilterDesktop.exe --selftest

      The header shows **`On-device name detection (ONNX): ENABLED`**, it prints **`Result: PASS
      (6/6, pdf not checked)`**, and the result line ends with **`incl. name detection`** (exit code `0`).
- [ ] Redact a real **PDF** through the UI (exercises PDFium + SkiaSharp on ARM64) and confirm the PII
      is removed in the output.
- [ ] Redact a **scanned/image PDF** so OCR runs (`Windows.Media.Ocr`) and confirm text is detected and
      redacted.

## Sign-off

| Version | Arch | Tester | Date | Installer (Part 1) | Self-test (Part 2) | GUI + PDF (Part 3) | Uninstall (Part 4) | ARM64 (Part 5) | Result |
|---------|------|--------|------|:------------------:|:------------------:|:------------------:|:------------------:|:--------------:|:------:|
|         | x64  |        |      |                    |                    |                    |                    | n/a            |        |
|         | arm64|        |      |                    |                    |                    |                    |                |        |

Record any deviations or failures with the version, the step, and a short note (and file an issue if it's
a real defect).
