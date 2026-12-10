## What's new

### Highlights

- **Clearer Remove dialog.** Before you confirm, it shows which files go to the Recycle Bin and which are deleted for good.
- **Fixed a regression where magnets took too long to start.** A magnet no longer stays at **Checking** after its metadata arrives.

### Improvements

- The `.torrent` file now goes to the Recycle Bin together with the downloaded files.
- Files that cannot go to the Recycle Bin are kept instead of deleted for good, and TinyTorrent tells you.
- One unreadable file no longer stops the whole removal.
- Table columns fit their rows as soon as a list first fills.
- After you remove a row, the next row becomes current and the keyboard focus stays in the table.
- The **Queue** summary in Settings shows the connection limit.

### Bug fixes

- Fixed paused torrents showing **Stopped**. They show **Paused** again, and **Stopped** means paused after finishing. The commands are **Pause** and **Resume**.
- Fixed torrents that stopped with "file too short" when a skipped file changed while TinyTorrent was closed.
- Fixed moving a torrent with skipped files: their saved pieces move too, without a check.
- Fixed download folders being refused when you can create files there but not delete them.
- Fixed missing free space for a folder that you can write to but not list.
- Fixed drives being treated as having no Recycle Bin when it had never been used.
- Fixed an empty tooltip square on some rows.
- Setup removes the old `WhatsNew.txt`.
