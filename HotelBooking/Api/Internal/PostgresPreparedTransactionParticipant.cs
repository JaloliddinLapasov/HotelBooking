using System.Text.RegularExpressions;
using Npgsql;

namespace HotelBooking.Api.Internal;

internal sealed class PostgresPreparedTransactionParticipant(
    string name,
    string connectionString,
    NpgsqlConnection connection,
    ILogger logger) : IPreparedTransactionParticipant, IDisposable
{
    private static readonly Regex GidPattern = new("^[a-z]+-R[0-9]+$", RegexOptions.CultureInvariant);
    private bool _prepared;

    public string Name { get; } = name;

    public bool Prepare(string gid)
    {
        ValidateGid(gid);
        try
        {
            Execute(connection, $"PREPARE TRANSACTION '{gid}'");
            _prepared = true;
            return true;
        }
        catch (NpgsqlException exception)
        {
            logger.LogError(exception, "Could not prepare participant {Participant} for {Gid}.", Name, gid);
            return false;
        }
    }

    public bool CommitPrepared(string gid)
    {
        ValidateGid(gid);
        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
            Execute(connection, $"COMMIT PREPARED '{gid}'");
            _prepared = false;
            return true;
        }
        catch (NpgsqlException exception)
        {
            logger.LogError(exception, "Could not commit prepared participant {Participant} for {Gid}.", Name, gid);
            return false;
        }
    }

    public bool Rollback(string gid)
    {
        ValidateGid(gid);
        try
        {
            if (_prepared)
            {
                Execute(connection, $"ROLLBACK PREPARED '{gid}'");
                _prepared = false;
            }
            else
            {
                Execute(connection, "ROLLBACK");
            }

            return true;
        }
        catch (NpgsqlException exception)
        {
            logger.LogError(exception, "Could not roll back participant {Participant} for {Gid}.", Name, gid);
            return false;
        }
    }

    public void Dispose() => connection.Dispose();

    private static void ValidateGid(string gid)
    {
        if (!GidPattern.IsMatch(gid))
        {
            throw new ArgumentException("Prepared transaction IDs must use the participant-R### format.", nameof(gid));
        }
    }

    private static void Execute(NpgsqlConnection connection, string sql)
    {
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}
