using BjjSM.Modules.Curriculum.Domain;
using BjjSM.Modules.Curriculum.Infrastructure.Pdf;
using BjjSM.Modules.Curriculum.Infrastructure.Persistence;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace BjjSM.Api.Features.Curriculum.MonthlyPlans;

public record MonthlyPlanDto(
    Guid Id,
    Guid AcademyId,
    Guid ProgramId,
    int Year,
    int Month,
    string MonthlyObjective,
    PlanStatus Status,
    DateTime CreatedAt,
    DateTime? PublishedAt,
    IReadOnlyList<WeeklyFocusDto> Weeks);

public record WeeklyFocusDto(
    Guid Id,
    int WeekNumber,
    string Theme,
    IReadOnlyList<TechniqueDrillDto> Techniques);

public record TechniqueDrillDto(
    Guid Id,
    string Title,
    TechniqueCategory Category,
    string? CoachingNotes,
    string? ReferenceUrl,
    int SortOrder);

public record GetPlanRequest(
    Guid AcademyId,
    Guid ProgramId,
    int Year,
    int Month);

public record CreateMonthlyPlanRequest(
    Guid AcademyId,
    Guid ProgramId,
    int Year,
    int Month,
    string MonthlyObjective,
    Guid CreatedByInstructorId,
    int WeekCount);

public record UpdateObjectiveRequest(string Objective);

public record UpdateWeeklyThemeRequest(string Theme);

public sealed class GetMonthlyPlanEndpoint : Endpoint<GetPlanRequest, MonthlyPlanDto?>
{
    private readonly CurriculumDbContext _context;

    public GetMonthlyPlanEndpoint(CurriculumDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("/api/v1/plans");
        AllowAnonymous();
    }

    public override async Task HandleAsync(GetPlanRequest req, CancellationToken ct)
    {
        var plan = await _context.MonthlyPlans
            .AsNoTracking()
            .Include(p => p.Weeks)
            .ThenInclude(w => w.Techniques)
            .FirstOrDefaultAsync(p => p.AcademyId == req.AcademyId && p.ProgramId == req.ProgramId && p.Year == req.Year && p.Month == req.Month, ct);

        if (plan is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(MapToDto(plan), ct);
    }

    public static MonthlyPlanDto MapToDto(MonthlyPlan plan) => new(
        plan.Id,
        plan.AcademyId,
        plan.ProgramId,
        plan.Year,
        plan.Month,
        plan.MonthlyObjective,
        plan.Status,
        plan.CreatedAt,
        plan.PublishedAt,
        plan.Weeks.OrderBy(w => w.WeekNumber).Select(w => new WeeklyFocusDto(
            w.Id,
            w.WeekNumber,
            w.Theme,
            w.Techniques.OrderBy(t => t.SortOrder).Select(t => new TechniqueDrillDto(
                t.Id,
                t.Title,
                t.Category,
                t.CoachingNotes,
                t.ReferenceUrl,
                t.SortOrder
            )).ToList()
        )).ToList()
    );
}

public sealed class CreateMonthlyPlanEndpoint : Endpoint<CreateMonthlyPlanRequest, MonthlyPlanDto>
{
    private readonly CurriculumDbContext _context;

    public CreateMonthlyPlanEndpoint(CurriculumDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Post("/api/v1/plans");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CreateMonthlyPlanRequest req, CancellationToken ct)
    {
        var existing = await _context.MonthlyPlans
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.AcademyId == req.AcademyId && p.ProgramId == req.ProgramId && p.Year == req.Year && p.Month == req.Month, ct);

        if (existing is not null)
        {
            AddError($"A plan for {req.Year}-{req.Month:D2} already exists for this program.");
            await Send.ErrorsAsync(409, cancellation: ct);
            return;
        }

        var result = MonthlyPlan.Create(
            req.AcademyId,
            req.ProgramId,
            req.Year,
            req.Month,
            req.MonthlyObjective,
            req.CreatedByInstructorId,
            req.WeekCount > 0 ? req.WeekCount : 4);

