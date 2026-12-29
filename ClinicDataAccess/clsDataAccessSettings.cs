namespace ClinicDataAccess
{
    /// <summary>
    /// Shared settings for every data-access class.
    /// Program.cs fills ConnectionString at startup from configuration
    /// (ConnectionStrings:DefaultConnection / ConnectionStrings__DefaultConnection),
    /// so the SQL connection string is never hardcoded in source code.
    /// </summary>
    public class clsDataAccessSettings
    {
        /// <summary>
        /// SQL Server connection string used by all clsXxxDataAccess classes.
        /// Set once in Program.cs before the application starts handling requests.
        /// </summary>
        public static string ConnectionString { get; set; } = string.Empty;
    }
}
