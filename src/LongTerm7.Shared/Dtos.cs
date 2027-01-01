using System.Text.Json.Serialization;

namespace LongTerm7.Shared;

// API 계약 (docs/design.md §5). 서버와 클라이언트가 같이 쓴다.
// 용어 (§1): Course(큰 학습 묶음) → Day(하루에 새로 배우는 분량) → Card(문장 또는 단어 하나). 진도(Progress)는 공부한 날에만 1 오르는 N이다 (멈춤을 예약한 코스는 복습할 카드가 없는 날에도 오른다, §2.3).

public sealed record MeDto(long Id, string Email, string Name, string? PictureUrl, string TimeZone, int RolloverHour, string Today);

public sealed record DevLoginRequest(string Email, string? Name);

public sealed record AuthProvidersDto(bool Google, bool Dev);

public sealed record UpdateSettingsRequest(string TimeZone, int RolloverHour);

/// <summary>출제 방향: 문제로 보여 줄 쪽과 답할 쪽. CSV의 korean, english 열은 방향과 상관없이 그대로다.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CardDirection>))]
public enum CardDirection
{
    KoreanToEnglish,
    EnglishToKorean,
}

/// <summary>
/// Progress는 진도(N)다. 진행 중일 때만 있고, 회차를 넘어 계속 커진다 (예: 108).
/// Day와 Round는 진도를 한 회차 안의 Day와 회차로 나눈 값이다. 멈춤 예약으로 복습만 남았으면 예약한 회차의 마지막 Day다. DayCount는 카드가 있는 마지막 Day 번호(한 회차의 길이)다.
/// </summary>
public sealed record CourseDto(
    long Id,
    string Name,
    int DayCapacity,
    CardDirection Direction,
    int CardCount,
    int DayCount,
    bool IsActive,
    int? Progress,
    int? Day,
    int? Round,
    int SortOrder,
    StopPlanDto? StopPlan = null);

/// <summary>
/// 멈춤 예약 (§2.6): AfterRound 회차를 마치고 남은 복습까지 끝나면 코스가 멈춘다. 예약이 없으면 이 값 대신 null이 온다.
/// ReviewOnly는 새 Day가 끝나고 복습만 남았는지, DaysLeft는 오늘을 포함해 남은 공부일 수다. 카드가 없으면 끝을 알 수 없어서 DaysLeft가 0이다.
/// </summary>
public sealed record StopPlanDto(int AfterRound, bool ReviewOnly, int DaysLeft);

public sealed record UpsertCourseRequest(
    string Name,
    int DayCapacity = CourseDefaults.DayCapacity,
    CardDirection Direction = CardDirection.KoreanToEnglish,
    int? SortOrder = null);

/// <summary>진행을 켤 때의 진도. 1회차에서는 시작할 Day 번호와 같다.</summary>
public sealed record ActivateCourseRequest(int StartProgress = 1);

/// <summary>오늘의 진도를 직접 고친다.</summary>
public sealed record SetProgressRequest(int Progress);

/// <summary>Day는 카드가 속한 Day(1..DayCapacity), Position은 그 Day 안의 순서(1부터)다.</summary>
public sealed record CardDto(long Id, long CourseId, int Day, int Position, string Korean, string English, string? Note, int SubmissionCount);

/// <summary>
/// 만들 때: Day가 null이면 마지막 Day 다음에 새 Day를 만든다. Position이 null이면 그 Day의 맨 뒤에 붙인다.
/// 고칠 때: Day나 Position이 null이면 그대로 둔다. Day를 바꾸면 그 Day의 맨 뒤(또는 Position)로 옮긴다.
/// </summary>
public sealed record UpsertCardRequest(string Korean, string English, string? Note = null, int? Day = null, int? Position = null);

public sealed record TodayDto(string Today, IReadOnlyList<TodayCourseDto> Courses);

