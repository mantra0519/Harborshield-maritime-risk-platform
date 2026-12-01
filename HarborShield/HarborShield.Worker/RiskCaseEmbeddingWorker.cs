using HarborShield.Application.RiskCases;
using HarborShield.Application.RiskCases.Copilot;
using HarborShield.Domain.Copilot;
using HarborShield.Infrastructure.Messaging;
using HarborShield.Infrastructure.Persistence;
using HarborShield.Infrastructure.Persistence.Queues;
using HarborShield.Worker.Processing;
using Pgvector;

namespace HarborShield.Worker;

public sealed class RiskCaseEmbeddingWorker(
    IServiceScopeFactory scopeFactory,
    WorkSignal signal,
    ILogger<RiskCaseEmbeddingWorker> logger) : QueueWorker(scopeFactory, signal, logger)
{
    private const int BatchSize = 10;

    protected override string Channel => WorkChannels.RiskCases;

    protected override async Task<int> ProcessBatchAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<HarborShieldDbContext>();
        var embeddings = services.GetRequiredService<IEmbeddingService>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var claimed = await db.ClaimUnembeddedRiskCasesAsync(BatchSize, cancellationToken);
        foreach (var riskCase in claimed)
        {
            var vector = await embeddings.EmbedAsync(RiskCaseText.ForEmbedding(riskCase), cancellationToken);
            db.RiskCaseEmbeddings.Add(RiskCaseEmbedding.Create(riskCase.Id, new Vector(vector)));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return claimed.Count;
    }
}
