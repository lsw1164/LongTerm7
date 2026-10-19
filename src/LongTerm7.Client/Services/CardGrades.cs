using LongTerm7.Shared;

namespace LongTerm7.Client.Services;

/// <summary>채점 4단계(docs/design.md §2.5)의 화면 이름과 단축키. 서버 값은 CardGrade(Again/Hard/Good/Easy)다.</summary>
public static class CardGrades
{
    public static readonly IReadOnlyList<CardGrade> All = [CardGrade.Again, CardGrade.Hard, CardGrade.Good, CardGrade.Easy];

    /// <summary>Enter나 →로 넘어갈 때 아직 채점하지 않았으면 매기는 값.</summary>
    public const CardGrade Default = CardGrade.Good;

    public static string Label(CardGrade grade) => grade switch
    {
        CardGrade.Again => "다시",
        CardGrade.Hard => "어려움",
        CardGrade.Good => "보통",
        CardGrade.Easy => "쉬움",
        _ => grade.ToString(),
    };

    /// <summary>숫자 키 1–4.</summary>
    public static int Key(CardGrade grade) => (int)grade;

    public static string CssClass(CardGrade grade) => grade.ToString().ToLowerInvariant();
}
