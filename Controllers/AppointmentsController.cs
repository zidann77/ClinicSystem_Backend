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
    public class AppointmentsController : ControllerBase
    {
        [Authorize(Roles = "Admin, Doctor, User ,  Receptionist")]
        [HttpGet("AllAppointments", Name = "GetAllAppointments")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<IEnumerable<AppointmentDTO>> GetAllAppointments()
        {
            try
            {
                var List = clsAppointment.GetAllAppointments();

                if (List == null || List.Count == 0)
                    return NotFound("No Appointments Found.");

                return Ok(List);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while retrieving all appointments.");

                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"An error occurred: {ex.Message}");
            }
        }

        [Authorize(Roles = "Admin, Doctor, User , Receptionist , Patient")]
        [HttpGet("{id}", Name = "GetAppointmentById")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<AppointmentDTO> GetAppointmentByID(int id)
        {
            if (id <= 0)
                return BadRequest("Invalid ID provided.");

            try
            {
                var appointment = clsAppointment.Find(id);

                if (appointment == null)
                    return NotFound($"Appointment with ID {id} not found.");

                // Gap 1: a Patient may only read their own appointments.
                if (User.IsInRole("Patient"))
                {
                    int.TryParse(User.FindFirst("PersonID")?.Value, out int personId);
                    clsPatient? loggedInPatient = clsPatient.FindByPersonId(personId);

                    if (loggedInPatient == null || appointment.PatientID != loggedInPatient.ID)
                    {
                        return StatusCode(StatusCodes.Status403Forbidden,
                            "You are not authorized to access this appointment.");
                    }
                }

                return Ok(appointment.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex,
                    $"Error occurred while retrieving appointment with ID {id}.");

                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"An error occurred: {ex.Message}");
            }
        }


        [Authorize(Roles = "Admin, User , Receptionist")]
        [HttpDelete("{id}", Name = "DeleteAppointmentById")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult DeleteAppointmentByID(int id)
        {
            if (id <= 0)
                return BadRequest("Invalid ID provided.");

            try
            {
                bool isDeleted = clsAppointment.Delete(id);

                if (!isDeleted)
                    return NotFound($"Appointment with ID {id} not found or could not be deleted.");

                LogAudit("Appointment", "Deleted", id);
                return Ok($"Appointment with ID {id} has been deleted successfully.");
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex,
                    $"Error occurred while deleting appointment with ID {id}.");

                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"An error occurred: {ex.Message}");
            }
        }


        [Authorize(Roles = "Admin , Doctor , User , Receptionist")]
        [HttpPost("AddNew", Name = "AddAppointment")]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult AddAppointment( AppointmentDTO appointmentDTO)
        {
            if (appointmentDTO == null)
                return BadRequest("Appointment data is required.");

            try
            {
                clsAppointment appointment = new clsAppointment
                {
                    PatientID = appointmentDTO.PatientID,
                    Datetime = appointmentDTO.Datetime,
                    Status = appointmentDTO.Status,
                    Notes = appointmentDTO.Notes,
                    DoctorID = appointmentDTO.DoctorID,
                    MedicalRecordID = appointmentDTO.MedicalRecordID,
                    InvoiceID = appointmentDTO.InvoiceID
                };


                bool isAdded = appointment.Save();


                if (!isAdded)
                    return StatusCode(
                        StatusCodes.Status500InternalServerError,
                        "An error occurred while adding the appointment.");

                LogAudit("Appointment", "Created", appointment.ID);

                return CreatedAtAction(
                    "GetAppointmentById",
                    new { id = appointment.ID },
                    appointment.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex,
                    "Error occurred while adding a new appointment.");

                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"An error occurred: {ex.Message}");
            }
        }


        [Authorize(Roles = "Admin, Doctor , User , Receptionist")]
        [HttpPut("{id}", Name = "UpdateAppointment")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult UpdateAppointment(
            int id,
            AppointmentDTO appointmentDTO)
        {
            if (id <= 0 || appointmentDTO == null || id <=0)
                return BadRequest("Invalid ID or appointment data.");


            try
            {
                var existingAppointment = clsAppointment.Find(id);


                if (existingAppointment == null)
                    return NotFound($"Appointment with ID {id} not found.");



                existingAppointment.PatientID = appointmentDTO.PatientID;
                existingAppointment.Datetime = appointmentDTO.Datetime;
                existingAppointment.Status = appointmentDTO.Status;
                existingAppointment.Notes = appointmentDTO.Notes;
                existingAppointment.DoctorID = appointmentDTO.DoctorID;
                existingAppointment.MedicalRecordID = appointmentDTO.MedicalRecordID;
                existingAppointment.InvoiceID = appointmentDTO.InvoiceID;



                bool isUpdated = existingAppointment.Save();



                if (!isUpdated)
                    return StatusCode(
                        StatusCodes.Status500InternalServerError,
                        "An error occurred while updating the appointment.");

                LogAudit("Appointment", "Updated", id);

                return Ok(existingAppointment.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex,
                    $"Error occurred while updating appointment with ID {id}.");

                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"An error occurred: {ex.Message}");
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