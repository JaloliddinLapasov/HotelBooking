using HotelBooking.Api.Internal;

namespace HotelBooking.Tests;

public class TwoPhaseCommitCoordinatorTests
{
    [Fact]
    public void Commit_decision_is_durable_before_either_participant_commits()
    {
        var events = new List<string>();
        var coordinator = new TwoPhaseCommitCoordinator(new RecordingDecisionLog(events));
        var participants = new IPreparedTransactionParticipant[]
        {
            new RecordingParticipant("booking", events),
            new RecordingParticipant("payment", events)
        };

        var outcome = coordinator.Execute("R101", participants);

        Assert.Equal(TwoPhaseCommitOutcome.Committed, outcome);
        Assert.Equal(
            [
                "prepare:booking-R101",
                "prepare:payment-R101",
                "decision:commit",
                "commit:booking-R101",
                "commit:payment-R101"
            ],
            events);
    }

    [Fact]
    public void Prepare_refusal_records_abort_before_rolling_back_each_participant()
    {
        var events = new List<string>();
        var coordinator = new TwoPhaseCommitCoordinator(new RecordingDecisionLog(events));
        var participants = new IPreparedTransactionParticipant[]
        {
            new RecordingParticipant("booking", events),
            new RecordingParticipant("payment", events, prepareResult: false)
        };

        var outcome = coordinator.Execute("R102", participants);

        Assert.Equal(TwoPhaseCommitOutcome.Aborted, outcome);
        Assert.Equal(
            [
                "prepare:booking-R102",
                "prepare:payment-R102",
                "decision:abort",
                "rollback:booking-R102",
                "rollback:payment-R102"
            ],
            events);
    }

    private sealed class RecordingDecisionLog(List<string> events) : IDecisionLog
    {
        public bool Write(string reservationId, string decision)
        {
            events.Add($"decision:{decision}");
            return true;
        }
    }

    private sealed class RecordingParticipant(
        string name,
        List<string> events,
        bool prepareResult = true) : IPreparedTransactionParticipant
    {
        public string Name { get; } = name;

        public bool Prepare(string gid)
        {
            events.Add($"prepare:{gid}");
            return prepareResult;
        }

        public bool CommitPrepared(string gid)
        {
            events.Add($"commit:{gid}");
            return true;
        }

        public bool Rollback(string gid)
        {
            events.Add($"rollback:{gid}");
            return true;
        }
    }
}
