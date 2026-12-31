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

### Messages and dialogs

- **Read any message at a glance.** The title says what happened, and the reason is under it.
- **See which torrents could not be moved.** The message lists up to three names and counts the rest.
- **Learn something from every tooltip.** It tells you what the screen doesn't show, in short lines.
- **Recognize each button.** The same action has the same word and icon everywhere in the window.
- **See what matters in a long path.** The drive and the file name stay in view. Point to the path to see all of it.
- **Compare matches without the dialog moving.** In **Fetch metadata** and **Download subtitle**, results and errors now show in one place.

### Also better

- **See this PC's media sooner.** When you turn on **Show media from this PC in Library**, files appear in groups as they are added. A large collection used to appear only at the end.
- **See another torrent's peers at once.** The rows no longer slide from one list to the other.
- **See both torrents and commands in the search suggestions.** One kind used to push the other out.
- **Do more from the keyboard.** More menu commands have an access key.

### Changed

- **Enter now selects Skip for missing files.** In that dialog, Enter used to select **Cancel**. To download the files again, select **Redownload**.
- **The Priority button above the file list is gone.** Set the priority in the file's row. For several files, select them and right-click.
- **Silence is now Snooze.** You find it on warnings about a download folder.
- **Abandon is now Discard.** You find it in the question about unfinished tasks, and in **Settings > General**.
- **Find is now Search** for subtitles, and **Update now** is **Update**.

### Fixed

- After a long session, Exit could end before everything was saved.
- Exit never finished when the window was frozen.
- Exit could take many seconds when the window was still opening.
- Read-only files could not move to another drive.
- Torrents got stuck when a drive disconnected during a move.
- After you moved a large library, files showed as missing although they were in the new folder.
- After an interrupted move, choosing a new download folder could lose track of the files already moved.
- Files you moved from some network drives to this PC were not found, even with gozler.
- One file in use kept the torrent's other files out of the Recycle Bin.
- Discarding a check that had not started cleared the progress of a complete torrent.
- Adding more than 256 torrents at once skipped the rest.
- When trackers could not be merged into a torrent, the torrents after it were not added.
- Dropping several torrents also added one that still waited for its **Add** dialog.
- Moving a torrent in the queue lost the place of torrents that were still loading.
- Torrents with only skipped files showed **Queued**.
- A torrent with only skipped files stayed stopped after you chose one of them.
- One unreadable answer stopped all subtitle searches.
- A proxy error ended Library searches and failed subtitle downloads for good.
- Subtitles were forgotten while their drive was disconnected.
- **Stop** did not always stop a subtitle search.
- The same subtitle error showed again and again.
- Short movie titles caused an error with OMDb.
- When a folder was refused in **Move**, pressing Enter again closed the dialog and lost the path.
- You could not cancel an edit of the trackers after its torrent was removed.
- Saving a proxy during its check showed a false error.
- A corrected system clock erased the speed history.
- The peer map kept showing places that had no peers left.
- Table columns could cut off the end of their longest text.
- Arrow keys did not always work in tables.
- Warnings in **Settings** and long provider errors were cut off.
- **Check for updates** kept turning off for a moment.
- The message about moved files that were found showed on the desktop, even with the window open.
- The question about unfinished tasks stayed open when it could no longer be answered.
- The warning about permanent deletion was hard to read in the light theme.
