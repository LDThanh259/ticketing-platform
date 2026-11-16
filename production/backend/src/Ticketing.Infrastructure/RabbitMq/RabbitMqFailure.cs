using RabbitMQ.Client.Exceptions;

namespace Ticketing.Infrastructure.RabbitMq;

public static class RabbitMqFailure
{
    public static bool IsPermanent(Exception exception) => exception switch
    {
        AuthenticationFailureException or PossibleAuthenticationFailureException or ArgumentException or InvalidOperationException => true,
        OperationInterruptedException interrupted when interrupted.ShutdownReason?.ReplyCode is 403 or 404 or 405 or 406 or 530 => true,
        AggregateException aggregate => aggregate.InnerExceptions.Any(IsPermanent),
        _ => exception.InnerException is { } inner && IsPermanent(inner)
    };
}
