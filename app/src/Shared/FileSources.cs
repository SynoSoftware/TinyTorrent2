using Microsoft.Data.Sqlite;
using Syno.TinyTorrent.Shared.Storage;

namespace Syno.TinyTorrent.Shared;

internal sealed class FileSources(Database database)
{
    internal Task Invalidate(CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE file_reads SET collected=0, checked=0;";
                return command.ExecuteNonQuery();
            },
            cancellation
        );

    // Confirmed files stay confirmed until each new read replaces them.
    internal Task Reread(CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE file_reads SET checked=0;";
                return command.ExecuteNonQuery();
            },
            cancellation
        );

    internal Task<Contribution?> Next(CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT r.origin, r.name, r.complete, r.settled, r.save_path, r.stamp, r.downloaded
                    FROM file_reads r LEFT JOIN contributions c USING(origin)
                    WHERE r.checked=0 OR (r.complete=0 AND r.checked<$active) OR r.checked<$idle
                    ORDER BY r.checked<>0, c.origin IS NOT NULL AND c.stamp=r.stamp,
                        r.collected, r.checked LIMIT 1;
                    """;
                command.Parameters.AddWithValue("$active", Environment.TickCount64 - 5000);
                command.Parameters.AddWithValue("$idle", Environment.TickCount64 - 60000);
                using var reader = command.ExecuteReader();
                return reader.Read()
                    ? new Contribution(
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.GetBoolean(2),
                        reader.GetBoolean(3)
                    )
                    {
                        SavePath = reader.GetString(4),
                        Stamp = reader.GetString(5),
                        Downloaded = reader.GetBoolean(6),
                    }
                    : null;
            },
            cancellation
        );

    internal Task<bool> IsReady(CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT NOT EXISTS(SELECT 1 FROM file_reads WHERE checked=0);";
                return Convert.ToInt64(command.ExecuteScalar()) != 0;
            },
            cancellation
        );

    internal Task MarkChecked(Contribution contribution, CancellationToken cancellation) =>
        database.Run(connection => MarkChecked(connection, contribution), cancellation);

    private static int MarkChecked(SqliteConnection connection, Contribution contribution)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "UPDATE file_reads SET checked=$checked WHERE origin=$origin AND stamp=$stamp;";
        command.Parameters.AddWithValue("$checked", Environment.TickCount64);
        command.Parameters.AddWithValue("$origin", contribution.Origin);
        command.Parameters.AddWithValue("$stamp", contribution.Stamp);
        return command.ExecuteNonQuery();
    }

    internal Task<bool> Reconcile(
        IReadOnlyList<Contribution> contributions,
        CancellationToken cancellation
    ) =>
        database.Run(
            connection =>
            {
                using var current = connection.CreateCommand();
                current.CommandText = "DELETE FROM present;";
                current.ExecuteNonQuery();
                using var insert = connection.CreateCommand();
                insert.CommandText = "INSERT INTO present VALUES ($origin);";
                var origin = insert.Parameters.Add("$origin", SqliteType.Text);
                using var update = connection.CreateCommand();
                update.CommandText = """
                    INSERT INTO file_reads (origin, name, complete, settled, downloaded, save_path, stamp)
                    VALUES ($origin, $name, $complete, $settled, $downloaded, $path, $stamp)
                    ON CONFLICT(origin) DO UPDATE SET name=excluded.name,
                        complete=excluded.complete, settled=excluded.settled,
                        downloaded=excluded.downloaded, save_path=excluded.save_path,
                        checked=CASE WHEN stamp=excluded.stamp THEN checked ELSE 0 END,
                        collected=CASE WHEN stamp=excluded.stamp THEN collected ELSE 0 END,
                        stamp=excluded.stamp
                    WHERE stamp<>excluded.stamp OR name<>excluded.name
                        OR downloaded<>excluded.downloaded;
                    """;
                update.Parameters.Add("$origin", SqliteType.Text);
                update.Parameters.Add("$name", SqliteType.Text);
                update.Parameters.Add("$complete", SqliteType.Integer);
                update.Parameters.Add("$settled", SqliteType.Integer);
                update.Parameters.Add("$downloaded", SqliteType.Integer);
                update.Parameters.Add("$path", SqliteType.Text);
                update.Parameters.Add("$stamp", SqliteType.Text);
                foreach (var contribution in contributions)
                {
                    cancellation.ThrowIfCancellationRequested();
                    origin.Value = contribution.Origin;
                    insert.ExecuteNonQuery();
                    update.Parameters["$origin"].Value = contribution.Origin;
                    update.Parameters["$name"].Value = contribution.Name;
                    update.Parameters["$complete"].Value = contribution.Complete;
                    update.Parameters["$settled"].Value = contribution.Settled;
                    update.Parameters["$downloaded"].Value = contribution.Downloaded;
                    update.Parameters["$path"].Value = contribution.SavePath;
                    update.Parameters["$stamp"].Value = contribution.Stamp;
                    update.ExecuteNonQuery();
                }
                // known_torrents lists every torrent whose subtitle completion
                // search is decided, and new_origins the present torrents
                // missing from it. Subtitles move a torrent from one to the
                // other when they decide, so a download that finishes after a
                // restart, or before a window close let them decide, is still
                // searched, once. The first list is taken as known, even when
                // empty, so a new database does not search the whole collection.
                // A removed torrent is forgotten, so adding it again is new.
                using var history = connection.CreateCommand();
                history.CommandText = "SELECT initialized FROM source_state WHERE singleton=1;";
                var recorded = Convert.ToInt64(history.ExecuteScalar()) != 0;
                history.CommandText = """
                    INSERT OR IGNORE INTO new_origins SELECT origin FROM present
                    WHERE $recorded AND origin NOT IN (SELECT origin FROM known_torrents);
                    DELETE FROM new_origins WHERE origin NOT IN (SELECT origin FROM present);
                    DELETE FROM known_torrents WHERE origin NOT IN (SELECT origin FROM present);
                    INSERT OR IGNORE INTO known_torrents SELECT origin FROM present
                    WHERE NOT $recorded;
                    UPDATE source_state SET initialized=1 WHERE singleton=1 AND initialized=0;
                    """;
                history.Parameters.AddWithValue("$recorded", recorded);
                history.ExecuteNonQuery();
                return ChangeFiles(
                    connection,
                    leaves: true,
                    arrives: false,
                    () =>
                    {
                        // The torrent list withdraws torrents only; the disk
                        // contribution answers to disk discovery.
                        current.CommandText = """
                            DELETE FROM source_files WHERE origin NOT IN (SELECT origin FROM present)
                                AND origin NOT IN (SELECT origin FROM contributions WHERE data_source='disk');
                            DELETE FROM contributions WHERE data_source='torrent'
                                AND origin NOT IN (SELECT origin FROM present);
                            """;
                        var changed = current.ExecuteNonQuery() != 0;
                        current.CommandText =
                            "DELETE FROM file_reads WHERE origin NOT IN (SELECT origin FROM present);";
                        current.ExecuteNonQuery();
                        return changed;
                    }
                );
            },
            cancellation
        );

    internal Task<bool> Replace(
        Contribution contribution,
        IReadOnlyList<SourceFile> files,
        CancellationToken cancellation
    ) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT c.stamp FROM file_reads r LEFT JOIN contributions c USING(origin)
                    WHERE r.origin=$origin AND r.stamp=$stamp;
                    """;
                command.Parameters.AddWithValue("$origin", contribution.Origin);
                command.Parameters.AddWithValue("$stamp", contribution.Stamp);
                var stamp = command.ExecuteScalar();
                if (stamp is null)
                    return false;

                if (
                    stamp is string
                    && Unchanged(connection, contribution.Origin, files, cancellation)
                )
                {
                    return Confirm(connection, contribution);
                }

                // A torrent's first list has no saved files that could leave.
                return ChangeFiles(
                    connection,
                    leaves: stamp is string,
                    arrives: true,
                    () =>
                    {
                        command.CommandText = "DELETE FROM received;";
                        command.ExecuteNonQuery();
                        using var received = connection.CreateCommand();
                        received.CommandText = "INSERT INTO received VALUES ($index);";
                        received.Parameters.Add("$index", SqliteType.Integer);
                        using var write = new FileWriter(connection);
                        var changed = false;
                        foreach (var file in files)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            var path = Path.GetFullPath(file.FinalPath);
                            received.Parameters["$index"].Value = file.Index;
                            received.ExecuteNonQuery();
                            changed |= write.Save(
                                contribution.Origin,
                                file.Index,
                                file.Path,
                                path,
                                file.Size,
                                IsComplete(file, path),
                                file.Wanted
                            );
                        }
                        command.CommandText =
                            "DELETE FROM source_files WHERE origin=$origin AND file_index NOT IN (SELECT file_index FROM received);";
                        changed |= command.ExecuteNonQuery() != 0;
                        return Confirm(connection, contribution) || changed;
                    }
                );
            },
            cancellation
        );

    /// <summary>
    /// Runs <paramref name="change"/>, which changes the files that belong to a
    /// source, in the one order that keeps the matches a person made. Returns
    /// whether anything changed; <paramref name="change"/> returns whether it
    /// changed a file or a contribution.
    /// </summary>
    /// <remarks>
    /// Files at one location share its matches, facts and subtitles, and each
    /// file holds its own copy. They share before a file leaves or moves,
    /// because its copy can be the only one, and again after a file arrives or
    /// moves. Cleanup deletes the copies that no confirmed file holds, so
    /// <paramref name="change"/> also confirms or withdraws the source.
    /// </remarks>
    /// <param name="leaves">Whether a file can leave its location, also by moving.</param>
    /// <param name="arrives">Whether a file can come to a location or become confirmed.</param>
    private static bool ChangeFiles(
        SqliteConnection connection,
        bool leaves,
        bool arrives,
        Func<bool> change
    )
    {
        using var command = connection.CreateCommand();
        var changed = false;
        if (leaves)
        {
            command.CommandText = Database.Reconcile;
            changed = command.ExecuteNonQuery() != 0;
        }
        changed |= change();
        if (!changed)
            return false;
        command.CommandText =
            "DELETE FROM locations WHERE entry_id NOT IN (SELECT entry_id FROM source_files);"
            + (arrives ? Database.Reconcile : string.Empty)
            + Database.Cleanup;
        command.ExecuteNonQuery();
        return true;
    }

    // The statements that withdraw the disk files a condition selects. The
    // person did not delete these files, so each keeps its number, and with it
    // its matches, for when gozler reports it again. Deleting the source file
    // also deletes the disk_files row that holds the number.
    private static string Withdraw(string condition) =>
        $"""
            INSERT OR IGNORE INTO withdrawn_disk_files(volume,file_id,origin,file_index)
                SELECT volume,file_id,origin,file_index FROM disk_files WHERE {condition};
            DELETE FROM source_files WHERE {condition};
            """;

    private static bool Confirm(SqliteConnection connection, Contribution contribution)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO contributions(origin,name,stamp) VALUES($origin,$name,$stamp)
            ON CONFLICT(origin) DO UPDATE SET name=excluded.name, stamp=excluded.stamp
            WHERE name<>excluded.name OR stamp<>excluded.stamp;
            """;
        command.Parameters.AddWithValue("$origin", contribution.Origin);
        command.Parameters.AddWithValue("$name", contribution.Name);
        command.Parameters.AddWithValue("$stamp", contribution.Stamp);
        var changed = command.ExecuteNonQuery() != 0;
        command.CommandText =
            "UPDATE file_reads SET collected=1, checked=$checked WHERE origin=$origin AND stamp=$stamp;";
        command.Parameters.AddWithValue("$checked", Environment.TickCount64);
        command.ExecuteNonQuery();
        return changed;
    }

    internal Task<bool> HasCache(CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT EXISTS(SELECT 1 FROM contributions);";
                return Convert.ToInt64(command.ExecuteScalar()) != 0;
            },
            cancellation
        );

    private static bool Unchanged(
        SqliteConnection connection,
        string origin,
        IReadOnlyList<SourceFile> files,
        CancellationToken cancellation
    )
    {
        var incoming = files.ToDictionary(file => file.Index);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT f.file_index,f.path,f.name,l.path,f.size,f.complete,f.wanted,f.kind
            FROM source_files f JOIN locations l USING(entry_id) WHERE f.origin=$origin;
            """;
        command.Parameters.AddWithValue("$origin", origin);
        using var reader = command.ExecuteReader();
        var count = 0;
        while (reader.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            if (!incoming.TryGetValue(reader.GetInt32(0), out var file))
                return false;
            var path = Path.GetFullPath(file.FinalPath);
            if (
                reader.GetString(1) != file.Path
                || reader.GetString(2) != Path.GetFileName(path)
                || !StringComparer.OrdinalIgnoreCase.Equals(reader.GetString(3), path)
                || reader.GetInt64(4) != file.Size
                || reader.GetBoolean(5) != IsComplete(file, path)
                || reader.GetBoolean(6) != file.Wanted
                || reader.GetInt32(7) != (int)FileName.Kind(path)
            )
                return false;
            count++;
        }
        return count == files.Count;
    }

    private static bool IsComplete(SourceFile file, string path) =>
        file.Complete && StringComparer.OrdinalIgnoreCase.Equals(file.Path, path);

    // The disk contribution is addressed by this origin; its behaviour is
    // selected by its data source.
    private const string Disk = "disk";

    internal Task<bool> ReadDiscovery(CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT discovery FROM library_settings WHERE singleton=1;";
                return Convert.ToInt64(command.ExecuteScalar()) != 0;
            },
            cancellation
        );

    internal Task EnableDiscovery(CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE library_settings SET discovery=1 WHERE singleton=1;";
                return command.ExecuteNonQuery();
            },
            cancellation
        );

    // Saves the option off and withdraws the disk contribution in one job,
    // so no refresh can accept files between them. Files that a torrent
    // also lists stay, and the torrents alone decide them again.
    internal Task<bool> DisableDiscovery(CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE library_settings SET discovery=0 WHERE singleton=1;";
                command.ExecuteNonQuery();
                return ChangeFiles(
                    connection,
                    leaves: true,
                    arrives: false,
                    () =>
                    {
                        command.CommandText =
                            Withdraw("origin=$disk")
                            + "DELETE FROM contributions WHERE origin=$disk;"
                            + "DELETE FROM disk_reads;";
                        command.Parameters.AddWithValue("$disk", Disk);
                        return command.ExecuteNonQuery() != 0;
                    }
                );
            },
            cancellation
        );

    internal Task<IReadOnlyList<SavedDiskFile>> ReadDisk(CancellationToken cancellation) =>
        database.Run<IReadOnlyList<SavedDiskFile>>(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT f.file_index,l.path,k.volume,k.file_id,f.size,k.modified,f.complete
                    FROM source_files f JOIN locations l USING(entry_id)
                    JOIN disk_files k USING(origin,file_index) WHERE f.origin=$disk;
                    """;
                command.Parameters.AddWithValue("$disk", Disk);
                using var reader = command.ExecuteReader();
                var files = new List<SavedDiskFile>();
                while (reader.Read())
                {
                    cancellation.ThrowIfCancellationRequested();
                    files.Add(
                        new(
                            reader.GetInt32(0),
                            new DiskFile(reader.GetString(1), reader.GetString(2), reader.GetString(3))
                            {
                                Size = reader.GetInt64(4),
                                Modified = reader.IsDBNull(5) ? null : reader.GetInt64(5),
                                Placeholder = !reader.GetBoolean(6),
                            }
                        )
                    );
                }
                return files;
            },
            cancellation
        );

    // The torrents that list a file at one of these paths, so the engine
    // can be asked to look for the files the person's check found gone.
    internal Task<IReadOnlyList<string>> ReadTorrents(
        IReadOnlyCollection<string> paths,
        CancellationToken cancellation
    ) =>
        database.Run<IReadOnlyList<string>>(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT f.origin FROM locations l JOIN source_files f USING(entry_id)
                    JOIN contributions c USING(origin)
                    WHERE l.path=$path AND c.data_source='torrent';
                    """;
                var path = command.Parameters.Add("$path", SqliteType.Text);
                var torrents = new HashSet<string>();
                foreach (var gone in paths)
                {
                    cancellation.ThrowIfCancellationRequested();
                    path.Value = gone;
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                        torrents.Add(reader.GetString(0));
                }
                return torrents.ToArray();
            },
            cancellation
        );

    // Writes one job of a disk refresh. A refresh that the option or a newer
    // refresh ended writes nothing. The job that confirms is the refresh's
    // last; it makes the disk files available to file work.
    internal Task<bool> AcceptDisk(DiskChanges changes, CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT discovery FROM library_settings WHERE singleton=1;";
                if (Convert.ToInt64(command.ExecuteScalar()) == 0)
                    return false;
                // A file that is only added cannot separate files that share.
                return ChangeFiles(
                    connection,
                    leaves: changes.Removed.Count + changes.Updated.Count > 0,
                    arrives: true,
                    () => WriteDisk(connection, changes, cancellation)
                );
            },
            cancellation
        );

    private static bool WriteDisk(
        SqliteConnection connection,
        DiskChanges changes,
        CancellationToken cancellation
    )
    {
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$disk", Disk);
        command.CommandText = """
            INSERT INTO contributions(origin,name,stamp,data_source) VALUES($disk,$disk,'','disk')
            ON CONFLICT(origin) DO NOTHING;
            """;
        var changed = command.ExecuteNonQuery() != 0;
        var subtitles = false;
        // A torrent that still lists a removed file keeps its row
        // until the engine's look finds the file gone.
        using var removal = connection.CreateCommand();
        removal.CommandText = """
            DELETE FROM source_files WHERE origin=$disk AND file_index=$index RETURNING path;
            """;
        removal.Parameters.AddWithValue("$disk", Disk);
        var removed = removal.Parameters.Add("$index", SqliteType.Integer);
        foreach (var index in changes.Removed)
        {
            cancellation.ThrowIfCancellationRequested();
            removed.Value = index;
            if (removal.ExecuteScalar() is not string path)
                continue;
            subtitles |= FileName.IsSubtitle(path);
            changed = true;
        }
        using var write = new FileWriter(connection);
        using var identity = connection.CreateCommand();
        identity.CommandText = """
            INSERT INTO disk_files(origin,file_index,volume,file_id,modified)
            VALUES($disk,$index,$volume,$id,$modified)
            ON CONFLICT(origin,file_index) DO UPDATE SET volume=excluded.volume,
                file_id=excluded.file_id, modified=excluded.modified
            WHERE (volume,file_id,modified) IS NOT (excluded.volume,excluded.file_id,excluded.modified);
            """;
        identity.Parameters.AddWithValue("$disk", Disk);
        var fileIndex = identity.Parameters.Add("$index", SqliteType.Integer);
        var volume = identity.Parameters.Add("$volume", SqliteType.Text);
        var id = identity.Parameters.Add("$id", SqliteType.Text);
        var modified = identity.Parameters.Add("$modified", SqliteType.Integer);
        using var stale = connection.CreateCommand();
        // A file written since its facts were read has them read again
        // when it is displayed.
        stale.CommandText = """
            DELETE FROM file_facts WHERE (origin,file_index) IN (
                SELECT o.origin,o.file_index FROM source_files f
                JOIN disk_files k USING(origin,file_index)
                JOIN source_files o ON o.entry_id=f.entry_id
                WHERE f.origin=$disk AND f.file_index=$index
                    AND (f.size<>$size OR k.modified IS NOT $modified));
            DELETE FROM fact_attempts WHERE entry_id IN (
                SELECT f.entry_id FROM source_files f JOIN disk_files k USING(origin,file_index)
                WHERE f.origin=$disk AND f.file_index=$index
                    AND (f.size<>$size OR k.modified IS NOT $modified));
            """;
        stale.Parameters.AddWithValue("$disk", Disk);
        var staleIndex = stale.Parameters.Add("$index", SqliteType.Integer);
        var staleSize = stale.Parameters.Add("$size", SqliteType.Integer);
        var staleModified = stale.Parameters.Add("$modified", SqliteType.Integer);
        command.CommandText = """
            SELECT path FROM source_files WHERE origin=$disk AND file_index=$index;
            """;
        command.Parameters.Add("$index", SqliteType.Integer);
        foreach (var (index, file) in changes.Updated)
        {
            cancellation.ThrowIfCancellationRequested();
            command.Parameters["$index"].Value = index;
            if (command.ExecuteScalar() is not string before)
                continue;
            if (!StringComparer.OrdinalIgnoreCase.Equals(before, file.Path))
                subtitles |=
                    FileName.IsSubtitle(before) || FileName.IsSubtitle(file.Path);
            staleIndex.Value = index;
            staleSize.Value = file.Size ?? 0;
            staleModified.Value = (object?)file.Modified ?? DBNull.Value;
            changed |= stale.ExecuteNonQuery() != 0;
            changed |= Save(index, file);
        }
        using var numbers = connection.CreateCommand();
        numbers.CommandText = "UPDATE disk_numbers SET next=next+1 RETURNING next-1;";
        // A file that a left-out folder or switching discovery off withdrew takes
        // back its number, and with it the matches it kept.
        using var withdrawn = connection.CreateCommand();
        withdrawn.CommandText = """
            DELETE FROM withdrawn_disk_files WHERE volume=$volume AND file_id=$id
            RETURNING file_index;
            """;
        var withdrawnVolume = withdrawn.Parameters.Add("$volume", SqliteType.Text);
        var withdrawnId = withdrawn.Parameters.Add("$id", SqliteType.Text);
        foreach (var file in changes.Added)
        {
            cancellation.ThrowIfCancellationRequested();
            subtitles |= FileName.IsSubtitle(file.Path);
            withdrawnVolume.Value = file.Volume;
            withdrawnId.Value = file.Id;
            var number = withdrawn.ExecuteScalar() ?? numbers.ExecuteScalar();
            changed |= Save(Convert.ToInt32(number), file);
        }
        if (changes.Confirms)
        {
            command.CommandText = "INSERT OR IGNORE INTO disk_reads VALUES($disk);";
            changed |= command.ExecuteNonQuery() != 0;
        }
        if (subtitles)
        {
            // Subtitle discovery checks a disk movie again only when
            // this stamp changes.
            command.CommandText = "UPDATE contributions SET stamp=$stamp WHERE origin=$disk;";
            command.Parameters.AddWithValue("$stamp", Guid.NewGuid().ToString("N"));
            command.ExecuteNonQuery();
        }
        return changed;

        bool Save(int index, DiskFile file)
        {
            var saved = write.Save(
                Disk,
                index,
                file.Path,
                file.Path,
                file.Size ?? 0,
                !file.Placeholder,
                wanted: true
            );
            fileIndex.Value = index;
            volume.Value = file.Volume;
            id.Value = file.Id;
            modified.Value = (object?)file.Modified ?? DBNull.Value;
            return identity.ExecuteNonQuery() != 0 || saved;
        }
    }

    internal Task<FolderChoices> ReadFolders(CancellationToken cancellation) =>
        database.Run(connection => ReadFolders(connection), cancellation);

    private static FolderChoices ReadFolders(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT path,shown FROM library_folders;";
        using var reader = command.ExecuteReader();
        var choices = new List<FolderChoice>();
        while (reader.Read())
            choices.Add(new(reader.GetString(0), reader.GetBoolean(1)));
        return new(choices);
    }

    /// <summary>
    /// Applies <paramref name="change"/> to the saved choices and withdraws the
    /// disk files that it leaves out, in one job, so their rows leave at once
    /// and two changes never overwrite each other. Files that a torrent lists
    /// stay. Saves nothing when the choices would not change.
    /// <paramref name="saving"/> runs in the job just before it saves, so no
    /// job queued after it still sees the old choices.
    /// </summary>
    internal Task<FolderChange> ChangeFolders(
        Func<FolderChoices, FolderChoices> change,
        CancellationToken cancellation,
        Action? saving = null
    ) =>
        database.Run(
            connection =>
            {
                var before = ReadFolders(connection);
                var after = change(before);
                if (after.All.SequenceEqual(before.All))
                    return new FolderChange(before, before, Withdrew: false);
                saving?.Invoke();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM library_folders;";
                command.ExecuteNonQuery();
                command.CommandText = "INSERT INTO library_folders VALUES($path,$shown);";
                var path = command.Parameters.Add("$path", SqliteType.Text);
                var shown = command.Parameters.Add("$shown", SqliteType.Integer);
                foreach (var choice in after.All)
                {
                    path.Value = choice.Path;
                    shown.Value = choice.Shown;
                    command.ExecuteNonQuery();
                }
                // Only a file at or inside a folder that the change leaves out
                // can leave, and the location index finds the files inside a
                // folder, so a change reads no other file.
                string[] leaving = [.. FolderChange.Flips(after, before)];
                if (leaving.Length == 0)
                    return new FolderChange(before, after, Withdrew: false);
                command.Parameters.Clear();
                command.CommandText = """
                    SELECT f.file_index,f.path FROM locations l
                    JOIN source_files f ON f.entry_id=l.entry_id AND f.origin=$disk
                    WHERE l.path>=$low AND l.path<$high;
                    """;
                command.Parameters.AddWithValue("$disk", Disk);
                var low = command.Parameters.AddWithValue("$low", string.Empty);
                var high = command.Parameters.AddWithValue("$high", string.Empty);
                var withdrawn = new HashSet<int>();
                foreach (var folder in leaving)
                {
                    (low.Value, high.Value) = PathRange(folder);
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                        if (!after.Shows(reader.GetString(1)))
                            withdrawn.Add(reader.GetInt32(0));
                }
                if (withdrawn.Count == 0)
                    return new FolderChange(before, after, Withdrew: false);
                ChangeFiles(
                    connection,
                    leaves: true,
                    arrives: false,
                    () =>
                    {
                        command.CommandText = Withdraw("origin=$disk AND file_index=$index");
                        var index = command.Parameters.Add("$index", SqliteType.Integer);
                        foreach (var file in withdrawn)
                        {
                            index.Value = file;
                            command.ExecuteNonQuery();
                        }
                        return true;
                    }
                );
                return new FolderChange(before, after, Withdrew: true);
            },
            cancellation
        );

    // A folder as the start of the paths under it. A drive root already ends
    // with its separator.
    internal static string Folder(string folder) =>
        Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;

    // The bounds of the paths under a folder, at any depth, in the PATH order
    // of locations.path: each lies after "folder\" and before "folder]",
    // because ']' follows '\'. A query between them reads the index.
    internal static (string Low, string High) PathRange(string folder)
    {
        var low = Folder(folder);
        return (low, low[..^1] + "]");
    }

    // Writes one file of a contribution at its location; both data sources
    // save files through it, so a file's row means the same for each.
    private sealed class FileWriter : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly SqliteCommand _write;

        internal FileWriter(SqliteConnection connection)
        {
            _connection = connection;
            _write = connection.CreateCommand();
            _write.CommandText = """
                INSERT INTO source_files
                    (origin, file_index, entry_id, name, path, size, complete, wanted, kind, title, type, year, search)
                VALUES ($origin, $index, $entry, $name, $path, $size, $complete, $wanted, $kind, $title, $type, $year, $search)
                ON CONFLICT(origin, file_index) DO UPDATE SET
                    entry_id=excluded.entry_id, name=excluded.name, path=excluded.path,
                    size=excluded.size, complete=excluded.complete, wanted=excluded.wanted,
                    kind=excluded.kind, title=excluded.title, type=excluded.type, year=excluded.year,
                    search=excluded.search
                WHERE (entry_id,name,path,size,complete,wanted,kind) <>
                    (excluded.entry_id,excluded.name,excluded.path,excluded.size,excluded.complete,excluded.wanted,excluded.kind);
                """;
            foreach (var name in new[] { "origin", "name", "path", "title", "type", "search" })
                _write.Parameters.Add("$" + name, SqliteType.Text);
            foreach (
                var name in new[] { "index", "entry", "size", "complete", "wanted", "kind", "year" }
            )
                _write.Parameters.Add("$" + name, SqliteType.Integer);
        }

        // Saves the file whose data is at path and which belongs at
        // location, and reports whether its row changed.
        internal bool Save(
            string origin,
            int index,
            string path,
            string location,
            long size,
            bool complete,
            bool wanted
        )
        {
            var entryId = Locate(_connection, origin, index, location);
            var name = Path.GetFileName(location);
            var release = FileName.Interpret(name);
            _write.Parameters["$origin"].Value = origin;
            _write.Parameters["$index"].Value = index;
            _write.Parameters["$entry"].Value = entryId;
            _write.Parameters["$name"].Value = name;
            _write.Parameters["$path"].Value = path;
            _write.Parameters["$size"].Value = size;
            _write.Parameters["$complete"].Value = complete;
            _write.Parameters["$wanted"].Value = wanted;
            var kind = FileName.Kind(location);
            _write.Parameters["$kind"].Value = (int)kind;
            _write.Parameters["$title"].Value = release.Title;
            // The name identifies a video before any provider does: a
            // file of a series is one of its episodes.
            _write.Parameters["$type"].Value =
                kind != FileKind.Video ? string.Empty
                : release.Kind == VideoKind.Movie ? "movie"
                : "episode";
            _write.Parameters["$year"].Value =
                kind != FileKind.Video ? DBNull.Value : (object?)release.Year ?? DBNull.Value;
            _write.Parameters["$search"].Value = FileName.Normalize(location + " " + release.Title);
            return _write.ExecuteNonQuery() != 0;
        }

        public void Dispose() => _write.Dispose();
    }

    private static long Locate(SqliteConnection connection, string origin, int index, string path)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT entry_id FROM locations WHERE path=$path COLLATE PATH;";
        command.Parameters.AddWithValue("$path", path);
        if (command.ExecuteScalar() is long existing)
            return existing;

        command.CommandText = """
            SELECT f.entry_id FROM source_files f
            WHERE origin=$origin AND file_index=$index;
            """;
        command.Parameters.AddWithValue("$origin", origin);
        command.Parameters.AddWithValue("$index", index);
        if (command.ExecuteScalar() is long previous)
        {
            command.CommandText = "SELECT path FROM locations WHERE entry_id=$entry;";
            command.Parameters.AddWithValue("$entry", previous);
            var oldPath = (string)command.ExecuteScalar()!;
            command.CommandText = "UPDATE locations SET path=$path WHERE entry_id=$entry;";
            command.ExecuteNonQuery();
            command.CommandText = """
                INSERT INTO locations(path)
                SELECT $old WHERE EXISTS(SELECT 1 FROM source_files
                    WHERE entry_id=$entry AND (origin<>$origin OR file_index<>$index));
                UPDATE source_files SET entry_id=(SELECT entry_id FROM locations WHERE path=$old COLLATE PATH)
                WHERE entry_id=$entry AND (origin<>$origin OR file_index<>$index);
                """;
            command.Parameters.AddWithValue("$old", oldPath);
            command.ExecuteNonQuery();
            return previous;
        }
        command.CommandText = "INSERT INTO locations(path) VALUES ($path) RETURNING entry_id;";
        return (long)command.ExecuteScalar()!;
    }
}

