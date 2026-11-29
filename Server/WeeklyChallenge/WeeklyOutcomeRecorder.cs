using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace ProjectWeapon.WeeklyChallenge;

public sealed record VerifiedWeeklyOutcome(Guid SubmissionId, DateTimeOffset CompletedAtUtc, bool Extracted, bool BossDefeated,
    IReadOnlyList<int> RecoveredPersonalGrades);

public sealed record WeeklyScoringRules(int Extraction, int Boss, int PerRemainingSecond,
    int GradeOne, int GradeTwo, int GradeThree, int GradeFour, int GradeFive)
{
    public static WeeklyScoringRules Prototype { get; } = new(1000, 500, 2, 10, 25, 60, 140, 300);

    public string Version
    {
        get
        {
            string values = FormattableString.Invariant(
                $"{Extraction},{Boss},{PerRemainingSecond},{GradeOne},{GradeTwo},{GradeThree},{GradeFour},{GradeFive}");
            return "weekly-score-v1-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(values)));
        }
    }

    internal long GradeValue(int grade) => grade switch
    {
        1 => GradeOne, 2 => GradeTwo, 3 => GradeThree, 4 => GradeFour, 5 => GradeFive,
        _ => throw new ArgumentOutOfRangeException(nameof(grade))
    };
}

public sealed record WeeklyOutcomeReceipt(Guid AttemptId, Guid SubmissionId, DateTimeOffset WeekStartUtc,
    DateTimeOffset CompletedAtUtc, bool Extracted, long Score);

public sealed record WeeklyOutcomeLedger(string AccountId, WeeklyOutcomeReceipt[] Outcomes,
    WeeklyOutcomeReceipt[] PersonalBests);

public sealed record LockedWeeklyOutcomes(string WriteLock, WeeklyOutcomeLedger Ledger);

/// <summary>Stores a result and its corresponding best in the same protected write.</summary>
public interface IWeeklyOutcomeStore
{
    Task<LockedWeeklyOutcomes?> ReadAsync(string accountId);
    Task<bool> TryReplaceAsync(string accountId, LockedWeeklyOutcomes observed, WeeklyOutcomeLedger next);
}

public enum WeeklyRecordStatus
{
    Recorded, AlreadyRecorded, InvalidOutcome, RulesUnavailable, AuthorityUnavailable, Retryable
}

public sealed record WeeklyRecordResult(WeeklyRecordStatus Status, WeeklyOutcomeReceipt? Outcome = null,
    WeeklyOutcomeReceipt? PersonalBest = null);

/// <summary>Records results supplied by an authoritative caller. This is not a client submission endpoint.</summary>
public sealed class WeeklyOutcomeRecorder
{
    private readonly IWeeklyOutcomeStore store;
    private readonly WeeklyScoringRules rules;
    private readonly string rulesVersion;

