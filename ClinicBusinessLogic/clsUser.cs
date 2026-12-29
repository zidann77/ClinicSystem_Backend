using ClinicDataAccess;
using ClinicDTO;
using SecurityLayer;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace ClinicBusinessLogic
{
    public class clsUser 
    {
        public  enum enMode { AddNew = 0, Update = 1 };
        public  enMode Mode = enMode.AddNew;

        public enum enRole {  User = 0, Admin = 1, Doctor = 2, Receptionist = 3, Accountant = 4, Patient = 5 };

        public int UserID { get; set; }
        public string UserName { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public bool Active { get; set; }
        public DateTime? LastSeen { get; set; }

        public clsPerson PersonINFO { get; set; } = new clsPerson();

        public string FirstName { get; set; } = string.Empty;
        public string SecondName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;

        public int? RoleID { get; set; }    

        public string RoleName { get { return ((enRole)(RoleID ?? 0)).ToString(); } }

        public clsUser()
        {
            
            this.UserID = -1;
           PersonINFO = new clsPerson();
            this.UserName = string.Empty;
            this.Password = string.Empty;
            this.Active = true;
            this.LastSeen = null;
            this.PersonINFO = new clsPerson();
            RoleID = null;
            Mode = enMode.AddNew;
        }

        private clsUser(UserDTO dto)
        {

            this.UserID = dto.ID;
            this.PersonINFO = clsPerson.Find(dto.PersonID) ?? new clsPerson();
            this.UserName = dto.UserName;
            this.Active = dto.Active;
            this.LastSeen = dto.LastSeen;
            this.Password = dto.Password;
            this.RoleID = dto.RoleID;
            Mode = enMode.Update;
        }

        private clsUser(UserFullDTO dto)
        {
            
            this.UserID = dto.ID;
            this.PersonINFO = clsPerson.Find(dto.PersonID) ?? new clsPerson();
            this.UserName = dto.UserName;
            this.Active = dto.Active;
            this.LastSeen = dto.LastSeen;
            this.Password = string.Empty;
            this.FirstName = dto.FirstName;
            this.SecondName = dto.SecondName;
            this.LastName = dto.LastName;
            this.Email = string.IsNullOrEmpty(dto.Email) ? string.Empty : dto.Email; // can be empty not null
            this.Phone = string.IsNullOrEmpty(dto.Phone) ? string.Empty : dto.Phone;
            this.RoleID = dto.RoleID;   
            this.Mode = enMode.Update;
        }

        public  static clsUser? Find(int ID)
        {
            var dto = clsUserDataAccess.GetUserByID(ID);
            return (dto != null) ? new clsUser(dto) : null;
        }

        // ============================================================
        // ACCOUNT LOCKOUT (Gap 2)
        // 5 wrong passwords in a row lock the account for 15 minutes.
        // The state is stored in dbo.Users (FailedLoginCount, LockedUntil),
        // so it survives restarts and works across multiple servers.
        // ============================================================
        public const int MaxFailedAttempts = 5;
        public const int LockoutMinutes = 15;

        /// <summary>Current lockout state of an account.</summary>
        public static (int FailedLoginCount, DateTime? LockedUntil) GetAccountLockout(int userID)
            => clsUserDataAccess.GetAccountLockout(userID);

        /// <summary>
        /// Records one wrong password for the account and returns the new
        /// counter / lock state (the account is locked once the counter hits
        /// <see cref="MaxFailedAttempts"/>).
        /// </summary>
        public static (int FailedLoginCount, DateTime? LockedUntil) IncrementFailedLogin(int userID)
            => clsUserDataAccess.IncrementFailedLogin(userID, MaxFailedAttempts, LockoutMinutes);

        /// <summary>Clears the failed-login counter and LockedUntil.</summary>
        public static bool ResetFailedLogin(int userID)
            => clsUserDataAccess.ResetFailedLogin(userID);

        /// <summary>Locks the account for the given number of minutes (default 15).</summary>
        public static bool LockAccount(int userID, int lockoutMinutes = LockoutMinutes)
            => clsUserDataAccess.LockAccount(userID, lockoutMinutes);

        private bool _AddNewUser()
        {
            var dto = new UserDTO
            {
                PersonID = PersonINFO.PersonID,
                UserName = this.UserName,
                Password = this.Password,
                Active = this.Active,
                LastSeen = this.LastSeen,
                RoleID = this.RoleID

            };

            this.UserID = clsUserDataAccess.AddUser(dto);
            return (this.UserID != -1);
        }

        private bool _UpdateUser()
        {
            var dto = new UserDTO
            {
                ID = this.UserID,
                // usr.Update_User also writes PersonID; without this value the
                // procedure tried to set PersonID = 0 and broke the FK_Users_People
                // constraint (pre-existing bug that made PUT /api/Users/{id} fail).
                PersonID = this.PersonINFO.PersonID,
                UserName = this.UserName,
                Active = this.Active,
                LastSeen = this.LastSeen,
                RoleID = this.RoleID
            };

            return clsUserDataAccess.UpdateUserBasicInfo(dto);
        }

        public bool Save()
        {
            // W2: A User must reference a Person that already exists in
            // dbo.People (the frontend selects an existing PersonID). Reject an
            // invalid PersonID and NEVER insert a second copy of the Person.
            if (PersonINFO == null || PersonINFO.PersonID <= 0)
                return false;

            switch (Mode)
            {
                case enMode.AddNew:
                    // The selected Person already exists, so only add the User row.
                    if (_AddNewUser())
                    {
                        Mode = enMode.Update;
                        return true;
                    }
                    return false;

                case enMode.Update:
                    // Keep the linked Person's details in sync without creating a copy.
                    PersonINFO.Mode = clsPerson.enMode.Update;
                    if (!PersonINFO.Save())
                        return false;
                    return _UpdateUser();
            }
            return false;
        }

        public static bool DeleteUser(int ID)
            => clsUserDataAccess.DeleteUser(ID);

        public static List<UserDTO> GetAllUsers()
        {
            return clsUserDataAccess.GetAllUsers();

        }

        /// <summary>
        /// METHOD: GetAllUsers_FullData
        /// PURPOSE: Retrieves all users with their full combined profile details from the database.
        /// DESIGN: Maps a list of flat <see cref="UserFullDTO"/> data-containers into fully-behaved <see cref="clsUser"/> business objects.
        /// </summary>
        /// <returns>A <see cref="List{clsUser}"/> containing full user objects, or an empty list if no records exist.</returns>
        /// <remarks>
        /// PERFORMANCE: Utilizes an iterative mapping approach. For massive datasets, consider 
        /// asynchronous streaming or memory optimization patterns.
        /// </remarks>
        public static List<UserFullDTO> GetAllUsers_FullDAata()
        {
            return clsUserDataAccess.GetAllUsersView();
           
        }

        // login

        public static clsUser? Login(string userName)
        {
            UserDTO? User = clsUserDataAccess.GetUserByUserName(userName);

            if (User != null)
            {
                return new clsUser(User);
            }
            return null;

        }


        public static bool IsUserNameExists(string username) // prevent duplicate username when adding new user
            => clsUserDataAccess.IsUserNameExists(username);

        /// <summary>
        /// Changes a user's password. The plain password is hashed here so callers
        /// never need to know which hashing algorithm is in use.
        /// </summary>
        public static bool UpdatePassword(int userID, string newPassword)
        {
            if (userID <= 0 || string.IsNullOrWhiteSpace(newPassword))
                return false;

            return clsUserDataAccess.UpdateUserPassword(userID, clsPasswordHasher.HashPassword(newPassword));
        }

        public UserDTO ToUserDTO()
        {
            return new UserDTO
            {
                ID = this.UserID,
                PersonID = PersonINFO.PersonID,
                UserName = this.UserName,
                Active = this.Active,
                LastSeen = this.LastSeen,
                RoleID = this.RoleID    
            };

        }

        public UserFullDTO ToUserFullDTO()
        {
            return new UserFullDTO
            {
                ID = this.UserID,
                PersonID = PersonINFO.PersonID,
                UserName = this.UserName,
                Active = this.Active,
                LastSeen = this.LastSeen,
                FirstName = this.FirstName,
                SecondName = this.SecondName,
                LastName = this.LastName,
                Email = this.Email != null ? this.Email : string.Empty,
                Phone = this.Phone,
                RoleID = this.RoleID
            };

        }

        public UserDTO? GetUserByUserName(string username)
        {
            var dto = clsUserDataAccess.GetUserByUserName(username);
            return dto;
        }
    }
}