/// <summary>
/// Today는 이 세트의 학습일(YYYY-MM-DD)이다. 기기는 지금 학습일과 비교해서 어제 세트인지 안다 (D13).
/// Progress는 오늘의 진도, Day와 Round는 오늘 새로 배우는 Day와 회차다. 복습만 남았으면(StopPlan.ReviewOnly) 예약한 회차의 마지막 Day다.
/// Done과 Total은 7차 세트(Slots)만 센다. 보강은 ReinforceDone/ReinforceTotal로 따로 센다.
/// ReinforceBacklog는 오늘 복습할 때가 됐지만 하루 상한(CourseDefaults.MaxReinforcePerDay)에 걸려 내일 이후로 넘어간 보강 카드 수다.
/// Cards는 7차 카드 다음에 보강 카드(StudyCardDto.Reinforce)가 온다.
/// </summary>
public sealed record TodayCourseDto(
    long CourseId,
    string Name,
    CardDirection Direction,
    string Today,
    int Progress,
    int Day,
    int Round,
    int DayCount,
    IReadOnlyList<SlotDto> Slots,
    int Done,
    int Total,
    IReadOnlyList<StudyCardDto> Cards,
    int ReinforceDone,
    int ReinforceTotal,
    int ReinforceBacklog,
    StopPlanDto? StopPlan = null);

/// <summary>오늘 세트의 칸 하나. Label은 "0일차" … "15일 후".</summary>
public sealed record SlotDto(string Label, int Offset, int Day, int Round, int Done, int Total);

/// <summary>
/// 영작 화면에 쓰는 카드. 슬롯 순서(0일차 → 15일 후), 그 안에서는 Day 안의 Position 순으로 온다. 그 뒤에 보강 카드가 급한 순서로 온다.
/// Prompt는 출제 방향에 따라 korean 또는 english이고, Answer는 그 반대쪽(추천 답안)이다.
/// 추천 답안이 함께 오는 것은 오프라인에서도 풀 수 있게 하려는 것이고, 화면은 제출한 뒤에만 보여 준다 (D5, D13).
/// Offset은 이 카드가 들어 있는 7차 칸의 offset(0..28)이고, 제출할 때 그대로 보낸다. 보강 카드는 null이다.
/// Reinforce가 true면 7차를 마친 뒤 다시 보는 보강 카드이고, SlotLabel은 "보강"이다.
/// </summary>
public sealed record StudyCardDto(
    long CardId,
    string SlotLabel,
    int? Offset,
    int Day,
    string Prompt,
    string Answer,
    string? Note,
    bool DoneToday,
    bool Reinforce = false);

/// <summary>추천 답안을 보고 스스로 매기는 채점 (Anki와 같은 4단계). UI 이름은 다시 / 어려움 / 보통 / 쉬움.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CardGrade>))]
public enum CardGrade
{
    Again = 1,
    Hard = 2,
    Good = 3,
    Easy = 4,
}

/// <summary>ClientId는 제출을 만든 기기가 붙인 id다. 채점을 바꿀 때 이 id로 다시 보낸다. Grade는 아직 채점하지 않았으면 null이다.</summary>
public sealed record SubmissionDto(long Id, Guid ClientId, long CardId, string Text, DateTime SubmittedAt, string StudyDate, CardGrade? Grade = null);

/// <summary>
/// 동기화 한 건: 제출 하나와 그 채점 (docs/design.md D13). 같은 ClientId를 다시 보내도 제출은 한 번만 저장되고, 채점은 마지막 값이 이긴다.
/// 학습일은 서버가 SubmittedAt으로 구한다. ScheduleOffset은 제출한 날 그 카드가 들어 있던 7차 칸의 offset이고, 세트 밖이거나 어제 세트면 null이다.
/// </summary>
public sealed record SyncRequest(Guid ClientId, long CardId, string Text, DateTimeOffset SubmittedAt, int? ScheduleOffset = null, CardGrade? Grade = null);

/// <summary>제출 기록 한 페이지. Items는 제출(Submission)들이다.</summary>
public sealed record SubmissionPageDto(IReadOnlyList<SubmissionDto> Items, long? NextBefore);

public sealed record ImportResultDto(int Inserted, int Updated, int Deleted, int CoursesCreated, IReadOnlyList<ImportErrorDto> Errors);

public sealed record ImportErrorDto(int Line, string Message);

/// <summary>Course → Day → Card. Course에는 기본 100개의 Day가 있고, Day마다 카드를 여러 장 담는다.</summary>
public static class CourseDefaults
{
    public const int DayCapacity = 100;
    public const int MaxDayCapacity = 1000;
    public const int MaxCardsPerDay = 50;

    /// <summary>코스마다 하루에 보여 줄 보강 카드 수. 넘는 카드는 다음 날로 넘어간다.</summary>
    public const int MaxReinforcePerDay = 20;
}

public static class SubmissionPaging
{
    public const int DefaultLimit = 10;
    public const int MaxLimit = 50;
}
