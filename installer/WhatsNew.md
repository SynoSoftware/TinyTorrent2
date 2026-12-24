## What's new

Mostly bug fixes and code cleanup.

### Changed

- Checks continue where they stopped after a restart
- Download or skip missing files right in the message
- The watched folder adds all its files at once
- Library shows files while it scans
- Peers show at once when you select another torrent
- A failed addition names the torrent
- Set file priority in the file's row; the Priority button is gone
- Long paths keep the file name and the drive
- Messages and dialogs look the same everywhere
- Silence is now called Snooze
- More keyboard shortcuts in menus

### Fixed

- Exit closed before everything was saved
- Exit never finished when the window was frozen
- Torrents lost their peers again and again when many files finished
- Read-only files could not move to another drive
- Torrents got stuck when a drive disconnected during a move
- Files showed as missing after moving a large library
- Moved files were not found on some network drives
- One slow network drive held up all the others
- One file in use stopped a whole removal
- Abandon cleared the progress of a complete torrent
- One bad answer stopped all subtitle searches
- Subtitles were forgotten while their drive was disconnected
- Stop did not always stop a subtitle search
- Torrents with only skipped files showed Queued
- Choosing a skipped file did not start its stopped torrent
- Speed history was erased when the clock changed
- Dropping several torrents added a waiting one without its Add dialog
- Saving a proxy during its check showed a false error
- Short movie titles caused an OMDb error
- An edit could not be cancelled after its torrent was removed
- The unfinished tasks question stayed open
- Table columns cut off their text
- Arrow keys did not always work in tables
- Warnings in Settings were cut off
- Check for updates kept turning off for a moment
- Moved files found showed on the desktop, not in the window
- The peer map kept places without peers

### Under the hood

- Peer map code split into land, routes and drawing
- Torrent code split by job, such as content, problems and display
- Subtitle code split into searches, movies and saved work
- Folder and path rules moved into one place
- All dialogs define their title and buttons the same way
