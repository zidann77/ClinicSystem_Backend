using BackendClinicProject.GlobalClasses;
using ClinicBusinessLogic;
using ClinicDTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Security.Claims;

namespace BackendClinicProject.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class PatientController : ControllerBase
    {
        [Authorize(Roles = "Admin, Doctor, User, Receptionist")]
        [HttpGet("AllPatients", Name = "GetAllPatients")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<IEnumerable<PatientDTO>> GetAllPatients()
        {
            try
            {
                var patients = clsPatient.GetAllPatients();

                if (patients == null || patients.Count == 0)
                {
                    return NotFound("No patients found.");
                }

                return Ok(patients);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while retrieving all patients.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");
            }
        }

        [Authorize(Roles = "Admin, Doctor, User, Receptionist")]
        [HttpGet("AllPatientsView", Name = "GetAllPatientView")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<IEnumerable<PatientFullDTO>> GetAllPatientsView()
        {
            try
            {
                var patientsView = clsPatient.GetAllPatientsView();

                if (patientsView == null || patientsView.Count == 0)
                {
                    return NotFound("No detailed patient data found.");
                }

                return Ok(patientsView);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while retrieving detailed patient data.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");
            }
        }

        [Authorize(Roles = "Admin, Doctor, User, Receptionist,Patient")]
        [HttpGet("{id}", Name = "GetPatientByID")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public ActionResult<PatientDTO> GetPatientById(int id)
        {
            try
            {
                if (id <= 0)
                {
                    return BadRequest("Invalid Patient ID.");
                }

                var patient = clsPatient.Find(id);

                if (patient == null)
                {
                    return NotFound($"Patient with ID {id} not found.");
                }

                // Gap 1: a Patient may only read their own patient record.
                // The JWT carries PersonID, so map PersonID -> Patient.ID first.
                if (User.IsInRole("Patient"))
                {
                    int.TryParse(User.FindFirst("PersonID")?.Value, out int personId);
                    clsPatient? loggedInPatient = clsPatient.FindByPersonId(personId);

                    if (loggedInPatient == null || loggedInPatient.ID != patient.ID)
                    {
                        return StatusCode(StatusCodes.Status403Forbidden,
                            "You are not authorized to access this patient's data.");
                    }
                }

                // نُرجع الـ DTO الخاص بكائن البزنس مباشرة للفرونت إند
                return Ok(patient.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while retrieving patient with ID {id}.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");
            }
        }

        [Authorize(Roles = "Admin,User,Receptionist")]
        [HttpPost("AddNew", Name = "AddNewPatient")]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<PatientDTO> AddPatient(PatientDTO newPatientDTO)
        {
            try
            {
                if (newPatientDTO == null || newPatientDTO.Status == 0)
                {
                    return BadRequest("Patient data is null.");
                }

                if (clsPatient.IsExist(newPatientDTO.PersonID))
                {
                    return Conflict($"Patient with PersonID {newPatientDTO.PersonID} already exists.");
                }


                clsPatient patient = new clsPatient
                {
                    PersonINFO = clsPerson.Find(newPatientDTO.PersonID) ?? new clsPerson(),
                    Status = newPatientDTO.Status,
                    Age = newPatientDTO.Age,
                    Notes = newPatientDTO.Notes ?? string.Empty
                };

                if (patient.Save())
                {

                    newPatientDTO.ID = patient.ID;

                    LogAudit("Patient", "Created", patient.ID);
                    return CreatedAtAction(nameof(GetPatientById), new { id = patient.ID }, newPatientDTO);
                }

                return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while adding the patient.");
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while adding a new patient.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");
            }


        }

        [Authorize(Roles = "Admin, User, Receptionist,Patient")]
        [HttpPut("{id}", Name = "UpdatePatient")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public ActionResult UpdatePatient(int id, PatientDTO updatedPatientDTO)
        {
            try
            {
                if (updatedPatientDTO == null || id <=0)
                {
                    return BadRequest("Patient data is corrupt.");
                }

                var patient = clsPatient.Find(id);

                if (patient == null)
                {
                    return NotFound($"Patient with ID {id} not found.");
                }

                // Gap 1: a Patient may only update their own patient record.
                // The JWT carries PersonID, so map PersonID -> Patient.ID first.
                if (User.IsInRole("Patient"))
                {
                    int.TryParse(User.FindFirst("PersonID")?.Value, out int personId);
                    clsPatient? loggedInPatient = clsPatient.FindByPersonId(personId);

                    if (loggedInPatient == null || loggedInPatient.ID != patient.ID)
                    {
                        return StatusCode(StatusCodes.Status403Forbidden,
                            "You are not authorized to access this patient's data.");
                    }
                }


                patient.Status = updatedPatientDTO.Status;
                patient.Age = updatedPatientDTO.Age;
                patient.Notes = updatedPatientDTO.Notes ?? string.Empty;

                if (patient.Save())
                {
                    LogAudit("Patient", "Updated", id);
                    return Ok("Patient updated successfully."); // أو NoContent() حسب رغبتك
                }
                else
                    return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while updating the patient.");
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while updating patient with ID {id}.");
                return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while updating the patient.");
            }
        }

        [Authorize(Roles = "Admin")]
        [HttpDelete("{id}", Name = "DeletePatient")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult DeletePatient(int id)
        {
            try
            {
                if (id <= 0)
                {
                    return BadRequest("Invalid Patient ID.");
                }

                var patient = clsPatient.Find(id);
                if (patient == null)
                {
                    return NotFound($"Patient with ID {id} not found.");
                }

                if (clsPatient.Delete(id))
                {
                    LogAudit("Patient", "Deleted", id);
                    return Ok($"Patient with ID {id} has been deleted.");
                }

                return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while deleting the patient.");
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while deleting patient with ID {id}.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");

            }
        }

        /// <summary>
        /// Gap 3: writes one SecurityLogs row after a successful create/update/delete.
        /// The acting user is taken from the JWT claims, never from the request body.
        /// </summary>
        private void LogAudit(string entity, string action, int entityId)
        {
            int? userId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int id) ? id : null;
            string? userName = User.FindFirstValue(ClaimTypes.Name);
            string ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            clsSecurityLog.LogEntityAction(entity, action, entityId, userId, userName, ipAddress);
        }
    }
}