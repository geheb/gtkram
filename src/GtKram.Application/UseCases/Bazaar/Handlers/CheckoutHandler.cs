using ErrorOr;
using GtKram.Application.Converter;
using GtKram.Application.Services;
using GtKram.Application.UseCases.Bazaar.Commands;
using GtKram.Application.UseCases.Bazaar.Models;
using GtKram.Application.UseCases.Bazaar.Queries;
using GtKram.Domain.Models;
using GtKram.Domain.Repositories;
using Mediator;

namespace GtKram.Application.UseCases.Bazaar.Handlers;

internal sealed class CheckoutHandler :
    IQueryHandler<GetEventWithCheckoutTotalsQuery, EventWithCheckoutTotals[]>,
    IQueryHandler<GetCheckoutWithTotalsAndEventQuery, ErrorOr<CheckoutWithTotalsAndEvent>>,
    IQueryHandler<GetArticlesWithCheckoutAndEventQuery, ErrorOr<ArticlesWithCheckoutAndEvent>>,
    IQueryHandler<FindCheckoutTotalQuery, ErrorOr<CheckoutTotal>>,
    IQueryHandler<FindCheckoutTotalByUserQuery, ErrorOr<CheckoutTotal>>,
    IQueryHandler<GetEventWithCheckoutCountByUserQuery, EventWithCheckoutCount[]>,
    IQueryHandler<GetCheckoutWithTotalsAndEventByUserQuery, ErrorOr<CheckoutWithTotalsAndEvent>>,
    IQueryHandler<GetArticlesWithCheckoutAndEventByUserQuery, ErrorOr<ArticlesWithCheckoutAndEvent>>,
    IQueryHandler<FindEventByCheckoutQuery, ErrorOr<Event>>,
    ICommandHandler<DeleteCheckoutArticleCommand, ErrorOr<Success>>,
    ICommandHandler<DeleteCheckoutArticleByUserCommand, ErrorOr<Success>>,
    ICommandHandler<CancelCheckoutCommand, ErrorOr<Success>>,
    ICommandHandler<CancelCheckoutByUserCommand, ErrorOr<Success>>,
    ICommandHandler<CompleteCheckoutCommand, ErrorOr<Success>>,
    ICommandHandler<CompleteCheckoutByUserCommand, ErrorOr<Success>>,
    ICommandHandler<CreateCheckoutByUserCommand, ErrorOr<Guid>>,
    ICommandHandler<CreateCheckoutArticleByUserCommand, ErrorOr<Success>>,
    ICommandHandler<CreateCheckoutArticleManuallyByUserCommand, ErrorOr<Success>>
{
    private readonly TimeProvider _timeProvider;
    private readonly ICurrentUser _currentUser;
    private readonly IUsers _users;
    private readonly IEvents _events;
    private readonly ISellers _sellers;
    private readonly ICheckouts _checkouts;
    private readonly ISellerRegistrations _sellerRegistrations;
    private readonly IArticles _articles;

    public CheckoutHandler(
        TimeProvider timeProvider,
        ICurrentUser currentUser,
        IUsers users,
        IEvents events,
        ISellers sellers,
        ICheckouts checkouts,
        ISellerRegistrations sellerRegistrations,
        IArticles articles)
    {
        _timeProvider = timeProvider;
        _currentUser = currentUser;
        _users = users;
        _events = events;
        _sellers = sellers;
        _checkouts = checkouts;
        _sellerRegistrations = sellerRegistrations;
        _articles = articles;
    }

    public async ValueTask<ErrorOr<CheckoutWithTotalsAndEvent>> Handle(GetCheckoutWithTotalsAndEventQuery query, CancellationToken cancellationToken)
    {
        var @event = await _events.Find(query.EventId, cancellationToken);
        if (@event.IsError)
        {
            return @event.Errors;
        }

        var checkouts = await _checkouts.GetByEventId(query.EventId, cancellationToken);
        if (checkouts.Length == 0)
        {
            return new CheckoutWithTotalsAndEvent([], @event.Value);
        }

        Dictionary<Guid, string> usersNameById;
        {
            var users = await _users.GetAll(cancellationToken);
            usersNameById = users.ToDictionary(u => u.Id, u => u.Name);
        }

        var result = new List<CheckoutWithTotals>(checkouts.Length);

        foreach (var checkout in checkouts)
        {
            var articleCount = checkout.ArticleIds.Count;

            result.Add(new(checkout, usersNameById[checkout.IdentityId], articleCount, checkout.Total));
        }

        return new CheckoutWithTotalsAndEvent([.. result.OrderByDescending(r => r.Checkout.Created)], @event.Value);
    }

    public async ValueTask<EventWithCheckoutTotals[]> Handle(GetEventWithCheckoutTotalsQuery query, CancellationToken cancellationToken)
    {
        var events = query.IncludeAll
            ? await _events.GetAll(cancellationToken)
            : await _events.GetLatest(cancellationToken);

        if (events.Length == 0)
        {
            return [];
        }

        Dictionary<Guid, Domain.Models.Checkout[]> checkoutsByEventId;
        {
            var checkouts = query.IncludeAll
                ? await _checkouts.GetAll(cancellationToken)
                : await _checkouts.GetByEventId(events.Select(e => e.Id).ToArray(), cancellationToken);

            checkoutsByEventId = checkouts.GroupBy(b => b.EventId).ToDictionary(b => b.Key, b => b.ToArray());
        }

        var result = new List<EventWithCheckoutTotals>(events.Length);
        foreach (var @event in events.OrderByDescending(e => e.Start))
        {
            var soldTotal = 0m;
            var checkoutCount = 0;
            if (checkoutsByEventId.TryGetValue(@event.Id, out var checkouts))
            {
                checkoutCount = checkouts.Length;
                soldTotal = checkouts.Where(c => c.IsCompleted).Sum(c => c.Total);
            }
            var commissionTotal = (@event.Commission / 100.0M) * soldTotal;

            result.Add(new(@event, checkoutCount, soldTotal, commissionTotal));
        }

        return [.. result];
    }

    public async ValueTask<ErrorOr<ArticlesWithCheckoutAndEvent>> Handle(GetArticlesWithCheckoutAndEventQuery query, CancellationToken cancellationToken)
    {
        var checkout = await _checkouts.Find(query.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        var @event = await _events.Find(checkout.Value.EventId, cancellationToken);
        if (@event.IsError)
        {
            return Domain.Errors.Internal.InvalidData;
        }

        if (checkout.Value.ArticleIds.Count == 0)
        {
            return new ArticlesWithCheckoutAndEvent(@event.Value, checkout.Value, []);
        }

        var articles = await _articles.GetById(checkout.Value.ArticleIds, cancellationToken);
        if (articles.Length == 0)
        {
            return Domain.Errors.Internal.InvalidData;
        }

        Dictionary<Guid, Domain.Models.Seller> sellersById;
        {
            var ids = articles.Select(s => s.SellerId).Distinct().ToArray();
            var sellers = await _sellers.GetById(ids, cancellationToken);
            sellersById = sellers.ToDictionary(s => s.Id);
        }

        var result = new List<ArticleWithCheckout>(articles.Length);
        foreach (var article in articles)
        {
            result.Add(new(
                article,
                checkout.Value,
                sellersById[article.SellerId].SellerNumber));
        }

        return new ArticlesWithCheckoutAndEvent(@event.Value, checkout.Value, [.. result.OrderBy(r => r.Article.Name)]);
    }

    public async ValueTask<ErrorOr<Success>> Handle(DeleteCheckoutArticleCommand command, CancellationToken cancellationToken)
    {
        var checkout = await _checkouts.Find(command.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        return await _checkouts.DeleteArticle(command.CheckoutId, command.ArticleId, cancellationToken);
    }

    public async ValueTask<ErrorOr<Success>> Handle(DeleteCheckoutArticleByUserCommand command, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }

        var checkout = await _checkouts.Find(command.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        if (checkout.Value.IsCompleted)
        {
            return Domain.Errors.Checkout.StatusCompleted;
        }
        if (checkout.Value.IdentityId != currentUserId.Value)
        {
            return Domain.Errors.Internal.InvalidRequest;
        }
        var @event = await _events.Find(checkout.Value.EventId, cancellationToken);
        if (@event.IsError)
        {
            return Domain.Errors.Internal.InvalidData;
        }
        var eventConverter = new EventConverter();
        if (eventConverter.IsExpired(@event.Value, _timeProvider))
        {
            return Domain.Errors.Event.Expired;
        }

        return await _checkouts.DeleteArticle(command.CheckoutId, command.ArticleId, cancellationToken);
    }

    public async ValueTask<ErrorOr<Success>> Handle(CancelCheckoutCommand command, CancellationToken cancellationToken)
    {
        return await _checkouts.Delete(command.CheckoutId, cancellationToken);
    }

    public async ValueTask<ErrorOr<Success>> Handle(CancelCheckoutByUserCommand command, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }

        var checkout = await _checkouts.Find(command.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        if (checkout.Value.IsCompleted)
        {
            return Domain.Errors.Checkout.StatusCompleted;
        }

        if (checkout.Value.IdentityId != currentUserId.Value)
        {
            return Domain.Errors.Internal.InvalidRequest;
        }

        var @event = await _events.Find(checkout.Value.EventId, cancellationToken);
        if (@event.IsError)
        {
            return Domain.Errors.Internal.InvalidData;
        }

        var eventConverter = new EventConverter();
        if (eventConverter.IsExpired(@event.Value, _timeProvider))
        {
            return Domain.Errors.Event.Expired;
        }

        return await _checkouts.Delete(command.CheckoutId, cancellationToken);
    }

    public async ValueTask<ErrorOr<Success>> Handle(CompleteCheckoutCommand command, CancellationToken cancellationToken)
    {
        var checkout = await _checkouts.Find(command.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        if (checkout.Value.IsCompleted)
        {
            return Domain.Errors.Checkout.StatusCompleted;
        }

        if (checkout.Value.ArticleIds.Count == 0)
        {
            return Domain.Errors.Checkout.Empty;
        }

        var result = await _checkouts.SetCompleted(command.CheckoutId, cancellationToken);
        return result.IsError ? Domain.Errors.Checkout.CompleteFailed : Result.Success;
    }

    public async ValueTask<ErrorOr<Success>> Handle(CompleteCheckoutByUserCommand command, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }

        var checkout = await _checkouts.Find(command.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        if (checkout.Value.IsCompleted)
        {
            return Domain.Errors.Checkout.StatusCompleted;
        }

        if (checkout.Value.IdentityId != currentUserId.Value)
        {
            return Domain.Errors.Internal.InvalidRequest;
        }

        if (checkout.Value.ArticleIds.Count == 0)
        {
            return Domain.Errors.Checkout.Empty;
        }

        var result = await _checkouts.SetCompleted(command.CheckoutId, cancellationToken);
        return result.IsError ? Domain.Errors.Checkout.CompleteFailed : Result.Success;
    }

    public async ValueTask<ErrorOr<CheckoutTotal>> Handle(FindCheckoutTotalQuery query, CancellationToken cancellationToken)
    {
        var checkout = await _checkouts.Find(query.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        if (checkout.Value.ArticleIds.Count == 0)
        {
            return new CheckoutTotal(0, 0);
        }

        return new CheckoutTotal(checkout.Value.ArticleIds.Count, checkout.Value.Total);
    }

    public async ValueTask<ErrorOr<CheckoutTotal>> Handle(FindCheckoutTotalByUserQuery query, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }

        var checkout = await _checkouts.Find(query.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        if (checkout.Value.IdentityId != currentUserId.Value)
        {
            return Domain.Errors.Checkout.NotFound;
        }

        if (checkout.Value.ArticleIds.Count == 0)
        {
            return new CheckoutTotal(0, 0);
        }

        return new CheckoutTotal(checkout.Value.ArticleIds.Count, checkout.Value.Total);
    }

    public async ValueTask<EventWithCheckoutCount[]> Handle(GetEventWithCheckoutCountByUserQuery query, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return [];
        }

        var sellers = query.IncludeAll
            ? await _sellers.GetByIdentityId(currentUserId.Value, cancellationToken)
            : await _sellers.GetLatestByIdentityId(currentUserId.Value, cancellationToken);

        sellers = sellers.Where(s => s.CanCheckout).ToArray();
        if (sellers.Length == 0)
        {
            return [];
        }

        var ids = sellers.Select(s => s.Id).ToArray();
        {
            var registrations = await _sellerRegistrations.GetBySellerId(ids, cancellationToken);
            var registrationsBySellerId = new HashSet<Guid>(registrations.Where(r => r.IsAccepted == true).Select(r => r.SellerId!.Value));
            sellers = sellers.Where(s => registrationsBySellerId.Contains(s.Id)).ToArray();
        }

        if (sellers.Length == 0)
        {
            return [];
        }

        ids = sellers.Select(s => s.EventId).ToArray();
        var events = await _events.GetById(ids, cancellationToken);

        Dictionary<Guid, int> checkoutsByEventId;
        {
            var userCheckouts = await _checkouts.GetByEventIdAndUserId(ids, currentUserId.Value, cancellationToken);
            checkoutsByEventId = userCheckouts.GroupBy(a => a.EventId).ToDictionary(a => a.Key, a => a.Count());
        }

        var result = new List<EventWithCheckoutCount>(events.Length);
        foreach (var @event in events.OrderByDescending(e => e.Start))
        {
            if (!checkoutsByEventId.TryGetValue(@event.Id, out var count))
            {
                count = 0;
            }
            result.Add(new(@event, count));
        }

        return [.. result];
    }

    public async ValueTask<ErrorOr<CheckoutWithTotalsAndEvent>> Handle(GetCheckoutWithTotalsAndEventByUserQuery query, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }

        var @event = await _events.Find(query.EventId, cancellationToken);
        if (@event.IsError)
        {
            return @event.Errors;
        }

        var checkouts = await _checkouts.GetByEventIdAndUserId(query.EventId, currentUserId.Value, cancellationToken);
        if (checkouts.Length == 0)
        {
            return new CheckoutWithTotalsAndEvent([], @event.Value);
        }

        var user = await _users.FindById(currentUserId.Value, cancellationToken);
        if (user.IsError)
        {
            return user.Errors;
        }

        var result = new List<CheckoutWithTotals>(checkouts.Length);

        foreach (var checkout in checkouts)
        {
            var articleCount = checkout.ArticleIds.Count;
            result.Add(new(checkout, user.Value.Name, articleCount, checkout.Total));
        }

        return new CheckoutWithTotalsAndEvent([.. result.OrderByDescending(r => r.Checkout.Created)], @event.Value);
    }

    public async ValueTask<ErrorOr<Guid>> Handle(CreateCheckoutByUserCommand command, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }

        var seller = await _sellers.FindByIdentityIdAndEventId(currentUserId.Value, command.EventId, cancellationToken);
        if (seller.IsError)
        {
            return seller.Errors;
        }

        var user = await _users.FindById(currentUserId.Value, cancellationToken);
        if (user.IsError)
        {
            return Domain.Errors.Internal.InvalidData;
        }

        var isManager = user.Value.Roles.Any(r => r == UserRoleType.Manager || r == UserRoleType.Administrator);
        if (!isManager)
        {
            if (!seller.Value.CanCheckout)
            {
                return Domain.Errors.Seller.CheckoutNotAllowed;
            }

            var @event = await _events.Find(command.EventId, cancellationToken);
            if (@event.IsError)
            {
                return Domain.Errors.Internal.InvalidData;
            }

            var eventConverter = new EventConverter();
            if (eventConverter.IsExpired(@event.Value, _timeProvider))
            {
                return Domain.Errors.Event.Expired;
            }
        }

        return await _checkouts.Create(command.EventId, currentUserId.Value, cancellationToken);
    }

    public async ValueTask<ErrorOr<ArticlesWithCheckoutAndEvent>> Handle(GetArticlesWithCheckoutAndEventByUserQuery query, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }

        var checkout = await _checkouts.Find(query.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        if (checkout.Value.IdentityId != currentUserId.Value)
        {
            return Domain.Errors.Checkout.NotFound;
        }

        var @event = await _events.Find(checkout.Value.EventId, cancellationToken);
        if (@event.IsError)
        {
            return Domain.Errors.Internal.InvalidData;
        }

        if (checkout.Value.ArticleIds.Count == 0)
        {
            return new ArticlesWithCheckoutAndEvent(@event.Value, checkout.Value, []);
        }

        var articles = await _articles.GetById([.. checkout.Value.ArticleIds], cancellationToken);
        if (articles.Length == 0)
        {
            return Domain.Errors.Internal.InvalidData;
        }

        Dictionary<Guid, Domain.Models.Seller> sellersById;
        {
            var ids = articles.Select(s => s.SellerId).Distinct().ToArray();
            var sellers = await _sellers.GetById(ids, cancellationToken);
            sellersById = sellers.ToDictionary(s => s.Id);
        }

        var result = new List<ArticleWithCheckout>(articles.Length);
        foreach (var article in articles)
        {
            result.Add(new(
                article,
                checkout.Value,
                sellersById[article.SellerId].SellerNumber));
        }

        return new ArticlesWithCheckoutAndEvent(@event.Value, checkout.Value, [.. result.OrderBy(r => r.Article.Name)]);

    }

    public async ValueTask<ErrorOr<Success>> Handle(CreateCheckoutArticleByUserCommand command, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }

        var checkout = await _checkouts.Find(command.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        if (checkout.Value.IdentityId != currentUserId.Value)
        {
            return Domain.Errors.Internal.InvalidRequest;
        }

        if (checkout.Value.IsCompleted)
        {
            return Domain.Errors.Checkout.StatusCompleted;
        }

        var article = await _articles.Find(command.SellerArticleId, cancellationToken);
        if (article.IsError)
        {
            return article.Errors;
        }

        var seller = await _sellers.Find(article.Value.SellerId, cancellationToken);
        if (seller.IsError)
        {
            return Domain.Errors.Internal.InvalidData;
        }

        if (seller.Value.EventId != checkout.Value.EventId)
        {
            return Domain.Errors.Checkout.WrongEvent;
        }

        var result = await _checkouts.AddArticle(checkout.Value.Id, command.SellerArticleId, checkout.Value.EventId, cancellationToken);
        return result.IsError ? Domain.Errors.Checkout.AlreadyBooked : Result.Success;
    }

    public async ValueTask<ErrorOr<Event>> Handle(FindEventByCheckoutQuery query, CancellationToken cancellationToken)
    {
        var checkout = await _checkouts.Find(query.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        return await _events.Find(checkout.Value.EventId, cancellationToken);
    }

    public async ValueTask<ErrorOr<Success>> Handle(CreateCheckoutArticleManuallyByUserCommand command, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }

        var checkout = await _checkouts.Find(command.CheckoutId, cancellationToken);
        if (checkout.IsError)
        {
            return checkout.Errors;
        }

        if (checkout.Value.IdentityId != currentUserId.Value)
        {
            return Domain.Errors.Internal.InvalidRequest;
        }

        if (checkout.Value.IsCompleted)
        {
            return Domain.Errors.Checkout.StatusCompleted;
        }

        var @event = await _events.Find(checkout.Value.EventId, cancellationToken);
        if (@event.IsError)
        {
            return Domain.Errors.Internal.InvalidData;
        }

        var eventConverter = new EventConverter();
        if (eventConverter.IsExpired(@event.Value, _timeProvider))
        {
            return Domain.Errors.Event.Expired;
        }

        var seller = await _sellers.FindByEventIdAndSellerNumber(checkout.Value.EventId, command.SellerNumber, cancellationToken);
        if (seller.IsError)
        {
            return seller.Errors;
        }

        var article = await _articles.FindBySellerIdAndLabelNumber(seller.Value.Id, command.LabelNumber, cancellationToken);
        if (article.IsError)
        {
            return article.Errors;
        }

        var result = await _checkouts.AddArticle(checkout.Value.Id, article.Value.Id, checkout.Value.EventId, cancellationToken);
        return result.IsError ? Domain.Errors.Checkout.AlreadyBooked : Result.Success;
    }
}