        if (result.IsFailure)
        {
            AddError(result.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        var plan = result.Value;
        await _context.MonthlyPlans.AddAsync(plan, ct);
        await _context.SaveChangesAsync(ct);

        await Send.CreatedAtAsync<GetMonthlyPlanEndpoint>(
            new { AcademyId = plan.AcademyId, ProgramId = plan.ProgramId, Year = plan.Year, Month = plan.Month },
            GetMonthlyPlanEndpoint.MapToDto(plan),
            cancellation: ct);
    }
}

public sealed class UpdateObjectiveEndpoint : Endpoint<UpdateObjectiveRequest, MonthlyPlanDto>
{
    private readonly CurriculumDbContext _context;

    public UpdateObjectiveEndpoint(CurriculumDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Put("/api/v1/plans/{id:guid}/objective");
        AllowAnonymous();
    }

    public override async Task HandleAsync(UpdateObjectiveRequest req, CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var plan = await _context.MonthlyPlans
            .Include(p => p.Weeks)
            .ThenInclude(w => w.Techniques)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (plan is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var updateResult = plan.UpdateObjective(req.Objective);
        if (updateResult.IsFailure)
        {
            AddError(updateResult.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        await _context.SaveChangesAsync(ct);
        await Send.OkAsync(GetMonthlyPlanEndpoint.MapToDto(plan), ct);
    }
}

public sealed class UpdateWeeklyThemeEndpoint : Endpoint<UpdateWeeklyThemeRequest, MonthlyPlanDto>
{
    private readonly CurriculumDbContext _context;

    public UpdateWeeklyThemeEndpoint(CurriculumDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Put("/api/v1/plans/{id:guid}/weeks/{weekNumber:int}/theme");
        AllowAnonymous();
    }

    public override async Task HandleAsync(UpdateWeeklyThemeRequest req, CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var weekNumber = Route<int>("weekNumber");

        var plan = await _context.MonthlyPlans
            .Include(p => p.Weeks)
            .ThenInclude(w => w.Techniques)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (plan is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var updateResult = plan.UpdateWeekTheme(weekNumber, req.Theme);
        if (updateResult.IsFailure)
        {
            AddError(updateResult.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        await _context.SaveChangesAsync(ct);
        await Send.OkAsync(GetMonthlyPlanEndpoint.MapToDto(plan), ct);
    }
}

public sealed class DeletePlanEndpoint : EndpointWithoutRequest
{
    private readonly CurriculumDbContext _context;

    public DeletePlanEndpoint(CurriculumDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Delete("/api/v1/plans/{id:guid}");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var plan = await _context.MonthlyPlans
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (plan is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        _context.MonthlyPlans.Remove(plan);
        await _context.SaveChangesAsync(ct);
        await Send.NoContentAsync(ct);
    }
}

public sealed class DownloadPlanPdfEndpoint : EndpointWithoutRequest
{
    private readonly CurriculumDbContext _context;
    private readonly QuestPdfSyllabusGenerator _pdfGenerator;

    public DownloadPlanPdfEndpoint(
        CurriculumDbContext context,
        QuestPdfSyllabusGenerator pdfGenerator)
    {
        _context = context;
        _pdfGenerator = pdfGenerator;
    }

    public override void Configure()
    {
        Get("/api/v1/plans/{id:guid}/pdf");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var id = Route<Guid>("id");
        var plan = await _context.MonthlyPlans
            .AsNoTracking()
            .Include(p => p.Weeks)
            .ThenInclude(w => w.Techniques)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (plan is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var academyName = Query<string>("academyName", isRequired: false) ?? "Arte Suave Academy";
        var programName = Query<string>("programName", isRequired: false) ?? "Adult Fundamentals BJJ";
        var instructorName = Query<string>("instructorName", isRequired: false) ?? "Head Coach";

        var pdfBytes = _pdfGenerator.Generate(plan, academyName, programName, instructorName);

        var monthName = new DateTime(plan.Year, plan.Month, 1).ToString("MMMM_yyyy");
        var filename = $"Syllabus_{monthName}.pdf";

        await Send.BytesAsync(pdfBytes, filename, "application/pdf", cancellation: ct);
    }
}
