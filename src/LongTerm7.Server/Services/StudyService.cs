using LongTerm7.Domain;
using LongTerm7.Server.Data;
using LongTerm7.Shared;
using Microsoft.EntityFrameworkCore;

namespace LongTerm7.Server.Services;

/// <summary>진행 중인 코스의 오늘 진도와 오늘 세트, 보강, 멈춤 예약의 끝 (docs/design.md §2.2–§2.6).</summary>
public sealed class StudyService(AppDbContext db, TimeProvider time)
{
    /// <summary>
    /// 오늘의 진도. 기준점이 지난 날이면 기준일부터 어제까지 공부한 날 수만큼 올리고, 기준점을 {진도, 오늘}로 옮겨 저장한다.
    /// 멈춤을 예약한 코스는 복습할 카드가 없는 날도 센다 (§2.3).
    /// 멈춤 예약의 마지막 복습을 지났으면 여기서 코스를 멈춘다 (§2.6). 진행 중이 아니거나 방금 멈췄으면 null.
    /// </summary>
    /// <param name="dayCount">카드가 있는 마지막 Day. 카드가 없으면 0이고, 그때는 끝을 알 수 없어서 멈추지 않는다.</param>
    public async Task<int?> CurrentProgressAsync(Course course, int dayCount, string today, CancellationToken ct)
    {
        if (!course.IsActive) return null;
        var n = await AdvanceAnchorAsync(course, today, ct);
        // 늦게 온 제출이 오늘의 기준 진도를 올렸을 수 있으므로, 기준점이 이미 오늘이어도 확인한다
        if (course.StopAfterRound is not { } last || dayCount == 0 || n <= Schedule.LastReviewProgress(dayCount, last)) return n;
        await StopAsync(course, ct);
        return null;
    }

