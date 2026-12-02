using BjjSM.Modules.Memberships.Domain;
using BjjSM.Modules.Memberships.Infrastructure.Persistence;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace BjjSM.Api.Features.Memberships;

public record RankDto(
    BeltLadder Ladder,
    string BeltName,
    AdultBelt? Belt,
    KidsBelt? KidsBelt,
    int Stripes);

public static class RankDtoExtensions
{
    public static RankDto ToDto(this Rank rank) => new(
        rank.Ladder,
        rank.BeltName,
        rank.Belt,
        rank.KidsBelt,
        rank.Stripes);
}

public record MemberDto(
    Guid Id,
    Guid AcademyId,
    string FirstName,
    string LastName,
    string Email,
    PractitionerRole Roles,
    RankDto CurrentRank,
    IReadOnlyList<GraduationDto> Graduations);

public record GraduationDto(
    Guid Id,
    RankDto Rank,
    DateTime AwardedAt,
    Guid AwardedBy,
    string? Notes);

public record CreateMemberRequest(
    Guid AcademyId,
    string FirstName,
    string LastName,
    string Email,
    PractitionerRole Roles,
    BeltLadder Ladder,
    AdultBelt? AdultBelt,
    KidsBelt? KidsBelt,
    int Stripes);

public record PromoteMemberRequest(
    BeltLadder Ladder,
    AdultBelt? AdultBelt,
    KidsBelt? KidsBelt,
    int Stripes,
    DateTime AwardedAt,
    Guid AwardedBy,
    string? Notes);

public sealed class GetMembersEndpoint : EndpointWithoutRequest<IReadOnlyList<MemberDto>>
{
    private readonly MembershipsDbContext _context;

    public GetMembersEndpoint(MembershipsDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("/api/v1/members");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var academyId = Query<Guid>("academyId", isRequired: false);
        var query = _context.Practitioners
            .AsNoTracking()
            .Include(p => p.Graduations)
            .AsQueryable();

        if (academyId != Guid.Empty)
        {
            query = query.Where(p => p.AcademyId == academyId);
        }

        var members = await query
            .OrderBy(p => p.LastName)
            .ThenBy(p => p.FirstName)
            .ToListAsync(ct);

        var dtos = members.Select(m => new MemberDto(
            m.Id,
            m.AcademyId,
            m.FirstName,
            m.LastName,
            m.Email,
            m.Roles,
            m.CurrentRank.ToDto(),
            m.Graduations.Select(g => new GraduationDto(g.Id, g.Rank.ToDto(), g.AwardedAt, g.AwardedBy, g.Notes)).ToList()
        )).ToList();

        await Send.OkAsync(dtos, ct);
    }
}

public sealed class GetMemberByIdEndpoint : EndpointWithoutRequest<MemberDto>
{
    private readonly MembershipsDbContext _context;

    public GetMemberByIdEndpoint(MembershipsDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("/api/v1/members/{id:guid}");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var member = await _context.Practitioners
            .AsNoTracking()
            .Include(p => p.Graduations)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (member is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var dto = new MemberDto(
            member.Id,
            member.AcademyId,
            member.FirstName,
            member.LastName,
            member.Email,
            member.Roles,
            member.CurrentRank.ToDto(),
            member.Graduations.Select(g => new GraduationDto(g.Id, g.Rank.ToDto(), g.AwardedAt, g.AwardedBy, g.Notes)).ToList()
        );

        await Send.OkAsync(dto, ct);
    }
}

public sealed class CreateMemberEndpoint : Endpoint<CreateMemberRequest, MemberDto>
{
    public static readonly Guid DefaultAcademyId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private readonly MembershipsDbContext _context;

    public CreateMemberEndpoint(MembershipsDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Post("/api/v1/members");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CreateMemberRequest req, CancellationToken ct)
    {
        var rankResult = req.Ladder == BeltLadder.Adult
            ? Rank.CreateAdult(req.AdultBelt ?? AdultBelt.White, req.Stripes)
            : Rank.CreateKids(req.KidsBelt ?? KidsBelt.White, req.Stripes);

        if (rankResult.IsFailure)
        {
            AddError(rankResult.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        var memberResult = Practitioner.Create(
            req.AcademyId == Guid.Empty ? DefaultAcademyId : req.AcademyId,
            req.FirstName,
            req.LastName,
            req.Email,
            req.Roles,
            rankResult.Value);

        if (memberResult.IsFailure)
        {
            AddError(memberResult.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        var member = memberResult.Value;
        await _context.Practitioners.AddAsync(member, ct);
        await _context.SaveChangesAsync(ct);

        var response = new MemberDto(
            member.Id,
            member.AcademyId,
            member.FirstName,
            member.LastName,
            member.Email,
            member.Roles,
            member.CurrentRank.ToDto(),
            []);

        await Send.CreatedAtAsync<GetMemberByIdEndpoint>(new { id = member.Id }, response, cancellation: ct);
    }
}

public sealed class PromoteMemberEndpoint : Endpoint<PromoteMemberRequest, MemberDto>
{
    private readonly MembershipsDbContext _context;

    public PromoteMemberEndpoint(MembershipsDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Post("/api/v1/members/{id:guid}/promote");
        AllowAnonymous();
    }

    public override async Task HandleAsync(PromoteMemberRequest req, CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var member = await _context.Practitioners
            .Include(p => p.Graduations)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (member is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var rankResult = req.Ladder == BeltLadder.Adult
            ? Rank.CreateAdult(req.AdultBelt ?? AdultBelt.White, req.Stripes)
            : Rank.CreateKids(req.KidsBelt ?? KidsBelt.White, req.Stripes);

        if (rankResult.IsFailure)
        {
            AddError(rankResult.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        var promoteResult = member.Promote(rankResult.Value, req.AwardedAt, req.AwardedBy, req.Notes);
        if (promoteResult.IsFailure)
        {
            AddError(promoteResult.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        await _context.SaveChangesAsync(ct);

        var dto = new MemberDto(
            member.Id,
            member.AcademyId,
            member.FirstName,
            member.LastName,
            member.Email,
            member.Roles,
            member.CurrentRank.ToDto(),
            member.Graduations.Select(g => new GraduationDto(g.Id, g.Rank.ToDto(), g.AwardedAt, g.AwardedBy, g.Notes)).ToList()
        );

        await Send.OkAsync(dto, ct);
    }
}
