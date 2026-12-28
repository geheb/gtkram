using Dapper;
using GtKram.Infrastructure.Database.Models;
using GtKram.Infrastructure.Database.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using System.Data.Common;
using System.Text.Json;

namespace GtKram.Infrastructure.Worker;

internal sealed class SqliteMigration
{
    private readonly ILookupNormalizer _lookupNormalizer;
    private readonly ISqlRepository<Identity, IdentityValues> _users;
    private readonly ISqlRepository<Event, EventValues> _events;
    private readonly ISqlRepository<Seller, SellerValues> _sellers;
    private readonly ISqlRepository<SellerRegistration, SellerRegistrationValues> _sellerRegistrations;
    private readonly ISqlRepository<Article, ArticleValues> _articles;
    private readonly ISqlRepository<Checkout, CheckoutValues> _checkouts;
    private readonly ISqlRepository<Planning, PlanningValues> _plannings;

    public SqliteMigration(
        ILookupNormalizer lookupNormalizer,
        ISqlRepository<Identity, IdentityValues> users,
        ISqlRepository<Event, EventValues> events,
        ISqlRepository<Seller, SellerValues> sellers,
        ISqlRepository<SellerRegistration, SellerRegistrationValues> sellerRegistrations,
        ISqlRepository<Article, ArticleValues> articles,
        ISqlRepository<Checkout, CheckoutValues> checkouts,
        ISqlRepository<Planning, PlanningValues> plannings)
    {
        _lookupNormalizer = lookupNormalizer;
        _users = users;
        _events = events;
        _sellers = sellers;
        _sellerRegistrations = sellerRegistrations;
        _articles = articles;
        _checkouts = checkouts;
        _plannings = plannings;
    }

    public async Task Execute(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection("Data Source=.database/gtkram.sqlite;Mode=ReadWriteCreate;Cache=Shared;Foreign Keys=True");
        await connection.OpenAsync(cancellationToken);

        await InsertIdentities(connection, cancellationToken);
        await InsertEvents(connection, cancellationToken);
        await InsertSeller(connection, cancellationToken);
        await InsertSellerRegistration(connection, cancellationToken);
        await InsertArticles(connection, cancellationToken);
        await InsertCheckouts(connection, cancellationToken);
        await InsertPlannings(connection, cancellationToken);
    }

    
    private async Task InsertCheckouts(DbConnection connection, CancellationToken cancellationToken)
    {
        var count = await _checkouts.CountBy("1=1", null, cancellationToken);
        if (count > 0)
        {
            return;
        }

        var checkouts = await connection.QueryAsync("select Id,Created,Updated,JsonProperties,JsonVersion from checkouts");
        foreach (var e in checkouts)
        {
            var id = Guid.Parse(e.Id);
            var data = JsonSerializer.Deserialize<CheckoutValues>((string)e.JsonProperties)!;

            await _checkouts.Insert(new()
            {
                Id = id,
                Created = new DateTimeOffset(DateTime.Parse(e.Created), TimeSpan.Zero),
                Updated = e.Updated == null ? null : new DateTimeOffset(DateTime.Parse(e.Updated), TimeSpan.Zero),
                Version = (int)e.JsonVersion,
                Value = data
            }, cancellationToken);
        }
    }

    private async Task InsertArticles(DbConnection connection, CancellationToken cancellationToken)
    {
        var count = await _articles.CountBy("1=1", null, cancellationToken);
        if (count > 0)
        {
            return;
        }

        var articles = await connection.QueryAsync("select Id,Created,Updated,JsonProperties,JsonVersion from articles");
        foreach (var e in articles)
        {
            var id = Guid.Parse(e.Id);
            var data = JsonSerializer.Deserialize<ArticleValues>((string)e.JsonProperties)!;

            await _articles.Insert(new()
            {
                Id = id,
                Created = new DateTimeOffset(DateTime.Parse(e.Created), TimeSpan.Zero),
                Updated = e.Updated == null ? null : new DateTimeOffset(DateTime.Parse(e.Updated), TimeSpan.Zero),
                Version = (int)e.JsonVersion,
                Value = data
            }, cancellationToken);
        }
    }


