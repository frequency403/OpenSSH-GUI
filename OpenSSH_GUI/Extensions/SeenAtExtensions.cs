using OpenSSH_GUI.Resources;

namespace OpenSSH_GUI.Extensions;

/// <summary>Describes how old the information about a server is.</summary>
public static class SeenAtExtensions
{
    private static readonly TimeSpan OutdatedAfter = TimeSpan.FromDays(30);

    extension(DateTimeOffset seenAt)
    {
        /// <summary>Whether the information is so old that it has probably changed.</summary>
        public bool IsOutdated => DateTimeOffset.Now - seenAt > OutdatedAfter;

        /// <summary>The age in calendar days, for example "yesterday".</summary>
        public string DescribeAge() => (DateTime.Today - seenAt.LocalDateTime.Date).Days switch
        {
            <= 0 => StringsAndTexts.SeenToday,
            1 => StringsAndTexts.SeenYesterday,
            var days => string.Format(StringsAndTexts.SeenDaysAgo, days)
        };
    }
}
