namespace Ticketing.Ticketing.Application;

public sealed class TicketIssuanceRabbitOptions
{
    public const string SectionName = "RabbitMq:TicketIssuance";

    public string Queue { get; set; } = "ticketing.ticket-issuance";
    public string RetryQueue { get; set; } = "ticketing.ticket-issuance.retry";
    public string DeadLetterQueue { get; set; } = "ticketing.ticket-issuance.dlq";
    public int Prefetch { get; set; } = 16;
    public int Concurrency { get; set; } = 4;
    public int MaxRetries { get; set; } = 5;
    public int RetryDelaySeconds { get; set; } = 10;

    public int EffectivePrefetch => Math.Clamp(Prefetch, 1, 128);
    public int EffectiveConcurrency => Math.Clamp(Concurrency, 1, EffectivePrefetch);
    public int EffectiveMaxRetries => Math.Clamp(MaxRetries, 0, 20);
    public int EffectiveRetryDelaySeconds => Math.Clamp(RetryDelaySeconds, 1, 300);
}
