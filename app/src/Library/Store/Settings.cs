using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Library;

internal sealed partial class Store
{
    /// <summary>
    /// The saved provider choice. Its option is null when none of
    /// <paramref name="options"/> is the saved provider.
    /// </summary>
    internal Task<ProviderChoice> ReadProviderChoice(
        IReadOnlyList<ProviderOption> options,
        CancellationToken cancellation
    ) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT source,enabled FROM library_settings WHERE singleton=1;";
                string? providerId;
                bool? enabled;
                using (var reader = command.ExecuteReader())
                {
                    reader.Read();
                    providerId = reader[0] as string;
                    enabled = reader[1] switch
                    {
                        0L => false,
                        1L => true,
                        _ => null,
                    };
                }
                if (enabled is null)
                {
                    command.CommandText =
                        "UPDATE library_settings SET enabled=0 WHERE singleton=1;";
                    command.ExecuteNonQuery();
                }
                return new ProviderChoice(
                    options.FirstOrDefault(option => option.ProviderId == providerId),
                    enabled == true
                );
            },
            cancellation
        );

    /// <summary>
    /// Saves <paramref name="choice"/>. A choice without an option keeps the
    /// saved provider, so one that this release does not have is still chosen
    /// in a release that has it.
    /// </summary>
    internal Task SaveProviderChoice(ProviderChoice choice, CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText =
                    "UPDATE library_settings SET source=COALESCE($provider,source),enabled=$enabled "
                    + "WHERE singleton=1;";
                command.Parameters.AddWithValue(
                    "$provider",
                    (object?)choice.Option?.ProviderId ?? DBNull.Value
                );
                command.Parameters.AddWithValue("$enabled", choice.AutomaticDownload);
                return command.ExecuteNonQuery();
            },
            cancellation
        );

    /// <summary>
    /// The person's own API keys by provider. A key another Windows user or
    /// computer saved, or a damaged one, cannot be read, so it is removed and
    /// the provider uses its built-in key again.
    /// </summary>
    internal Task<Dictionary<string, string>> Keys(CancellationToken cancellation) =>
        database.Run(
            connection =>
            {
                var keys = new Dictionary<string, string>();
                var unreadable = new List<string>();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT provider_id,secret FROM provider_keys;";
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        try
                        {
                            keys[reader.GetString(0)] = reader[1] is byte[] secret
                                ? Credentials.Unprotect(secret)
                                : throw new CryptographicException();
                        }
                        catch (CryptographicException)
                        {
                            unreadable.Add(reader.GetString(0));
                        }
                    }
                }
                command.CommandText = "DELETE FROM provider_keys WHERE provider_id=$provider;";
                var provider = command.Parameters.Add("$provider", SqliteType.Text);
                foreach (var providerId in unreadable)
                {
                    provider.Value = providerId;
                    command.ExecuteNonQuery();
                }
                return keys;
            },
            cancellation
        );

    /// <summary>Saves the person's own API key, or removes it when <paramref name="key"/> is null.</summary>
    internal Task SaveKey(string providerId, string? key, CancellationToken cancellation)
    {
        var secret = key is null ? null : Credentials.Protect(key);
        return database.Run(
            connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = secret is null
                    ? "DELETE FROM provider_keys WHERE provider_id=$provider;"
                    : "INSERT INTO provider_keys VALUES($provider,$secret) "
                        + "ON CONFLICT(provider_id) DO UPDATE SET secret=excluded.secret;";
                command.Parameters.AddWithValue("$provider", providerId);
                if (secret is not null)
                    command.Parameters.AddWithValue("$secret", secret);
                return command.ExecuteNonQuery();
            },
            cancellation
        );
    }
}
