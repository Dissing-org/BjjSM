using BjjSM.Modules.Curriculum.Domain;
using BjjSM.Modules.Curriculum.Infrastructure.Persistence;
using BjjSM.SharedKernel;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace BjjSM.Api.Features.Curriculum.MonthlyPlans;

public record AddTechniqueRequest(
    string Title,
    TechniqueCategory Category,
    string? CoachingNotes,
    string? ReferenceUrl,
    int SortOrder);

public record UpdateTechniqueRequest(
    string Title,
    TechniqueCategory Category,
    string? CoachingNotes,
    string? ReferenceUrl,
    int SortOrder);

public sealed class AddTechniqueEndpoint : Endpoint<AddTechniqueRequest, MonthlyPlanDto>
{
    private readonly CurriculumDbContext _context;

    public AddTechniqueEndpoint(CurriculumDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Post("/api/v1/plans/{id:guid}/weeks/{weekNumber:int}/techniques");
        AllowAnonymous();
    }

    public override async Task HandleAsync(AddTechniqueRequest req, CancellationToken ct)
    {
        var planId = Route<Guid>("id");
        var weekNumber = Route<int>("weekNumber");

        var plan = await _context.MonthlyPlans
            .Include(p => p.Weeks)
            .ThenInclude(w => w.Techniques)
            .FirstOrDefaultAsync(p => p.Id == planId, ct);

        if (plan is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        if (!string.IsNullOrWhiteSpace(req.ReferenceUrl) && !SafeUrlValidator.IsSafeExternalUrl(req.ReferenceUrl))
        {
            AddError("Reference URL must be a valid http:// or https:// URL.");
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        var technique = new TechniqueDrill(
            Guid.NewGuid(),
            req.Title,
            req.Category,
            req.CoachingNotes,
            req.ReferenceUrl,
            req.SortOrder);

        var addResult = plan.AddTechnique(weekNumber, technique);
        if (addResult.IsFailure)
        {
            AddError(addResult.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        await _context.SaveChangesAsync(ct);
        await Send.OkAsync(GetMonthlyPlanEndpoint.MapToDto(plan), ct);
    }
}

public sealed class UpdateTechniqueEndpoint : Endpoint<UpdateTechniqueRequest, MonthlyPlanDto>
{
    private readonly CurriculumDbContext _context;

    public UpdateTechniqueEndpoint(CurriculumDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Put("/api/v1/plans/{id:guid}/weeks/{weekNumber:int}/techniques/{techniqueId:guid}");
        AllowAnonymous();
    }

    public override async Task HandleAsync(UpdateTechniqueRequest req, CancellationToken ct)
    {
        var planId = Route<Guid>("id");
        var weekNumber = Route<int>("weekNumber");
        var techniqueId = Route<Guid>("techniqueId");

        var plan = await _context.MonthlyPlans
            .Include(p => p.Weeks)
            .ThenInclude(w => w.Techniques)
            .FirstOrDefaultAsync(p => p.Id == planId, ct);

        if (plan is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        if (!string.IsNullOrWhiteSpace(req.ReferenceUrl) && !SafeUrlValidator.IsSafeExternalUrl(req.ReferenceUrl))
        {
            AddError("Reference URL must be a valid http:// or https:// URL.");
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        var updateResult = plan.UpdateTechnique(
            weekNumber,
            techniqueId,
            req.Title,
            req.Category,
            req.CoachingNotes,
            req.ReferenceUrl,
            req.SortOrder);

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

public sealed class DeleteTechniqueEndpoint : EndpointWithoutRequest<MonthlyPlanDto>
{
    private readonly CurriculumDbContext _context;

    public DeleteTechniqueEndpoint(CurriculumDbContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Delete("/api/v1/plans/{id:guid}/weeks/{weekNumber:int}/techniques/{techniqueId:guid}");
        AllowAnonymous();
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var planId = Route<Guid>("id");
        var weekNumber = Route<int>("weekNumber");
        var techniqueId = Route<Guid>("techniqueId");

        var plan = await _context.MonthlyPlans
            .Include(p => p.Weeks)
            .ThenInclude(w => w.Techniques)
            .FirstOrDefaultAsync(p => p.Id == planId, ct);

        if (plan is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var removeResult = plan.RemoveTechnique(weekNumber, techniqueId);
        if (removeResult.IsFailure)
        {
            AddError(removeResult.Error);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        await _context.SaveChangesAsync(ct);
        await Send.OkAsync(GetMonthlyPlanEndpoint.MapToDto(plan), ct);
    }
}