    public WeeklyOutcomeRecorder(IWeeklyOutcomeStore store, WeeklyScoringRules rules)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.rules = rules ?? throw new ArgumentNullException(nameof(rules));
        if (rules.Extraction <= 0 || rules.Boss < 0 || rules.PerRemainingSecond < 0
            || Enumerable.Range(1, 5).Any(grade => rules.GradeValue(grade) < 0))
            throw new ArgumentOutOfRangeException(nameof(rules));
        rulesVersion = rules.Version;
    }

    public async Task<WeeklyRecordResult> RecordAsync(IssuedAttempt attempt, VerifiedWeeklyOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        ArgumentNullException.ThrowIfNull(outcome);
        if (!IsValid(attempt, outcome))
            return new(WeeklyRecordStatus.InvalidOutcome);

        WeeklyOutcomeReceipt? receipt = null;
        for (int tries = 0; tries < WeeklyChallengeIssuer.MaxTries; tries++)
        {
            var observed = await store.ReadAsync(attempt.AccountId);
            if (observed is null || string.IsNullOrWhiteSpace(observed.WriteLock)
                || observed.Ledger is not { Outcomes: not null, PersonalBests: not null } ledger
                || !StringComparer.Ordinal.Equals(ledger.AccountId, attempt.AccountId)
                || ledger.Outcomes.Any(item => item is null) || ledger.PersonalBests.Any(item => item is null))
                return new(WeeklyRecordStatus.AuthorityUnavailable);

            var previous = ledger.Outcomes.FirstOrDefault(item => item.AttemptId == attempt.AttemptId);
            if (previous is not null)
                return new(WeeklyRecordStatus.AlreadyRecorded, previous, ledger.PersonalBests
                    .FirstOrDefault(item => item.WeekStartUtc == previous.WeekStartUtc));
            if (ledger.Outcomes.Any(item => item.SubmissionId == outcome.SubmissionId))
                return new(WeeklyRecordStatus.InvalidOutcome);
            if (!StringComparer.Ordinal.Equals(attempt.Conditions.RulesVersion, rulesVersion))
                return new(WeeklyRecordStatus.RulesUnavailable);

            receipt ??= BuildReceipt(attempt, outcome);
            var best = ledger.PersonalBests.FirstOrDefault(item => item.WeekStartUtc == receipt.WeekStartUtc);
            bool becomesBest = receipt.Extracted && IsBetter(receipt, best);
            var next = ledger with
            {
                Outcomes = [.. ledger.Outcomes, receipt],
                PersonalBests = becomesBest
                    ? [.. ledger.PersonalBests.Where(item => item.WeekStartUtc != receipt.WeekStartUtc), receipt]
                    : ledger.PersonalBests
            };
            if (await store.TryReplaceAsync(attempt.AccountId, observed, next))
                return new(WeeklyRecordStatus.Recorded, receipt, becomesBest ? receipt : best);
        }
        return new(WeeklyRecordStatus.Retryable);
    }

    private static bool IsValid(IssuedAttempt attempt, VerifiedWeeklyOutcome outcome)
    {
        var week = attempt.Conditions.WeekStartUtc;
        return attempt.AttemptId != Guid.Empty && outcome.SubmissionId != Guid.Empty
            && WeeklyConditions.IsKey(attempt.AccountId)
            && attempt.Conditions.IsValidFor(WeeklyConditions.Monday(week))
            && attempt.IssuedAtUtc.Offset == TimeSpan.Zero && attempt.IssuedAtUtc >= week
            && attempt.ExpiresAtUtc.Offset == TimeSpan.Zero && attempt.ExpiresAtUtc > attempt.IssuedAtUtc
            && attempt.ExpiresAtUtc <= attempt.Conditions.WeekEndUtc
            && (attempt.ExpiresAtUtc - attempt.IssuedAtUtc).TotalSeconds <= attempt.Conditions.DurationSeconds
            && outcome.CompletedAtUtc.Offset == TimeSpan.Zero && outcome.CompletedAtUtc >= attempt.IssuedAtUtc
            && (!outcome.Extracted || outcome.CompletedAtUtc < attempt.ExpiresAtUtc)
            && outcome.RecoveredPersonalGrades is not null
            && outcome.RecoveredPersonalGrades.All(grade => grade is >= 1 and <= 5);
    }

    private WeeklyOutcomeReceipt BuildReceipt(IssuedAttempt attempt, VerifiedWeeklyOutcome outcome)
    {
        long score = 0;
        if (outcome.Extracted)
        {
            long remainingSeconds = (attempt.ExpiresAtUtc - outcome.CompletedAtUtc).Ticks / TimeSpan.TicksPerSecond;
            score = rules.Extraction + (outcome.BossDefeated ? (long)rules.Boss : 0)
                + remainingSeconds * rules.PerRemainingSecond + outcome.RecoveredPersonalGrades.Sum(rules.GradeValue);
        }
        return new(attempt.AttemptId, outcome.SubmissionId, attempt.Conditions.WeekStartUtc,
            outcome.CompletedAtUtc, outcome.Extracted, score);
    }

    private static bool IsBetter(WeeklyOutcomeReceipt candidate, WeeklyOutcomeReceipt? previous)
        => previous is null || candidate.Score > previous.Score
            || (candidate.Score == previous.Score &&
                (candidate.CompletedAtUtc < previous.CompletedAtUtc
                    || (candidate.CompletedAtUtc == previous.CompletedAtUtc
                        && StringComparer.Ordinal.Compare(candidate.SubmissionId.ToString("N"), previous.SubmissionId.ToString("N")) < 0)));
}
