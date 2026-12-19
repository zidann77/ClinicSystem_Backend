using ClinicDTO;
using Microsoft.Data.SqlClient;
using System.Data;

namespace ClinicDataAccess
{
    /// <summary>
    /// Stores the clinic's SMTP settings in a single-row table. The table is
    /// created on first use so the feature works on an existing database
    /// without a separate migration step.
    /// </summary>
    public static class clsEmailSettingsDataAccess
    {
        private const int RowID = 1;

        private const string CreateTableSql = @"
IF OBJECT_ID(N'dbo.EmailSettings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmailSettings
    (
        ID                INT            NOT NULL CONSTRAINT PK_EmailSettings PRIMARY KEY,
        Host              NVARCHAR(255)  NOT NULL CONSTRAINT DF_EmailSettings_Host DEFAULT (''),
        Port              INT            NOT NULL CONSTRAINT DF_EmailSettings_Port DEFAULT (587),
        EnableSsl         BIT            NOT NULL CONSTRAINT DF_EmailSettings_EnableSsl DEFAULT (1),
        UserName          NVARCHAR(255)  NOT NULL CONSTRAINT DF_EmailSettings_UserName DEFAULT (''),
        PasswordEncrypted NVARCHAR(MAX)  NOT NULL CONSTRAINT DF_EmailSettings_Password DEFAULT (''),
        FromEmail         NVARCHAR(255)  NOT NULL CONSTRAINT DF_EmailSettings_FromEmail DEFAULT (''),
        FromName          NVARCHAR(150)  NOT NULL CONSTRAINT DF_EmailSettings_FromName DEFAULT (''),
        UpdatedAt         DATETIME2      NOT NULL CONSTRAINT DF_EmailSettings_UpdatedAt DEFAULT (SYSUTCDATETIME())
    );
END";

        private static void EnsureTable(SqlConnection connection)
        {
            using SqlCommand cmd = new SqlCommand(CreateTableSql, connection);
            cmd.ExecuteNonQuery();
        }

        public static EmailSettingsDTO? Get()
        {
            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            con.Open();
            EnsureTable(con);

            using SqlCommand cmd = new SqlCommand(@"
SELECT Host, Port, EnableSsl, UserName, PasswordEncrypted, FromEmail, FromName
FROM dbo.EmailSettings
WHERE ID = @ID", con);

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

            using SqlCommand cmd = new SqlCommand(@"
IF EXISTS (SELECT 1 FROM dbo.EmailSettings WHERE ID = @ID)
BEGIN
    UPDATE dbo.EmailSettings
    SET Host = @Host,
        Port = @Port,
        EnableSsl = @EnableSsl,
        UserName = @UserName,
        PasswordEncrypted = @PasswordEncrypted,
        FromEmail = @FromEmail,
        FromName = @FromName,
        UpdatedAt = SYSUTCDATETIME()
    WHERE ID = @ID;
END
ELSE
BEGIN
    INSERT INTO dbo.EmailSettings (ID, Host, Port, EnableSsl, UserName, PasswordEncrypted, FromEmail, FromName)
    VALUES (@ID, @Host, @Port, @EnableSsl, @UserName, @PasswordEncrypted, @FromEmail, @FromName);
END", con);

            cmd.Parameters.Add("@ID", SqlDbType.Int).Value = RowID;
            cmd.Parameters.Add("@Host", SqlDbType.NVarChar, 255).Value = dto.Host ?? string.Empty;
            cmd.Parameters.Add("@Port", SqlDbType.Int).Value = dto.Port;
            cmd.Parameters.Add("@EnableSsl", SqlDbType.Bit).Value = dto.EnableSsl;
            cmd.Parameters.Add("@UserName", SqlDbType.NVarChar, 255).Value = dto.UserName ?? string.Empty;
            cmd.Parameters.Add("@PasswordEncrypted", SqlDbType.NVarChar, -1).Value = dto.PasswordEncrypted ?? string.Empty;
            cmd.Parameters.Add("@FromEmail", SqlDbType.NVarChar, 255).Value = dto.FromEmail ?? string.Empty;
            cmd.Parameters.Add("@FromName", SqlDbType.NVarChar, 150).Value = dto.FromName ?? string.Empty;

            return cmd.ExecuteNonQuery() > 0;
        }
    }
}
