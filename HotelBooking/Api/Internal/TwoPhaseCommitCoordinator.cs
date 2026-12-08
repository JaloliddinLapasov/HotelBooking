using System.Text.RegularExpressions;

namespace HotelBooking.Api.Internal;

public sealed class TwoPhaseCommitCoordinator(IDecisionLog decisions)
{
    private static readonly Regex ReservationIdPattern = new("^R[0-9]+$", RegexOptions.CultureInvariant);
    private static readonly Regex ParticipantNamePattern = new("^[a-z]+$", RegexOptions.CultureInvariant);

    public TwoPhaseCommitOutcome Execute(
        string reservationId,
        IReadOnlyList<IPreparedTransactionParticipant> participants)
    {
        ArgumentNullException.ThrowIfNull(participants);
        if (!ReservationIdPattern.IsMatch(reservationId))
        {
            throw new ArgumentException("Reservation IDs must use the R### format.", nameof(reservationId));
        }

        if (participants.Count == 0)
        {
            throw new ArgumentException("At least one participant is required.", nameof(participants));
        }

        var gids = participants.Select(participant =>
        {
            if (!ParticipantNamePattern.IsMatch(participant.Name))
            {
                throw new ArgumentException("Participant names must contain lowercase letters only.", nameof(participants));
            }

            return (Participant: participant, Gid: $"{participant.Name}-{reservationId}");
        }).ToArray();

        var allPrepared = true;
        foreach (var (participant, gid) in gids)
        {
            if (!participant.Prepare(gid))
            {
                allPrepared = false;
            }
        }

        var decision = allPrepared ? "commit" : "abort";
        if (!decisions.Write(reservationId, decision))
        {
            return RollbackAll(gids) ? TwoPhaseCommitOutcome.Aborted : TwoPhaseCommitOutcome.Incomplete;
        }

        if (!allPrepared)
        {
            return RollbackAll(gids) ? TwoPhaseCommitOutcome.Aborted : TwoPhaseCommitOutcome.Incomplete;
        }

        foreach (var (participant, gid) in gids)
        {
            if (!participant.CommitPrepared(gid))
            {
                return TwoPhaseCommitOutcome.Incomplete;
            }
        }

        return TwoPhaseCommitOutcome.Committed;
    }

    private static bool RollbackAll(
        IEnumerable<(IPreparedTransactionParticipant Participant, string Gid)> participants)
    {
        var allRolledBack = true;
        foreach (var (participant, gid) in participants)
        {
            if (!participant.Rollback(gid))
            {
                allRolledBack = false;
            }
        }

        return allRolledBack;
    }
}
