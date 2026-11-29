using System;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

namespace ProjectWeapon.WeeklyChallenge.Tests;

[TestFixture]
public sealed class WeeklyOutcomeRecorderTests
{
    private static readonly DateTimeOffset Monday = new(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
    private static readonly WeeklyConditions Week = new(Monday, "conditions", "map", 1, "enemies", "chests",
        WeeklyScoringRules.Prototype.Version, "gear", "old_sword", null, 120);

    [Test]
    public async Task FailureStoresZeroWithoutReplacingEarlierBest()
    {
        var store = new MemoryStore();
        var recorder = new WeeklyOutcomeRecorder(store, WeeklyScoringRules.Prototype);
        var first = Attempt(Week, Monday);
        var success = await recorder.RecordAsync(first, new(Guid.NewGuid(), Monday.AddSeconds(59.2), true, true, [1, 3]));
        var fail = await recorder.RecordAsync(Attempt(Week, Monday.AddMinutes(3)),
            new(Guid.NewGuid(), Monday.AddMinutes(4), false, true, [5]));

        Assert.That(success.Outcome!.Score, Is.EqualTo(1690));
        Assert.That(fail.Outcome!.Score, Is.Zero);
        Assert.That(fail.PersonalBest, Is.EqualTo(success.Outcome));
        Assert.That(store.Ledger.Outcomes, Has.Length.EqualTo(2));
        Assert.That(store.Ledger.PersonalBests, Is.EqualTo(new[] { success.Outcome }));
    }

    [Test]
    public async Task LostResponseReplayInAnotherRecorderDoesNotChangeScoreOrWriteAgain()
    {
        var store = new MemoryStore { LoseNextResponse = true };
        var attempt = Attempt(Week, Monday);
        var recorder = new WeeklyOutcomeRecorder(store, WeeklyScoringRules.Prototype);
        var first = await recorder.RecordAsync(attempt, new(Guid.NewGuid(), Monday.AddSeconds(60), true, false, [1]));
        var replay = await new WeeklyOutcomeRecorder(store, WeeklyScoringRules.Prototype)
            .RecordAsync(attempt, new(Guid.NewGuid(), Monday.AddSeconds(1), true, true, [5]));

        Assert.That(first.Status, Is.EqualTo(WeeklyRecordStatus.AlreadyRecorded));
        Assert.That(replay.Status, Is.EqualTo(WeeklyRecordStatus.AlreadyRecorded));
        Assert.That(replay.Outcome, Is.EqualTo(first.Outcome));
        Assert.That(replay.Outcome!.Score, Is.EqualTo(1130));
        Assert.That(store.Writes, Is.EqualTo(1));
    }

    [Test]
    public async Task ExactRolloverCannotSucceedAndNextWeekHasIndependentBest()
    {
        var store = new MemoryStore();
        var recorder = new WeeklyOutcomeRecorder(store, WeeklyScoringRules.Prototype);
        DateTimeOffset rollover = Monday.AddDays(7);
        var old = Attempt(Week, rollover.AddSeconds(-30));
        var invalid = await recorder.RecordAsync(old, new(Guid.NewGuid(), rollover, true, false, []));
        var failure = await recorder.RecordAsync(old, new(Guid.NewGuid(), rollover, false, false, []));
        var next = await recorder.RecordAsync(Attempt(Week with { WeekStartUtc = rollover }, rollover),
            new(Guid.NewGuid(), rollover.AddSeconds(30), true, false, []));

        Assert.That(invalid.Status, Is.EqualTo(WeeklyRecordStatus.InvalidOutcome));
        Assert.That(failure.Outcome!.WeekStartUtc, Is.EqualTo(Monday));
        Assert.That(failure.PersonalBest, Is.Null);
        Assert.That(next.PersonalBest!.WeekStartUtc, Is.EqualTo(rollover));
    }

    [Test]
    public async Task ConflictRereadsAndRetainsCompetitorBestAndBreaksTiesByEarlierCompletion()
    {
        var store = new MemoryStore();
        var recorder = new WeeklyOutcomeRecorder(store, WeeklyScoringRules.Prototype);
        var late = Attempt(Week, Monday.AddMinutes(2));
        var early = Attempt(Week, Monday);
        store.BeforeReplace = () => store.Install(new(late.AttemptId, Guid.NewGuid(), Monday, Monday.AddSeconds(180), true, 1120));

        var recorded = await recorder.RecordAsync(early, new(Guid.NewGuid(), Monday.AddSeconds(60), true, false, []));

        Assert.That(recorded.Status, Is.EqualTo(WeeklyRecordStatus.Recorded));
        Assert.That(recorded.PersonalBest!.AttemptId, Is.EqualTo(early.AttemptId));
        Assert.That(store.Ledger.Outcomes.Select(x => x.AttemptId), Is.EquivalentTo(new[] { early.AttemptId, late.AttemptId }));
    }

    [Test]
    public async Task ChangedScoringRulesCanReplayButCannotScoreAnotherAttemptUnderTheOldVersion()
    {
        var store = new MemoryStore();
        var original = new WeeklyOutcomeRecorder(store, WeeklyScoringRules.Prototype);
        var changed = new WeeklyOutcomeRecorder(store, WeeklyScoringRules.Prototype with { Boss = 900 });
        var attempt = Attempt(Week, Monday);
        var outcome = new VerifiedWeeklyOutcome(Guid.NewGuid(), Monday.AddSeconds(60), true, true, []);
        var first = await original.RecordAsync(attempt, outcome);
        var replay = await changed.RecordAsync(attempt, outcome);
        var rejected = await changed.RecordAsync(Attempt(Week, Monday), outcome with { SubmissionId = Guid.NewGuid() });

        Assert.That(first.Outcome!.Score, Is.EqualTo(1620));
        Assert.That(replay.Outcome, Is.EqualTo(first.Outcome));
        Assert.That(rejected.Status, Is.EqualTo(WeeklyRecordStatus.RulesUnavailable));
        Assert.That(store.Writes, Is.EqualTo(1));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task NullReceiptInProtectedArraysMakesAuthorityUnavailable(bool corruptOutcomes)
    {
        var store = new MemoryStore();
        store.Corrupt(corruptOutcomes);
        var result = await new WeeklyOutcomeRecorder(store, WeeklyScoringRules.Prototype).RecordAsync(
            Attempt(Week, Monday), new(Guid.NewGuid(), Monday.AddSeconds(1), true, false, []));

        Assert.That(result.Status, Is.EqualTo(WeeklyRecordStatus.AuthorityUnavailable));
        Assert.That(store.Writes, Is.Zero);
    }

    private static IssuedAttempt Attempt(WeeklyConditions week, DateTimeOffset start)
        => new(Guid.NewGuid(), Guid.NewGuid(), "alice", week, 1, start,
            start.AddSeconds(week.DurationSeconds) < week.WeekEndUtc ? start.AddSeconds(week.DurationSeconds) : week.WeekEndUtc);

    private sealed class MemoryStore : IWeeklyOutcomeStore
    {
        public WeeklyOutcomeLedger Ledger { get; private set; } = new("alice", [], []);
        public int Writes { get; private set; }
        public bool LoseNextResponse { get; init; }
        public Action? BeforeReplace { get; set; }

        public Task<LockedWeeklyOutcomes?> ReadAsync(string accountId)
            => Task.FromResult<LockedWeeklyOutcomes?>(new(Writes.ToString(), Ledger));

        public Task<bool> TryReplaceAsync(string accountId, LockedWeeklyOutcomes observed, WeeklyOutcomeLedger next)
        {
            var action = BeforeReplace;
            BeforeReplace = null;
            action?.Invoke();
            if (observed.WriteLock != Writes.ToString())
                return Task.FromResult(false);
            Ledger = next;
            Writes++;
            return Task.FromResult(!LoseNextResponse || Writes != 1);
        }

        public void Install(WeeklyOutcomeReceipt receipt)
        {
            Ledger = Ledger with { Outcomes = [receipt], PersonalBests = [receipt] };
            Writes++;
        }

        public void Corrupt(bool outcomes)
            => Ledger = outcomes ? Ledger with { Outcomes = [null!] } : Ledger with { PersonalBests = [null!] };
    }
}