internal sealed record Contribution(string Origin, string Name, bool Complete, bool Settled)
{
    // The engine received data for the torrent. A torrent whose data was
    // already on disk completes without it.
    internal bool Downloaded { get; init; }
    internal string SavePath { get; init; } = string.Empty;
    internal string Stamp { get; init; } = string.Empty;
}

internal sealed record SourceFile(int Index, string Path, string FinalPath, long Size)
{
    internal bool Complete { get; init; }
    internal bool Wanted { get; init; }
}

// A file as gozler names it: its path, its volume and its ID on that volume.
// A size or date that gozler does not know is null.
internal sealed record DiskFile(string Path, string Volume, string Id)
{
    internal long? Size { get; init; }
    internal long? Modified { get; init; }

    // A cloud file whose data is not on the disk; reading it downloads it.
    internal bool Placeholder { get; init; }
}

internal sealed record SavedDiskFile(int Index, DiskFile File);

// One job of a disk refresh. An updated file carries the values to save.
internal sealed record DiskChanges
{
    internal IReadOnlyList<DiskFile> Added { get; init; } = [];
    internal IReadOnlyList<(int Index, DiskFile File)> Updated { get; init; } = [];
    internal IReadOnlyList<int> Removed { get; init; } = [];
    internal bool Confirms { get; init; }
}
