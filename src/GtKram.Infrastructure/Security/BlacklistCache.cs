using Microsoft.Extensions.Caching.Memory;
using System.Net;

namespace GtKram.Infrastructure.Security;

public sealed class BlacklistCache
{
    private static readonly string _prefix = Guid.NewGuid().ToString("N")[..8];
    private static readonly TimeSpan _window = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _expiry = TimeSpan.FromHours(1);

    private readonly IMemoryCache _cache;
    private readonly TimeProvider _timeProvider;

    public readonly record struct Item(string Key, uint Count, DateTimeOffset LastCall, DateTimeOffset WindowStart)
    {
        public bool IsSuspicious => Count >= 30 && LastCall - WindowStart <= _window;
    }

    public BlacklistCache(IMemoryCache cache, TimeProvider timeProvider)
    {
        _cache = cache;
        _timeProvider = timeProvider;
    }

    public Item? Get(IPAddress address) =>
        _cache.TryGetValue<Item>(CreateKey(address), out var item)
        ? item
        : null;

    public void Update(IPAddress address, bool isListed)
    {
        var key = CreateKey(address);
        var now = _timeProvider.GetUtcNow();
        if (!_cache.TryGetValue<Item>(key, out var item) || now - item.WindowStart > _window)
        {
            item = new Item(key, isListed ? 4u : 1u, now, now);
            _cache.Set(item.Key, item, now.Add(_expiry));
            return;
        }

        item = item with
        {
            Count = item.Count + (isListed ? 4u : 1u),
            LastCall = now
        };
        _cache.Set(item.Key, item, now.Add(_expiry));
    }

    private static string CreateKey(IPAddress address) =>
        _prefix + PartitionKey.Create(address);
}
