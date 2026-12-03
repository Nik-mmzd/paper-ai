namespace PaperAi.Core.Storage;

/// <summary>Conversions between <see cref="DateTimeOffset"/> and stored Unix milliseconds.</summary>
internal static class Time
{
    public static long ToMs(DateTimeOffset value) => value.ToUnixTimeMilliseconds();

    public static DateTimeOffset FromMs(long value) => DateTimeOffset.FromUnixTimeMilliseconds(value);

    public static DateTimeOffset? FromMs(long? value) => value is null ? null : FromMs(value.Value);
}
