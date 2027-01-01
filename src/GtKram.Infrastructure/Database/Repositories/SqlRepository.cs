using Dapper;
using GtKram.Application.Services;
using GtKram.Infrastructure.Database.Models;
using System.Text;
using System.Text.Json;

namespace GtKram.Infrastructure.Database.Repositories;

internal sealed class SqlRepository<TEntity, TValue> : ISqlRepository<TEntity, TValue>
    where TEntity : JsonEntity<TValue>
    where TValue : new()
{
    private const string _setVersionUpdatedDataFields = $"""
        "{nameof(JsonEntity<>.Version)}" = "{nameof(JsonEntity<>.Version)}" + 1,
        "{nameof(JsonEntity<>.Updated)}" = @_{nameof(JsonEntity<>.Updated)},
        "{nameof(JsonEntity<>.Data)}" = @_{ nameof(JsonEntity<>.Data)}
        """;

    private const string _setVersionUpdatedFields = $"""
        "{nameof(JsonEntity<>.Version)}" = "{nameof(JsonEntity<>.Version)}" + 1,
        "{nameof(JsonEntity<>.Updated)}" = @_{nameof(JsonEntity<>.Updated)}
        """;

    private const string _insertFields = $"""
        "{nameof(JsonEntity<>.Id)}",
        "{nameof(JsonEntity<>.Created)}",
        "{nameof(JsonEntity<>.Data)}"
        """;

    private const string _insertParams = $"""
        @_{nameof(JsonEntity<>.Id)},
        @_{nameof(JsonEntity<>.Created)},
        @_{nameof(JsonEntity<>.Data)}
        """;

    private const string _insertParamsWithoutData = $"""
        @_{nameof(JsonEntity<>.Id)},
        @_{nameof(JsonEntity<>.Created)}
        """;

    private readonly TimeProvider _timeProvider;
    private readonly ISqlContext _dbContext;
    private readonly string _table;

    public SqlRepository(
        EntityTable<TEntity, TValue> table,
        TimeProvider timeProvider,
        ISqlContext dbContext)
    {
        _table = table.Name;
        _timeProvider = timeProvider;
        _dbContext = dbContext;
    }

    public async Task<Guid> Insert(TEntity entity, CancellationToken cancellationToken)
    {
        using var data = JsonSerializer.SerializeToDocument(entity.Value);

        var id = entity.Id == default ? Guid.CreateVersion7() : entity.Id;

        var values = new Dictionary<string, object?>
        {
            [$"@_{nameof(JsonEntity<>.Id)}"] = id,
            [$"@_{nameof(JsonEntity<>.Created)}"] = entity.Created == default ? _timeProvider.GetUtcNow() : entity.Created,
            [$"@_{nameof(JsonEntity<>.Data)}"] = data
        };

        var query = BuildInsertTableQuery();

        var connection = await _dbContext.GetConnection(cancellationToken);
        await connection.ExecuteAsync(query, values, _dbContext.Transaction);

        return id;
    }

    public async Task<object?> ExecuteScalar(
        TEntity entity, 
        string sql, 
        Dictionary<string, object?> values,
        CancellationToken cancellationToken)
    {
        using var data = JsonSerializer.SerializeToDocument(entity.Value);

        var query = BuildQuery(sql)!;

        values[$"@_{nameof(JsonEntity<>.Id)}"] = entity.Id == default ? Guid.CreateVersion7() : entity.Id;
        if (entity.Created == default)
        {
            values[$"@_{nameof(JsonEntity<>.Created)}"] = _timeProvider.GetUtcNow();
        }
        else
        {
            values[$"@_{nameof(JsonEntity<>.Updated)}"] = _timeProvider.GetUtcNow();
        }
        values[$"@_{nameof(JsonEntity<>.Data)}"] = data;

        var connection = await _dbContext.GetConnection(cancellationToken);
        var result = await connection.ExecuteScalarAsync(query, values, _dbContext.Transaction);

        return result;
    }

    public async Task<object?> ExecuteScalar(
        string sql,
        Dictionary<string, object?> values,
        CancellationToken cancellationToken)
    {
        values[$"@_{nameof(JsonEntity<>.Updated)}"] = _timeProvider.GetUtcNow();

        var query = BuildQuery(sql)!;

        var connection = await _dbContext.GetConnection(cancellationToken);
        var result = await connection.ExecuteScalarAsync(query, values, _dbContext.Transaction);

        return result;
    }

    public async Task<int> Delete(Guid id, CancellationToken cancellationToken)
    {
        var connection = await _dbContext.GetConnection(cancellationToken);

        var query = $"""DELETE FROM {_table} WHERE "{nameof(JsonEntity<>.Id)}"=@id""";

        return await connection.ExecuteAsync(query, new { id }, _dbContext.Transaction);
    }

    public async Task<TEntity?> SelectOne(Guid id, CancellationToken cancellationToken)
    {
        var connection = await _dbContext.GetConnection(cancellationToken);

        var query = BuildSelectTableQuery(0, $""" "{nameof(JsonEntity<>.Id)}"=@id """, null);
        var entity = await connection.QueryFirstOrDefaultAsync<TEntity>(query, new { id }, _dbContext.Transaction);

        return entity is null ? null : Deserialize(entity);
    }

    public async Task<TEntity[]> SelectMany(ICollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0) throw new ArgumentException(nameof(ids));

        var connection = await _dbContext.GetConnection(cancellationToken);
        var result = new List<TEntity>(ids.Count);

        var query = BuildSelectTableQuery(0, $""" ("{nameof(JsonEntity<>.Id)}")::uuid = ANY(@ids) """, null);

        foreach (var chunk in ids.Chunk(100))
        {
            var entities = await connection.QueryAsync<TEntity>(query, new { ids = chunk }, _dbContext.Transaction);
            result.AddRange(entities.Select(Deserialize));
        }

        return [.. result];
    }

    public async Task<TEntity[]> SelectAll(CancellationToken cancellationToken)
    {
        var connection = await _dbContext.GetConnection(cancellationToken);

        var query = BuildSelectTableQuery(0, null, null);
        var entities = await connection.QueryAsync<TEntity>(query, _dbContext.Transaction);

        return [.. entities.Select(Deserialize)];
    }

    public async Task<TEntity[]> SelectBy(
        int limit,
        string? whereCondition,
        object? whereValues,
        string? orderBy,
        CancellationToken cancellationToken)
    {
        var connection = await _dbContext.GetConnection(cancellationToken);

        var query = BuildSelectTableQuery(limit, BuildQuery(whereCondition), BuildQuery(orderBy));

        var entities = await connection.QueryAsync<TEntity>(query, whereValues, _dbContext.Transaction);
        return [.. entities.Select(Deserialize)];
    }

    public async Task<TEntity[]> Select(
        string sql,
        object? values,
        CancellationToken cancellationToken)
    {
        var connection = await _dbContext.GetConnection(cancellationToken);

        var query = BuildQuery(sql)!;

        var entities = await connection.QueryAsync<TEntity>(query, values, _dbContext.Transaction);
        return [.. entities.Select(Deserialize)];
    }

    public async Task<T[]> Query<T>(string sql, object? values, CancellationToken cancellationToken)
    {
        var connection = await _dbContext.GetConnection(cancellationToken);

        var query = BuildQuery(sql)!;

        var result = await connection.QueryAsync<T>(query, values, _dbContext.Transaction);
        return [.. result];
    }

    public async Task<bool> Update(TEntity entity, CancellationToken cancellationToken)
    {
        var connection = await _dbContext.GetConnection(cancellationToken);

        using var data = JsonSerializer.SerializeToDocument(entity.Value);

        var values = new Dictionary<string, object?>
        {
            [$"@_{nameof(JsonEntity<>.Id)}"] = entity.Id,
            [$"@_{nameof(JsonEntity<>.Updated)}"] = _timeProvider.GetUtcNow(),
            [$"@_{nameof(JsonEntity<>.Data)}"] = data
        };

        var query = BuildUpdateTableQuery();

        var affectedRows = await connection.ExecuteAsync(query, values, _dbContext.Transaction);
        if (affectedRows == 0)
        {
            return false;
        }

        return true;
    }

    public async Task<int> CountBy(
        string whereCondition,
        object? whereValues,
        CancellationToken cancellationToken)
    {
        var connection = await _dbContext.GetConnection(cancellationToken);

        var sql = BuildCountTableQuery(BuildQuery(whereCondition));

        return await connection.ExecuteScalarAsync<int?>(sql, whereValues, _dbContext.Transaction) ?? default;
    }

    private string? BuildQuery(string? sql) =>
        sql?
        .Replace("$table", _table)
        .Replace("$id_field", $"\"{nameof(JsonEntity<>.Id)}\"")
        .Replace("$id_param", $"@_{nameof(JsonEntity<>.Id)}")
        .Replace("$insert_fields", _insertFields)
        .Replace("$insert_table_query", BuildInsertTableQuery())
        .Replace("$update_table_query", BuildUpdateTableQuery())
        .Replace("$created_field", $"\"{nameof(JsonEntity<>.Created)}\"")
        .Replace("$created_param", $"@_{nameof(JsonEntity<>.Created)}")
        .Replace("$version_field", $"\"{nameof(JsonEntity<>.Version)}\"")
        .Replace("$updated_field", $"\"{nameof(JsonEntity<>.Updated)}\"")
        .Replace("$updated_param", $"@_{nameof(JsonEntity<>.Updated)}")
        .Replace("$data_field", $"\"{nameof(JsonEntity<>.Data)}\"")
        .Replace("$data_param", $"@_{nameof(JsonEntity<>.Data)}")
        .Replace("$insert_params_without_data", _insertParamsWithoutData)
        .Replace("$insert_params", _insertParams)
        .Replace("$set_version_updated", _setVersionUpdatedFields);

    private static TEntity Deserialize(TEntity entity)
    {
        if (!string.IsNullOrWhiteSpace(entity.Data))
        {
            entity.Value = JsonSerializer.Deserialize<TValue>(entity.Data)!;
            entity.Data = null;
        }
        return entity;
    }

    private string BuildInsertTableQuery() =>
        $"""
        INSERT INTO {_table} (
            {_insertFields}
        ) 
        VALUES (
            {_insertParams}
        );
        """;

    private string BuildUpdateTableQuery()
    {
        const string where = $""" 
            "{nameof(JsonEntity<>.Id)}" = @_{nameof(JsonEntity<>.Id)}
            """;

        return $"UPDATE {_table} SET {_setVersionUpdatedDataFields} WHERE {where};";
    }

    private string BuildSelectTableQuery(int limit, string? where, string? order)
    {
        var query = new StringBuilder($"SELECT * FROM {_table}");
        if (where is not null)
        {
            query.Append($" WHERE {where}");
        }

        if (order is not null)
        {
            query.Append($" ORDER BY {order}");
        }

        if (limit > 0)
        {
            query.Append($" LIMIT {limit}");
        }

        return query.ToString();
    }

    private string BuildCountTableQuery(string? where)
    {
        if (where is null)
        {
            return $"SELECT COUNT(*) FROM {_table};";
        }

        return $"SELECT COUNT(*) FROM {_table} WHERE {where};";
    }
}