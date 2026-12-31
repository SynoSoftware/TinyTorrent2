# Generate an installer

Double-click `Release.cmd` in the repository root. It generates the installer,
then opens `artifacts/release/`. There are no setup questions. The first run
downloads and verifies a portable Inno Setup compiler and Microsoft runtime
installers; later runs reuse that cache. PowerShell 7, Visual Studio, the .NET
SDK, and the owner's compiled `3rdParty/` dependencies must already be available.

From PowerShell, run:

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File .\installer\Build.ps1
```

Before it reserves a build number, the command compares every language file of
the engine, TableView and the app with its `en.json`. It lists each message that
a translation lacks, that English lacks, or whose placeholders differ, and asks
whether to release anyway. Any answer other than `y` stops the release.

The shared version lives in `Directory.Build.props`. Each run reserves the next
build number before preparing tools or compiling: `0.9.0.1`, `0.9.0.2`, and so
on. The engine, UI, installer, and filename all use that same number. The command
updates the shared file, so commit it with the release; cleaning `artifacts/`
does not reset the count. A failed build consumes its number too.

The release command checks the file and product versions, product name,
publisher and description of both applications and the installer before placing
it in `artifacts/release/`. The publisher comes from the shared build properties;
the command checks all embedded icon images against `resources/TinyTorrent.ico`.
Capture diagnostics are disabled explicitly, and the command rejects debug or
capture compilation symbols and capture members in the published application.
Debug symbols, test hosts and capture evidence are not installer inputs.
The native Release build defines `NDEBUG` to exclude assertion diagnostics;
the command also rejects native debug compilation symbols and debug runtime settings.
The application references the WinUI components it uses rather than the whole
Windows App SDK, avoiding unused AI, machine-learning, widgets and search files.
The published executables must be `TinyTorrent.exe` and `TinyTorrentUI.exe`.
The publish step includes the UI resource index with its embedded compiled XAML;
the release command rejects missing application or library resource indexes,
the flag font and the DB-IP country data, so published
installations keep their icons and peer flags. The app build fetches the month's
country data, as [peer location](../docs/contracts/peer-location.md) describes.
The command does not compress the executables with a packer such as UPX,
because antivirus heuristics often flag packed programs, and a flagged
installer stops people from installing it.

To move to another product version:

```powershell
.\Release.cmd -Version 0.2.0
```

That starts at `0.2.0.1`; subsequent runs continue incrementing its build number.
Pass all four parts, such as `-Version 0.9.9.2`, to build that exact version
without incrementing it.

Before each release, [write its notes](#write-the-release-notes). The command
converts them to rich text for Setup's own **What's new** window, preserving
headings, emphasis, lists and code. During an upgrade, a button at the bottom left of the feature
selection and final pages opens the notes. The window starts at 720 by 500,
centered on Setup, and can be resized or maximized. First installations and
silent installations show no notes button. The final page also offers **Open
TinyTorrent**, checked, unless Windows needs a restart first.

The command builds Release x64 for the engine and publishes the product UI. It
waits while another build or installer runs, and
[builds into a folder that no running program uses](../docs/agents/compilation.md#build-on-the-laptop),
so a running TinyTorrent stays as it is. It packages a fresh publish directory,
checks that both executables have the requested version, includes licence
notices, and writes the installer and its SHA-256 checksum to
`artifacts/release/`. Logs and staging files remain under `artifacts/installer/`
if something needs investigating.

## Write the release notes

`installer/WhatsNew.md` tells a person why to install the release. It holds the
notes of the next release only, and the same text is the GitHub release
description. Write it from the person's side, in plain words and the Fluent 2
tone, because the person reads it in Setup while they decide.

1. **Read first.** Read every commit since the last release's tag, and the
   earlier notes on GitHub (`gh release view <tag>`), so nothing is missed and
   nothing is told twice.
2. **Open with the biggest gain,** as something the person can now do, such as
   "Exit whenever you like, and carry on where you stopped." It is the biggest
   feature, or where most of the work went. Say what was wrong before, because
   the gain is not clear without it. Then name up to three things to try first,
   each with its key or command.
3. **Start each point with what the person gains,** in bold. Then say what to
   select, or what was wrong before. Leave out how it works inside. Each point
   has one gain: split a point that has two. List every gain, because any number
   of points is fine while each is short and easy to read.
4. **Put the most important first,** both the sections and the points in them.
   Importance is how many people gain, and how much. Changed habits come under
   **Changed**, just before the fixes: say what is different and what to do now.
   Fixes come last, each one sentence that says what went wrong.
5. **Claim only what is new to a person who has the last release.** Compare with
   its code (`git show <tag>:<file>`), not only with the commit messages. When a
   part already existed, claim only the rest. Leave out the fix of a defect that
   came after the tag, because no release had it.
6. **Cut what changes nothing for the reader:** internal work, sentences that
   repeat an earlier release, and how to upgrade. Keep a change that breaks a
   habit.
7. **Give a number only when it was measured,** and use the names the window
   shows, so the person finds the command.
8. **Use only headings, paragraphs, one-level lists, bold, italics, code and
   links.** Setup's window shows any other Markdown, such as a table, as raw
   text.

## Generate it on GitHub

To try an installer without using the laptop, run this from the repository root
with PowerShell 7:

```powershell
.\check.ps1 -Installer
```

It sends the working tree to the branch `installer`, as the
[app check](../docs/agents/compilation.md#compile-and-check-on-github)
does with `work`, and downloads the finished installer to `artifacts/release/`.
It publishes no release, so no installed TinyTorrent offers this build as an
update. Anyone signed in to GitHub can download it from the run, because the
repository is public.

- GitHub reserves the build number only in its own copy. Each run therefore has
  the same version, the one after `Directory.Build.props`, until a release
  commits a new one. An installed test build is not offered the release of the
  same number, so install that release over it yourself.
- The first run compiles `3rdParty/` from the pins in
  [Dependencies.ps1](../engine/src/Dependencies.ps1), and later runs reuse it.
  Every pinned commit must be on GitHub, the libtorrent fork's included.
- The services' keys come from the repository secrets that
  [the workflow](../.github/workflows/installer.yml) names. The run warns about
  a missing one, and the installed app then has no built-in key for that service.
- The installer is unsigned.

## Signing

Signing is optional. The filename is `TinyTorrent-<version>-x64-Setup.exe`
with or without a signing certificate. To sign the application, installer, and
uninstaller, supply the thumbprint of a code signing certificate in your Windows
Current User certificate store:

```powershell
.\Release.cmd -Certificate YOUR_40_CHARACTER_CERTIFICATE_THUMBPRINT
```

Alternatively, set the `TINYTORRENT_CERTIFICATE` environment variable once.
Signing uses Windows SDK SignTool with SHA-256 and a timestamp. The certificate
and its private key stay in the certificate store.

## What the installer does

Setup installs for the current user under Local App Data. The installer uses
Inno Setup's smaller x86 engine in 64-bit install mode; TinyTorrent and its
prerequisites remain x64. It checks compatible .NET and Windows App Runtime
installations and downloads only
missing prerequisites from the verified Microsoft URLs pinned into this
installer. Runtime installers and shared runtime files are not bundled in the
release. Internet access is needed when a prerequisite is missing; Microsoft
prerequisite installers can request administrator approval. Cancelling or a
failed runtime check stops setup before application files are replaced. Setup
cannot be cancelled while it replaces them. An update started from TinyTorrent
while a proxy or a network adapter is set downloads no prerequisite: Setup names
the missing one and its Microsoft address, and stops before TinyTorrent closes.
While it checks the runtimes, installs one or waits for a running TinyTorrent
to exit, Setup shows a page that names the step. It checks .NET and the
running engine in its own code; only the Windows App Runtime check starts
PowerShell (`Requirements.ps1`), because Windows lists app packages only
through `Get-AppxPackage`, which takes seconds. That check starts as soon as
Setup opens and runs while the person reads the first page.
Setup checks the installed components again after each Microsoft installer runs;
when Windows needs a restart to finish a prerequisite, Setup offers that restart
before application files are replaced.
Visual C++ redistributables are unnecessary: the engine uses a static CRT, and
the Windows App Runtime uses Microsoft's
[Hybrid CRT](https://github.com/microsoft/WindowsAppSDK/blob/main/docs/Coding-Guidelines/HybridCRT.md).

First installation offers torrent/link handling and optional sign-in startup.
Inno Setup's setup-type list defaults to "Typical installation" (automatic
subtitles on, automatic video information off, media discovery on when gozler
is installed already, and no downloads) on a first installation, and to
keeping the current features on an upgrade. Its custom type
shows a tree with Behavior (automatic subtitles, automatic video information,
media discovery) and Features (gozler, IMDb ratings, city data) that opens with
what the installed app has: Setup reads three
settings from the Library database with Windows' own `winsqlite3.dll` and
checks the data files. Sizes count only what is missing. Setup only records
the boxes the person changed; the app applies them at its next start. Upgrades request the engine's coordinated
Exit and resume background transfers if TinyTorrent was running. Setup asks the installed
engine to exit before replacing it, so shutdown uses that release's pipe protocol.
If that executable is missing or cannot start, Setup uses its bundled engine to
request Exit instead. A refused Exit still stops installation to protect unfinished
input. Inno Setup handles remaining file locks through Windows Restart Manager.
Optional handler or startup registration failures leave the app installed and
usable, with those choices available again in Settings. Uninstall uses the same
Exit and registration owners, once the person has confirmed the removal, and
preserves saved state, downloads, and shared
runtimes. Missing or damaged program files, or failed optional registration
cleanup, do not prevent removal. The [installation contract](../docs/contracts/architecture.md#installation-and-updates)
owns these decisions.

Generating an installer does not publish it or establish product release
acceptance. Before publication, validate fresh installation with missing
runtimes, upgrade with active transfers and an unfinished edit, cancellation,
and uninstall on a disposable Windows machine. The command does not launch
TinyTorrent or run these installed journeys.
