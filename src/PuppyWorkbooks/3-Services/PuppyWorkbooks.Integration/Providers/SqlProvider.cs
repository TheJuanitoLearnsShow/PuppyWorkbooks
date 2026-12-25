using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Providers;

public sealed class SqlProvider : IExternalDataStep
{
    private readonly DbConnection _connection;
    private readonly string _tableName;
    private readonly string? _query;
    private readonly SqlCommandType _commandType;
    private readonly IReadOnlyList<SqlParameterOption> _parameters;

    public SqlProvider(DbConnection connection, string tableName = "", string? query = null,
        SqlCommandType commandType = SqlCommandType.Text, IReadOnlyList<SqlParameterOption>? parameters = null)
    {
        _connection = connection;
        _tableName = tableName;
        _query = query;
        _commandType = commandType;
        _parameters = parameters ?? [];
    }

    public string ConnectionString => _connection.ConnectionString;

    public async IAsyncEnumerable<IntegrationRecord> IngestRowAsync(IntegrationRecord? input = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (_commandType == SqlCommandType.StoredProcedure && string.IsNullOrWhiteSpace(_query))
            throw new InvalidOperationException("SQL stored procedure requires a procedure name in Query.");

        if (string.IsNullOrWhiteSpace(_query) && string.IsNullOrWhiteSpace(_tableName))
            throw new InvalidOperationException("SQL provider requires either Query or TableName.");

        if (_connection.State != ConnectionState.Open)
            await _connection.OpenAsync(cancellationToken);

        await using var command = _connection.CreateCommand();
        var names = input?.Values.Keys.ToArray() ?? [];
        var generatedInsert = string.IsNullOrWhiteSpace(_query);
        command.CommandText = generatedInsert
            ? $"INSERT INTO {Quote(_tableName)} ({string.Join(",", names.Select(Quote))}) VALUES ({string.Join(",", names.Select((_, index) => "@p" + index))})"
            : _query;
        command.CommandType = _commandType == SqlCommandType.StoredProcedure
            ? CommandType.StoredProcedure
            : CommandType.Text;

        if (generatedInsert)
        {
            for (var index = 0; index < names.Length; index++)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@p" + index;
                parameter.Value = input!.Values[names[index]] ?? DBNull.Value;
                command.Parameters.Add(parameter);
            }
        }
        else if (_commandType == SqlCommandType.Text && input is not null)
        {
            var configuredNames = _parameters.Select(parameter => parameter.Name.StartsWith('@')
                ? parameter.Name
                : "@" + parameter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in input.Values)
            {
                var parameterName = "@" + name;
                if (configuredNames.Contains(parameterName)) continue;
                var parameter = command.CreateParameter();
                parameter.ParameterName = parameterName;
                parameter.Value = value ?? DBNull.Value;
                command.Parameters.Add(parameter);
            }
        }

        SqlParameterBinder.AddParameters(command, _parameters, input);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (reader.FieldCount > 0)
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (var index = 0; index < reader.FieldCount; index++)
                    values[reader.GetName(index)] = await reader.IsDBNullAsync(index, cancellationToken)
                        ? null
                        : reader.GetValue(index);
                OutputStatusStorage.Set(this, OutputStatus.Success("SQL command returned a row", 1));
                yield return new IntegrationRecord(values);
            }

            yield break;
        }

        var affectedRows = Math.Max(0, reader.RecordsAffected);
        OutputStatusStorage.Set(this, OutputStatus.Success("SQL command completed", affectedRows));
        if (input is not null)
            yield return input;
    }

    private static string Quote(string value) => "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}