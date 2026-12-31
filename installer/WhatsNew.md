## What's new

**Exit whenever you like, and carry on where you stopped.** Exit used to interrupt a check for good: the next start read the whole torrent again, which can take hours. Now it continues from where it stopped once you select **Continue**. A frozen window no longer stops Exit from saving your downloads.

**Two things to try first:** When files are missing, select **Skip** or **Redownload** right in the message. To add many torrents at once, copy their `.torrent` files into your watched folder (**Settings > Transfers > Watched folder**).

### Downloads and drives

- **Lose your peers less often while files finish.** A torrent used to disconnect from its peers for each finished file. Files that finish together now cause one short break.
- **Keep going when one network drive is slow.** The torrents on your other drives no longer wait for it.
- **Answer for missing files in one click.** The message itself has **Skip** and **Redownload**.
- **Decide about missing files later.** Close the message, and it stays closed until more files go missing, also after a restart. To decide, right-click the torrent and select **Review missing files…**.
- **Add a folder full of torrents at once.** The watched folder used to add one torrent at a time.
- **Know which torrent wasn't added.** When you drop several, the message names the first one that failed and counts the rest.
- **Know when a move failed because the original folder can't be reached.** The torrent's details now say so. They used to say only that the torrent needs attention.

### Messages and dialogs

- **Read any message at a glance.** The title says what happened, and the reason is under it.
- **See which torrents could not be moved.** The message lists up to three names and counts the rest.
- **Learn something from every tooltip.** It tells you what the screen doesn't show, in short lines.
- **Recognize each button.** The same action has the same word and icon everywhere in the window.
- **See what matters in a long path.** The drive and the file name stay in view. Point to the path to see all of it.
- **Compare matches without the dialog moving.** In **Fetch metadata** and **Download subtitle**, results and errors now show in one place.

### Also better

- **See this PC's media sooner.** When you turn on **Show media from this PC in Library**, files appear in groups as they are added. A large collection used to appear only at the end.
- **Find films with a year in their title.** Library now recognizes *Blade Runner 2049* and *Wonder Woman 1984* from their file names.
- **Get videos identified while the online service makes you wait.** If you have installed the IMDb data, Library uses it until the service answers again.
- **See another torrent's peers at once.** The rows no longer slide from one list to the other.
- **See both torrents and commands in the search suggestions.** One kind used to push the other out.
- **See more settings without opening their group.** Groups such as **File selection** and **Connection encryption** now show their current value.
- **Know the day of the next try.** When a search must wait until tomorrow, the message now says so.
- **Do more from the keyboard.** More menu commands have an access key.

### Changed

- **Enter now selects Skip for missing files.** In that dialog, Enter used to select **Cancel**. To download the files again, select **Redownload**.
- **The Priority button above the file list is gone.** Set the priority in the file's row. For several files, select them and right-click.
- **A click on a partly selected folder now selects all its files.** It used to skip them all. To skip them, click once more.
- **Silence is now Snooze.** You find it on warnings about a download folder.
- **Abandon is now Discard.** You find it in the question about unfinished tasks, and in **Settings > General**.
- **Find is now Search** for subtitles, and **Update now** is **Update**.

### Fixed

