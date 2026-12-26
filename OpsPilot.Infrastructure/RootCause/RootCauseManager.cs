using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.DTOs.RootCause;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.RootCause;
using OpsPilot.Domain.Entities;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.RootCause;

public sealed class RootCauseManager(OpsPilotDbContext db, EvidenceReader reader, RootCauseEngine engine,
    RootCauseOptions options, TimeProvider clock) : IRootCauseManager
{
    private IQueryable<RootCauseAnalysis> Snapshots => db.RootCauseAnalyses.AsNoTracking()
        .Where(a => a.AnalysisKey != null && a.AnalysisMethod == RootCauseEngine.Method);

    private static async Task<AnalysisResult?> Load(IQueryable<RootCauseAnalysis> query, CancellationToken token)
    {
        var payload = await query.Select(r => r.EvidenceJson).FirstOrDefaultAsync(token);
        return payload == null ? null : JsonSerializer.Deserialize<AnalysisResult>(payload);
    }

    public Task<AnalysisResult?> GetAsync(Guid analysisId, CancellationToken token) =>
        Load(Snapshots.Where(a => a.Id == analysisId), token);

    private IOrderedQueryable<RootCauseAnalysis> History(Guid incidentId) =>
        Snapshots.Where(a => a.IncidentId == incidentId).OrderByDescending(a => a.AnalyzedAt).ThenBy(a => a.Id);

    public Task<AnalysisResult?> LatestAsync(Guid incidentId, CancellationToken token) =>
        Load(History(incidentId), token);

    public async Task<PagedResult<AnalysisSummary>?> HistoryAsync(Guid incidentId, PageQuery page, CancellationToken token)
    {
        if (!await db.Incidents.AnyAsync(i => i.Id == incidentId, token)) return null;
        var history = History(incidentId);
        return new()
        {
            PageNumber = page.PageNumber, PageSize = page.PageSize,
            TotalCount = await history.CountAsync(token),
            Items = await history.Skip(page.Offset()).Take(page.PageSize)
                .Select(a => new AnalysisSummary(a.Id, a.IncidentId, DateTime.SpecifyKind(a.AnalyzedAt, DateTimeKind.Utc),
                    a.EvidenceCutoff.HasValue ? DateTime.SpecifyKind(a.EvidenceCutoff.Value, DateTimeKind.Utc) : null,
                    a.AnalysisMethod, a.SuspectedServiceId, a.ConfidenceScore, a.Summary)).ToListAsync(token)
        };
    }

    public async Task<(AnalysisResult Result, bool Created)?> AnalyzeAsync(
        Guid incidentId, AnalysisRequest request, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var cutoff = request.EvidenceCutoff?.UtcDateTime ?? now;
        if (cutoff > now || request.BeforeMinutes is < 1 or > 120 || request.AfterMinutes is < 1 or > 120)
            throw new BusinessRuleException("Specify a non-future cutoff and windows of 1 to 120 minutes.");

        var evidence = await reader.ReadAsync(incidentId, request, cutoff, token);
        if (evidence == null) return null;

        // Live retries with no new facts reuse the original snapshot. Explicit as-of requests
        // also include the chosen UTC cutoff, even if the underlying evidence is identical.
        var identity = new
        {
            RootCauseEngine.Version, options.Weights, request.BeforeMinutes, request.AfterMinutes,
            Cutoff = request.EvidenceCutoff?.UtcDateTime, Evidence = evidence with { Through = default }
        };
        var key = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(identity)));
        var matches = Snapshots.Where(a => a.IncidentId == incidentId && a.AnalysisKey == key);
        var previous = await Load(matches, token);
        if (previous != null) return (previous, false);

        var findings = engine.Analyze(evidence, token);
        var result = new AnalysisResult(Guid.NewGuid(), incidentId, clock.GetUtcNow().UtcDateTime, cutoff,
            RootCauseEngine.Method, RootCauseEngine.Version, evidence, findings);
        var top = findings.Candidates[0];
        var record = new RootCauseAnalysis
        {
            Id = result.AnalysisId, IncidentId = incidentId, AnalysisKey = key, EvidenceCutoff = cutoff,
            SuspectedServiceId = findings.SuspectedServiceId, AnalyzedAt = result.AnalyzedAt,
            AnalysisMethod = result.Method, Summary = findings.Summary,
            ConfidenceScore = findings.Inconclusive ? null : top.Score.Total,
            ImpactedServiceCount = findings.Inconclusive ? 0 : top.Impact.Length,
            RecommendedActions = string.Join(Environment.NewLine, findings.InvestigationSteps),
            EvidenceJson = JsonSerializer.Serialize(result)
        };
        db.RootCauseAnalyses.Add(record);
        try
        {
            await db.SaveChangesAsync(token);
            return (result, true);
        }
        catch (DbUpdateException)
        {
            // A unique index settles races across processes. Never swallow unrelated write errors.
            db.Entry(record).State = EntityState.Detached;
            var winner = await Load(matches, token);
            if (winner == null) throw;
            return (winner, false);
        }
    }
}
