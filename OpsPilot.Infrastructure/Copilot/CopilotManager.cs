using System.Diagnostics;
using OpsPilot.Application.Security;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OpsPilot.Application.Common;
using OpsPilot.Application.DTOs.Copilot;
using OpsPilot.Application.DTOs.Intelligence;
using OpsPilot.Application.Exceptions;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.Copilot;
using OpsPilot.Domain.Entities;
using OpsPilot.Infrastructure.Persistence;

namespace OpsPilot.Infrastructure.Copilot;

public sealed class CopilotManager(OpsPilotDbContext db, IncidentContextReader context,
    ICopilotProvider provider, CopilotOptions options, TimeProvider clock, ILogger<CopilotManager> logger,
    ICurrentOperator current)
    : ICopilotManager
{
    private IQueryable<CopilotConversation> Owned => db.CopilotConversations.Where(c =>
        c.OwnerUserId == current.Id || (c.OwnerUserId == null && current.IsAdministrator));

    private static ConversationDto Describe(CopilotConversation row) =>
        new(row.Id, row.IncidentId, DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc), row.TurnCount);

    public async Task<ConversationDto?> CreateAsync(Guid incidentId, CancellationToken token)
    {
        if (incidentId == Guid.Empty) throw new BusinessRuleException("Incident ID is required.");
        if (!await db.Incidents.AnyAsync(x => x.Id == incidentId, token)) return null;
        var conversation = new CopilotConversation { IncidentId = incidentId, OwnerUserId = current.Id };
        db.CopilotConversations.Add(conversation);
        await db.SaveChangesAsync(token);
        return Describe(conversation);
    }

    public async Task<ConversationDto?> FindAsync(Guid id, CancellationToken token)
    {
        var conversation = await Owned.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, token);
        return conversation == null ? null : Describe(conversation);
    }

    public async Task<PagedResult<TurnDto>?> HistoryAsync(Guid id, PageQuery page, CancellationToken token)
    {
        var conversation = await FindAsync(id, token);
        if (conversation == null) return null;
        var rows = await db.CopilotTurns.AsNoTracking().Where(x => x.ConversationId == id)
            .OrderBy(x => x.Sequence).Skip(page.Offset()).Take(page.PageSize).ToListAsync(token);
        return new()
        {
            PageNumber = page.PageNumber, PageSize = page.PageSize, TotalCount = conversation.TurnCount,
            Items = rows.Select(row => new TurnDto(row.Id, id, conversation.IncidentId, row.Sequence,
                row.Question, DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc),
                JsonSerializer.Deserialize<CopilotResponse>(row.AnswerJson)!)).ToList()
        };
    }

    public async Task<TurnDto?> AskAsync(Guid id, string question, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(question) || question.Length > 1000)
            throw new BusinessRuleException("Provide a question of up to 1000 characters.");
        var conversation = await Owned.SingleOrDefaultAsync(x => x.Id == id, token);
        if (conversation == null) return null;
        var recent = await db.CopilotTurns.AsNoTracking().Where(x => x.ConversationId == id)
            .OrderByDescending(x => x.Sequence).Select(x => x.Topic).Take(options.HistoryTurns).ToListAsync(token);
        var topics = recent.Select(t => Enum.TryParse<Topic>(t, out var topic) ? topic : Topic.Unknown).Reverse().ToArray();
        var intent = QuestionPolicy.Classify(question, topics.Length == 0 ? null : topics[^1]);
        var task = intent == Topic.Investigation ? CopilotTask.Troubleshooting : CopilotTask.Question;
        var evidence = await context.IncidentAsync(conversation.IncidentId, token);
        if (evidence == null) return null;
        var answer = await ExecuteAsync(evidence, task, intent, topics, token);
        var row = new CopilotTurn
        {
            ConversationId = id, Sequence = ++conversation.TurnCount, Topic = intent.ToString(),
            Question = QuestionPolicy.Paraphrase(intent), AnswerJson = JsonSerializer.Serialize(answer)
        };
        conversation.DataVersion = Guid.NewGuid();
        conversation.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        db.CopilotTurns.Add(row);
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Another turn completed. Reload the conversation."); }
        return new(row.Id, id, conversation.IncidentId, row.Sequence, row.Question, row.CreatedAt, answer);
    }

    public async Task<CopilotResponse?> GenerateAsync(Guid? incidentId, CopilotTask task, CancellationToken token)
    {
        if (task == CopilotTask.Handover)
            return await ExecuteAsync(await context.HandoverAsync(token), task, Topic.Overview, [], token);
        if (!incidentId.HasValue) return null;
        var evidence = await context.IncidentAsync(incidentId.Value, token);
        if (evidence == null) return null;
        var topic = task switch
        {
            CopilotTask.RootCause => Topic.Cause,
            CopilotTask.Troubleshooting => Topic.Investigation,
            _ => Topic.Overview
        };
        return await ExecuteAsync(evidence, task, topic, [], token);
    }

    private async Task<CopilotResponse> ExecuteAsync(CopilotContext source, CopilotTask task,
        Topic topic, Topic[] previous, CancellationToken token)
    {
        var input = PromptCatalog.Prepare(source, task, topic, previous, options);
        var watch = Stopwatch.StartNew();
        var status = "Failure";
        var attempts = 0;
        TokenUsage? usage = null;
        try
        {
            var reply = await provider.GenerateAsync(input.Prompt, token);
            token.ThrowIfCancellationRequested();
            attempts = reply.Retries;
            usage = reply.Usage;
            var metadata = new GenerationMetadata(provider.Name, provider.Model, input.Prompt.Version,
                clock.GetUtcNow().UtcDateTime, watch.ElapsedMilliseconds, attempts, usage, input.Context.Truncated);
            var rendered = BriefingRenderer.Render(input, reply.Json, metadata, options.MaxResponseBytes);
            status = "Success";
            return rendered;
        }
        catch (CopilotException ex)
        {
            status = ex.Failure.ToString();
            attempts = Math.Max(attempts, ex.Retries);
            throw;
        }
        catch (OperationCanceledException) { status = "Cancelled"; throw; }
        finally
        {
            logger.LogInformation("Copilot {Provider} {Model} {Version} {Status} in {DurationMs} ms, retries {Retries}, input {InputTokens}, output {OutputTokens}",
                provider.Name, provider.Model, input.Prompt.Version, status, watch.ElapsedMilliseconds,
                attempts, usage?.Input, usage?.Output);
        }
    }
}