- Moving a torrent could delete files that another torrent, added during the move, still used.
- Deleting a torrent with its files could delete files that another torrent reached through another drive letter or a linked folder.
- Files stayed on the drive when you deleted a torrent with its files right after you added it.
- TinyTorrent could stop by itself when Windows reported an error with accented letters, for example for a missing watched folder.
- Some magnet links could stop TinyTorrent, or keep you from adding other torrents.
- One subtitle file with a year at the end of its name could use up the memory.
- Starting TinyTorrent right after Exit showed an error.
- Exit seemed to do nothing when it asked about unsaved changes in a minimized window.
- After a long session, Exit could end before everything was saved.
- Exit never finished when the window was frozen.
- Exit could take many seconds when the window was still opening.
- After you signed in to Windows, the TinyTorrent icon could be missing next to the clock.
- **Open folder** in a desktop message could freeze TinyTorrent for a minute when a network folder did not answer.
- **Add** did nothing right after you typed a folder.
- In a narrow window, **Add** did not warn you that other torrents already use the same files.
- Read-only files could not move to another drive.
- Torrents got stuck when a drive disconnected during a move.
- After you moved a large library, files showed as missing although they were in the new folder.
- After an interrupted move, choosing a new download folder could lose track of the files already moved.
- Files you moved from some network drives to this PC were not found, even with gozler.
- One file in use kept the torrent's other files out of the Recycle Bin.
- Discarding a check that had not started cleared the progress of a complete torrent.
- Discarding a move left empty folders in the new place.
- Adding more than 256 torrents at once skipped the rest.
- When trackers could not be merged into a torrent, the torrents after it were not added.
- Dropping several torrents also added one that still waited for its **Add** dialog.
- Moving a torrent in the queue lost the place of torrents that were still loading.
- Torrents with only skipped files showed **Queued**.
- A torrent with only skipped files stayed stopped after you chose one of them.
- With several lines in **Skip files with matching names**, matching files were still downloaded.
- An unfinished torrent could show **100.0%**.
- **Ratio** showed ∞ for a torrent whose files were already on this PC.
- **Pieces** said **Can finish** when nobody had the missing part any more.
- The window lost its connection when you opened a torrent with very deep folders.
- Selecting a third torrent moved you from **General** to **Peers**.
- While you edited a list of trackers, the cursor jumped to the start after each key.
- One unreadable answer stopped all subtitle searches.
- A proxy error ended Library searches and failed subtitle downloads for good.
- Subtitles were forgotten while their drive was disconnected.
- **Stop** did not always stop a subtitle search.
- After you changed the subtitle supplier or its account, waiting searches kept waiting.
- One unreadable subtitle file hid the others in its folder.
- Subtitle files in Tagalog, Kurdish, Cantonese and Dari were not recognized by their names.
- The same subtitle error showed again and again.
- Short movie titles caused an error with OMDb.
- A file name with the picture size 1920x1080 was read as a film from 1920.
- **Show in Torrents** was off when you right-clicked a file in Library that was not selected.
- Library showed a wrong length for recordings of 24 hours or more.
- When a folder was refused in **Move**, pressing Enter again closed the dialog and lost the path.
- You could not cancel an edit of the trackers after its torrent was removed.
- Saving a proxy during its check showed a false error.
- Turning the proxy off could fail because of the server name that was still in the field.
- An update could download Microsoft components outside your proxy or network adapter.
- With a network adapter selected, searches for video information and subtitles could fail.
- **Network adapter** in **Settings** did not show an adapter that you connected later.
- In some fields, 2.5 could be saved as 25.
- **Settings** on a message did nothing while a dialog was open.
- A corrected system clock erased the speed history.
- After you set the clock back, searches for video information and subtitles could stop for a long time.
- The peer map kept showing places that had no peers left.
- Pressing Esc while you dragged the full-window connections map closed the map.
- The peers table kept showing old speeds after the connection was lost.
- Table columns could cut off the end of their longest text.
- Arrow keys did not always work in tables.
- Screen readers could not select a row in tables.
- The Tab key stopped at places where nothing was visible.
- A maximized window that you closed while it was minimized did not open maximized again.
- Warnings in **Settings** and long provider errors were cut off.
- **Check for updates** kept turning off for a moment.
- When an update failed, Setup did not say why.
- Windows kept sending magnet links to TinyTorrent after you turned off **Open torrents with TinyTorrent**.
- After you moved TinyTorrent's folder, magnet links no longer opened.
- Answering No to the question about removing TinyTorrent still closed it, and it no longer opened torrents or started with Windows.
- A damaged program file kept you from uninstalling TinyTorrent.
- The message about moved files that were found showed on the desktop, even with the window open.
- The question about unfinished tasks stayed open when it could no longer be answered.
- The warning about permanent deletion was hard to read in the light theme.
