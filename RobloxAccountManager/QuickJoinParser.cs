using System.Globalization;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

public enum QuickJoinKind
{
    Empty,
    Invalid,
    ShareLink,
    PrivateServer,
    JobId,
    PublicPlace
}

/// <summary>Phase 5: what the Quick-Join box contains.</summary>
public sealed record QuickJoinInput(QuickJoinKind Kind, long PlaceId, string? LinkCode, string? JobId, string? ShareCode, string Message)
{
    /// <summary>A launch target for every kind except ShareLink (which must be resolved first) and errors.</summary>
    public LaunchTarget? ToTarget() => Kind switch
    {
        QuickJoinKind.PrivateServer when PlaceId > 0 && LinkCode != null => LaunchTarget.Private(PlaceId, LinkCode),
        QuickJoinKind.JobId when PlaceId > 0 && JobId != null => LaunchTarget.ForJob(PlaceId, JobId),
        QuickJoinKind.PublicPlace when PlaceId > 0 => LaunchTarget.Public(PlaceId),
        _ => null
    };
}

/// <summary>
/// Phase 5 (YTZStrap): reads the Quick-Join box. Accepts:
/// - roblox.com/share?code=...&amp;type=Server (resolved later with an account's cookie)
/// - any link with privateServerLinkCode=... (PlaceId from /games/&lt;id&gt;, placeId=, or a number in the box)
/// - a PlaceId and a JobId (GUID) in any order or format, including games/start?placeId=..&amp;gameInstanceId=..
///   and roblox://experiences/start?placeId=..&amp;gameInstanceId=..
/// - a games/&lt;id&gt; link or a bare PlaceId (public server)
/// fallbackPlaceId (the Launcher's PlaceId box) is used when a private link or JobId has no place.
/// </summary>
public static class QuickJoinParser
{
    private static readonly Regex ShareRegex = new(@"share(?:-links)?\?[^\s]*?\bcode=([A-Za-z0-9_\-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ShareTypeRegex = new(@"[?&]type=([A-Za-z]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex LinkCodeRegex = new(@"privateServerLinkCode=([^&\s#]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex GuidRegex = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.CultureInvariant);
    private static readonly Regex GamesPathRegex = new(@"/games/(\d{1,19})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PlaceParamRegex = new(@"placeId=(\d{1,19})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex BareNumberRegex = new(@"(?<![\w\-])(\d{1,19})(?![\w\-])", RegexOptions.CultureInvariant);

    public static QuickJoinInput Parse(string? input, long fallbackPlaceId = 0)
    {
        string text = (input ?? string.Empty).Trim();

        if (text.Length == 0)
        {
            return new QuickJoinInput(QuickJoinKind.Empty, 0, null, null, null,
                "Paste a VIP/private server link, a share link, or a PlaceId + JobId.");
        }

        // 1. Share links (the code is resolved with an account's cookie).
        Match share = ShareRegex.Match(text);
        if (share.Success)
        {
            Match type = ShareTypeRegex.Match(text);
            if (type.Success && !type.Groups[1].Value.Equals("Server", StringComparison.OrdinalIgnoreCase))
            {
                return Invalid($"That share link is a \"{type.Groups[1].Value}\" link, not a server link.");
            }

            return new QuickJoinInput(QuickJoinKind.ShareLink, 0, null, null, share.Groups[1].Value,
                "Share link: resolved with the first account's cookie when you join.");
        }

        long placeId = FindPlaceId(text, excludeGuid: true);

        // 2. privateServerLinkCode=...
        Match link = LinkCodeRegex.Match(text);
        if (link.Success)
        {
            string code = Uri.UnescapeDataString(link.Groups[1].Value).Trim();
            if (code.Length == 0) return Invalid("The privateServerLinkCode in that link is empty.");

            long place = placeId > 0 ? placeId : fallbackPlaceId;
            if (place <= 0)
            {
                return Invalid("Private server link found, but no PlaceId. Paste the full roblox.com/games/<id>/...?privateServerLinkCode=... link.");
            }

            return new QuickJoinInput(QuickJoinKind.PrivateServer, place, code, null, null,
                $"Private server of place {place}" + (placeId > 0 ? "." : " (PlaceId from the Launcher box)."));
        }

        // 3. PlaceId + JobId.
        Match guid = GuidRegex.Match(text);
        if (guid.Success)
        {
            string jobId = Guid.Parse(guid.Value).ToString("D", CultureInfo.InvariantCulture);
            long place = placeId > 0 ? placeId : fallbackPlaceId;
            if (place <= 0)
            {
                return Invalid("JobId found, but no PlaceId. Paste \"<PlaceId> <JobId>\".");
            }

            return new QuickJoinInput(QuickJoinKind.JobId, place, null, jobId, null,
                $"Server {jobId[..8]}… of place {place}" + (placeId > 0 ? "." : " (PlaceId from the Launcher box)."));
        }

        // 4. A place on its own (public server).
        if (placeId > 0)
        {
            return new QuickJoinInput(QuickJoinKind.PublicPlace, placeId, null, null, null,
                $"Public server of place {placeId}.");
        }

        if (text.Contains("/share", StringComparison.OrdinalIgnoreCase))
        {
            return Invalid("That share link has no code=... . Copy the whole link.");
        }

        return Invalid("Not recognised. Paste a private/VIP server link, a share link, or a PlaceId and a JobId.");
    }

    private static QuickJoinInput Invalid(string message) =>
        new(QuickJoinKind.Invalid, 0, null, null, null, message);

    private static long FindPlaceId(string text, bool excludeGuid)
    {
        Match m = GamesPathRegex.Match(text);
        if (!m.Success) m = PlaceParamRegex.Match(text);

        if (m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long fromLink) && fromLink > 0)
        {
            return fromLink;
        }

        // A bare number: only when the box is not a URL with other numbers in it, and never a
        // piece of the JobId.
        string scan = excludeGuid ? GuidRegex.Replace(text, " ") : text;
        scan = LinkCodeRegex.Replace(scan, " "); // A numeric link code is never the PlaceId.
        if (scan.Contains("://", StringComparison.Ordinal) || scan.Contains("roblox.com", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        foreach (Match n in BareNumberRegex.Matches(scan))
        {
            if (long.TryParse(n.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long value) && value > 0)
            {
                return value;
            }
        }

        return 0;
    }
}
