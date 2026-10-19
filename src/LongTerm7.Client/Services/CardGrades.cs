using LongTerm7.Shared;

namespace LongTerm7.Client.Services;

/// <summary>채점 4단계(docs/design.md §2.5)의 화면 이름과 단축키. 서버 값은 CardGrade(Again/Hard/Good/Easy)다.</summary>
public static class CardGrades
{
    public static readonly IReadOnlyList<CardGrade> All = [CardGrade.Again, CardGrade.Hard, CardGrade.Good, CardGrade.Easy];

    /// <summary>답이 열릴 때 체크되어 있는 채점. 바꾸지 않고 Enter나 →로 넘어가면 이 값으로 매긴다.</summary>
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
