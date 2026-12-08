using System.Text.Json;
using HotelBooking.Reservations;
using Npgsql;

namespace HotelBooking.Api.Internal;

public sealed class PostgresSpecialRequestStore(
    string connectionString,
    string machine) : ISpecialRequestStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public SpecialRequestUpdateResult Update(
        string reservationId,
        string specialRequest,
        IReadOnlyDictionary<string, int> version)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var found = false;
        string? currentRequest = null;
        IReadOnlyDictionary<string, int> currentVersion =
            new SortedDictionary<string, int>(StringComparer.Ordinal);
        using (var command = new NpgsqlCommand(
            "SELECT special_request, version FROM reservations WHERE id = @id FOR UPDATE",
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", reservationId);
            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                found = true;
                currentRequest = reader.IsDBNull(0) ? null : reader.GetString(0);
                currentVersion = JsonSerializer.Deserialize<Dictionary<string, int>>(
                    reader.GetString(1),
                    JsonOptions) ?? throw new InvalidOperationException(
                        $"Reservation {reservationId} has an invalid version vector.");
            }
        }

        if (!found)
        {
            transaction.Rollback();
            return new SpecialRequestUpdateResult(
                Found: false,
                Conflict: false,
                SpecialRequest: null,
                Version: currentVersion);
        }

        var relation = VersionVector.Compare(version, currentVersion);
        if (relation is VersionVectorRelation.IsDominated or VersionVectorRelation.Concurrent)
        {
            transaction.Rollback();
            return new SpecialRequestUpdateResult(
                Found: true,
                Conflict: true,
                SpecialRequest: currentRequest,
                Version: currentVersion);
        }

        var updatedVersion = VersionVector.Increment(version, machine);
        using (var command = new NpgsqlCommand(
            "UPDATE reservations SET special_request = @special_request, version = @version::jsonb WHERE id = @id",
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("special_request", specialRequest);
            command.Parameters.AddWithValue("version", JsonSerializer.Serialize(updatedVersion, JsonOptions));
            command.Parameters.AddWithValue("id", reservationId);
            if (command.ExecuteNonQuery() != 1)
            {
                throw new InvalidOperationException(
                    $"Reservation {reservationId} disappeared while its special request was locked.");
            }
        }

        transaction.Commit();
        return new SpecialRequestUpdateResult(
            Found: true,
            Conflict: false,
            SpecialRequest: specialRequest,
            Version: updatedVersion);
    }
}
