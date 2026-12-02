using BjjSM.Modules.Curriculum.Domain;
using Microsoft.EntityFrameworkCore;

namespace BjjSM.Modules.Curriculum.Infrastructure.Persistence;

public static class SpacedRepetitionDbContextExtensions
{
    public static async Task<IReadOnlyList<CardTemplate>> GetTemplatesAsync(this CurriculumDbContext context, Guid academyId, CancellationToken ct = default)
        => await context.CardTemplates
            .AsNoTracking()
            .Include(t => t.Fields)
            .Where(t => t.AcademyId == academyId)
            .OrderBy(t => t.Name)
            .ToListAsync(ct);

    public static async Task<CardTemplate?> GetTemplateByIdAsync(this CurriculumDbContext context, Guid id, CancellationToken ct = default)
        => await context.CardTemplates
            .Include(t => t.Fields)
            .FirstOrDefaultAsync(t => t.Id == id, ct);

    public static async Task AddTemplateAsync(this CurriculumDbContext context, CardTemplate template, CancellationToken ct = default)
    {
        await context.CardTemplates.AddAsync(template, ct);
        await context.SaveChangesAsync(ct);
    }

    public static async Task UpdateTemplateAsync(this CurriculumDbContext context, CardTemplate template, CancellationToken ct = default)
    {
        await context.SaveChangesAsync(ct);
    }

    public static async Task DeleteTemplateAsync(this CurriculumDbContext context, Guid id, CancellationToken ct = default)
    {
        var template = await context.CardTemplates
            .Include(t => t.Fields)
            .FirstOrDefaultAsync(t => t.Id == id, ct);

        if (template is not null)
        {
            context.CardTemplates.Remove(template);
            await context.SaveChangesAsync(ct);
        }
    }

    public static async Task<IReadOnlyList<StudyDeck>> GetDecksAsync(this CurriculumDbContext context, Guid academyId, CancellationToken ct = default)
        => await context.StudyDecks
            .AsNoTracking()
            .Include(d => d.Cards)
                .ThenInclude(c => c.FieldValues)
            .Where(d => d.AcademyId == academyId)
            .OrderBy(d => d.Name)
            .ToListAsync(ct);

    public static async Task<StudyDeck?> GetDeckByIdAsync(this CurriculumDbContext context, Guid id, CancellationToken ct = default)
        => await context.StudyDecks
            .Include(d => d.Cards)
                .ThenInclude(c => c.FieldValues)
            .FirstOrDefaultAsync(d => d.Id == id, ct);

    public static async Task AddDeckAsync(this CurriculumDbContext context, StudyDeck deck, CancellationToken ct = default)
    {
        await context.StudyDecks.AddAsync(deck, ct);
        await context.SaveChangesAsync(ct);
    }

    public static async Task UpdateDeckAsync(this CurriculumDbContext context, StudyDeck deck, CancellationToken ct = default)
    {
        await context.SaveChangesAsync(ct);
    }

    public static async Task DeleteDeckAsync(this CurriculumDbContext context, Guid id, CancellationToken ct = default)
    {
        var deck = await context.StudyDecks
            .Include(d => d.Cards)
                .ThenInclude(c => c.FieldValues)
            .FirstOrDefaultAsync(d => d.Id == id, ct);

        if (deck is not null)
        {
            var logs = await context.ReviewLogs.Where(r => r.DeckId == id).ToListAsync(ct);
            if (logs.Count > 0)
            {
                context.ReviewLogs.RemoveRange(logs);
            }

            context.StudyDecks.Remove(deck);
            await context.SaveChangesAsync(ct);
        }
    }

    public static async Task AddReviewLogAsync(this CurriculumDbContext context, ReviewLog log, CancellationToken ct = default)
    {
        await context.ReviewLogs.AddAsync(log, ct);
        await context.SaveChangesAsync(ct);
    }

    public static async Task<IReadOnlyList<ReviewLog>> GetReviewLogsAsync(this CurriculumDbContext context, Guid academyId, DateTime? sinceUtc = null, CancellationToken ct = default)
    {
        var deckIds = await context.StudyDecks
            .AsNoTracking()
            .Where(d => d.AcademyId == academyId)
            .Select(d => d.Id)
            .ToListAsync(ct);

        var query = context.ReviewLogs
            .AsNoTracking()
            .Where(r => deckIds.Contains(r.DeckId));

        if (sinceUtc.HasValue)
        {
            query = query.Where(r => r.ReviewedAt >= sinceUtc.Value);
        }

        return await query
            .OrderByDescending(r => r.ReviewedAt)
            .ToListAsync(ct);
    }
}
