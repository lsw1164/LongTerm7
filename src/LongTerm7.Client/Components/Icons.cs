using Microsoft.AspNetCore.Components;

namespace LongTerm7.Client.Components;

/// <summary>선으로 그린 16px 아이콘. 색은 글자색(currentColor)을 따른다.</summary>
public static class Icons
{
    public static MarkupString Svg(string body) =>
        new($"""<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">{body}</svg>""");

    public static readonly MarkupString Copy = Svg("""<rect x="9" y="9" width="12" height="12" rx="2"/><path d="M5 15H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h10a1 1 0 0 1 1 1v1"/>""");

    public static readonly MarkupString Check = Svg("""<path d="M20 6 9 17l-5-5"/>""");

    public static readonly MarkupString Close = Svg("""<path d="M18 6 6 18"/><path d="m6 6 12 12"/>""");

    public static readonly MarkupString Speaker = Svg("""<path d="M11 5 6 9H3v6h3l5 4V5z"/><path d="M15.5 8.5a5 5 0 0 1 0 7"/><path d="M18.5 5.5a9 9 0 0 1 0 13"/>""");
}
