using ClinicDTO;
using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Data;

namespace ClinicDataAccess
{
    /// <summary>
    /// Data access for the SecurityLogs audit table.
    /// All calls use stored procedures in the DBClinic database:
    ///   dbo.Insert_SecurityLog, dbo.GetRecent_SecurityLogs, dbo.DeleteOld_SecurityLogs
    /// </summary>
    public class clsSecurityLogDataAccess
    {
        /// <summary>
        /// Inserts one audit row.
        /// </summary>
        /// <returns>The new row ID, or -1 when the insert did not return an ID.</returns>
        public static int InsertLog(SecurityLogDTO dto)
        {
            if (dto == null) throw new ArgumentNullException(nameof(dto));

            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            using SqlCommand cmd = new SqlCommand("dbo.Insert_SecurityLog", con);

            cmd.CommandType = CommandType.StoredProcedure;

            cmd.Parameters.AddWithValue("@EventType", dto.EventType ?? string.Empty);
            cmd.Parameters.AddWithValue("@UserID", (object?)dto.UserID ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Username", (object?)dto.Username ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IPAddress",
                string.IsNullOrWhiteSpace(dto.IPAddress) ? "unknown" : dto.IPAddress);
            cmd.Parameters.AddWithValue("@Details", (object?)dto.Details ?? DBNull.Value);

            SqlParameter outputId = new SqlParameter("@NewID", SqlDbType.Int)
            {
                Direction = ParameterDirection.Output
            };
            cmd.Parameters.Add(outputId);

            con.Open();
            cmd.ExecuteNonQuery();

            return (outputId.Value != null && outputId.Value != DBNull.Value)
                ? Convert.ToInt32(outputId.Value)
                : -1;
        }

        /// <summary>
        /// Returns the newest log rows (newest first).
        /// </summary>
        public static List<SecurityLogDTO> GetRecentLogs(int count = 100)
        {
            var logs = new List<SecurityLogDTO>();

            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            using SqlCommand cmd = new SqlCommand("dbo.GetRecent_SecurityLogs", con);

            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.AddWithValue("@Count", count);

            con.Open();
            using SqlDataReader reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                logs.Add(new SecurityLogDTO
                {
                    ID = Convert.ToInt32(reader["ID"]),
                    EventType = Convert.ToString(reader["EventType"]) ?? string.Empty,
                    UserID = reader["UserID"] == DBNull.Value ? (int?)null : Convert.ToInt32(reader["UserID"]),
                    Username = reader["Username"] == DBNull.Value ? null : Convert.ToString(reader["Username"]),
                    IPAddress = Convert.ToString(reader["IPAddress"]) ?? string.Empty,
                    Timestamp = Convert.ToDateTime(reader["Timestamp"]),
                    Details = reader["Details"] == DBNull.Value ? null : Convert.ToString(reader["Details"])
                });
            }

            return logs;
        }

        /// <summary>
        /// Deletes log rows older than <paramref name="olderThanDays"/> days.
        /// </summary>
        /// <returns>Number of deleted rows.</returns>
        public static int DeleteOldLogs(int olderThanDays = 90)
        {
            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            using SqlCommand cmd = new SqlCommand("dbo.DeleteOld_SecurityLogs", con);

            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.AddWithValue("@OlderThanDays", olderThanDays);

            con.Open();
            return cmd.ExecuteNonQuery();
        }
    }
}
