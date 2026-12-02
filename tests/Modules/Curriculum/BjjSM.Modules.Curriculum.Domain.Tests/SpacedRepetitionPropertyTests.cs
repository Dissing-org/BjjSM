using CsCheck;

namespace BjjSM.Modules.Curriculum.Domain.Tests;

public class SpacedRepetitionPropertyTests
{
    private static readonly DateTime BaseUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Gen<DeckSchedulingOptions> ValidOptionsGen() =>
        from stepCount in Gen.Int[1, 5]
        from steps in Gen.Int[1, 120].Array[stepCount]
        from gradDays in Gen.Int[1, 30]
        from easyDays in Gen.Int[1, 60]
        from minEase in Gen.Double[1.1, 2.0]
        from startEaseExtra in Gen.Double[0.0, 2.0]
        from easyBonus in Gen.Double[1.0, 2.5]
        from hardMult in Gen.Double[1.0, 2.0]
        from intervalMod in Gen.Double[0.1, 2.5]
        from lapseMult in Gen.Double[0.0, 1.0]
        from maxDays in Gen.Int[1, 3650]
        from dailyNew in Gen.Int[0, 200]
        from dailyRev in Gen.Int[0, 500]
        let startEase = Math.Max(1.3, minEase + startEaseExtra)
        select DeckSchedulingOptions.Create(
            string.Join(", ", steps),
            gradDays,
            easyDays,
            startEase,
            minEase,
            easyBonus,
            hardMult,
            intervalMod,
            lapseMult,
            maxDays,
            dailyNew,
            dailyRev).Value;

    private static Gen<DateTime> UtcDateGen() =>
        Gen.Int[0, 365 * 24 * 60].Select(minutes => BaseUtc.AddMinutes(minutes));

    private static Flashcard CreateCard(
        DeckSchedulingOptions options,
        CardState state,
        int stepIndex,
        double intervalDays,
        double easeFactor,
        int repetitions,
        int lapses,
        DateTime nowUtc)
    {
        var deck = StudyDeck.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Deck",
            "Desc",
            "Guard",
            options).Value;

        var fields = new[]
        {
            new CardFieldValue(Guid.NewGuid(), Guid.NewGuid(), "Front", CardFieldSide.Front, CardFieldType.Text, "Prompt", 1),
            new CardFieldValue(Guid.NewGuid(), Guid.NewGuid(), "Back", CardFieldSide.Back, CardFieldType.Text, "Answer", 2)
        };