    private async Task InsertSeller(DbConnection connection, CancellationToken cancellationToken)
    {
        var count = await _sellers.CountBy("1=1", null, cancellationToken);
        if (count > 0)
        {
            return;
        }

        var sellers = await connection.QueryAsync("select Id,Created,Updated,JsonProperties,JsonVersion from sellers");
        foreach (var e in sellers)
        {
            var id = Guid.Parse(e.Id);
            var data = JsonSerializer.Deserialize<SellerValues>((string)e.JsonProperties)!;

            await _sellers.Insert(new()
            {
                Id = id,
                Created = new DateTimeOffset(DateTime.Parse(e.Created), TimeSpan.Zero),
                Updated = e.Updated == null ? null : new DateTimeOffset(DateTime.Parse(e.Updated), TimeSpan.Zero),
                Version = (int)e.JsonVersion,
                Value = data
            }, cancellationToken);
        }
    }

    private async Task InsertSellerRegistration(DbConnection connection, CancellationToken cancellationToken)
    {
        var count = await _sellerRegistrations.CountBy("1=1", null, cancellationToken);
        if (count > 0)
        {
            return;
        }

        var registrations = await connection.QueryAsync("select Id,Created,Updated,JsonProperties,JsonVersion from seller_registrations");
        foreach (var e in registrations)
        {
            var id = Guid.Parse(e.Id);
            var data = JsonSerializer.Deserialize<SellerRegistrationValues>((string)e.JsonProperties)!;
            data.NormalizedEmail = _lookupNormalizer.NormalizeEmail(data.Email);

            await _sellerRegistrations.Insert(new()
            {
                Id = id,
                Created = new DateTimeOffset(DateTime.Parse(e.Created), TimeSpan.Zero),
                Updated = e.Updated == null ? null : new DateTimeOffset(DateTime.Parse(e.Updated), TimeSpan.Zero),
                Version = (int)e.JsonVersion,
                Value = data
            }, cancellationToken);
        }
    }

    public async Task InsertEvents(DbConnection connection, CancellationToken cancellationToken)
    {
        var count = await _events.CountBy("1=1", null, cancellationToken);
        if (count > 0)
        {
            return;
        }

        var events = await connection.QueryAsync("select Id,Created,Updated,JsonProperties,JsonVersion from events");
        foreach (var e in events)
        {
            var id = Guid.Parse(e.Id);
            var data = JsonSerializer.Deserialize<EventValues>((string)e.JsonProperties)!;

            await _events.Insert(new()
            {
                Id = id,
                Created = new DateTimeOffset(DateTime.Parse(e.Created), TimeSpan.Zero),
                Updated = e.Updated == null ? null : new DateTimeOffset(DateTime.Parse(e.Updated), TimeSpan.Zero),
                Version = (int)e.JsonVersion,
                Value = data
            }, cancellationToken);
        }
    }
    

    private async Task InsertIdentities(DbConnection connection, CancellationToken cancellationToken)
    {
        var count = await _users.CountBy("1=1", null, cancellationToken);
        if (count > 0)
        {
            return;
        }

        var users = await connection.QueryAsync("select Id,Created,Updated,JsonProperties,JsonVersion from identities");
        foreach (var e in users)
        {
            var id = Guid.Parse(e.Id);
            var data = JsonSerializer.Deserialize<IdentityValues>((string)e.JsonProperties)!;
            data.NormalizedUserName = _lookupNormalizer.NormalizeName(data.UserName);
            data.NormalizedEmail = _lookupNormalizer.NormalizeEmail(data.Email);
            data.Claims.ForEach(c => c.Value = _lookupNormalizer.NormalizeName(c.Value));

            await _users.Insert(new()
            {
                Id = id,
                Created = new DateTimeOffset(DateTime.Parse(e.Created), TimeSpan.Zero),
                Updated = e.Updated == null ? null : new DateTimeOffset(DateTime.Parse(e.Updated), TimeSpan.Zero),
                Version = (int)e.JsonVersion,
                Value = data
            }, cancellationToken);
        }
    }

    private async Task InsertPlannings(DbConnection connection, CancellationToken cancellationToken)
    {
        var count = await _plannings.CountBy("1=1", null, cancellationToken);
        if (count > 0)
        {
            return;
        }

        var users = await connection.QueryAsync("select Id,Created,Updated,JsonProperties,JsonVersion from plannings");
        foreach (var e in users)
        {
            var id = Guid.Parse(e.Id);
            var data = JsonSerializer.Deserialize<PlanningValues>((string)e.JsonProperties)!;

            await _plannings.Insert(new()
            {
                Id = id,
                Created = new DateTimeOffset(DateTime.Parse(e.Created), TimeSpan.Zero),
                Updated = e.Updated == null ? null : new DateTimeOffset(DateTime.Parse(e.Updated), TimeSpan.Zero),
                Version = (int)e.JsonVersion,
                Value = data
            }, cancellationToken);
        }
    }
}
