using LongTerm7.Shared;

namespace LongTerm7.Client.Services;

/// <summary>출제 방향(docs/design.md §1)에 따라 카드의 문제 쪽과 답 쪽을 고른다.</summary>
public static class CardSides
{
    public static bool Reversed(CardDirection d) => d == CardDirection.EnglishToKorean;

    public static string Label(CardDirection d) => Reversed(d) ? "영→한" : "한→영";

    public static string Prompt(CardDto card, CardDirection d) => Reversed(d) ? card.English : card.Korean;

    public static string Answer(CardDto card, CardDirection d) => Reversed(d) ? card.Korean : card.English;

    public static string PromptLang(CardDirection d) => Reversed(d) ? "en" : "ko";

    public static string AnswerLang(CardDirection d) => Reversed(d) ? "ko" : "en";

    /// <summary>영작 화면 안내문.</summary>
    public static string Instruction(CardDirection d) =>
        Reversed(d) ? "아래 문장을 한국어로 작성해보세요." : "아래 예문을 영어로 작성해보세요.";

    public static string Placeholder(CardDirection d) => Reversed(d) ? "한국어로 입력" : "Type to translate";
}
