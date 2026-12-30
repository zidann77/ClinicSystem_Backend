using Microsoft.Data.SqlClient;

namespace Medvero.Maintenance.Services;

/// <summary>
/// Creates SQL Server connections from the configured connection string.
/// A new connection is returned every time so callers can safely use
/// "await using" and SQL connection pooling still works as usual.
/// </summary>
public sealed class SqlConnectionFactory
{
    private readonly string _connectionString;

    public SqlConnectionFactory(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("Connection string cannot be empty.", nameof(connectionString));
        }

        _connectionString = connectionString;
    }

    public SqlConnection CreateConnection()
    {
        return new SqlConnection(_connectionString);
    }
}
