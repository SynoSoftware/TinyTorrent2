# Product WinUI

Follow the [root instructions](../AGENTS.md). This directory holds the
TinyTorrent product UI described by the [architecture](../docs/contracts/architecture.md).
The reusable table and its development hosts live in
[lib/TableView](../lib/TableView/AGENTS.md).

Table design belongs to the
[TableView visual contract](../lib/TableView/docs/tableview-contract.md#8-rendering-layout-and-visual-language).
The app consumes that design rather than defining another table appearance,
so its tables remain consistent with every other library host.

Before changing product UI, read the [shared UI contract](../docs/contracts/ui.md)
and the sections linked from its [change index](../docs/contracts/ui.md#read-for-the-change)
for the affected surfaces and interactions.
Text and formatting follow [localisation](../docs/contracts/localisation.md); test scope
follows [testing](../docs/agents/testing.md).

Before changing Settings navigation, read its
[icon and label owner ruling](../docs/contracts/ui/settings.md#settings-navigation), so the shared
24-DIP icons and visually centred labels survive styling and template changes.

Reference [TableView.csproj](../lib/TableView/src/TableView.csproj). Keep torrent
commands, persistence, and product settings in their product owners; the
library owns generic table mechanics. Build through
[compilation](../docs/agents/compilation.md).

## Design and review

Describe the affected layout, information order, commands, states, sizing, and
keyboard paths before writing production UI. Review them from user,
product-design, Microsoft Fluent, and keyboard-only perspectives, with depth
matched to the magnitude of the change: a wording fix needs no new screen
design, and a substantial new journey gets independent review, because
building in the wrong direction costs far more than the review. Resolve
concrete findings before implementation.

Review both clutter and missing essentials: every visible element should support
a decision, and every required task needs a discoverable path. Review layout,
native semantics, reachable actions, focus return, automation, live text and
bounded hidden work in the code first. Apply the
[verification gate](../docs/agents/testing.md#verification-must-answer-a-question)
before adding tests, launching the app or capturing screenshots. Review relevant
sizes, themes, text scales and input methods only where a concrete doubt remains;
an ordinary UI change does not require a runtime matrix. State the evidence and
any unresolved questions accurately.

## Dialogs

Every dialog is a `Shared.Dialog` that `MainWindow` opens through `Interact`
and then `ShowDialog`, or `ShowEditor` when the primary button saves an editor's draft,
or through `Confirm` when it asks to confirm an act.
These owners hold what every dialog shares, so a dialog states only its title,
content, buttons and outcome:

- `Dialog` places the buttons and the one `DialogFooter` item, and sets focus
  when the dialog opens. App.xaml gives every dialog one width, which `Dialog`
  widens only for a button row that needs more; `SizeToContent`
  lifts it and the height limit, for Add only. Its `IsMessage` lays out a dialog
  that holds only text; `Ask` sets it, and a text dialog opened without `Ask`
  sets it itself.
- `Interact` opens one dialog at a time and none while the window closes,
  except the question about an unfinished draft. WinUI throws when a second
  dialog opens, for example when Exit arrives from the tray.
- `DialogLabels` is what a dialog shows around its content: the title, its
  icon, the subject under it, each button as a `DialogButton`, and the footer's fact. The default
  button follows from it. Save, Delete, Cancel, Close, Redownload and Skip come
  from `DialogButton`, so each has one word and one icon. A draft states its own
  labels, so the code that opens its dialog copies none and subscribes to no
  change of one.
- `ShowDialog` sets the window root and the theme, and shows the labels and the
  content's text again when the language changes. `ShowDraft` also follows an
  `IDraft`: it shows the draft's labels after each change, and enables the
  primary button from `CanSubmit` except while the window closes.
- `Confirm` opens a confirmation from its labels and its body in its own
  interaction, and runs the confirmed act inside it, so no other dialog opens
  before the act ends. `Ask` does the same for a question whose interaction is
  already open.
- `ShowEditor` takes the dialog's `IDraft`. It submits the draft and keeps the
  dialog open while the draft is pending or after a refused submit. When the
  dialog closes, it stops the draft's running work and discards the draft.
  When the window closes, it applies the draft's `ClosePolicy`: save, discard,
  or ask, as Add and Move do.
- Remove confirms through `ShowDraft` and submits only after it closes, so
  membership changes cannot overlap the modal popup's teardown. A refused
  command is reported in the window; the confirmation does not reopen itself.

A view other than `MainWindow` raises an event and lets `MainWindow` open its
dialog, as `SettingsPage.ProxyRequested` does, so the one-dialog rule holds.
When a dialog needs something these owners lack, add it to the owner, because a
copy in one dialog drifts from the others.

Follow [dialog prose and facts](../docs/contracts/ui.md#text-icons-and-typography)
when choosing a plain string or a `Lines` list for the body. `Lines` takes the
facts and then the lines that support them. Button words,
icons, tooltips, colour, placement and the default button
follow the [button rulings](../docs/contracts/ui.md#buttons).

A dialog's fields are `SettingsRow` controls with App.xaml's
`TinyTorrentFieldRowStyle` on a `TinyTorrentSectionStyle` card, and a dialog
that searches shows its answer in a `ChoiceList`, so each follows the
[dialog layout](../docs/contracts/ui.md#dialog-layout) without a size of its own.

## WinUI behavior that designs depend on

WinUI forces a blocking full collection when the working set grows, so memory
that a design allocates and drops becomes a stall the person sees. Every 51
render walks WinUI reads the process working set (`CCoreServices::TrackMemory`);
when it has grown more than 50 MiB since the last trigger, WinUI calls
`DisconnectUnusedReferenceSources`, and .NET runs a full collection of 100 to
160 ms on the UI thread. It stops every thread that runs .NET code, the peer
map's game loop and its dots included. An app cannot turn this off
([microsoft-ui-xaml#12113](https://github.com/microsoft/microsoft-ui-xaml/issues/12113)),
so the app can only grow its working set less. New WinUI elements add to the
growth, because their managed wrappers report memory pressure as they are
created.

The table's part is in
[WinUI list behavior the design depends on](../lib/TableView/docs/tableview-implementation.md#winui-list-behavior-the-design-depends-on),
and the map's in the [peer location contract](../docs/contracts/peer-location.md#map).

## Capture review

A capture review, when justified by the
[verification gate](../docs/agents/testing.md#verification-must-answer-a-question),
is a diagnostic build that drives the app off-screen through
scripted journeys. It saves screenshots and control bounds in English and
Spanish, Light and Dark, at several window sizes. It does not take over the
desktop. The [root owner ruling](../AGENTS.md#working-rules) governs whether a
review may run; the [pre-launch check](../docs/agents/compilation.md#verify-the-build-before-launch)
establishes which successful build the capture will actually run.

It has found text and controls clipped or pushed out of view at narrow sizes or
in Spanish, input and drafts lost, and crashes while the window closes. Choose
the smallest mode that answers the remaining question.

Reuse a current capture build across review modes; another mode alone needs no
build. [Testing](../docs/agents/testing.md#windows-evidence) owns validation scope and
the available journeys. When a visual doubt justified a capture, inspect the
relevant images to resolve that doubt; running the journey alone cannot do so.
