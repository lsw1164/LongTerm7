using LongTerm7.Domain;
using LongTerm7.Server.Data;
using LongTerm7.Shared;
using Microsoft.EntityFrameworkCore;

namespace LongTerm7.Server.Services;

/// <summary>진행 중인 코스의 오늘 진도와 오늘 세트, 보강 (docs/design.md §2.2–§2.5).</summary>
public sealed class StudyService(AppDbContext db)
{
    /// <summary>
    /// 오늘의 진도. 기준점이 지난 날이면 기준일부터 어제까지 공부한 날 수만큼 올리고, 기준점을 {진도, 오늘}로 옮겨 저장한다.
    /// 진행 중이 아니면 null.
    /// </summary>
    public async Task<int?> CurrentProgressAsync(Course course, string today, CancellationToken ct)
    {
        if (!course.IsActive) return null;
        if (course.AnchorProgress is not { } anchorProgress || course.AnchorDate is not { } anchorDate)
        {
            course.AnchorProgress = 1;
            course.AnchorDate = today;
            await db.SaveChangesAsync(ct);
            return 1;
        }
        if (string.CompareOrdinal(anchorDate, today) >= 0) return anchorProgress;

        var studied = await db.Submissions
            .Where(s => s.CourseId == course.Id
                && string.Compare(s.StudyDate, anchorDate) >= 0
                && string.Compare(s.StudyDate, today) < 0)
            .Select(s => s.StudyDate)
            .Distinct()
            .ToListAsync(ct);
        var n = ProgressRule.Current(anchorProgress, anchorDate, studied, today);
        course.AnchorProgress = n;
        course.AnchorDate = today;
        await db.SaveChangesAsync(ct);
        return n;
    }

    public async Task<TodayCourseDto> TodayAsync(Course course, string today, CancellationToken ct)
    {
        var n = await CurrentProgressAsync(course, today, ct) ?? throw new InvalidOperationException("course is not active");
        var cards = await db.Cards
            .Where(c => c.CourseId == course.Id)
            .OrderBy(c => c.Day).ThenBy(c => c.Position)
            .AsNoTracking()
            .ToListAsync(ct);
        var doneToday = (await db.Submissions
                .Where(s => s.CourseId == course.Id && s.StudyDate == today)
                .Select(s => s.CardId)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet();

        // 한 회차는 카드가 있는 마지막 Day까지다. 중간에 빈 Day가 있으면 그 칸은 0/0으로 나온다.
        var dayCount = cards.Count == 0 ? 0 : cards[^1].Day;
        var cardsByDay = cards.ToLookup(c => c.Day);

        var slots = new List<SlotDto>();
        var studyCards = new List<StudyCardDto>();
        foreach (var slot in Schedule.Slots(n, dayCount))
        {
            var dayCards = cardsByDay[slot.Day].ToList();
            slots.Add(new SlotDto(slot.Label, slot.Offset, slot.Day, slot.Round, dayCards.Count(c => doneToday.Contains(c.Id)), dayCards.Count));
            studyCards.AddRange(dayCards.Select(c => new StudyCardDto(c.Id, slot.Label, slot.Day, PromptOf(c, course.Direction), c.Note, doneToday.Contains(c.Id))));
        }

        var inSet = studyCards.Select(c => c.CardId).ToHashSet();
        var (reinforce, backlog) = await ReinforceAsync(course, today, inSet, ct);
        var cardById = cards.ToDictionary(c => c.Id);
        foreach (var id in reinforce)
        {
            var c = cardById[id];
            studyCards.Add(new StudyCardDto(c.Id, Reinforcement.Label, c.Day, PromptOf(c, course.Direction), c.Note, doneToday.Contains(c.Id), Reinforce: true));
        }

        var (day, round) = Schedule.Locate(n, dayCount);
        return new TodayCourseDto(
            course.Id,
            course.Name,
            course.Direction,
            n,
            day,
            round,
            dayCount,
            slots,
            slots.Sum(s => s.Done),
            slots.Sum(s => s.Total),
            studyCards,
            reinforce.Count(doneToday.Contains),
            reinforce.Count,
            backlog);
    }

    /// <summary>
    /// 오늘 볼 보강 카드 (§2.5). 오늘 아침 기준의 상태로 고르므로 오늘 채점해도 목록은 하루 동안 그대로다.
    /// 오늘 7차 세트에 이미 있는 카드는 빼고, 급한 순서로 하루 상한까지 고른다. Backlog는 상한에 걸려 넘긴 수다.
    /// </summary>
    private async Task<(List<long> CardIds, int Backlog)> ReinforceAsync(Course course, string today, HashSet<long> inSet, CancellationToken ct)
    {
        // 보강에 들어온 적이 있는 카드: 15일 후 칸에서 다시나 어려움으로 채점한 제출이 있다.
        var candidates = await db.Submissions
            .Where(s => s.CourseId == course.Id
                && s.ScheduleOffset == Reinforcement.EntryOffset
                && (s.Grade == CardGrade.Again || s.Grade == CardGrade.Hard))
            .Select(s => s.CardId)
            .Distinct()
            .ToListAsync(ct);
        if (candidates.Count == 0) return ([], 0);

        var reviews = await db.Submissions
            .Where(s => candidates.Contains(s.CardId) && s.Grade != null)
            .OrderBy(s => s.Id)
            .Select(s => new { s.CardId, s.StudyDate, s.Grade, s.ScheduleOffset, s.Card!.Day, s.Card.Position })
            .ToListAsync(ct);
        var due = reviews
            .GroupBy(r => r.CardId)
            .Where(g => !inSet.Contains(g.Key))
            .Select(g => (Card: g.First(), State: Reinforcement.Replay(g.Select(r => new GradedReview(r.StudyDate, (int)r.Grade!.Value, r.ScheduleOffset)), today)))
            .Where(x => x.State is { } state && Reinforcement.IsDue(state, today))
            .OrderByDescending(x => Reinforcement.Urgency(x.State!, today))
            .ThenBy(x => x.State!.Due, StringComparer.Ordinal)
            .ThenBy(x => x.Card.Day).ThenBy(x => x.Card.Position)
            .Select(x => x.Card.CardId)
            .ToList();
        var shown = due.Take(CourseDefaults.MaxReinforcePerDay).ToList();
        return (shown, due.Count - shown.Count);
    }

    /// <summary>오늘 이 카드가 들어 있는 7차 칸의 offset. 진행 중이 아니거나 오늘 세트에 없으면 null.</summary>
    public async Task<int?> ScheduleOffsetAsync(Course course, int cardDay, string today, CancellationToken ct)
    {
        if (await CurrentProgressAsync(course, today, ct) is not { } n) return null;
        var dayCount = await db.Cards.Where(c => c.CourseId == course.Id).MaxAsync(c => (int?)c.Day, ct) ?? 0;
        return Schedule.Slots(n, dayCount).FirstOrDefault(s => s.Day == cardDay)?.Offset;
    }

    /// <summary>출제 방향에 따라 문제로 보여 줄 쪽.</summary>
    public static string PromptOf(Card card, CardDirection direction) =>
        direction == CardDirection.EnglishToKorean ? card.English : card.Korean;

    /// <summary>출제 방향에 따른 추천 답안.</summary>
    public static string AnswerOf(Card card, CardDirection direction) =>
        direction == CardDirection.EnglishToKorean ? card.Korean : card.English;
}
