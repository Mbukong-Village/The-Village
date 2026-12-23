using Api.Data.Entities;
using Api.Sessions;

namespace Api.Tests;

public class SessionRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(new[] { Role.Mentor }, true)]
    [InlineData(new[] { Role.Creator }, true)]
    [InlineData(new[] { Role.Parent, Role.Creator }, true)]
    [InlineData(new[] { Role.Parent }, false)]
    [InlineData(new[] { Role.Specialist, Role.Moderator, Role.Admin }, false)]
    public void OnlyMentorsAndCreators_Host(string[] roles, bool expected) =>
        Assert.Equal(expected, SessionRules.CanHost(roles.ToHashSet()));

    [Theory]
    [InlineData(29, SessionError.StartTooSoon)]
    [InlineData(30, null)]
    [InlineData(90 * 24 * 60, null)]
    [InlineData(90 * 24 * 60 + 1, SessionError.StartTooFar)]
    [InlineData(-60, SessionError.StartTooSoon)]
    public void Starts_From30MinutesTo90DaysAhead(int minutesAhead, SessionError? expected) =>
        Assert.Equal(expected, SessionRules.CheckStart(Now.AddMinutes(minutesAhead), Now));

    [Theory]
    [InlineData(14, false)] [InlineData(15, true)] [InlineData(180, true)] [InlineData(181, false)]
    public void Lasts15To180Minutes(int minutes, bool ok) => Assert.Equal(ok, SessionRules.CheckDuration(minutes) is null);

    [Theory]
    [InlineData(1, false)] [InlineData(2, true)] [InlineData(100, true)] [InlineData(101, false)]
    public void Holds2To100(int capacity, bool ok) => Assert.Equal(ok, SessionRules.CheckCapacity(capacity) is null);

    [Fact]
    public void Phase_IsWorkedOutFromTheTimes()
    {
        var start = Now.AddHours(1);
        Assert.Equal(SessionPhase.Scheduled, SessionRules.Phase(LiveSessionStatus.Scheduled, start, 60, Now));
        Assert.Equal(SessionPhase.Live, SessionRules.Phase(LiveSessionStatus.Scheduled, start, 60, start));
        Assert.Equal(SessionPhase.Ended, SessionRules.Phase(LiveSessionStatus.Scheduled, start, 60, start.AddMinutes(60)));
        Assert.Equal(SessionPhase.Cancelled, SessionRules.Phase(LiveSessionStatus.Cancelled, start, 60, Now));
    }

    [Fact]
    public void Changing_OnlyBeforeTheStart_CancellingUntilTheEnd()
    {
        Assert.Null(SessionRules.CanChange(SessionPhase.Scheduled));
        Assert.Equal(SessionError.SessionStarted, SessionRules.CanChange(SessionPhase.Live));
        Assert.Equal(SessionError.SessionStarted, SessionRules.CanChange(SessionPhase.Ended));
        Assert.Equal(SessionError.SessionCancelled, SessionRules.CanChange(SessionPhase.Cancelled));
        Assert.Null(SessionRules.CanCancel(SessionPhase.Scheduled));
        Assert.Null(SessionRules.CanCancel(SessionPhase.Live));
        Assert.Equal(SessionError.SessionEnded, SessionRules.CanCancel(SessionPhase.Ended));
        Assert.Equal(SessionError.SessionCancelled, SessionRules.CanCancel(SessionPhase.Cancelled));
    }

    [Fact]
    public void TheRoom_OpensWithTheJoinWindow_AndClosesAtTheEnd()
    {
        var (from, until) = SessionRules.RoomTimes(Now, 45);
        Assert.Equal(Now.AddMinutes(-15), from);
        Assert.Equal(Now.AddMinutes(45), until);
    }

    [Theory]
    [InlineData(1, 2, 0, RegistrationStatus.Registered)]
    [InlineData(2, 2, 0, RegistrationStatus.Waitlisted)]
    [InlineData(1, 2, 1, RegistrationStatus.Waitlisted)]   // someone is already waiting for that place
    public void ANewRegistrant_GetsAFreePlace_OnlyIfNobodyIsWaiting(int registered, int capacity, int waitlisted, RegistrationStatus expected) =>
        Assert.Equal(expected, SessionRules.PlaceFor(registered, capacity, waitlisted));

    [Theory]
    [InlineData(SessionPhase.Scheduled, 1, 3, 5, 2)]
    [InlineData(SessionPhase.Scheduled, 1, 3, 1, 1)]
    [InlineData(SessionPhase.Scheduled, 3, 3, 5, 0)]
    [InlineData(SessionPhase.Scheduled, 4, 3, 5, 0)]
    [InlineData(SessionPhase.Live, 1, 3, 5, 0)]
    [InlineData(SessionPhase.Cancelled, 1, 3, 5, 0)]
    public void Promotion_FillsFreePlaces_OnlyBeforeTheStart(SessionPhase phase, int registered, int capacity, int waitlisted, int expected) =>
        Assert.Equal(expected, SessionRules.ToPromote(phase, registered, capacity, waitlisted));
}
