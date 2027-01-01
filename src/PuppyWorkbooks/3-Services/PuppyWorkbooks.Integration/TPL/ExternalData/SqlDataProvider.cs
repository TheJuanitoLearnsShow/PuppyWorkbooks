using System.Data.Common;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

public sealed class SqlDataProvider : ExternalDataProvider
{
    public SqlDataProvider(DbConnection connection, string tableName = "", string? query = null,
        SqlCommandType commandType = SqlCommandType.Text, IReadOnlyList<SqlParameterOption>? parameters = null)
        : base(new SqlProvider(connection, tableName, query, commandType, parameters))
    {
    }
}