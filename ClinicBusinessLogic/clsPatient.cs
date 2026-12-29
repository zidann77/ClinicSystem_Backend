using System;
using System.Collections.Generic;
using ClinicDataAccess;
using ClinicDTO;

namespace ClinicBusinessLogic
{
    public class clsPatient 
    {
      
        public   enum enMode { AddNew = 0, Update = 1 }
        public  enMode Mode = enMode.AddNew;
        public clsPerson PersonINFO { get; set; } = new clsPerson();
        public int ID { get; set; }
        public byte Status { get; set; }
        public byte? Age { get; set; }
        public string Notes { get; set; } = string.Empty;

       
        public PatientDTO DTO
        {
            get
            {
                return new PatientDTO
                {
                    ID = this.ID,
                    PersonID =PersonINFO.PersonID,
                    Status = this.Status,
                    Age = this.Age,
                    Notes = this.Notes
                };
            }
        }

        public PatientFullDTO FullDTO
        {
            get
            {
                return new PatientFullDTO
                {
                    FirstName = this.PersonINFO.FirstName,
                    SecondName = this.PersonINFO.SecondName,
                    LastName = this.PersonINFO.LastName,
                    Phone = this.PersonINFO.Phone,
                    Email = this.PersonINFO.Email ?? string.Empty,
                    Status = this.Status,
                    Age = this.Age,
                    Notes = this.Notes
                };
            }
        }


        public clsPatient()
        {
            this.ID = -1;
            //   this.PersonID = -1;
            this. PersonINFO = new clsPerson();  
            this.Status = 0;
            this.Age = null;
            this.Notes = string.Empty;

            Mode = enMode.AddNew;
        }

        
        private clsPatient(PatientDTO DTO)
        {
            this.ID = DTO.ID;
            //    this.PersonID = DTO.PersonID;
            this.PersonINFO = clsPerson.Find(DTO.PersonID)?? new clsPerson() ;
            this.Status = DTO.Status;
            this.Age = DTO.Age;
            this.Notes = DTO.Notes ?? string.Empty;

            Mode = enMode.Update;
        }

        
        public static clsPatient? Find(int id)
        {
            PatientDTO? DTO = clsPatientDataAccess.GetPatientByID(id);

            if (DTO != null)
            {
                return new clsPatient(DTO); 
            }
            return null;
        }

        /// <summary>
        /// Returns the patient linked to a PersonID, or null when that person
        /// is not registered as a patient. Used by ownership checks: the JWT
        /// has a PersonID claim, while appointments/invoices store a PatientID.
        /// </summary>
        public static clsPatient? FindByPersonId(int personId)
        {
            if (personId <= 0)
                return null;

            PatientDTO? DTO = clsPatientDataAccess.GetPatientByPersonID(personId);

            if (DTO != null)
            {
                return new clsPatient(DTO);
            }
            return null;
        }


       
        private bool _Add()
        {
            this.ID = clsPatientDataAccess.AddPatient(this.DTO);
            return (this.ID != -1);
        }

        private bool _Update()
        {
            return clsPatientDataAccess.UpdatePatient(this.DTO);
        }

        public  bool Save()
        {
            // W2: A Patient must reference a Person that already exists in
            // dbo.People (the frontend selects an existing PersonID). Reject an
            // invalid PersonID and NEVER insert a second copy of the Person.
            if (PersonINFO == null || PersonINFO.PersonID <= 0)
                return false;

            switch (Mode)
            {
                case enMode.AddNew:
                    if (_Add())
                    {
                        Mode = enMode.Update;
                        return true;
                    }
                    return false;

                case enMode.Update:
                    // On edit the Person already exists; update their details only.
                    PersonINFO.Mode = clsPerson.enMode.Update;
                    if (!PersonINFO.Save())
                        return false;
                    return _Update();
            }
            return false;
        }

       
        public static bool Delete(int id)
        {
            return clsPatientDataAccess.DeletePatient(id);
        }

       
        public static List<PatientDTO> GetAllPatients()
        {
            return clsPatientDataAccess.GetAllPatients();
        }

      
        public static List<PatientFullDTO> GetAllPatientsView()
        {
            return clsPatientDataAccess.GetAllPatientsView();
        }


        // new API for prevent dublicated records

        public static bool IsExist(int id)
        {
            return clsPatientDataAccess.IsPatientExists(id);
        }

    }
}