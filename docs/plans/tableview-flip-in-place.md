# TableView: flip rows in place (issue 582 and the sort command)

Status: both requests are built. The TableView contract, section 5.3, and its
implementation map hold the rules, and the
[Peers contract](../contracts/ui/torrents.md#peers-and-connections-map) holds the
host's rule. Do not build from this plan. It stays only until these platform facts
stand in the implementation map, "WinUI list behavior the design depends on",
which is in TableView's own repository:

- A `Replace` notice builds another container, so it costs what an insert costs
  (section 0, C4).
- WinUI compares stored items with `PropertyValue::AreEqual`, which compares
  objects that are not boxed values by identity, and `ContainerFromItem` returns
  the first container with an equal item (C2, C3).
- WinUI looks a stored item up in the view with `IndexOf` on a collection reset,
  which the view never raises, and when UI Automation scrolls to an item (C14).

Questions 5, 6, 8 and 9 of section 8 have no recorded answer.

Fable's review changed four parts of this design:
`Withdraw` is unchanged; `OnRowsRealizing` does not set `Handled`, so WinUI
still sets a container's content (the placement) in its own phase and
`Placement.RowOf` reads the row; a placement is never given out again; and every flip raises one structure-changed event
while a client listens. Request 1 is the peers-pane switch (sections 2.7 and 9):
the owner ruled "switch instantly". Every scope the person chooses flips (A1, B1);
a filter that hides a selected torrent does not (F1). Every platform fact below comes from WinUI's source in
`3rdParty/microsoft-ui-xaml/src/dxaml/xcp/dxaml/lib` (named "WinUI" with a
file and a function) or from the table's code in `lib/TableView/src`.

## What this plan does

Two owner requests, in this order:

1. **Issue 582.** The table must be able to put another list's rows into the
   row containers it already holds, without animation, even when the two
   lists share rows. WinUI's stored item for each container must stay unique,
   so that no container answers for a row it does not show.
2. **Owner decision, 17 December 2026: a sort command shows its new order
   without animation; the rows flip in place.** A sort command is a header
   click, the keyboard or menu sort (Clear sort included), or the host
   assigning `Sort` or a `Layout` with a different sort. A live re-sort (the
   sort already in force reorders rows because values changed) keeps its row
   animation.

The recommendation, in three sentences. The private view hands WinUI a small
object of its own for each position WinUI reads, a **placement**, instead of
the host's row, so WinUI's stored item names a placement and never a row. A
flip changes only what a container shows and drops nothing WinUI holds, so no
placement can ever be the current item of two positions, whatever rows two
lists share. A sort command and a list the host declares with `Withdraw` then
use the flip the table already uses for a list that shares no row.

Terms used below:

- **Container**: the `ListViewItem` that WinUI builds for one position of the
  list and reuses for other positions when it scrolls.
- **Stored item**: the object WinUI recorded for a container when it prepared
  it (`VirtualizationInformation` item). `ItemFromContainer` returns it, and
  `ContainerFromItem` searches for it.
- **Told update**: an update that raises a remove or insert notice for each
  row that leaves, arrives or moves where WinUI holds a container. WinUI
  animates these rows.
- **Flip**: an update that changes the rows behind the positions without a
  notice. Each held container keeps its place and shows its position's new
  row. Nothing animates. Today only a different list flips.

## Contents

- [0. Issue 582's claims, checked](#0-issue-582s-claims-checked)
- [History: earlier attempts](#history-earlier-attempts)
- [1. What the person sees](#1-what-the-person-sees)
- [2. The mechanism](#2-the-mechanism)
- [3. Every place WinUI hands an item to the table](#3-every-place-winui-hands-an-item-to-the-table)
- [4. Cost](#4-cost)
- [5. What stays animated](#5-what-stays-animated)
- [6. Contract and implementation text](#6-contract-and-implementation-text)
- [7. Tripwire tests](#7-tripwire-tests)
- [8. What only a build, a run or a look can settle](#8-what-only-a-build-a-run-or-a-look-can-settle)
- [9. Host side: the peers pane](#9-host-side-the-peers-pane)

## 0. Issue 582's claims, checked

An agent wrote issue 582, and its two defects are hand traces from reviews
that ran no build. This section checks each claim this design uses against
WinUI's source and the table's code. "Confirmed" means the source lines show
it. No claim here was confirmed by a run.

| # | Claim in 582 | Verdict | Evidence |
| --- | --- | --- | --- |
| C1 | Each container stores the item it was prepared for, and `ItemFromContainer` returns it. | Confirmed | `ModernCollectionBasePanel_ContainerMapper_Partial.cpp`, `Interface_DataItemFromElement` (about line 889) returns `pInfo->GetItem()`. The item is set only by `LinkContainerToItem` (`ModernCollectionBasePanel_IICG2_Partial.cpp`, about line 953) and cleared only by `UnlinkContainerFromItem` (about line 983), when the container is recycled. |
| C2 | `ContainerFromItem` returns the first valid container that stores an equal item. | Confirmed | Same file, `Interface_ElementFromDataItem` (about line 1053): it tries a suggested container, the preparation holding area, then `find_if` over the valid containers in index order, then pinned containers, then the focused one. |
| C3 | Stored items are compared with `PropertyValue::AreEqual`. | Confirmed, with a detail 582 leaves out | `xcp/components/valueboxer/lib/Value.cpp`, `PropertyValue::AreEqual` (line 54): objects that are not boxed values compare by COM identity. So two different .NET objects are never equal, and one object is equal only to itself. |
| C4 | A `Replace` notice does not refill a container; WinUI builds another one. | Confirmed | `ModernCollectionBasePanel_IICG2_Partial.cpp`, `OnDataElementReplaced` (line 1938): `GenerateContainerAtIndexImpl`, then `RecycleContainerImpl` of the old one, then `PrepareContainerViaItemsHost`. That is a full container preparation per replaced row. |
| C5 | Whether a `Replace` plays a transition is unknown. | Unsettled | The same function calls `BeginTrackingOnCollectionChange(..., ItemChanged)`, and its comment says the path exists "if we want animations to run". Only a run shows it. This design does not use `Replace`. |
| C6 | A refill without a notice changes a container's content, not its stored item. | Confirmed | `Table.RebindRows` (`src/Table/View.cs`, about line 150) sets only `container.Content`. Nothing in the table calls WinUI's link methods. |
| C7 | The only readers of WinUI's stored item are the table's automation peers, through `Table.ContainerItem` and `Table.ShownRow`. | Refuted in part | WinUI reads it too. `ItemAutomationPeer::GetContainer` (`ItemAutomationPeer_Partial.cpp`, about line 192) finds an item peer's container with `ContainerFromItem(item)`; the peer's bounds, name and visibility come from that container. The list peer's children walk (`ItemsControlAutomationPeer_Partial.cpp`, `GetModernItemsControlChildrenChildrenHelper`, line 278) reads `ItemFromContainer` for each cached index and looks up peers by item (`GetItemPeerFromChildrenCache`, `GetItemPeerFromItemContainerCache`, about lines 860 to 950). So a duplicate stored item breaks WinUI's own automation, not only the table's `Current`. |
| C8 | The committed code keeps every stored item unique, because a different list shares no row with the old one. | Confirmed for one switch; refuted for a return | Found by this review, by hand: after list A, then a different list B, then A again in a new order, held containers still store A's rows from the first time, at their old positions. The next told insert or scroll that realizes one of those rows at its new position gives two containers one stored item. Not run. |
| C9 | Defect 2: after a quiet refill between lists that share rows, `ContainerFromItem` returns a container that shows another row, so Narrator reads and UI Automation selects the wrong row. | Confirmed from source; not run | Trace: all peers is shown; container K at position 0 stores peer P. The host switches to torrent T's peers by a flip; P is at position 5 of the new list, and K shows T's row 0. The next told update inserts P at position 5 (or a scroll realizes position 5). `GenerateContainerAtIndexImpl` reads the item at 5, which is P, and links a new container M to it (C1). Now K and M both store P. The children walk finds M's item P in the children cache and returns the peer it made for K (C7), so row 5 has no peer of its own; `ContainerFromItem(P)` returns K (C2, lower index), so that peer reports K's bounds and `ShownRow(P)` returns row 0. Every step is a source line above. |
| C10 | Defect 1: with notices bounded to the cache, a row on screen leaves and comes back, and a container shows the wrong row until `FlushRebind`. | Not used | It concerns the bounded notices (582's change 2), which this design does not revive. Left unsettled. |
| C11 | WinUI's cache per side is `CacheLength × window / 2`. | Confirmed | `ModernCollectionBasePanel_Partial.cpp`, line 28: the default cache length is "Total cache; not per-side". With `CacheLength="0.5"` (`Generic.xaml`, line 395) the cache is a quarter of the viewport on each side. |
| C12 | With rows selected, a range call makes the list re-read the whole selection. | Confirmed | `Selector_Partial.cpp`, `UpdatePublicSelectionPropertiesAfterDataSourceSelectionInfo` (about line 4517) calls `ISelectionInfo.GetSelectedRanges`, and the code at about line 4620 calls `IsSelected` for each cached index and each pinned one. |
| C13 | Item peers are cached by item. | Confirmed | C7's functions. The pattern cache drops a peer when no UIA client holds it (`RemoveItemAutomationPeerFromStorage`, line 1112, from `NotifyNoUIAClientObjectToOwner`). |
| C14 | WinUI calls `IndexOf` on the view with a stored item. | Confirmed, narrower than 582 says | `ContainerManager::Reset` (`ModernCollectionBasePanel_ContainerMapper_Partial.cpp`, line 114 and 196) does, but only on a collection reset, which the view never raises. `SelectorItemAutomationPeer::ScrollIntoViewCommon` (line 304) reaches `Selector::ScrollIntoViewInternal`, which calls `IndexOf(item)` (`Selector_Partial.cpp`, about line 3164). The selection calls of the same peer (lines 139, 183, 227) are not reached, because the table's `ItemPeer` provides its own `ISelectionItemProvider`. |
| C15 | Selection is index based and needs no change. | Confirmed | `Body.View` implements `ISelectionInfo` (`src/Body/View.cs`, line 185); WinUI asks `IsSelected(index)`. |
| C16 | WinUI wrapped 165,559 rows for 159,810 peers. | Unsettled | A plan 17 measurement. No source line can confirm it. This design does not depend on it. |
| C17 | `Table.Withdraw` drops a source not yet shown, and does not mark the next source as a different list. | Confirmed | `src/Table.cs`, `Withdraw` (about line 625), and `Holding.Caused` in `src/Body/Projection.cs` (line 50). |

So the defect that ended 582's changes 2 and 3 is real by WinUI's source:
a flip between lists that share rows leaves stored items that the next told
insert or scroll duplicates. A sort command keeps every row in the list, so a
sort flip without a fix meets this defect on almost every later update.

**If the owner accepts the automation defect**, the simplest design is the
flip alone: route a sort command and a `Withdraw` list through the existing
`Changes.Flip` and `RebindRows`, about 20 changed lines and no new type. The
screen would be right; Narrator and UI Automation would read and select wrong
rows after the next update, and one row would be missing from the automation
tree. This plan does not recommend it, because the requirement in 582 is that
they read and select the right row.

## History: earlier attempts

The owner's ruling says a TableView change starts from the table's history.
These commits and plans since `v0.9.1.2` tried the same change or its
opposite.

| When | Attempt | What ended it | What this design does better |
| --- | --- | --- | --- |
| 3 Nov, `efa5594` (WIP) | The opposite: rows of a reorder slid to their new places with the table's own motion. | `3225465`: the owner watched it beside WinUI's transitions and chose WinUI's. | Does not touch live re-sorts. A sort command drops motion by the owner's new decision. |
| 3 Nov, `b21d7ae`, `22cac10`, `216cded` (WIP) | A different list started at the top, decided per frame. | `39aa6d3` reverted the table to `v0.9.1.2`: "three times the heap per row (788 bytes against 266)". The revert also removed the "never flashes" ruling without a decision; `44abf54` restored it. | Adds no memory per row. Placements exist only for positions WinUI holds (section 4). |
| 3 Nov, `55336a5` | A different list replaced in one step: rows on screen animated out and in; a new instance of a row kept its container; lookups went by view index. | Kept; `0c77208` made the different list flip. | Uses the same position-based lookups. |
| 10 Nov, `0c77208` | A different list (no shared row) flips in place: `RebindRows` now, `QueueRebind` for rows below the screen, scroll to the top. | Current code. | Reused as is for the two new cases. |
| 10 Nov, plan 17 review | Put a new sort order into the existing rows when most visible rows change. | The owner declined: "the animation has a purpose and your proposal invalidates the purpose of the animation" (plan 17 at `5b62f32`). | The owner's decision of 17 December now takes this for sort commands only. Live re-sorts keep the animation the owner defended. |
| 10 Nov, batch 12 (not committed) | Notices for the containers on screen only. | Worse in the rest of plan 17's measures (582, change 1). | Not revived. Told updates keep their notices. |
| 11 Nov, fifth round | Notices bounded to the cache. | 582's verdict: the saving and the defect are the same thing. | Not revived. |
| 11 Nov, "3.3" | A different list through `Withdraw`, with shared rows. | Duplicate stored items (C9), a selection re-read on every update that moved rows (C12), a cache estimate twice too large (C11), and the three host cases of section 9. | Placements make stored items unique by construction. The selection re-read runs once per flip, not per update. No cache estimate is used. The host cases go to the owner. |
| 9 Nov, plan 18 | Rows filled in pieces that ran later. | The median click was slower in all 15 pairs. | Fills a container's row in one step, as today. |
| 11 Nov (designed, dropped) | A store of recycled containers that kept their rows. | It kept rows bound and measured at every update (implementation doc, WinUI facts). | Keeps no extra containers. |
| 12 to 15 Nov, `efb5bee`, `be4847f`, `8cf726d` | Fills after a sort command and after a list the person chose; the list fill moved from "shares no row" to `Withdraw`. | Current code. | Keeps both fills; `Withdraw` already marks the person's list. |

## 1. What the person sees

| Case | Rows | Scroll position | Focus | Selection | Rows off screen |
| --- | --- | --- | --- | --- | --- |
| Sort command, list shorter than the screen | Every row changes its text in place in one frame. Nothing slides or fades. The header arrow changes in the same frame. | Stays at the top. | The keyboard focus mark moves to the focused row's new place. | The highlight moves with the selected rows in the same frame. | None. |
| Sort command, longer list, at the top | The screen shows the first rows of the new order, in place, in one frame. | Stays at the top. The scroll bar thumb does not move. | Moves to the focused row's new place when that place is on screen. When the row moved off screen, the rows keep focus without a mark, as a sort does today. | As above. | The containers WinUI keeps below the screen show their new rows at Low priority after the frame, or at once when a scroll starts. |
| Sort command, scrolled to the middle | The screen shows the rows at the same positions of the new order. | Stays where it was, as today, because the list is told no join or leave (`ItemsUpdatingScrollMode="KeepScrollOffset"`). | As above. | As above. | The containers above and below the screen show their new rows later, as above. |
| A sort command that also changes membership (a source change waiting under the pointer applies with the sort) | As above. | As above, clamped if the list got shorter. | As above. | As above. | Every held container shows its new row in the update, because a change in count can move containers onto the screen. |
| Live re-sort (the sort in force reorders rows after `RefreshView`) | Unchanged: rows that move fade out and in with WinUI's transitions; rows that stay keep their containers. | Unchanged. | Unchanged. | Unchanged. | Unchanged. |
| All peers, then one torrent's peers (host calls `Withdraw`) | The torrent's peers appear in the containers on screen in one frame, without animation, although the lists share rows. | The table scrolls to the first row without animation (owner ruling "a different list starts at the top"). | As for a different list today: the rows keep focus, and the current row takes it when it is shown. | Selected peers that the new list still has stay selected; the highlight follows them. | Rebound after the frame, as for a different list today. A fill follows 300 ms later. |
| One torrent's peers, then all peers (host calls `Withdraw`) | Same as the line above. Which rows arrive in that first update is the host's decision (section 9, limit A). | Top. | As above. | As above. | As above. |
| A different list the host did not declare (shares no row) | Unchanged from today. | Top, unchanged. | Unchanged. | Unchanged. | Unchanged. |

A hierarchical table behaves the same: a sort command flips its shown rows; a
`Withdraw` list flips and goes to the top; expanding and collapsing stay told
and animated.

The fill after a sort command keeps working. `PrepareView` and `ApplyTree`
still call `DelayFillAfterSort` for `Ordering.Changed` and `sortChanged`. A
flip keeps every container and its `CellsPanel`, so `CellsPanel._watched`
keeps the same text blocks. The rebind changes the cells' content, the next
arrange updates `IsTextTrimmed`, and `_arrangedNewRow` keeps that arrange from
asking for a fill by itself. One second later `ShowsCutAFillCanShow` reads the
rows a fit measures; the rows on screen were rebound in the update and the
others by `FlushRebind` long before, so `RealizedPanels(fitting: true)`
accepts them (`panel.DataContext` is the view's row).

## 2. The mechanism

### 2.1 Choice

| Candidate | Stored items unique? | Cost of a flip | Verdict |
| --- | --- | --- | --- |
| Flip only (no fix) | No (C9). | Least. | Rejected: the requirement fails (section 0). |
| B: a `Replace` notice for each held container whose old row is in the new list | Yes. | One container preparation per replaced row (C4). A sort keeps every row, so every held container: the cost the flip removes. A transition may play (C5). | Rejected for sort commands: it is today's cost. |
| A: a placement for each position WinUI reads | Yes, by construction. | Zero notices and zero new objects per flip (section 4). | **Chosen.** |

### 2.2 The placement

A placement is a new internal class, `Body.Placement`, in `src/Body/View.cs`:

- `Row`: the row it was made for. Read-only.
- `At`: its position, kept up to date while the view keeps it.
- `ToString()` returns `Row.ToString()`, because WinUI's item peer falls back
  to the item's text when it has no container
  (`ItemAutomationPeer::GetNameCore`, line 561).

What forces it: WinUI compares stored items by identity (C3), so the only way
to keep a stored item from equalling the current item of another position is
to hand WinUI an object that no other position can ever hand out.

The view's list face (`View.Positions`) keeps the placements it handed out in
one list, sorted by `At`, at most one per position. Call it `_placed`.

### 2.3 The rules

1. **Handing out (GetAt).** When WinUI reads position `p`, the view returns
   the placement at `p` if its `Row` is the row now at `p`. Otherwise it makes
   a new placement for that row, puts it at `p` in `_placed` (replacing the
   old one there), and returns it. The placeholder position of an arriving row
   still returns null, as today.
2. **Told notices move placements.** Every notice goes through `View.Raise`.
   Before it raises an insert at `i`, every placement at `i` or after moves up
   by one. Before it raises a removal at `i`, the placement at `i` leaves
   `_placed`, and those after it move down by one. Before a `Replace` at `i`,
   the placement at `i` leaves. WinUI moves its containers by exactly the same
   notices, so a container's position stays equal to its placement's `At`.
3. **A flip moves nothing.** Rows change behind positions; placements stay. A
   placement whose row changed is stale: the container that stores it shows
   the new row (through `RebindRows`), and rule 1 replaces it if WinUI ever
   reads that position again.
4. **A placement leaves when its container is recycled.** WinUI raises
   `ContainerContentChanging` with `InRecycleQueue` at once when it recycles a
   container, even though it clears the container later
   (`ListViewBase::ClearContainerForItemOverride`, `ListViewBase_Partial.cpp`,
   line 356). The handler removes that placement from `_placed` if it is still
   there.
5. **Positions far from the screen are let go.** After a layout that realized
   rows, the table's Low-priority `QueueRealized` pass already reads the
   cache range and the pinned focused row (`ReadRealized`). There the view
   drops placements outside that range, except the focused row's. This bounds
   `_placed` when WinUI reads positions it never builds, as UI Automation's
   `FindItemByProperty` does (`ItemsControlAutomationPeer_Partial.cpp`, line
   636, reads every position).
6. **`IndexOf(placement)`** returns `At` while the placement is in `_placed`,
   and -1 otherwise. `IndexOf(row)` keeps today's search.

### 2.4 Why stored items stay unique

**The invariant.** Each placement is handed out for one position only, and a
placement that left `_placed` is never handed out again. A container stores
the placement of its own position or one that left.

From that: the placement rule 1 hands out for position `q` is either new or
the one WinUI already stores at `q`. No container at another position can
store it, because every placement was made for one position and moves only
with the notices that move its container. So `ContainerFromItem` finds at most
one container for any placement the view hands out. Dropping a placement
early (rules 4 and 5) never breaks this; it can only make `IndexOf` of that
placement answer -1.

Each path:

| Path | What happens | Why unique |
| --- | --- | --- |
| Insert (told) | Placements at and after `i` move up; WinUI reads `i` in the notice or at layout and gets a new placement. | The new placement is in no container. |
| Remove (told) | The placement at `i` leaves; the leaving container keeps it while it animates out. | A placement that left is never handed out again (C2 cannot match it to a current one). |
| Arrival at the end (`CatchUp`, `Arrive`) | Announced as null; the placement is made when WinUI builds the container. | Rule 1. |
| Scroll and recycle | A recycled container is unlinked (`UnlinkContainerFromItem` clears its item) and its placement leaves (rule 4). A newly realized position gets a new placement. | Rule 1 and C1. |
| Sort command (flip) | No notice. Containers keep their placements; their rows changed. | No placement moved, so none is current at two positions. |
| Live re-sort (told) | Moved rows are a removal and an insert, as today. | Insert and remove rows above. |
| Different list (no shared row) | Flip. | As the sort flip. The return case of C8 is fixed: a stale placement can never equal a later row's placement. |
| `Withdraw` list that shares rows | Flip. | As the sort flip. This is C9's case. |
| New instance of a row (quiet `Put`) | The row behind the position changes; rule 1 replaces the placement if WinUI reads it. | As the sort flip. |
| Hierarchy expand and collapse | `View.Show` raises its notices through `Raise`; other positions change quietly. | Rules 1 to 3. |
| Drag reorder | The table's own gesture; the host's new order arrives as a told update. | As live re-sort. |
| `ScrollIntoView(row)` | WinUI calls `IndexOf(row)` (C14), which keeps today's search; it hands out nothing. | Nothing handed out. |
| Containers below the screen rebound later | Their placements did not move; only `Content` changes later (`FlushRebind`). | As the sort flip. |
| Pinned or focused container far from the screen | Keeps its placement until it is recycled or its position is told removed. | Rule 2 moves it with its container. |

### 2.5 How the container shows the row, not the placement

WinUI sets a container's `Content` to its stored item in
`ListViewBase::SetupContainerContentChangingAfterPrepare`
(`ListViewBase_Partial_ContainerPhase.cpp`, line 108), unless the
`ContainerContentChanging` handler marks the event handled (line 188: "never
set the content any more"; also in the placeholder path, line 192). So the
table's existing handler, `OnRowsRealizing`:

- sets `args.Handled = true`, and
- sets `container.Content` to the view's row at `args.ItemIndex`.

Then no cell template ever sees a placement, and `Row`, `CellsPanel`,
`HierarchyCell`, `RealizedPanels` and the hit test keep reading rows as
today. The row template has no `x:Bind`, so WinUI's `ProcessBindings` path
(line 255) does not run with the placement.

This also removes `ShowCurrent` and its `RegisterUpdateCallback` per
container. `ShowCurrent` existed because WinUI filled a container from the
stored instance after the handler, or later for a scrolling placeholder.
With `Handled`, WinUI never sets the content, and a publish between the
preparation and the frame is covered by `RebindRows`, which visits every
realized container.

### 2.6 How an update chooses told or flip

The decision has one owner, a static `Changes.Choose`, used by the flat table
and the tree, so the two cannot drift:

- A **different list** when the view has rows, the order has rows, and either
  they share no row or the host declared the list with `Withdraw`
  (`Holding.Caused`; `caused` in `ApplyTree`). It flips and goes to the top.
- Otherwise a **new order** when the update carries a sort command
  (`Ordering.Changed`; `sortChanged` in a tree) and the view has rows. It
  flips and keeps the offset.
- Otherwise **told**, as today.

`Changes.IsDifferentList` becomes a three-value enum (told, new order,
different list), because a flip that keeps the offset and a flip that goes to
the top are two exclusive outcomes of one decision; two booleans could hold
the forbidden pair. The tree's `Shown.IsDifferentList` stays the tree's own
"shares no row" fact, an input of `Choose`.

What each outcome does after the view changed (`ApplyProjection`, and the
same steps in `ApplyTree`):

| Step | Told | New order | Different list |
| --- | --- | --- | --- |
| Notices | As today | None, except the change in count at the end | Same |
| Current row's old index (`currentAt`) | Read | Read | Not read, as today |
| Rebind now | Every realized container | The visible range (`FirstVisibleIndex` to `LastVisibleIndex`), or every container when the count changed | The first screen of rows, as today |
| Rebind later (`QueueRebind`) | None | The rest of the held containers | The rest, as today |
| Re-read selection when the old view had selected rows (one range call over the held range) | No | Yes | Yes, as today |
| Scroll to the top | No | No | Yes, unless a host `ScrollTo` waits, as today |
| Fill | None | `DelayFillAfterSort`, as today | `DelayFill` for `Withdraw`, as today |

`RebindRows(int? below)` becomes `RebindRows(first, end)`, the positions to
rebind now, because a new order in the middle of the list must defer the
containers above the screen as well as those below.

`ShowDifferentList` becomes the shared step for both flips; its scroll to the
top runs only for a different list.

### 2.7 What `Withdraw` now means

`Withdraw` keeps everything it does today and adds one thing: the next new
source is a different list, so it flips in place and starts at the top even
when it shares rows with the shown list. The three hosts that call it today
already call it for exactly that case: another torrent's files
(`FileBrowser.Show`), another torrent's trackers (`InspectorPane` line 464)
and the peer subject (`Peers.OnPeersWithdrawn`). The peers pane must change
in the same release, because its event also fires when a torrent joins or
leaves the scope (section 9).

## 3. Every place WinUI hands an item to the table

Searched in `lib/TableView/src` for `ContainerContentChanging`,
`ItemFromContainer`, `ContainerFromItem`, `IndexOf`, `ScrollIntoView`,
`ItemClick`, `DragItemsStarting`, `ChoosingItemContainer`, `.Content`,
`DataContext` and the automation peers.

| # | Where | Symbol | Change |
| --- | --- | --- | --- |
| 1 | `src/Body/View.cs`, `Positions.this[int]` getter (line 476) | WinUI's `GetAt` | Rule 1: return the position's placement. |
| 2 | `src/Body/View.cs`, `Positions.IndexOf` (line 486) | WinUI's `IndexOf` | Rule 6 for a placement; rows unchanged. |
| 3 | `src/Body/View.cs`, `Positions.CopyTo`, `GetEnumerator` | WinUI's `First` and copies | None: they read through the getter, so they hand out placements too. |
| 4 | `src/Body/View.cs`, `Raise` (line 84) | Every notice | Rule 2, before the handler check, so placements move even with no listener. |
| 5 | `src/Table/View.cs`, `OnRowsRealizing` (line 249) | `ContainerContentChanging` | Preparation: `Handled = true`, `Content` = view row at `ItemIndex`. Recycle: rule 4. |
| 6 | `src/Table/View.cs`, `ShowCurrent` (line 277) and `_showCurrent` | Update callback | Removed (2.5). |
| 7 | `src/Table/View.cs`, `ContainerItem` (line 244) | `ItemFromContainer` | None: it now returns the container's placement. |
| 8 | `src/Table/View.cs`, `ShownRow` (line 235) | `ContainerFromItem` | When no container stores the item, resolve `placement.Row`, not the placement, because `ResolveItem` reads the row's key. |
| 9 | `src/Body/Surface.cs`, `Peer.OnCreateItemAutomationPeer` (line 55) | Items from WinUI's children walk and from callers | Convert with `ContainerItem` only an item that is not a placement. WinUI's own walk now passes placements; a host or test that passes a row still gets its container's placement. |
| 10 | `src/Body/Surface.cs`, `PeerFor` (line 120), `GetSelection` (line 138) | `CreateItemAutomationPeer` | None. `PeerFor` still converts a row first, so WinUI's peer cache is searched with the placement and makes one peer per placement. |
| 11 | `src/Body/Surface.cs`, `ItemPeer.Current` (line 152) | `ShownRow(Item)` | None. |
| 12 | WinUI: `ItemAutomationPeer::GetContainer`, the children walk (C7) | Internal | None: each placement has one container, so bounds and names come from the right container. |
| 13 | `src/Table/Input.cs`, `ScrollIntoView` (line 1317) | `ListViewBase.ScrollIntoView(row)` | None: `IndexOf(row)` keeps its search (C14). |
| 14 | `src/Table/Input.cs`, `HitTest` (line 840) | `container.Content` | None: the content is a row. |
| 15 | `src/Table/Columns.cs`, `RealizedPanels` (line 990), `MeasuredTooFewRows` (line 548) | `DataContext`, the container | None. |
| 16 | `Selector::ShowPlaceholderIfVirtualized` (`Selector_Partial.cpp`, line 4091) | `ItemFromContainer` null check | None: a placement is not null. |
| 17 | Item click, WinUI drag, `ChoosingItemContainer` | Not used | `IsItemClickEnabled="False"` (`Generic.xaml`, line 336); the table's drag is its own gesture; no handler for `ChoosingItemContainer`. |

Outside `src`, two kinds of callers read WinUI's items of a table and must
change with it, because `ContainerFromItem(row)` will return null and
`list.Items[i]` will be a placement:

- Tests: `FeatureProofTests.cs` (23 uses), `KeyboardAndGestureTests.cs`,
  `RealPointerTests.cs` (4 each), `Downloads.cs` (3), `RealKeyboardTests.cs`,
  `SelectionTests.cs`, `TableHarness.cs` (2 each), `AutomationTests.cs`,
  `HierarchyTests.cs`, `SortingTests.cs` (1 each), and `ReconcileTests.cs`,
  whose `Rows(view)` and `Watcher` read the view's list face. They take one
  harness helper that finds a row's container by its view position, and read
  rows from `View.Rows`.
- Sample: `sample/Jobs/JobsPage/Diagnostics.cs`, line 618, asks the table's
  list `ContainerFromItem(wanted)`. The other sample pages read plain
  `ListView`s of their own.

No TinyTorrent code reads a table's inner list.

One behavior narrows: an item peer made for a row that has no container
(`GetSelection` of selected rows off screen) holds the bare row. WinUI finds
no container for it even after a scroll realizes the row, because the new
container stores a placement. Its selection still works (`Current` resolves
the row). Today such a peer finds its container only while the row keeps the
same instance. Section 8 asks whether Narrator notices.

## 4. Cost

Counts for a torrent table with about 30 rows on screen. The cache adds a
quarter of the viewport on each side (C11), so WinUI holds about 38
containers at the top of a list and about 46 in the middle. These numbers do
not depend on the row count once the list is longer than the screen.

**One sort command (flip).**

| | 79 rows | 500 rows | 5,000 rows |
| --- | --- | --- | --- |
| Worker | Sort as today; `Changes.Flip` writes one edit per row: 79 | 500 | 5,000 edits, in a pooled buffer (24 bytes each), as the different-list flip does today |
| UI thread, view | 79 assignments | 500 | 5,000 (about 10 µs) |
| Notices | 0 when the count is unchanged | 0 | 0 |
| Placements made | 0 | 0 | 0 |
| Containers built | 0 | 0 | 0 |
| Rebinds in the update | About 30: per container one `ContainerFromIndex` and one `Content` set, which gives each cell its new row and one measure | Same | Same |
| Rebinds later | About 8 to 16 | Same | Same |
| Selection, when rows are selected | One range call: WinUI calls `GetSelectedRanges` (a lookup per selected row and a sort) and `IsSelected` for about 46 indices | Same, plus the selection size | Same |

Today's sort command does a remove and an insert notice for each moved held
row (four `ComWrappers` calls each) and builds a new container for each moved
row: a reversal moves 39 of 40 visible rows, about 13 ms per torrent row at
the stress load, plus WinUI's transition drawing (31.9% of a new order in
the 8 November trace). The flip keeps the rebind of the screen's cells, which
both designs pay.

**One live update (told).** The same notices as today, plus:

- One placement (about 32 bytes) and one COM wrapper for each row WinUI reads
  at a told insert: at most one per held container, so at most about 46,
  whatever the row count.
- For each notice, a walk of `_placed` (at most about 46 entries) to move
  positions: at most about 2,000 integer comparisons for an update that
  tells 46 changes.
- One fewer callback registration per new container (`ShowCurrent` removed).

**Scrolling.** One placement and one wrapper per container WinUI builds; the
placement leaves when that container is recycled (a binary search and a list
removal in `_placed`).

**Retained memory.** `_placed` holds at most one placement per held
container plus the focused row: about 46 × (32 + 8) bytes ≈ 2 KB, and one COM
wrapper for each placement WinUI still holds. This is the same at 79, 500,
5,000 and 159,810 rows. No memory per row is added. Rows keep the wrapper
they get today, because `Content` still holds the row.

**One exception.** A UI Automation `FindItemByProperty` call reads every
position (C7's file, line 636), so it makes one placement per row read. Rule
5 drops them after the next layout that realizes rows. Today the same call
makes WinUI wrap every row it reads.

## 5. What stays animated

- **A live re-sort**, because the owner kept it: "for a live re-sort, it is
  useful". The animation shows where each row went while the person is not
  the one who moved them.
- **Rows that join or leave a list that stays the same list**, such as a peer
  that connects or a torrent that is added, because the animation shows what
  arrived and what left.
- **Hierarchy expand and collapse**, because they are joins and leaves under
  the person's command and show where the children went.
- **A host's reorder after a row drag**, because it is a told update of the
  same list.

A sort command and a list the host declares are the person's command to see
another arrangement or another list; nothing on screen moved by itself, and
the old positions mean nothing in the new order.

## 6. Contract and implementation text

### 6.1 `docs/tableview-contract.md`, section 5.3

**The sort ruling.** Old:

> **Owner ruling: a new sort order keeps its row animation.** Only a switch to a
> different list may change its rows without animation. The owner declined to put
> a new order into the existing rows when most visible rows change: "the
> animations is there for a purpose. it is acceptable to flip it when you change
> the torrent, but not when you switch the sort order because the animation has a
> purpose and your proposal invalidates the purpose of the animation." The
> animation shows where each row went, so the cost of a new order is reduced only
> by what the animation does not need.

New:

> **Owner ruling, 17 December 2026: a sort command shows its new order without
> animation; the rows flip in place.** A sort command is a header click, the
> keyboard or menu sort, Clear sort, or the host assigning `Sort` or a `Layout`
> with a different sort. Each held container keeps its place and shows the row
> now at its position, and the scroll offset stays. A live re-sort, where the
> sort already in force reorders rows because values changed, keeps its row
> animation, because it shows where each row went while the person moved
> nothing. The owner: "for a sort click, the animation does little; for a live
> re-sort, it is useful", and "drop the animation on sort click". An earlier
> ruling of 10 November kept the animation for every new order; this one
> replaces it for sort commands only. A list moves its rows by a removal and an
> insertion, so a sort click built a new row for every moved row: with 79
> torrents a click held the UI thread for 300 to 600 ms (Release, 17 December
> 2026).

**The different list.** Old (the paragraph that starts "An update that shares
no row with the view, a different list, is the one exception"):

> An update that shares no row with the view, a different list, is the one
> exception: every position takes its new row without a notification, only the
> change in count is told, at the end, and each held container shows the row now
> at its index.

New:

> Two kinds of update put their rows into the containers the list holds,
> without a notification: a different list and a sort command's new order. A
> different list is an update that shares no row with the view, or the next
> source after `Withdraw`, even when it shares rows. Every position takes its
> new row without a notification, only the change in count is told, at the end,
> and each held container shows the row now at its index.

The rest of that paragraph ("The containers on screen show their new rows in
the update ... the work a click made during the switch waits for") stays, with
one added sentence after "...or at once when the rows start to scroll,":

> A new order in the middle of the list shows the containers above the screen
> the same way, and shows every held container in the update when the count
> changes, because a change in count can move a container onto the screen.

**The automation passage.** Old, from "The list's own record of a held
container's row still names the old list's row" to "the reference host's
diagnostics section J checks exactly that.":

> The list's own record of a held container's row still names the old list's
> row, so the table finds a container's row and its automation row by position,
> and, when the old list had selected rows, asks the list to read every held
> container's selection again.
> WinUI stores the item each container was prepared for, and putting another row
> into a container without a notification does not change that record. So the
> lookups that start from an item, `Table.ShownRow` and `Table.ContainerItem`,
> are correct only while no item a container was prepared for is also the view's
> row at another position. [...] A list that shares rows with the shown one, such
> as one torrent's peers after all peers, is therefore animated as a change of the
> same list. The owner's rule covers it too: "we established that there's no
> need to animate when we change the datasource so we flip it in place. u must
> not handle animation out of tableview".
> [Issue 582](https://github.com/SynoSoftware/TinyTorrent2/issues/582) holds that
> open work and the WinUI source that decides it.
> What falsifies the rule is a container whose content differs from the view's
> row at its index after a sort, a scroll, or `ScrollIntoView`; the reference
> host's diagnostics section J checks exactly that.

New:

> WinUI stores the item each container was prepared for, finds a container by
> that item (`ContainerFromItem` returns the first one whose item is the same
> object), and builds UI Automation item peers from it. A flip changes what a
> container shows, not that record. So the private view never hands WinUI a
> host row: for each position WinUI reads, it hands out a placement, an object
> of its own that names the row placed there. Told notices move placements
> with their containers; a flip moves none; a position whose row changed gets
> a new placement when WinUI reads it again; and a placement that left is never
> handed out again. So no two containers store the same item, and an item peer
> describes the row its container shows, whatever rows two lists share. The
> container's content is always the row: the table sets it when the list
> prepares a container and marks the event handled, so the list never puts a
> placement into a container. When the old list had selected rows, the table
> asks the list to read every held container's selection again after a flip.
> The owner's rule for a switch of list: "we established that there's no need
> to animate when we change the datasource so we flip it in place. u must not
> handle animation out of tableview".
> What falsifies the rule is a container whose content differs from the view's
> row at its index after a sort, a scroll, or `ScrollIntoView`, or two realized
> containers that store the same item; the reference host's diagnostics
> section J checks the first.

**The notifications passage.** Old: "A source update or sort therefore raises
a collection notification only where the surface can show a row". New: "A
source update or a live re-sort therefore raises a collection notification
only where the surface can show a row".

**The `Withdraw` bullet.** Old:

> - A change of what the table shows, such as another torrent's peers, is the
>   person's change as a whole. The host calls `Withdraw()` when the person makes
>   it, then sets the new source. `Withdraw()` drops a source the table has
>   accepted and not yet shown, and the rows on screen stay until the new source
>   arrives, which applies whole, as a change named with `Release` does.

New:

> - A change of what the table shows, such as another torrent's peers, is the
>   person's change as a whole. The host calls `Withdraw()` when the person makes
>   it, then sets the new source. `Withdraw()` drops a source the table has
>   accepted and not yet shown, and the rows on screen stay until the new source
>   arrives. It applies whole, as a change named with `Release` does, and it is a
>   different list: it flips in place and starts at the top, even when it shares
>   rows with the shown list. A host calls `Withdraw()` only for the person's
>   change of list, because every call jumps to the first row.

The rest of that bullet stays.

### 6.2 `docs/tableview-contract.md`, section 9

After the list of sorting requirements, add:

> - a sort command shows its new order in place, without row animation, and
>   keeps the scroll offset; a live re-sort keeps its row animation (section 5.3).

In "A sort applies changes at most once per interval", old: "Changes the person
caused (`Release`), a switch to a list that shares no row with the view, and
the first rows of an empty table apply at once." New: "Changes the person
caused (`Release`, `Withdraw`), a switch to a list that shares no row with the
view, and the first rows of an empty table apply at once."

### 6.3 `docs/tableview-contract.md`, section 20

Old:

> - A sort or source update raises collection notifications for membership
>   changes and for the positions the row surface holds a container for, and
>   for nothing else (section 5.3).

New:

> - A source update or a live re-sort raises collection notifications for
>   membership changes and for the positions the row surface holds a container
>   for, and for nothing else; a sort command and a different list raise only
>   the change in count (section 5.3).

### 6.4 `docs/tableview-implementation.md`

Owner table, old row: "Telling the list a change in count in slices, and
showing a different list's rows in the containers below the screen |
`CatchUp` and `QueueRebind` in Table/View". New: "Telling the list a change in
count in slices, and showing a flipped list's rows in the containers off
screen | `CatchUp` and `QueueRebind` in Table/View".

Owner table, old row "Displayed sequence, applying prepared edits and the
selected state the list reads | Body.View. It has two faces: ...". Append:
"The list's face hands out a placement per position it reads, never a row;
see [WinUI list behavior](#winui-list-behavior-the-design-depends-on)."

Fit paragraph, old: "A fit leaves out a row whose cells do not show the view's
row at its index, because the rows below the screen show a different list's
rows only after `QueueRebind`." New: "A fit leaves out a row whose cells do not
show the view's row at its index, because after a flip the rows off screen
show their new rows only after `QueueRebind`."

WinUI facts section, add three entries:

> - **A container keeps the item it was prepared for until it is recycled.**
>   `ItemFromContainer` returns it, `ContainerFromItem` returns the first valid
>   container whose item is the same object (`PropertyValue::AreEqual` compares
>   objects by identity), and WinUI's item automation peers find their
>   container and their children by it (`ItemAutomationPeer::GetContainer`,
>   `GetModernItemsControlChildrenChildrenHelper`). A flip does not change it.
>   So the view hands WinUI placements, never rows, and the table finds rows
>   and containers by position.
> - **A `Replace` notice builds another container** (`OnDataElementReplaced`),
>   so it costs what an insert costs.
> - **A handled `ContainerContentChanging` stops WinUI from setting the
>   container's content** (`SetupContainerContentChangingAfterPrepare`), also
>   for a scrolling placeholder. The table relies on it to show the row while
>   WinUI stores the placement.

The existing entry "A moved row does not keep its container while the list
animates" stays true for told updates; add at its end: "A sort command does
not move rows: it flips them in place."

### 6.5 Other text

- `docs/hierarchy.md` states nothing about sort animation; nothing changes.
- `CONTEXT.md` needs no new term: a placement is an implementation detail.
- Code comments that the change makes untrue: `Table.RebindRows` and
  `Table.ShowCurrent` remarks ("The list still records the old instance");
  `Body.Changes.Flip` and `Changes.IsDifferentList`; `Columns.MeasuredTooFewRows`
  ("because the list's ContainerFromItem answers from the instance it
  recorded"); `View.Arrive` (the wrapper count). The implementer rewrites them
  under `docs/agents/comments.md`.

## 7. Tripwire tests

Each test watches one failure a person or a screen reader would see. Each is
small.

1. **`AFlipBetweenListsThatShareRowsLeavesEachContainerItsOwnItem`**
   (`AutomationTests.cs`). This is the test issue 582 names. Load 60 rows
   with 30 on screen. Call `Withdraw`, then set a source with rows 20 to 59
   in another order (it shares rows). Then insert a row on screen with an
   ordinary source change, and scroll by ten rows. Assert:
   - no two realized containers return the same object from
     `ItemFromContainer` (by reference);
   - for each realized container at index `i`, the item peer of its stored
     item, selected with `ISelectionItemProvider.Select()`, makes
     `Table.Selection.Current` the view's row at `i`.

   Failure watched: Narrator reads, and UI Automation selects, another row
   than the one under the cursor (C9). Nothing else catches it: no current
   test selects through a peer after a flip.

2. **`ASortCommandFlipsInPlaceAndALiveReSortIsTold`** (`ReconcileTests.cs`, no
   list). Reconcile a 60-row view with 16 realized positions twice: once as a
   sort command to the reversed order, once as a live re-sort to the same
   order. Assert the sort command raises no notification when the count is
   unchanged, and the live re-sort raises its removals and insertions.
   Failure watched: a later change routes sort clicks back through told
   notices (the 300 to 600 ms stall returns) or routes live re-sorts through
   the flip (the owner's kept animation is lost). This pins the new owner
   ruling once.

3. **`ASortCommandKeepsTheSelectionHighlightOnTheSelectedRows`**
   (`SortingTests.cs`). Select two rows on screen, assign `Sort` so they move,
   and assert that each realized container's `IsSelected` equals whether the
   view's row at its index is selected. Failure watched: after a flip the
   highlight stays at the old positions, so the person acts on rows they did
   not select. The testing guide names lost or wrong selection across a sort
   as a failure worth a test, and no current test checks the highlight after
   a quiet refill.

The existing tests listed in section 3 change their lookups; they keep what
they assert.

## 8. What only a build, a run or a look can settle

Each question names the result that would change the next step.

1. **Compile:** does the change compile, including the reflection-based test
   calls that reach `Body.View` and `Changes.Prepare` by name?
2. **Selection and focus visuals on new containers.** With `Handled = true`,
   WinUI skips its own `Measure` and `UpdateVisualState` in
   `SetupContainerContentChangingAfterPrepare` (line 302). Does a row that a
   scroll realizes show its selection highlight and focus mark correctly?
   If not, the way the table keeps WinUI from setting the content needs
   another design, and the work goes back to the owner before code continues.
3. **Fast scrolling.** Today WinUI sets the content of a container it builds
   during a scroll later, in its placeholder phase. With `Handled`, the table
   sets it at once. At 500 and 5,000 rows, does a fast scroll show more blank
   rows or longer UI ticks? If yes, the handler sets the content in a phase-1
   update callback while the rows scroll, as WinUI does.
4. **The sort click.** With 79 torrents in Release, how long is the UI-thread
   block from header click to the frame that shows the new order, against
   today's 300 to 600 ms? Judged by plan 17's rule: the predicted measure
   improves and no measure is worse in five of five matched pairs.
5. **Look on screen** (contract 5.3 requires a review and a visual test for a
   change to the notices): a sort click on a short list, on a long list at the
   top and in the middle, a live re-sort, all peers to one torrent's peers and
   back. Do the rows flip in one frame with nothing blank, and do live
   re-sorts still animate?
6. **Narrator and Inspect,** after each case of question 5: are the row read
   and the row selected the row under the cursor? Does Narrator read a stale
   name for rows it already visited? If it does, the list peer raises one
   structure-changed event per flip while a client listens.
7. **The fill after a sort.** When the new order cuts a value off, does the
   fill come one second later? (`IsTextTrimmed` of rebound cells.)
8. **Touch and touchpad scroll** (582, "Not known"): does a scroll move cache
   rows onto the screen before `ViewChanging` reaches `OnRowsScrolling`, so a
   container off screen shows its old row for a frame after a sort flip in the
   middle of the list? If yes, a new order rebinds every held container in the
   update.
9. **Memory:** after scrolling 5,000 rows end to end and back, does `_placed`
   hold no more than the held containers? (A debugger watch or the sample's
   diagnostics.)

## 9. Host side: the peers pane

The table part is the same whatever the owner decides here. The peers pane
(`app/src/Shell/InspectorPane/Peers.cs`) must change in the same release,
because `OnPeersWithdrawn` (line 469) calls `Withdraw` whenever the
inspector's event fires, which includes a torrent joining or leaving the
scope. With the new meaning, each of those would flip and jump to the first
row. The pane withdraws exactly once for each new subject, together with that
subject's first rows, and decides by `Inspector.PeerSubject` when it sets
`ItemsSource`.

Three cases need the owner's decision before the pane is written. They are
listed with options, without a recommendation, as the brief asks.

**Limit A: from one torrent to all peers.** The first rows that arrive with
the switch are only the kept swarms: the shown torrent and at most 8 others.
The other torrents' peers arrive in later updates.

- A1. Flip with the kept swarms; the rest arrive as ordinary updates, so they
  animate in at the end of the sort or wherever they sort.
- A2. Keep the old rows on screen until every swarm has been read, then flip
  once. The switch shows later, and the screen shows the old list meanwhile.
- A3. Flip with the kept swarms, and give the later swarms' first arrival the
  same declaration (a second `Withdraw`), so they flip too. Each later batch
  then jumps to the first row.

**Limit B: each step of a multiple selection.** Each added torrent renews the
subject, so with `Withdraw` each step flips and jumps to the first row,
although the first torrent's peers stay in the list.

- B1. Withdraw at every step: every step flips and starts at the top.
- B2. Withdraw only when the new subject keeps none of the old subject's
  torrents; a step that adds torrents is an ordinary update, so new peers
  animate in and the offset stays.
- B3. Withdraw only for the first torrent of a selection gesture; the steps of
  the same gesture are ordinary updates.

**A filter that removes a selected torrent.** In selection scope, a filter
that hides a selected torrent renews the peer subject, although the person
did not change the selection.

- F1. Do not withdraw: the hidden torrent's peers leave as an ordinary
  update, animated, and the offset stays.
- F2. Withdraw: the peers flip and the table jumps to the first row.
- F3. Withdraw only when no selected torrent remains in the subject.
