using ClinicDTO;
using Microsoft.Data.SqlClient;
using System.Data;

namespace ClinicDataAccess
{
    /// <summary>
    /// Stores the clinic's SMTP settings in the single-row dbo.EmailSettings
    /// table (always ID = 1). Every database call uses a stored procedure
    /// created by DataBase/EmailSettings.sql:
    ///   dbo.Ensure_EmailSettingsTable, dbo.Get_EmailSettings, dbo.Save_EmailSettings
    /// </summary>
    public static class clsEmailSettingsDataAccess
    {
        // The settings table holds exactly one row, so it always uses this ID.
        private const int RowID = 1;

        /// <summary>
        /// Creates the dbo.EmailSettings table when it is missing.
        /// We keep this "create on first use" step (now inside the
        /// dbo.Ensure_EmailSettingsTable stored procedure) so the feature
        /// keeps working on an existing database even if the administrator
        /// forgets to run DataBase/EmailSettings.sql first. The SQL script
        /// is still the main way to create the table for a new deployment.
        /// </summary>
        private static void EnsureTable(SqlConnection connection)
        {
            using SqlCommand cmd = new SqlCommand("dbo.Ensure_EmailSettingsTable", connection);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.ExecuteNonQuery();
        }

        public static EmailSettingsDTO? Get()
        {
            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            con.Open();
            EnsureTable(con);

            using SqlCommand cmd = new SqlCommand("dbo.Get_EmailSettings", con);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add("@ID", SqlDbType.Int).Value = RowID;

            using SqlDataReader reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            return new EmailSettingsDTO
            {
                Host = Convert.ToString(reader["Host"]) ?? string.Empty,
                Port = Convert.ToInt32(reader["Port"]),
                EnableSsl = Convert.ToBoolean(reader["EnableSsl"]),
                UserName = Convert.ToString(reader["UserName"]) ?? string.Empty,
                PasswordEncrypted = Convert.ToString(reader["PasswordEncrypted"]) ?? string.Empty,
                FromEmail = Convert.ToString(reader["FromEmail"]) ?? string.Empty,
                FromName = Convert.ToString(reader["FromName"]) ?? string.Empty
            };
        }

        public static bool Save(EmailSettingsDTO dto)
        {
            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            con.Open();
            EnsureTable(con);

            using SqlCommand cmd = new SqlCommand("dbo.Save_EmailSettings", con);
            cmd.CommandType = CommandType.StoredProcedure;

            cmd.Parameters.Add("@ID", SqlDbType.Int).Value = RowID;
            cmd.Parameters.Add("@Host", SqlDbType.NVarChar, 255).Value = dto.Host ?? string.Empty;
            cmd.Parameters.Add("@Port", SqlDbType.Int).Value = dto.Port;
            cmd.Parameters.Add("@EnableSsl", SqlDbType.Bit).Value = dto.EnableSsl;
            cmd.Parameters.Add("@UserName", SqlDbType.NVarChar, 255).Value = dto.UserName ?? string.Empty;
            cmd.Parameters.Add("@PasswordEncrypted", SqlDbType.NVarChar, -1).Value = dto.PasswordEncrypted ?? string.Empty;
            cmd.Parameters.Add("@FromEmail", SqlDbType.NVarChar, 255).Value = dto.FromEmail ?? string.Empty;
            cmd.Parameters.Add("@FromName", SqlDbType.NVarChar, 150).Value = dto.FromName ?? string.Empty;

            // dbo.Save_EmailSettings does not use SET NOCOUNT ON, so the
            // affected row count (1) comes back here and means "saved".
            return cmd.ExecuteNonQuery() > 0;
        }
    }
}
