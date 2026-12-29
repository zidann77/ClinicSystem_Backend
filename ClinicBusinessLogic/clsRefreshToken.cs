using ClinicDTO;
using ClinicDataAccess;
using System;

namespace ClinicBusinessLogic
{
    public class clsRefreshToken
    {
      
        public int ID { get; set; }
        public int UserID { get; set; }
        public string Token { get; set; } = string.Empty;
        public DateTime ExpiresAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? RevokedAt { get; set; }

      
        public clsRefreshToken()
        {
            this.ID = -1;
            this.UserID = -1;
            this.Token = string.Empty;
            this.ExpiresAt = DateTime.MinValue;
            this.CreatedAt = DateTime.MinValue;
            this.RevokedAt = null;
        }

        private clsRefreshToken(RefreshTokenDTO dto)
        {
            this.ID = dto.ID;
            this.UserID = dto.UserID;
            this.Token = dto.Token;
            this.ExpiresAt = dto.ExpiresAt;
            this.CreatedAt = dto.CreatedAt;
            this.RevokedAt = dto.RevokedAt;
        }

       
        public RefreshTokenDTO DTO => new RefreshTokenDTO
        {
            ID = this.ID,
            UserID = this.UserID,
            Token = this.Token,
            ExpiresAt = this.ExpiresAt,
            CreatedAt = this.CreatedAt,
            RevokedAt = this.RevokedAt
        };

       
        public static clsRefreshToken? Create(int userId, int daysValid = 7)
        {
            var dto = new RefreshTokenDTO
            {
                UserID = userId,
                Token = GenerateSecureToken(),
                ExpiresAt = DateTime.Now.AddDays(daysValid),
                CreatedAt = DateTime.Now,
                RevokedAt = null
            };

            int newId = clsRefreshTokenDataAccess.AddRefreshToken(dto);
            if (newId == -1) return null;

            dto.ID = newId;
            return new clsRefreshToken(dto);
        }

        public static clsRefreshToken? Find(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;

            var dto = clsRefreshTokenDataAccess.GetRefreshTokenByToken(token);
            return dto == null ? null : new clsRefreshToken(dto);
        }

       
        public bool IsValid()
        {
            return this.RevokedAt == null && this.ExpiresAt > DateTime.Now;
        }

      
        public bool Revoke()
        {
            if (this.ID <= 0) return false;
            bool ok = clsRefreshTokenDataAccess.RevokeRefreshToken(this.ID);
            if (ok) this.RevokedAt = DateTime.Now;
            return ok;
        }

        public static bool RevokeAllForUser(int userId)
        {
            return clsRefreshTokenDataAccess.RevokeAllRefreshTokensForUser(userId);
        }

      
        private static string GenerateSecureToken()
        {
            // 64 بايت عشوائي -> 128 حرف hex
            var bytes = new byte[64];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return Convert.ToHexString(bytes);
        }
    }
}