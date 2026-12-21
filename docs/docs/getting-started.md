# Getting Started

This page covers installing [Philter Desktop](https://philterd.ai/philter-desktop/), redacting your first document, and
removing the program again.

## What you need

- A computer running **Windows 10 (version 1809 or later) or Windows 11**, 64-bit.
- **One installer covers every supported PC.** There is nothing to choose based on your hardware:
  the setup file contains the version built for **Intel/AMD (x64)** PCs *and* the version built for
  **Windows on ARM (ARM64)** PCs (such as Copilot+ PCs and Snapdragon-based laptops), and installs
  whichever one matches your PC. That is what lets on-device name detection run correctly on ARM PCs.

Philter Desktop's official, signed installer is **free to download** from
[philterd.ai](https://philterd.ai) and **free for personal use and evaluation**; using it for
commercial purposes requires a **per-user subscription that includes support** (see
[Licensing & Support](licensing.md)). There is no product key to type in, and every supported document
type (plain text, Microsoft Word, PDF, Rich Text, spreadsheets, and email) redacts out of the box. You
do **not** need administrator rights: Philter Desktop installs just for your own user account by
default.

## Installing Philter Desktop

Philter Desktop is delivered as a single **setup program**: one file you download and double-click.

To install:

1. **Download** the [Philter Desktop setup file](https://philterd.ai/philter-desktop). There is only
   one to choose from; it works on both Intel/AMD and ARM PCs. (The source is open on GitHub, so a
   technical user can also build their own copy; see [Licensing & Support](licensing.md).)
   To check that the file is genuine before running it, see
   [How to Check That Your Philter Desktop Download Is Genuine](https://philterd.ai/guides/verify-philter-desktop-download/).
2. **Double-click** the downloaded file to start the setup wizard. It first asks whether to install
   **for me only** or **for all users**; choose **Install for me only**, which needs no administrator
   permission.
3. On the **Select Destination Location** page, click **Next** to accept the suggested folder. (There
   is no reason to change it unless you keep programs somewhere particular.)
4. On the **Select Additional Tasks** page, choose whether to add a desktop shortcut (it's ticked) and
   click **Next**.

5. On the **Ready to Install** page, click **Install**. This is your last chance to go **Back** and
   change an answer.

    ![The setup wizard's Ready to Install page, with Back, Install, and Cancel buttons](img/install.png)

    *The final confirmation before the files are copied.*

6. When the files have been copied, the last page offers to **launch Philter Desktop** right away.
   Leave that ticked (or untick it) and click **Finish**.

Once it is done, Philter Desktop appears in your Start menu, and on your desktop if you chose that
option.

### The choices the setup wizard offers

The **Select Additional Tasks** page offers one option:

- **Create a desktop icon**: adds a Philter Desktop shortcut to your desktop. (On by default; untick
  it if you don't want one.)

To have Philter Desktop start each time you sign in to Windows, for example to keep
[watched folders](watched-folders.md) running, turn on **Start Philter Desktop at sign-in** in the
program's [Settings](settings.md#start-automatically-at-sign-in) after installing.

By default the program installs **only for you** and does **not** require administrator permission. (If
you are setting up a shared computer and want it available to everyone, the wizard has an option to
install for all users, which does require an administrator.)

> **If Windows asks for administrator approval near the end.** On-device name detection needs the
> free **Microsoft Visual C++ Runtime**, which most PCs already have. If yours doesn't (or has an
> older one), the installer installs it, and because it is shared by the whole PC, Windows asks for
> approval first. If you decline, Philter Desktop still installs, but redacting with a policy that
> detects names fails with an error until the runtime is installed. Occasionally Windows needs a
> restart to finish installing the runtime; the installer says so on its last page.

> **A note on Windows security warnings.** The **official signed installer** from
> [philterd.ai](https://philterd.ai) installs cleanly, with no warning. If you instead build
> Philter Desktop yourself from source, the resulting installer is unsigned, so Windows may show a
> blue **"Windows protected your PC"** message. This is a normal safety feature called SmartScreen
> that appears for software Windows hasn't seen signed by a known publisher. Click **More info** and
> then **Run anyway** to continue. If you have
> any doubt about where a file came from, stop and
> check with whoever provided it before going further.

### Installing without the wizard

If you would rather not click through the wizard, the setup file can install on its own. This is
useful when you are setting up several PCs, or installing from a script. Run the setup file from a
**Command Prompt** or **PowerShell** window with these options:

```
PhilterDesktop-Setup-<version>.exe /VERYSILENT /SUPPRESSMSGBOXES /CURRENTUSER
```

(Replace `<version>` with the version in the name of the file you downloaded, and include the folder
you saved it in.) The three options do this:

- **`/VERYSILENT`** installs with no wizard and no progress window at all.
- **`/SUPPRESSMSGBOXES`** answers any message the installer would show with its normal default, so
  nothing sits waiting for a click.
- **`/CURRENTUSER`** installs for your account only, which is what avoids the administrator prompt.

The installation itself is exactly the one the wizard performs with its default answers, including
picking the right version for your PC's processor. A few things follow from that, and are worth
knowing before you use it:

- **No desktop icon.** A silent install doesn't add one. To include it, add `/TASKS="desktopicon"`.
  Starting at sign-in isn't an installer option; turn it on from inside the program's Settings.
- **Philter Desktop does not open when the install finishes.** Start it from the Start menu.
- **The license agreement is not shown, and this is not a way to accept it in advance.** The first
  time anyone opens Philter Desktop it still shows the license screen, which has to be accepted before
  the main window appears. See *Your first time opening the program* below.
- **The Microsoft Visual C++ Runtime is not installed by a `/CURRENTUSER` install.** Installing it
  needs administrator approval, which a silent install can't ask for. Most PCs already have it; on
  one that doesn't, redacting with a policy that detects names fails until it is installed. To
  include it, install with
  `/ALLUSERS` from an elevated window instead (see below), or install the runtime separately first.

A few more options you can add if you need them:

- **`/DIR="C:\Some\Folder"`** installs somewhere other than the default location.
- **`/ALLUSERS`** installs for everyone who uses the PC instead of just you. Use this *instead of*
  `/CURRENTUSER`; it needs administrator rights, so run it from an elevated Command Prompt or
  PowerShell window (otherwise Windows shows a prompt, which defeats the point of installing
  silently).
- **`/LOG="C:\Some\Folder\install.log"`** writes a record of what the installer did, which is the
  first thing to look at if a silent install did not produce what you expected.
- **`/LICENSEFILE="C:\Some\Folder\license.txt"`** licenses Philter Desktop for work use for everyone
  on the PC, so nobody has to enter the license themselves. See
  [Licensing many computers at once](licensing.md#licensing-many-computers-at-once).
- **`/NORESTART`** stops the PC from restarting on its own. A silent install restarts Windows
  automatically in the rare case that installing the Visual C++ Runtime needs it; with this option,
  restart when convenient instead (redacting with name detection may fail until you do).

Installing a newer version silently works the same way: run the new setup file with the same options
and it replaces the old copy, keeping policies, contexts, settings, and history.

The uninstaller accepts `/VERYSILENT` too. Uninstalling this way never asks whether to remove your
saved data and **always keeps** your policies, contexts, settings, and history, so an unattended
uninstall cannot destroy them. To remove that data as well, uninstall normally and answer **Yes** to
the question (see
*[What uninstalling removes, and what it leaves behind](#what-uninstalling-removes-and-what-it-leaves-behind)*).

## Your first time opening the program

The very first time you run Philter Desktop, it shows a **license** screen with a link to the
**Philterd Commercial License Agreement** (the license for the official build), which opens the current
agreement on philterd.ai in your web browser, and a link to the **Apache License 2.0** that covers the
open-source code. Open the agreement and read it; **I Agree** becomes available once you've clicked
the link. Click **I Agree** to continue (or **I Disagree** to close the program). Each new version of
Philter Desktop shows this screen once more, the first time you open it after updating. It also shows
it again, saying the agreement has changed, when Philterd publishes a new version of the agreement.

Then, when you start Philter Desktop and its window opens, a short screen covers two things. If
Philter Desktop keeps running in the system tray (for example, watching folders), it appears the first
time you open the window and then at most once a day, including when you start Philter Desktop again
while it's already running.

- **Personal or work use.** Philter Desktop is free for personal use and for trying it out; using it
  for work needs a license (see [Licensing & Support](licensing.md)). Click **Personal Use** or **Work
  Use**. If you choose Work Use, click **I'm Trying It Out** to continue, or **Buy a License** to open the
  purchase page in your browser; Philter Desktop then opens **Manage License**, where you enter the email
  you bought it with once your purchase is done.
- **Reviewing redactions.** A reminder that automated redaction isn't perfect and can miss things, so
  always review each redacted document before sharing it. Choosing Personal Use or Work Use confirms
  you've read it.

Once you've entered a work license (**Help → Manage License…**), this screen no longer appears. If you
close it without choosing, Philter Desktop closes (or, if you opened it from the system tray, goes back
to the tray).

After that, you see the main window. The top of the window has a row of buttons
(a **toolbar**), and most of the window is taken up by the **redaction queue**, the list of
documents you've asked it to clean up. The first time you open the program, this list is empty.

![Philter Desktop main window: a toolbar across the top and a queue of documents below, each showing its status, policy, and context](img/main-form.png)

*The main window: the toolbar along the top and the redaction queue filling the rest.*

The toolbar buttons are:

- **Redact**: add one or more documents to be redacted. Click the small **arrow** on this button for
  more ways to redact: **Redact with Preview…** (a live before-and-after preview before saving),
  **Find & Redact…** (remove specific words you type in), **Redact Spreadsheet…** (for `.xlsx` and
  `.csv` files), and **Redact Folder…** (redact every supported file in a folder).
- **Policies**: create and edit [policies](policies.md) (the rules for what gets removed).
- **Contexts**: manage [contexts](contexts.md) (consistent replacements).
- **Lists**: edit the global **Always Redact** and **Always Ignore** term lists that apply to
  **every** redaction, no matter which policy is used. (This is different from the per-policy lists
  inside the Policy Editor; see
  [Lists that apply to every policy](policies.md#lists-that-apply-to-every-policy-the-lists-button).)
- **Settings**: output location, logging, Word and PDF handling, watched folders, security, and
  notifications.
- **Refresh**: reload the queue (you can also press **F5**).
- **Help**: open this documentation.
- **Support**: a link (at the far right) to the Philter Desktop product page, where the official,
  signed build and the support subscription live (see [Licensing & Support](licensing.md)).

Philter Desktop already creates a starter **policy** named **default** (the set
of rules for what to remove) and a starter **context** named **default** (which keeps
replacements consistent). Because these are ready to go, **you can redact a document immediately**,
without setting anything up first.

## Redacting your first document

1. Click the **Redact** button on the toolbar (or simply **drag a document from a folder and drop it
   onto the window**).
2. Watch the document's row in the list. Its status moves from **Pending**
   (waiting its turn), to **Processing** (being worked on), to **Completed** (finished).
3. When it says **Completed**, your cleaned-up copy is ready. Open it by
   right-clicking the row and choosing **Open redacted file**, or find it in the folder where Philter
   Desktop saves its output (see [Settings](settings.md)).

The cleaned-up copy is a **brand-new file**. Your original document is left exactly as it
was. Always open the cleaned-up copy and read through it before you send it to anyone.

## Installing a newer version later

When a newer version of Philter Desktop comes out, you do not need to uninstall the old one first.
Download the new Philter Desktop setup file and run it the same way; it installs **over** your
existing copy, keeping all of your policies, contexts, settings, and history intact.

Philter Desktop tells you when an update is available. It checks philterd.ai for a new version when you
first open its window, and about once a day while it keeps running in the background (you can turn this
off on the [Notifications tab](settings.md#notifications-tab) in Settings). You can also check at any
time with **Help → Check for Updates…**. If a newer version exists, it lets you know (with a notification
near the clock if its window isn't open) and points you to the download page. It never downloads or
installs anything on its own. The first time you open the new version, you're asked to review and accept
the license agreement again.

## Uninstalling Philter Desktop

Remove Philter Desktop the same way you would remove any Windows program:

1. Open the Windows **Settings** app and go to **Apps → Installed apps** (on Windows 10 this is
   **Apps & features**).
2. Find **Philter Desktop** in the list.
3. Click it (or the **⋯** menu next to it) and choose **Uninstall**, then confirm.

### What uninstalling removes, and what it leaves behind

When you uninstall, Philter Desktop automatically removes:

- the program itself and its Start-menu (and desktop) shortcuts;
- the **start-at-sign-in** entry, if you had it turned on; and
- the **"Redact with Philter Desktop"** right-click command, if you had turned that on in Settings.

**Your saved data is your choice.** Near the end, the uninstaller asks:

> *Also remove your saved Philter Desktop data for this account?*

This is your **policies, contexts, settings, and redaction history** (including any sensitive text the
history captured), kept in a private folder under your user account.

- **Choose No (the default)** to keep it, so a later reinstall still has everything. An upgrade keeps
  it too, and a silent or automated uninstall does not ask at all and always keeps it, so you never
  lose your setup by accident.
- **Choose Yes** to permanently delete that data for your account in one step. (You can also wipe just
  the history from inside the program with **File → Clear Redaction History…**, or delete the folder at
  `%LocalAppData%\PhilterDesktop\` by hand.)

**The cleaned-up files you already saved are never touched**, whichever choice you make: every redacted
copy stays where you saved it. Uninstalling never deletes your documents.

## Where to go from here

To fine-tune how Philter Desktop works:

- Learn how to control **what** gets removed and **how** it's replaced by creating and editing
  [policies](policies.md).
- Adjust [settings](settings.md) such as **where** your cleaned-up files are saved and what they're
  named.
- Set up [watched folders](watched-folders.md) so that documents dropped into a particular folder are
  cleaned up automatically.
