using CodexMeter.Core.Models;

namespace CodexMeter.Core.Recovery;

public enum QuotaRecoveryKind
{
    ScheduledReset,
    EarlyReset,
    SignificantRecovery
}

public sealed record QuotaRecoveryEvent(
    QuotaRecoveryKind Kind,
    int WindowMinutes,
    int PreviousRemainingPercent,
    int CurrentRemainingPercent,
    DateTimeOffset PreviousResetDate,
    DateTimeOffset CurrentResetDate,
    DateTimeOffset DetectedAt
)
{
    public string Fingerprint
    {
        get
        {
            var resetEpoch = (long)Math.Round(CurrentResetDate.ToUnixTimeSeconds() + (CurrentResetDate.Millisecond / 1000.0));
            return Kind switch
            {
                QuotaRecoveryKind.ScheduledReset => $"scheduledReset-{WindowMinutes}-{resetEpoch}",
                QuotaRecoveryKind.EarlyReset => $"earlyReset-{WindowMinutes}-{resetEpoch}",
                QuotaRecoveryKind.SignificantRecovery => $"significantRecovery-{WindowMinutes}-{resetEpoch}-{(CurrentRemainingPercent / 5) * 5}",
                _ => $"unknown-{WindowMinutes}-{resetEpoch}"
            };
        }
    }
}

public sealed class QuotaRecoveryDetector
{
    public TimeSpan ResetTimeTolerance { get; }
    public TimeSpan NaturalResetGrace { get; }
    public int MinimumEarlyResetGain { get; }
    public int MinimumSameWindowGain { get; }
    public int NearFullThreshold { get; }
    public int ConfirmationRemainingTolerance { get; }

    public QuotaRecoveryDetector(
        TimeSpan? resetTimeTolerance = null,
        TimeSpan? naturalResetGrace = null,
        int minimumEarlyResetGain = 3,
        int minimumSameWindowGain = 10,
        int nearFullThreshold = 99,
        int confirmationRemainingTolerance = 5)
    {
        ResetTimeTolerance = resetTimeTolerance ?? TimeSpan.FromSeconds(120);
        NaturalResetGrace = naturalResetGrace ?? TimeSpan.FromMinutes(5);
        MinimumEarlyResetGain = minimumEarlyResetGain;
        MinimumSameWindowGain = minimumSameWindowGain;
        NearFullThreshold = nearFullThreshold;
        ConfirmationRemainingTolerance = confirmationRemainingTolerance;
    }

    public QuotaRecoveryEvent? Detect(QuotaObservation previous, QuotaObservation current, DateTimeOffset now)
    {
        if (previous.WindowMinutes != current.WindowMinutes || current.ObservedAt < previous.ObservedAt)
        {
            return null;
        }

        var gain = current.RemainingPercent - previous.RemainingPercent;
        var resetDelta = current.ResetsAt - previous.ResetsAt;
        var resetAdvanced = resetDelta > ResetTimeTolerance;

        if (resetAdvanced)
        {
            var previousWindowWasDue = previous.ResetsAt <= now + NaturalResetGrace;
            if (previousWindowWasDue)
            {
                return CreateEvent(QuotaRecoveryKind.ScheduledReset, previous, current, now);
            }
            if (gain >= MinimumEarlyResetGain)
            {
                return CreateEvent(QuotaRecoveryKind.EarlyReset, previous, current, now);
            }
            return null;
        }

        var sameResetWindow = resetDelta.Duration() <= ResetTimeTolerance;
        var recoveredNearFull = current.RemainingPercent >= NearFullThreshold && gain >= MinimumEarlyResetGain;
        if (!sameResetWindow || (gain < MinimumSameWindowGain && !recoveredNearFull))
        {
            return null;
        }

        return CreateEvent(QuotaRecoveryKind.SignificantRecovery, previous, current, now);
    }

    public bool Confirms(QuotaRecoveryEvent evt, QuotaObservation observation)
    {
        if (observation.WindowMinutes != evt.WindowMinutes ||
            observation.ObservedAt <= evt.DetectedAt ||
            (observation.ResetsAt - evt.CurrentResetDate).Duration() > ResetTimeTolerance)
        {
            return false;
        }
        return observation.RemainingPercent >= evt.CurrentRemainingPercent - ConfirmationRemainingTolerance;
    }

    private static QuotaRecoveryEvent CreateEvent(
        QuotaRecoveryKind kind,
        QuotaObservation previous,
        QuotaObservation current,
        DateTimeOffset now) =>
        new(
            kind,
            current.WindowMinutes,
            previous.RemainingPercent,
            current.RemainingPercent,
            previous.ResetsAt,
            current.ResetsAt,
            now
        );
}
