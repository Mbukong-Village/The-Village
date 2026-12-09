using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Api.Posting;

// Passed: publish. Flagged: save as Pending for a Moderator, hidden from everyone but the author.
// Blocked: refuse; nothing is saved.
public enum ScreeningVerdict { Passed, Flagged, Blocked }

public enum PersonalDetail { PhoneNumber, EmailAddress, StreetAddress }

// PersonalDetails is reported alongside any verdict: PostService refuses with PersonalDetailsWarning
// unless the author has confirmed. Nothing here echoes the matched text back, so it can't leak into
// logs or error messages.
public record ScreeningResult(ScreeningVerdict Verdict, IReadOnlyList<PersonalDetail> PersonalDetails)
{
    public static readonly ScreeningResult Clean = new(ScreeningVerdict.Passed, []);
}

// Every new or edited post and comment goes through this before it is saved. The stand-in below is
// replaced by Azure Content Safety (mvp.md Sprint 12) behind the same interface.
public interface IContentScreeningService
{
    Task<ScreeningResult> ScreenAsync(string text, CancellationToken ct = default);
}

// Bound from "Screening". The content team owns the term lists; matching is whole words or phrases,
// ignoring case and spacing.
public class ScreeningSettings
{
    public List<string> BlockedTerms { get; set; } = [];
    public List<string> FlaggedTerms { get; set; } = [];
}

// The Sprint 4 stand-in: term lists plus patterns for phone numbers, email addresses and street
// addresses. Pure and synchronous underneath, so it is unit-tested directly.
public partial class BasicContentScreeningService(IOptions<ScreeningSettings> options) : IContentScreeningService
{
    private readonly Regex? _blocked = TermPattern(options.Value.BlockedTerms);
    private readonly Regex? _flagged = TermPattern(options.Value.FlaggedTerms);

    public Task<ScreeningResult> ScreenAsync(string text, CancellationToken ct = default) => Task.FromResult(Screen(text));

    public ScreeningResult Screen(string text)
    {
        var verdict = _blocked?.IsMatch(text) == true ? ScreeningVerdict.Blocked
            : _flagged?.IsMatch(text) == true ? ScreeningVerdict.Flagged
            : ScreeningVerdict.Passed;
        return new ScreeningResult(verdict, FindPersonalDetails(text));
    }

    public static IReadOnlyList<PersonalDetail> FindPersonalDetails(string text)
    {
        var found = new List<PersonalDetail>();
        if (Phone().IsMatch(text)) found.Add(PersonalDetail.PhoneNumber);
        if (Email().IsMatch(text)) found.Add(PersonalDetail.EmailAddress);
        if (StreetAddress().IsMatch(text) || PoBox().IsMatch(text)) found.Add(PersonalDetail.StreetAddress);
        return found;
    }

    // "shake the baby" also matches "Shake  the\nbaby", but not "milkshake the babysitter made".
    private static Regex? TermPattern(IEnumerable<string> terms)
    {
        var parts = terms
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .Select(t => string.Join(@"\s+", t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape)))
            .ToList();
        return parts.Count == 0
            ? null
            : new Regex($@"(?<![\p{{L}}\p{{N}}])(?:{string.Join('|', parts)})(?![\p{{L}}\p{{N}}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
    }

    // 10 to 15 digits, optionally starting with +, with spaces, dots, dashes or brackets between them:
    // "+1 (555) 123-4567", "07700 900123". Dates ("2026-12-09") and ages are too short to match.
    [GeneratedRegex(@"(?<![\d\w])\+?\d(?:[\s().-]{0,2}\d){9,14}(?!\d)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex Phone();

    [GeneratedRegex(@"[A-Z0-9._%+-]+@[A-Z0-9-]+(?:\.[A-Z0-9-]+)*\.[A-Z]{2,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex Email();

    // A house number, one to three capitalised words, then a street word: "12 Oak Street",
    // "221B Baker St", "4 Rose Hill Ave.". Capitals keep "2 kids all the way" from matching.
    [GeneratedRegex(@"(?<!\w)\d{1,5}[A-Za-z]?\s+(?:[A-Z][\w'.-]*\s+){1,3}(?i:street|st|avenue|ave|road|rd|lane|ln|drive|dr|boulevard|blvd|court|ct|way|place|pl|close|crescent|terrace|parkway|pkwy|highway|hwy)\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex StreetAddress();

    [GeneratedRegex(@"\bP\.?\s?O\.?\s+Box\s+\d+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex PoBox();
}
