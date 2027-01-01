using LongTerm7.Shared;

namespace LongTerm7.Server.Data;

// docs/design.md §3. Postgres로 옮겨도 그대로 쓰도록 id는 long, 학습일은 "YYYY-MM-DD" 문자열, 시각은 UTC DateTime이다.

public sealed class User
{
    public long Id { get; set; }
    public required string Subject { get; set; }
    public required string Email { get; set; }
    public required string Name { get; set; }
    public string? PictureUrl { get; set; }
    public required string TimeZone { get; set; }
    public int RolloverHour { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class Course
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public User? User { get; set; }
    public required string Name { get; set; }

    /// <summary>담을 수 있는 Day 수 (기본 100). 카드의 Day는 1..DayCapacity다.</summary>
    public int DayCapacity { get; set; }

    /// <summary>출제 방향. 기본은 한→영이다.</summary>
    public CardDirection Direction { get; set; }

    public bool IsActive { get; set; }

    /// <summary>기준점: AnchorDate 학습일의 진도 (§2.3). 진행 중일 때만 쓴다.</summary>
    public int? AnchorProgress { get; set; }
    public string? AnchorDate { get; set; }

    /// <summary>멈춤 예약 (§2.6): 이 회차를 마치고 남은 복습까지 끝나면 멈춘다. null이면 예약이 없다.</summary>
    public int? StopAfterRound { get; set; }

    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<Card> Cards { get; set; } = [];
}

public sealed class Card
{
    public long Id { get; set; }
    public long CourseId { get; set; }
    public Course? Course { get; set; }

    /// <summary>이 카드가 속한 Day (1..Course.DayCapacity).</summary>
    public int Day { get; set; }

    /// <summary>Day 안의 순서. Day마다 항상 1..n으로 빈틈 없이 유지한다.</summary>
    public int Position { get; set; }

    public required string Korean { get; set; }
    public required string English { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<Submission> Submissions { get; set; } = [];
}

public sealed class Submission
{
    public long Id { get; set; }

    /// <summary>제출을 만든 기기가 붙인 id. 동기화를 다시 보내도 한 번만 저장되게 한다 (사용자마다 unique).</summary>
    public Guid ClientId { get; set; }

    public long UserId { get; set; }
    public long CardId { get; set; }
    public Card? Card { get; set; }
    public long CourseId { get; set; }
    public required string Text { get; set; }
    public DateTime SubmittedAt { get; set; }
    public required string StudyDate { get; set; }

    /// <summary>추천 답안을 보고 매긴 채점. 아직 안 했으면 null.</summary>
    public CardGrade? Grade { get; set; }

    /// <summary>제출한 날 이 카드가 들어 있던 7차 칸의 offset (0..28). 오늘 세트 밖에서 냈으면 null. 보강에 들어갈지 정할 때 쓴다.</summary>
    public int? ScheduleOffset { get; set; }
}