    /// <summary>진행을 끄고 멈춤 예약도 지운다.</summary>
    public async Task StopAsync(Course course, CancellationToken ct)
    {
        course.IsActive = false;
        course.StopAfterRound = null;
        course.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>화면에 보일 멈춤 예약. 예약이 없으면 null.</summary>
    /// <param name="n">오늘의 진도.</param>
    public static StopPlanDto? StopPlanOf(Course course, int n, int dayCount)
    {
        if (course.StopAfterRound is not { } last) return null;
        if (dayCount == 0) return new StopPlanDto(last, ReviewOnly: false, DaysLeft: 0);
        return new StopPlanDto(last, n > Schedule.LastNewDayProgress(dayCount, last), Schedule.LastReviewProgress(dayCount, last) - n + 1);
    }

    private async Task<int> AdvanceAnchorAsync(Course course, string today, CancellationToken ct)
    {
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
        var daysWithCards = course.StopAfterRound is null
            ? []
            : await db.Cards.Where(c => c.CourseId == course.Id).Select(c => c.Day).Distinct().ToListAsync(ct);
        // 카드를 모두 지웠으면 끝을 알 수 없으므로 예약이 없을 때처럼 센다
        var n = course.StopAfterRound is { } last && daysWithCards.Count > 0
            ? ProgressRule.CurrentUntilStop(anchorProgress, anchorDate, studied, today, last, daysWithCards.ToHashSet())
            : ProgressRule.Current(anchorProgress, anchorDate, studied, today);
        course.AnchorProgress = n;
        course.AnchorDate = today;
        await db.SaveChangesAsync(ct);
        return n;
    }

    /// <summary>오늘 세트. 진행 중이 아니거나 멈춤 예약이 끝나 방금 멈췄으면 null.</summary>
    public async Task<TodayCourseDto?> TodayAsync(Course course, string today, CancellationToken ct)
    {
        var cards = await db.Cards
            .Where(c => c.CourseId == course.Id)
            .OrderBy(c => c.Day).ThenBy(c => c.Position)
            .AsNoTracking()
            .ToListAsync(ct);
        // 한 회차는 카드가 있는 마지막 Day까지다. 중간에 빈 Day가 있으면 그 칸은 0/0으로 나온다.
        var dayCount = cards.Count == 0 ? 0 : cards[^1].Day;
        if (await CurrentProgressAsync(course, dayCount, today, ct) is not { } n) return null;

        var doneToday = (await db.Submissions
                .Where(s => s.CourseId == course.Id && s.StudyDate == today)
                .Select(s => s.CardId)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet();

        var cardsByDay = cards.ToLookup(c => c.Day);

        var slots = new List<SlotDto>();
        var studyCards = new List<StudyCardDto>();
        foreach (var slot in Schedule.Slots(n, dayCount, course.StopAfterRound))
        {
            var dayCards = cardsByDay[slot.Day].ToList();
            slots.Add(new SlotDto(slot.Label, slot.Offset, slot.Day, slot.Round, dayCards.Count(c => doneToday.Contains(c.Id)), dayCards.Count));
            studyCards.AddRange(dayCards.Select(c => new StudyCardDto(
                c.Id, slot.Label, slot.Offset, slot.Day, PromptOf(c, course.Direction), AnswerOf(c, course.Direction), c.Note, doneToday.Contains(c.Id))));
        }

        var inSet = studyCards.Select(c => c.CardId).ToHashSet();
        var (reinforce, backlog) = await ReinforceAsync(course, today, inSet, ct);
        var cardById = cards.ToDictionary(c => c.Id);
        foreach (var id in reinforce)
        {
            var c = cardById[id];
            studyCards.Add(new StudyCardDto(
                c.Id, Reinforcement.Label, null, c.Day, PromptOf(c, course.Direction), AnswerOf(c, course.Direction), c.Note, doneToday.Contains(c.Id), Reinforce: true));
        }

        var (day, round) = Schedule.Locate(n, dayCount, course.StopAfterRound);
        return new TodayCourseDto(
            course.Id,
            course.Name,
            course.Direction,
            today,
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
            backlog,
            StopPlanOf(course, n, dayCount));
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

    /// <summary>
    /// 동기화 한 건을 저장한다 (D13). 같은 ClientId가 이미 있으면 제출은 그대로 두고 채점만 바꾼다(채점이 왔을 때). 마지막에 온 채점이 이긴다.
    /// 학습일은 제출 시각(기기 시계가 서버보다 빠르면 지금)으로 구한다. 기준점이 그날을 이미 지나갔는데(§2.3) 그날 그 코스에 다른 제출이 없었으면,
    /// 그날은 공부한 날로 세지 못한 채 지나갔으므로 기준 진도를 1 올린다.
    /// </summary>
    public async Task<Submission> SyncAsync(User user, Card card, SyncRequest item, CancellationToken ct)
    {
        var existing = await db.Submissions.SingleOrDefaultAsync(s => s.UserId == user.Id && s.ClientId == item.ClientId, ct);
        if (existing is not null)
        {
            if (item.Grade is { } grade && existing.Grade != grade)
            {
                existing.Grade = grade;
                await db.SaveChangesAsync(ct);
            }
            return existing;
        }

        // 기기 시계가 빠르면 아직 오지 않은 학습일에 저장되므로 지금으로 당긴다
        var now = time.GetUtcNow();
        var submittedAt = item.SubmittedAt > now ? now : item.SubmittedAt;
        var studyDate = StudyClock.StudyDate(submittedAt, user.TimeZone, user.RolloverHour);
        var course = await db.Courses.SingleAsync(c => c.Id == card.CourseId, ct);
        if (course is { IsActive: true, AnchorDate: { } anchorDate, AnchorProgress: { } anchorProgress }
            && string.CompareOrdinal(studyDate, anchorDate) < 0
            && !await db.Submissions.AnyAsync(s => s.CourseId == course.Id && s.StudyDate == studyDate, ct))
        {
            course.AnchorProgress = anchorProgress + 1;
        }

        var submission = new Submission
        {
            ClientId = item.ClientId,
            UserId = user.Id,
            CardId = card.Id,
            CourseId = card.CourseId,
            Text = item.Text.Trim(),
            SubmittedAt = submittedAt.UtcDateTime,
            StudyDate = studyDate,
            ScheduleOffset = item.ScheduleOffset,
            Grade = item.Grade,
        };
        db.Submissions.Add(submission);
        await db.SaveChangesAsync(ct);
        return submission;
    }

    /// <summary>출제 방향에 따라 문제로 보여 줄 쪽.</summary>
    public static string PromptOf(Card card, CardDirection direction) =>
        direction == CardDirection.EnglishToKorean ? card.English : card.Korean;

    /// <summary>출제 방향에 따른 추천 답안.</summary>
    public static string AnswerOf(Card card, CardDirection direction) =>
        direction == CardDirection.EnglishToKorean ? card.Korean : card.English;
}
