using BackendClinicProject.GlobalClasses;
using ClinicBusinessLogic;
using ClinicDTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace BackendClinicProject.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class MedicalRecordsController : ControllerBase
    {
        [Authorize(Roles = "Admin , User , Receptionist, Doctor")]
        [HttpGet("AllMedicalRecords", Name = "GetAllMedicalRecords")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult GetAllMedicalRecords()
        {
            try
            {
                var medicalRecords = clsMedicalRecord.GetAllMedicalRecords();
                if (medicalRecords == null || !medicalRecords.Any())
                {
                    return NotFound("No medical records found.");
                }
                return Ok(medicalRecords);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while retrieving medical records.");
                return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while retrieving medical records.");
            }
        }

        [Authorize(Roles = "Admin , User , Receptionist, Doctor ,Patient")]
        [HttpGet("{id}", Name = "GetMedicalRecordById")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult GetMedicalRecordById(int id)
        {
            try
            {
                var medicalRecord = clsMedicalRecord.Find(id);
                if (medicalRecord == null)
                {
                    return NotFound($"Medical record with ID {id} not found.");
                }

                // Gap 1: a Patient may only read records whose appointment is theirs.
                if (User.IsInRole("Patient"))
                {
                    int.TryParse(User.FindFirst("PersonID")?.Value, out int personId);
                    clsPatient? loggedInPatient = clsPatient.FindByPersonId(personId);
                    clsAppointment? appointment = clsAppointment.Find(medicalRecord.AppointmentID);

                    if (loggedInPatient == null || appointment == null || appointment.PatientID != loggedInPatient.ID)
                    {
                        return StatusCode(StatusCodes.Status403Forbidden,
                            "You are not authorized to access this medical record.");
                    }
                }

                return Ok(medicalRecord.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while retrieving medical record with ID {id}.");
                return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while retrieving the medical record.");
            }
        }

        [Authorize(Roles = "Admin , User , Receptionist, Doctor ")]
        [HttpPost("AddMedicalRecord", Name = "AddMedicalRecord")]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult AddMedicalRecord([FromBody] MedicalRecordDTO medicalRecordDTO)
        {
            try
            {
                if (medicalRecordDTO == null)
                {
                    return BadRequest("Medical record data is null.");
                }
                var medicalRecord = new clsMedicalRecord
                {
                    AppointmentID = medicalRecordDTO.AppointmentID,
                    Diagnosis = medicalRecordDTO.Diagnosis,
                    Prescription = medicalRecordDTO.Prescription,
                    Notes = medicalRecordDTO.Notes
                };
                bool isAdded = medicalRecord.Save();
                if (!isAdded)
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, "Failed to add the medical record.");
                }

                LogAudit("MedicalRecord", "Created", medicalRecord.ID);
                return CreatedAtRoute("GetMedicalRecordById", new { id = medicalRecord.ID }, medicalRecord.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while adding a new medical record.");
                return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while adding the medical record.");
            }
        }

        [Authorize(Roles = "Admin , User , Doctor ")]
        [HttpPut("{id}", Name = "UpdateMedicalRecord")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult UpdateMedicalRecord(int id, [FromBody] MedicalRecordDTO medicalRecordDTO)
        {
            try
            {
                if (medicalRecordDTO == null || id <= 0)
                {
                    return BadRequest("Invalid medical record data.");
                }
                var existingMedicalRecord = clsMedicalRecord.Find(id);
                if (existingMedicalRecord == null)
                {
                    return NotFound($"Medical record with ID {id} not found.");
                }
                existingMedicalRecord.AppointmentID = medicalRecordDTO.AppointmentID;
                existingMedicalRecord.Diagnosis = medicalRecordDTO.Diagnosis;
                existingMedicalRecord.Prescription = medicalRecordDTO.Prescription;
                existingMedicalRecord.Notes = medicalRecordDTO.Notes;
                bool isUpdated = existingMedicalRecord.Save();
                if (!isUpdated)
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, "Failed to update the medical record.");
                }

                LogAudit("MedicalRecord", "Updated", id);
                return Ok(existingMedicalRecord.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while updating medical record with ID {id}.");
                return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while updating the medical record.");
            }
        }

        [Authorize(Roles = "Admin")]
        [HttpDelete("{id}", Name = "DeleteMedicalRecord")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public IActionResult DeleteMedicalRecord(int id)
        {
            try
            {
                if (id <= 0)
                {
                    return BadRequest("Invalid medical record ID.");
                }
                var existingMedicalRecord = clsMedicalRecord.Find(id);
                if (existingMedicalRecord == null)
                {
                    return NotFound($"Medical record with ID {id} not found.");
                }
                bool isDeleted = clsMedicalRecord.Delete(id);
                if (!isDeleted)
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, "Failed to delete the medical record.");
                }

                LogAudit("MedicalRecord", "Deleted", id);
                return Ok($"Medical record with ID {id} deleted successfully.");
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while deleting medical record with ID {id}.");
                return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while deleting the medical record.");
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