        var card = deck.AddCard(Guid.NewGuid(), deck.TemplateId, ["bjj"], fields, nowUtc).Value;
        card.ApplySchedule(
            new ScheduleTransition(state, stepIndex, intervalDays, easeFactor, repetitions, lapses, nowUtc, ""),
            nowUtc);
        return card;
    }

    private static Gen<(DeckSchedulingOptions Options, Flashcard Card, ReviewRating Rating, DateTime NowUtc)> CardTransitionGen(
        Gen<double>? easeGen = null) =>
        from options in ValidOptionsGen()
        from state in Gen.Enum<CardState>()
        from stepIndex in Gen.Int[0, 10]
        from intervalDays in Gen.Double[0.0, 500.0]
        from easeFactor in easeGen ?? Gen.Double[-2.0, 5.0]
        from repetitions in Gen.Int[0, 100]
        from lapses in Gen.Int[0, 50]
        from rating in Gen.Enum<ReviewRating>()
        from nowUtc in UtcDateGen()
        select (
            options,
            CreateCard(options, state, stepIndex, intervalDays, easeFactor, repetitions, lapses, nowUtc),
            rating,
            nowUtc);

    [Fact]
    public void C1_CalculateNextSchedule_EaseFactorAlwaysAtLeastMinimumAndFinite()
    {
        var easeGen = Gen.OneOf(
            Gen.Double[-5.0, 0.0],
            Gen.Double[0.001, 5.0],
            Gen.Const(double.NaN),
            Gen.Const(double.PositiveInfinity));

        CardTransitionGen(easeGen).Sample(tuple =>
        {
            var (options, card, rating, nowUtc) = tuple;
            var t = Sm2Scheduler.CalculateNextSchedule(card, options, rating, nowUtc);

            Assert.True(double.IsFinite(t.NextEaseFactor));
            Assert.True(t.NextEaseFactor >= options.MinimumEaseFactor);
            Assert.Equal(Math.Round(t.NextEaseFactor, 2), t.NextEaseFactor);
        }, iter: 200);
    }

    [Fact]
    public void C2_CalculateNextSchedule_IntervalAndLearningStepWithinBounds()
    {
        CardTransitionGen().Sample(tuple =>
        {
            var (options, card, rating, nowUtc) = tuple;
            var t = Sm2Scheduler.CalculateNextSchedule(card, options, rating, nowUtc);

            if (t.NextState == CardState.Review)
            {
                Assert.InRange(t.NextIntervalDays, 1.0, Math.Max(1, options.MaximumIntervalDays));
                Assert.Equal(0, t.NextStepIndex);
            }
            else if (t.NextState is CardState.Learning or CardState.Relearning)
            {
                Assert.InRange(t.NextStepIndex, 0, options.GetLearningSteps().Count - 1);
                Assert.True(t.NextDueAt > nowUtc);
            }
        }, iter: 200);
    }

    [Fact]
    public void C3_CalculateNextSchedule_RepetitionsAndLapsesAccountingInvariant()
    {
        CardTransitionGen().Sample(tuple =>
        {
            var (options, card, rating, nowUtc) = tuple;
            var t = Sm2Scheduler.CalculateNextSchedule(card, options, rating, nowUtc);

            var expectedReps = t.NextState == CardState.Review ? card.Repetitions + 1 : card.Repetitions;
            var expectedLapses = card.State == CardState.Review && rating == ReviewRating.Again
                ? card.Lapses + 1
                : card.Lapses;

            Assert.Equal(expectedReps, t.NextRepetitions);
            Assert.Equal(expectedLapses, t.NextLapses);
        }, iter: 200);
    }

    [Fact]
    public void C4_CalculateNextSchedule_ReviewRatingMonotonicity()
    {
        var gen =
            from options in ValidOptionsGen()
            from intervalDays in Gen.Double[1.0, 365.0]
            from easeExtra in Gen.Double[0.0, 2.5]
            from repetitions in Gen.Int[1, 100]
            from lapses in Gen.Int[0, 50]
            from nowUtc in UtcDateGen()
            let easeFactor = Math.Round(Math.Max(options.MinimumEaseFactor, options.HardIntervalMultiplier) + easeExtra, 2)
            let card = CreateCard(options, CardState.Review, 0, intervalDays, easeFactor, repetitions, lapses, nowUtc)
            select (options, card, nowUtc);

        gen.Sample(tuple =>
        {
            var (options, card, nowUtc) = tuple;

            var again = Sm2Scheduler.CalculateNextSchedule(card, options, ReviewRating.Again, nowUtc);
            var hard = Sm2Scheduler.CalculateNextSchedule(card, options, ReviewRating.Hard, nowUtc);
            var good = Sm2Scheduler.CalculateNextSchedule(card, options, ReviewRating.Good, nowUtc);
            var easy = Sm2Scheduler.CalculateNextSchedule(card, options, ReviewRating.Easy, nowUtc);

            Assert.True(again.NextDueAt < hard.NextDueAt);
            Assert.True(hard.NextIntervalDays <= good.NextIntervalDays);
            Assert.True(good.NextIntervalDays <= easy.NextIntervalDays);
            Assert.True(hard.NextDueAt <= good.NextDueAt);
            Assert.True(good.NextDueAt <= easy.NextDueAt);
        }, iter: 200);
    }

    private enum DeckCommandKind
    {
        RecordReview,
        Suspend,
        Unsuspend,
        ResetProgress,
        RescheduleManual
    }

    private readonly record struct DeckCommand(
        DeckCommandKind Kind,
        ReviewRating Rating,
        int ManualDays,
        int MinutesOffset);

    private static Gen<DeckCommand[]> CommandSequenceGen() =>
        from len in Gen.Int[1, 30]
        from cmds in (
            from kind in Gen.Enum<DeckCommandKind>()
            from rating in Gen.Enum<ReviewRating>()
            from days in Gen.Int[-5, 60]
            from offset in Gen.Int[1, 1440]
            select new DeckCommand(kind, rating, days, offset)
        ).Array[len]
        select cmds;

    private static void ExecuteCommand(StudyDeck deck, Flashcard card, DeckCommand cmd, ref DateTime nowUtc)
    {
        nowUtc = nowUtc.AddMinutes(cmd.MinutesOffset);
        switch (cmd.Kind)
        {
            case DeckCommandKind.RecordReview:
                Assert.True(deck.RecordReview(card.Id, cmd.Rating, nowUtc, reschedule: true).IsSuccess);
                break;
            case DeckCommandKind.Suspend:
                card.Suspend();
                break;
            case DeckCommandKind.Unsuspend:
                card.Unsuspend(nowUtc);
                break;
            case DeckCommandKind.ResetProgress:
                card.ResetProgress(deck.SchedulingOptions.StartingEaseFactor, nowUtc);
                break;
            case DeckCommandKind.RescheduleManual:
                card.RescheduleManual(cmd.ManualDays, nowUtc.AddDays(Math.Max(0, cmd.ManualDays)));
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    [Fact]
    public void C5_StudyDeck_ArbitraryCommandSequencesPreserveLegalityAndMaturityTier()
    {
        var gen =
            from options in ValidOptionsGen()
            from cmds in CommandSequenceGen()
            from startUtc in UtcDateGen()
            select (options, cmds, startUtc);

        gen.Sample(tuple =>
        {
            var (options, cmds, nowUtc) = tuple;
            var deck = StudyDeck.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Deck", "", "Guard", options).Value;
            var fields = new[]
            {
                new CardFieldValue(Guid.NewGuid(), Guid.NewGuid(), "Front", CardFieldSide.Front, CardFieldType.Text, "Q", 1),
                new CardFieldValue(Guid.NewGuid(), Guid.NewGuid(), "Back", CardFieldSide.Back, CardFieldType.Text, "A", 2)
            };
            var card = deck.AddCard(Guid.NewGuid(), deck.TemplateId, null, fields, nowUtc).Value;

            foreach (var cmd in cmds)
            {
                ExecuteCommand(deck, card, cmd, ref nowUtc);

                Assert.True(Enum.IsDefined(card.State));
                Assert.True(Enum.IsDefined(card.MaturityTier));

                var expectedTier = card.State switch
                {
                    CardState.Suspended => CardMaturityTier.Suspended,
                    CardState.New => CardMaturityTier.New,
                    CardState.Learning or CardState.Relearning => CardMaturityTier.Learning,
                    CardState.Review when card.IntervalDays < 21.0 => CardMaturityTier.Young,
                    CardState.Review => CardMaturityTier.Mature,
                    _ => throw new InvalidOperationException()
                };

                Assert.Equal(expectedTier, card.MaturityTier);
            }
        }, iter: 200);
    }

    [Fact]
    public void C6_StudyDeck_NonReschedulingReviewIsPure()
    {
        var gen =
            from options in ValidOptionsGen()
            from cmds in CommandSequenceGen()
            from rating in Gen.Enum<ReviewRating>()
            from startUtc in UtcDateGen()
            select (options, cmds, rating, startUtc);

        gen.Sample(tuple =>
        {
            var (options, cmds, rating, nowUtc) = tuple;
            var deck = StudyDeck.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Deck", "", "Guard", options).Value;
            var fields = new[]
            {
                new CardFieldValue(Guid.NewGuid(), Guid.NewGuid(), "Front", CardFieldSide.Front, CardFieldType.Text, "Q", 1),
                new CardFieldValue(Guid.NewGuid(), Guid.NewGuid(), "Back", CardFieldSide.Back, CardFieldType.Text, "A", 2)
            };
            var card = deck.AddCard(Guid.NewGuid(), deck.TemplateId, null, fields, nowUtc).Value;

            foreach (var cmd in cmds)
                ExecuteCommand(deck, card, cmd, ref nowUtc);

            var reviewTime = nowUtc.AddMinutes(5);
            var prevState = card.State;
            var prevStep = card.LearningStepIndex;
            var prevInterval = card.IntervalDays;
            var prevEase = card.EaseFactor;
            var prevReps = card.Repetitions;
            var prevLapses = card.Lapses;
            var prevDueAt = card.DueAt;
            var prevLastReviewed = card.LastReviewedAt;
            var prevDeckModified = deck.LastModifiedAt;

            var result = deck.RecordReview(card.Id, rating, reviewTime, reschedule: false);

            Assert.True(result.IsSuccess);
            Assert.Equal(prevState, card.State);
            Assert.Equal(prevStep, card.LearningStepIndex);
            Assert.Equal(prevInterval, card.IntervalDays);
            Assert.Equal(prevEase, card.EaseFactor);
            Assert.Equal(prevReps, card.Repetitions);
            Assert.Equal(prevLapses, card.Lapses);
            Assert.Equal(prevDueAt, card.DueAt);
            Assert.Equal(prevLastReviewed, card.LastReviewedAt);
            Assert.Equal(prevDeckModified, deck.LastModifiedAt);

            var log = result.Value;
            Assert.Equal(prevState, log.NewState);
            Assert.Equal(prevInterval, log.IntervalDaysAfter);
            Assert.Equal(prevEase, log.EaseFactorAfter);
        }, iter: 200);
    }

    [Fact]
    public void C7_DeckSchedulingOptions_ValidCreateIsIdempotentAndWithinBounds()
    {
        var gen =
            from stepCount in Gen.Int[1, 6]
            from steps in Gen.Int[1, 240].Array[stepCount]
            from gradDays in Gen.Int[1, 30]
            from easyDays in Gen.Int[1, 60]
            from minEase in Gen.Double[1.1, 2.5]
            from startEaseExtra in Gen.Double[0.0, 2.0]
            from easyBonus in Gen.Double[1.0, 3.0]
            from hardMult in Gen.Double[1.0, 2.5]
            from intervalMod in Gen.Double[0.1, 3.0]
            from lapseMult in Gen.Double[0.0, 1.0]
            from maxDays in Gen.Int[1, 3650]
            from dailyNew in Gen.Int[0, 500]
            from dailyRev in Gen.Int[0, 1000]
            let startEase = Math.Max(1.3, minEase + startEaseExtra)
            select (
                string.Join(", ", steps),
                gradDays,
                easyDays,
                startEase,
                minEase,
                easyBonus,
                hardMult,
                intervalMod,
                lapseMult,
                maxDays,
                dailyNew,
                dailyRev);

        gen.Sample(p =>
        {
            var first = DeckSchedulingOptions.Create(
                p.Item1, p.Item2, p.Item3, p.Item4, p.Item5, p.Item6,
                p.Item7, p.Item8, p.Item9, p.Item10, p.Item11, p.Item12);

            Assert.True(first.IsSuccess);
            var opts = first.Value;
            var parsedSteps = opts.GetLearningSteps();
            Assert.True(parsedSteps.Count >= 1);
            Assert.All(parsedSteps, s => Assert.True(s > 0));

            var second = DeckSchedulingOptions.Create(
                opts.LearningStepsMinutes,
                opts.GraduatingIntervalDays,
                opts.EasyIntervalDays,
                opts.StartingEaseFactor,
                opts.MinimumEaseFactor,
                opts.EasyBonusMultiplier,
                opts.HardIntervalMultiplier,
                opts.IntervalModifier,
                opts.LapseIntervalMultiplier,
                opts.MaximumIntervalDays,
                opts.DailyNewCardsLimit,
                opts.DailyReviewLimit);

            Assert.True(second.IsSuccess);
            var roundTripped = second.Value;
            Assert.Equal(opts.LearningStepsMinutes, roundTripped.LearningStepsMinutes);
            Assert.Equal(opts.GraduatingIntervalDays, roundTripped.GraduatingIntervalDays);
            Assert.Equal(opts.EasyIntervalDays, roundTripped.EasyIntervalDays);
            Assert.Equal(opts.StartingEaseFactor, roundTripped.StartingEaseFactor);
            Assert.Equal(opts.MinimumEaseFactor, roundTripped.MinimumEaseFactor);
            Assert.Equal(opts.EasyBonusMultiplier, roundTripped.EasyBonusMultiplier);
            Assert.Equal(opts.HardIntervalMultiplier, roundTripped.HardIntervalMultiplier);
            Assert.Equal(opts.IntervalModifier, roundTripped.IntervalModifier);
            Assert.Equal(opts.LapseIntervalMultiplier, roundTripped.LapseIntervalMultiplier);
            Assert.Equal(opts.MaximumIntervalDays, roundTripped.MaximumIntervalDays);
            Assert.Equal(opts.DailyNewCardsLimit, roundTripped.DailyNewCardsLimit);
            Assert.Equal(opts.DailyReviewLimit, roundTripped.DailyReviewLimit);
        }, iter: 200);
    }
}
