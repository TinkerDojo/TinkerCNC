namespace TinkerCNC.Host;

/// <summary>Several texts as one, separated by commas, put into a language where they are shown.</summary>
public static class TextList
{
    public static Text Of(IEnumerable<Text> texts) => texts.Aggregate((all, next) => HostTexts.Of("Text.List", all, next));
}
