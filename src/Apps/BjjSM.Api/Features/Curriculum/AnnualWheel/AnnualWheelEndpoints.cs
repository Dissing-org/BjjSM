using BjjSM.Api.Features.Curriculum.MonthlyPlans;
using BjjSM.Modules.Curriculum.Domain;
using BjjSM.Modules.Curriculum.Infrastructure;
using BjjSM.Modules.Curriculum.Infrastructure.Persistence;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace BjjSM.Api.Features.Curriculum.AnnualWheelFeatures;

public record AnnualWheelSlotDto(
    Guid Id,
    int Month,
    Guid ThemeId,
    string ThemeName,
    string Objective,
    bool IsInstantiated,
    Guid? MonthlyPlanId);

public record AnnualWheelDto(
    Guid Id,
    Guid AcademyId,
    Guid ProgramId,
    int Year,
    WheelStatus Status,
    DateTime CreatedAt,
    DateTime LastModifiedAt,
    IReadOnlyList<AnnualWheelSlotDto> Slots);

public record GetAnnualWheelRequest(
    int Year,
    Guid AcademyId,
    Guid ProgramId);

public record SwapWheelMonthsRequest(
    Guid WheelId,
    int MonthA,
    int MonthB);

public record AssignWheelMonthThemeRequest(
    Guid WheelId,
    int Month,
    Guid ThemeId,
    string? CustomObjective);

public record InstantiateMonthRequest(
    Guid WheelId,
    int Month,
    Guid InstructorId);

public record ThemeDrillTemplateDto(
    Guid Id,
    string Title,
    TechniqueCategory Category,
    string? CoachingNotes,
    string? ReferenceUrl,
    int TargetWeekNumber,
    int SortOrder);

public record CurriculumThemeDto(
    Guid Id,
    string Name,
    string Category,
    string DefaultObjective,
    IReadOnlyList<ThemeDrillTemplateDto> DefaultDrills);

public sealed class GetAnnualWheelEndpoint : Endpoint<GetAnnualWheelRequest, AnnualWheelDto>
{
    private readonly AnnualWheelService _wheelService;

    public GetAnnualWheelEndpoint(AnnualWheelService wheelService)
    {
        _wheelService = wheelService;
    }

    public override void Configure()
    {
        Get("/api/curriculum/wheel");
        AllowAnonymous();
    }

    public override async Task HandleAsync(GetAnnualWheelRequest req, CancellationToken ct)
    {
        var result = await _wheelService.GetOrGenerateWheelAsync(req.AcademyId, req.ProgramId, req.Year, ct);
        if (result.IsFailure)
        {
            AddError(result.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        var dto = MapToDto(result.Value);
        await Send.OkAsync(dto, ct);
    }

    public static AnnualWheelDto MapToDto(AnnualWheel wheel) => new(
        wheel.Id,
        wheel.AcademyId,
        wheel.ProgramId,
        wheel.Year,
        wheel.Status,
        wheel.CreatedAt,
        wheel.LastModifiedAt,
        wheel.Slots.OrderBy(s => s.Month).Select(s => new AnnualWheelSlotDto(
            s.Id,
            s.Month,
            s.ThemeId,
            s.ThemeName,
            s.Objective,
            s.IsInstantiated,
            s.MonthlyPlanId
        )).ToList()
    );
}

public sealed class SwapWheelMonthsEndpoint : Endpoint<SwapWheelMonthsRequest, AnnualWheelDto>
{
    private readonly AnnualWheelService _wheelService;

    public SwapWheelMonthsEndpoint(AnnualWheelService wheelService)
    {
        _wheelService = wheelService;
    }

    public override void Configure()
    {
        Post("/api/curriculum/wheel/{wheelId}/swap");
        AllowAnonymous();
    }

    public override async Task HandleAsync(SwapWheelMonthsRequest req, CancellationToken ct)
    {
        var result = await _wheelService.SwapMonthsAsync(req.WheelId, req.MonthA, req.MonthB, ct);
        if (result.IsFailure)
        {
            AddError(result.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        await Send.OkAsync(GetAnnualWheelEndpoint.MapToDto(result.Value), ct);
    }
}

public sealed class AssignWheelMonthThemeEndpoint : Endpoint<AssignWheelMonthThemeRequest, AnnualWheelDto>
{
    private readonly AnnualWheelService _wheelService;

    public AssignWheelMonthThemeEndpoint(AnnualWheelService wheelService)
    {
        _wheelService = wheelService;
    }

    public override void Configure()
    {
        Put("/api/curriculum/wheel/{wheelId}/months/{month}/theme");
        AllowAnonymous();
    }

    public override async Task HandleAsync(AssignWheelMonthThemeRequest req, CancellationToken ct)
    {
        var result = await _wheelService.AssignThemeAsync(req.WheelId, req.Month, req.ThemeId, req.CustomObjective, ct);
        if (result.IsFailure)
        {
            AddError(result.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        await Send.OkAsync(GetAnnualWheelEndpoint.MapToDto(result.Value), ct);
    }
}

public sealed class InstantiateMonthFromWheelEndpoint : Endpoint<InstantiateMonthRequest, MonthlyPlanDto>
{
    private readonly AnnualWheelService _wheelService;

    public InstantiateMonthFromWheelEndpoint(AnnualWheelService wheelService)
    {
        _wheelService = wheelService;
    }

    public override void Configure()
    {
        Post("/api/curriculum/wheel/{wheelId}/months/{month}/instantiate");
        AllowAnonymous();
    }

    public override async Task HandleAsync(InstantiateMonthRequest req, CancellationToken ct)
    {
        var result = await _wheelService.InstantiateMonthPlanAsync(req.WheelId, req.Month, req.InstructorId, ct);
        if (result.IsFailure)
        {
            AddError(result.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        var dto = GetMonthlyPlanEndpoint.MapToDto(result.Value);
        await Send.OkAsync(dto, ct);
    }
}

public sealed class GetCurriculumThemesEndpoint : EndpointWithoutRequest<IReadOnlyList<CurriculumThemeDto>>
{
    private readonly CurriculumDbContext _context;

    public GetCurriculumThemesEndpoint(CurriculumDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("/api/curriculum/themes");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var dtos = await _context.CurriculumThemes
            .AsNoTracking()
            .Include(t => t.DefaultDrills)
            .Select(t => new CurriculumThemeDto(
                t.Id,
                t.Name,
                t.Category,
                t.DefaultObjective,
                t.DefaultDrills.OrderBy(d => d.TargetWeekNumber).ThenBy(d => d.SortOrder).Select(d => new ThemeDrillTemplateDto(
                    d.Id,
                    d.Title,
                    d.Category,
                    d.CoachingNotes,
                    d.ReferenceUrl,
                    d.TargetWeekNumber,
                    d.SortOrder
                )).ToList()
            ))
            .ToListAsync(ct);

        await Send.OkAsync(dtos, ct);
    }
}
