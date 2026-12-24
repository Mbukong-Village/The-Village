using Api.Auth;
using Api.Cohorts;
using Api.Data;
using Api.Data.Entities;
using Api.Journey;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Endpoints;

public static class FamilyEndpoints
{
    public static RouteGroupBuilder MapFamilyEndpoints(this RouteGroupBuilder api)
    {
        var family = api.MapGroup("/family").WithTags("Family").RequireAuthorization(Policies.ParentOnly);
        family.MapGet("/dashboard", GetDashboard);

        // Every query below filters on the signed-in user's own family, so another family's
        // child looks exactly like one that doesn't exist (404). Nicknames are never logged
        // and never appear in error messages.
        var children = family.MapGroup("/children");
        children.MapGet("", ListChildren);
        children.MapPost("", AddChild);
        children.MapGet("/{id:guid}", GetChild);
        children.MapPut("/{id:guid}", UpdateChild);
        children.MapDelete("/{id:guid}", DeleteChild);
        return api;
    }

    public const int MaxChildrenPerFamily = 10;
    public const int MaxNicknameLength = 50;

    // GET /family/dashboard: creates the family on first call.
    private static async Task<IResult> GetDashboard(
        HttpContext ctx, UserManager<User> users, FamilyJourneyService journey, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        return TypedResults.Ok(await journey.GetDashboardAsync(userId, ct));
    }

    // GET /family/children: oldest first, expected babies last. No family yet means no children.
    private static async Task<IResult> ListChildren(
        HttpContext ctx, UserManager<User> users, AppDbContext db, AgeCalculationEngine engine, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var list = await OwnChildren(db, userId)
            .OrderBy(c => c.BirthYear).ThenBy(c => c.BirthMonth).ThenBy(c => c.CreatedAt)
            .ToListAsync(ct);
        return TypedResults.Ok(list.Select(c => ToResponse(c, engine)).ToList());
    }

    // GET /family/children/{id}
    private static async Task<IResult> GetChild(
        Guid id, HttpContext ctx, UserManager<User> users, AppDbContext db, AgeCalculationEngine engine, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var child = await OwnChildren(db, userId).SingleOrDefaultAsync(c => c.Id == id, ct);
        return child is null ? NotFound() : TypedResults.Ok(ToResponse(child, engine));
    }

    // POST /family/children: creates the family if needed; at most 10 children per family.
    private static async Task<IResult> AddChild(
        ChildRequest req, HttpContext ctx, UserManager<User> users, AppDbContext db,
        AgeCalculationEngine engine, FamilyJourneyService journey, CohortService cohorts, TimeProvider time,
        CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        if (Validate(req, engine, out var nickname, out var age) is { } invalid) return invalid;

        var family = await journey.GetOrCreateFamilyAsync(userId, ct);

        // Lock the family row so two requests at once can't both add the 11th child.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM families WHERE id = {family.Id} FOR UPDATE", ct);
        if (await db.Children.CountAsync(c => c.FamilyId == family.Id, ct) >= MaxChildrenPerFamily)
            return TypedResults.Problem(
                $"A family can have at most {MaxChildrenPerFamily} children.",
                statusCode: StatusCodes.Status409Conflict, title: "child_limit_reached");

        var child = new Child
        {
            Id = Guid.NewGuid(),
            FamilyId = family.Id,
            Nickname = nickname,
            BirthYear = req.BirthYear!.Value,
            BirthMonth = req.BirthMonth!.Value,
            IsExpecting = age.AgeInMonths is null,
            CreatedAt = time.GetUtcNow(),
        };
        db.Children.Add(child);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await cohorts.ReconcileAsync(family.Id, ct);

        return TypedResults.Created($"/api/v1/family/children/{child.Id}", ToResponse(child, engine));
    }

    // PUT /family/children/{id}: replaces nickname, birth year and birth month.
    private static async Task<IResult> UpdateChild(
        Guid id, ChildRequest req, HttpContext ctx, UserManager<User> users, AppDbContext db,
        AgeCalculationEngine engine, CohortService cohorts, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var child = await OwnChildren(db, userId).SingleOrDefaultAsync(c => c.Id == id, ct);
        if (child is null) return NotFound();
        if (Validate(req, engine, out var nickname, out var age) is { } invalid) return invalid;

        child.Nickname = nickname;
        child.BirthYear = req.BirthYear!.Value;
        child.BirthMonth = req.BirthMonth!.Value;
        child.IsExpecting = age.AgeInMonths is null;
        await db.SaveChangesAsync(ct);
        await cohorts.ReconcileAsync(child.FamilyId, ct);

        return TypedResults.Ok(ToResponse(child, engine));
    }

    // DELETE /family/children/{id}
    private static async Task<IResult> DeleteChild(
        Guid id, HttpContext ctx, UserManager<User> users, AppDbContext db, CohortService cohorts, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var child = await OwnChildren(db, userId).SingleOrDefaultAsync(c => c.Id == id, ct);
        if (child is null) return NotFound();

        db.Children.Remove(child);
        await db.SaveChangesAsync(ct);
        // Ends the memberships only this child was causing.
        await cohorts.ReconcileAsync(child.FamilyId, ct);
        return TypedResults.NoContent();
    }

    private static IQueryable<Child> OwnChildren(AppDbContext db, Guid userId) =>
        db.Children.Where(c => c.Family.OwnerUserId == userId);

    private static IResult NotFound() =>
        TypedResults.Problem("Child not found.", statusCode: StatusCodes.Status404NotFound, title: "child_not_found");

    // Returns a 400 with field errors, or null when valid. Messages never include the nickname.
    private static IResult? Validate(ChildRequest req, AgeCalculationEngine engine, out string nickname, out AgeResult age)
    {
        var errors = new Dictionary<string, string[]>();
        nickname = req.Nickname?.Trim() ?? "";
        age = null!;

        if (nickname.Length is 0 or > MaxNicknameLength)
            errors["nickname"] = [$"Must be 1 to {MaxNicknameLength} characters."];
        if (req.BirthYear is null) errors["birthYear"] = ["Required."];
        if (req.BirthMonth is null) errors["birthMonth"] = ["Required."];
        else if (req.BirthMonth is < 1 or > 12) errors["birthMonth"] = ["Must be between 1 and 12."];

        if (req.BirthYear is { } year && req.BirthMonth is >= 1 and <= 12)
        {
            try { age = engine.Calculate(year, req.BirthMonth.Value); }
            catch (ArgumentOutOfRangeException e) { errors["birthYear"] = [e.Message.Split(" (Parameter")[0]]; }
        }

        return errors.Count > 0 ? TypedResults.ValidationProblem(errors) : null;
    }

    // Age fields are calculated on every response, never stored. A child who has turned 18
    // since being added is shown as "18+" with no range or stage.
    private static ChildResponse ToResponse(Child c, AgeCalculationEngine engine)
    {
        AgeResult? age = null;
        try { age = engine.Calculate(c.BirthYear, c.BirthMonth); }
        catch (ArgumentOutOfRangeException) { }

        return new ChildResponse(
            c.Id, c.Nickname, c.BirthYear, c.BirthMonth,
            IsExpecting: age is { AgeInMonths: null },
            AgeInMonths: age?.AgeInMonths,
            AgeLabel: age?.Label ?? "18+",
            AgeRange: age?.AgeRange,
            JourneyStage: age?.JourneyStage,
            c.CreatedAt);
    }
}
