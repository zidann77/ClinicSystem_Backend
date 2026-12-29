using ClinicDTO;
using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Data;

namespace ClinicDataAccess
{
    public class clsRefreshTokenDataAccess
    {
       
        public static int AddRefreshToken(RefreshTokenDTO dto)
        {
            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            using SqlCommand cmd = new SqlCommand("dbo.Insert_RefreshToken", con);

            cmd.CommandType = CommandType.StoredProcedure;

            cmd.Parameters.AddWithValue("@UserID", dto.UserID);
            cmd.Parameters.AddWithValue("@Token", dto.Token);
            cmd.Parameters.AddWithValue("@ExpiresAt", dto.ExpiresAt);

            SqlParameter outputId = new SqlParameter("@NewID", SqlDbType.Int)
            {
                Direction = ParameterDirection.Output
            };
            cmd.Parameters.Add(outputId);

            con.Open();
            cmd.ExecuteNonQuery();

            return (outputId.Value != DBNull.Value) ? (int)outputId.Value : -1;
        }

        
        public static RefreshTokenDTO? GetRefreshTokenByToken(string token)
        {
            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            using SqlCommand cmd = new SqlCommand("dbo.Get_RefreshTokenByToken", con);

            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.AddWithValue("@Token", token);

            con.Open();
            using SqlDataReader reader = cmd.ExecuteReader();

            if (reader.Read())
            {
                return new RefreshTokenDTO
                {
                    ID = Convert.ToInt32(reader["ID"]),
                    UserID = Convert.ToInt32(reader["UserID"]),
                    Token = Convert.ToString(reader["Token"]) ?? string.Empty,
                    ExpiresAt = Convert.ToDateTime(reader["ExpiresAt"]),
                    CreatedAt = Convert.ToDateTime(reader["CreatedAt"]),
                    RevokedAt = reader["RevokedAt"] == DBNull.Value
                        ? (DateTime?)null
                        : Convert.ToDateTime(reader["RevokedAt"])
                };
            }

            return null;
        }

        public static bool RevokeRefreshToken(int id)
        {
            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            using SqlCommand cmd = new SqlCommand("dbo.Revoke_RefreshToken", con);

            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.AddWithValue("@ID", id);

            con.Open();
            return cmd.ExecuteNonQuery() > 0;
        }

        public static bool RevokeAllRefreshTokensForUser(int userId)
        {
            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            using SqlCommand cmd = new SqlCommand("dbo.RevokeAll_RefreshTokensForUser", con);

            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.AddWithValue("@UserID", userId);

            con.Open();
            return cmd.ExecuteNonQuery() >= 0;
        }

        public static int DeleteExpiredRefreshTokens()
        {
            using SqlConnection con = new SqlConnection(clsDataAccessSettings.ConnectionString);
            using SqlCommand cmd = new SqlCommand("dbo.DeleteExpired_RefreshTokens", con);

            cmd.CommandType = CommandType.StoredProcedure;

            con.Open();
            return cmd.ExecuteNonQuery();
        }
    }
}