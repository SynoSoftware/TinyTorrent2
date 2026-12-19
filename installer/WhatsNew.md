## What's new

This release sorts your torrents without a pause, and its speed chart moves smoothly and zooms closer into the past.

### Highlights

- **Sort without waiting.** Click a column header, and the new order appears at once. With 79 torrents it takes about 0.1 seconds; before, the window stopped for 0.3 to 0.6 seconds. This works in every table.
- **See your speed as one steady movement.** Select **Speed** in the torrent's details, and the chart glides along with the clock instead of jumping once a second.
- **Zoom closer into the past.** Turn the mouse wheel over the **Speed** chart to see any 5 minutes of the last 24 hours. Before, a view of the past showed at least 30 minutes. Select **Now** to return to the present.

### Improvements

- **Know that a finished torrent is still sharing.** A torrent with skipped files now shows **Seeding** while it runs. The **Completed** status is gone.
- **Move through the speed chart as you do on the peer map.** Each wheel step zooms a little, a double-click zooms in, and a drag keeps the time you grabbed under the pointer. Press Esc during a drag to go back.
- **No empty folders left behind.** When you remove a torrent with its files, its folder now goes too after TinyTorrent deletes the subtitles in it.

### Bug fixes

- Fixed a removal that could delete your link to another folder (a junction or symbolic link). The files behind the link were not deleted.
- Fixed a removal of several torrents that could delete an empty download folder you chose, when it was inside another torrent's download folder.
- Fixed empty folders that stayed after a removal because their path was very long.
