using Mediator;

namespace GtKram.Application.Services;

internal sealed class TransactionBehavior<TMessage, TResponse> : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IBaseCommand
{
    private readonly ISqlContext _context;

    public TransactionBehavior(ISqlContext context)
    {
        _context = context;
    }

    public async ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _context.BeginTransaction(cancellationToken);

        var response = await next(message, cancellationToken);

        await transaction.Commit(cancellationToken);
        
        return response;
    }
}