using GtKram.Infrastructure.Database.Models;
using System.Reflection;

namespace GtKram.Infrastructure.Database.Repositories;

internal sealed class EntityTable<TEntity, TValue>
    where TEntity : JsonEntity<TValue>
    where TValue : new()
{
    private readonly string _name;
    
    public string Name => _name;

    public EntityTable()
    {
        var attribute = typeof(TEntity).GetCustomAttribute<JsonTableAttribute>()!;
        _name = $"\"{attribute.Schema}\".\"{attribute.Name}\"";
    }
}
