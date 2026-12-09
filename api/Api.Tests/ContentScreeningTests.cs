using Api.Posting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Api.Tests;

// Pure unit tests of the stand-in content screen: no database.
public class ContentScreeningTests
{
    private static BasicContentScreeningService Screen(string[]? blocked = null, string[]? flagged = null) =>
        new(Options.Create(new ScreeningSettings
        {
            BlockedTerms = [.. blocked ?? ["buy followers"]],
            FlaggedTerms = [.. flagged ?? ["shake the baby"]],
        }));

    [Theory]
    [InlineData("Any tips for getting a 7-month-old to nap?")]
    [InlineData("We moved house on 2026-12-09 and she was 3 months old.")]
    [InlineData("It took us 2 kids all the way to figure this out.")]
    [InlineData("I made a milkshake the babysitter loved.")]
    public void OrdinaryText_Passes(string text)
    {
        var result = Screen().Screen(text);

        Assert.Equal(ScreeningVerdict.Passed, result.Verdict);
        Assert.Empty(result.PersonalDetails);
    }

    [Theory]
    [InlineData("Want to BUY FOLLOWERS cheap?")]
    [InlineData("buy\n  followers here")]
    public void BlockedTerm_IsBlocked_IgnoringCaseAndSpacing(string text) =>
        Assert.Equal(ScreeningVerdict.Blocked, Screen().Screen(text).Verdict);

    [Fact]
    public void FlaggedTerm_IsFlagged() =>
        Assert.Equal(ScreeningVerdict.Flagged, Screen().Screen("Sometimes I worry I'll Shake the baby when I'm this tired.").Verdict);

    [Fact]
    public void Blocked_WinsOverFlagged() =>
        Assert.Equal(ScreeningVerdict.Blocked, Screen().Screen("shake the baby and buy followers").Verdict);

    [Fact]
    public void Terms_MatchWholeWordsOnly()
    {
        var screen = Screen(blocked: ["ass"], flagged: []);

        Assert.Equal(ScreeningVerdict.Passed, screen.Screen("The class was a great assessment of what works.").Verdict);
        Assert.Equal(ScreeningVerdict.Blocked, screen.Screen("Don't be an ass.").Verdict);
    }

    [Fact]
    public void TermsWithRegexCharacters_AreMatchedLiterally()
    {
        var screen = Screen(blocked: ["c.a.t (x)"], flagged: []);

        Assert.Equal(ScreeningVerdict.Blocked, screen.Screen("look: c.a.t (x)!").Verdict);
        Assert.Equal(ScreeningVerdict.Passed, screen.Screen("look: cxaxt xxx").Verdict);
    }

    [Fact]
    public void EmptyLists_PassEverything() =>
        Assert.Equal(ScreeningVerdict.Passed, Screen(blocked: [" ", ""], flagged: []).Screen("buy followers").Verdict);

    [Theory]
    [InlineData("Call me on +1 (555) 123-4567")]
    [InlineData("my number is 07700 900123")]
    [InlineData("text 555.123.4567 after 6")]
    [InlineData("+447700900123")]
    public void PhoneNumbers_AreFound(string text) =>
        Assert.Equal([PersonalDetail.PhoneNumber], BasicContentScreeningService.FindPersonalDetails(text));

    [Theory]
    [InlineData("Born 12/03/2025, now 9 months")]
    [InlineData("We spent $1,250 on the stroller")]
    [InlineData("Order 123456 arrived")]
    public void ShortNumbers_AreNotPhoneNumbers(string text) =>
        Assert.Empty(BasicContentScreeningService.FindPersonalDetails(text));

    [Theory]
    [InlineData("email me at dana.smith+kids@example.co.uk")]
    [InlineData("Reach me: SAM@Example.org")]
    public void EmailAddresses_AreFound(string text) =>
        Assert.Equal([PersonalDetail.EmailAddress], BasicContentScreeningService.FindPersonalDetails(text));

    [Theory]
    [InlineData("We're at 12 Oak Street if anyone wants the crib")]
    [InlineData("Pick up from 221B Baker St.")]
    [InlineData("come by 4 Rose Hill Ave tomorrow")]
    [InlineData("Send it to PO Box 1234")]
    public void StreetAddresses_AreFound(string text) =>
        Assert.Equal([PersonalDetail.StreetAddress], BasicContentScreeningService.FindPersonalDetails(text));

    [Fact]
    public void SeveralKinds_AreAllReported() =>
        Assert.Equal(
            [PersonalDetail.PhoneNumber, PersonalDetail.EmailAddress, PersonalDetail.StreetAddress],
            BasicContentScreeningService.FindPersonalDetails("12 Oak Street, 555-123-4567, me@example.com"));

    [Fact]
    public void PersonalDetails_AreReportedWithAnyVerdict()
    {
        var result = Screen().Screen("buy followers: call 555-123-4567");

        Assert.Equal(ScreeningVerdict.Blocked, result.Verdict);
        Assert.Equal([PersonalDetail.PhoneNumber], result.PersonalDetails);
    }

    [Fact]
    public void Result_NeverCarriesTheMatchedText()
    {
        var result = Screen().Screen("buy followers at 12 Oak Street");

        Assert.DoesNotContain("Oak", result.ToString());
        Assert.DoesNotContain("followers", result.ToString());
    }

    [Fact]
    public void ConfiguredDefaults_LoadFromAppSettings()
    {
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false).Build();
        var settings = config.GetSection("Screening").Get<ScreeningSettings>()!;

        Assert.NotEmpty(settings.BlockedTerms);
        Assert.NotEmpty(settings.FlaggedTerms);
        Assert.Equal(ScreeningVerdict.Flagged,
            new BasicContentScreeningService(Options.Create(settings)).Screen("I want to hurt myself").Verdict);
    }
}
