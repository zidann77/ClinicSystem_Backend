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
    public class InvoicesController : ControllerBase
    {
        [Authorize(Roles = "Admin,User, Receptionist")]
        [HttpGet("AllInvoices", Name = "GetAllInvoices")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<IEnumerable<InvoiceDTO>> GetAllInvoices()
        {
            try
            {
                var List = clsInvoice.GetAllInvoices();

                if (List == null || List.Count == 0)
                    return NotFound("No Invoice Found.");
                else
                    return Ok(List);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while retrieving all invoices.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");
            }
        }

        [Authorize(Roles = "Admin,User, Receptionist ,Patient")]
        [HttpGet("{id}", Name = "GetInvoiceById")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<InvoiceDTO> GetInvoiceById(int id)
        {
            if (id <= 0)
                return BadRequest("Invalid ID provided.");

            try
            {
                var invoice = clsInvoice.Find(id);
                if (invoice == null)
                    return NotFound($"Invoice with ID {id} not found.");

                // Gap 1: a Patient may only read invoices linked to one of their
                // own appointments (Invoices has no PatientID; the link is
                // Appointments.InvoiceID -> Invoices.ID).
                if (User.IsInRole("Patient"))
                {
                    int.TryParse(User.FindFirst("PersonID")?.Value, out int personId);
                    clsPatient? loggedInPatient = clsPatient.FindByPersonId(personId);

                    bool invoiceBelongsToPatient = loggedInPatient != null &&
                        clsAppointment.GetAllAppointments().Any(a =>
                            a.InvoiceID == invoice.ID && a.PatientID == loggedInPatient.ID);

                    if (!invoiceBelongsToPatient)
                    {
                        return StatusCode(StatusCodes.Status403Forbidden,
                            "You are not authorized to access this invoice.");
                    }
                }

                return Ok(invoice.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while retrieving invoice with ID {id}.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");

            }
        }

        [Authorize(Roles = "Admin")]
        [HttpDelete("{id}", Name = "DeleteInvoiceById")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult DeleteInvoiceByID(int id)
        {
            if (id <= 0)
                return BadRequest("Invalid ID provided.");
            try
            {
                bool isDeleted = clsInvoice.Delete(id);
                if (!isDeleted)
                    return NotFound($"Invoice with ID {id} not found or could not be deleted.");

                LogAudit("Invoice", "Deleted", id);
                return Ok($"Invoice with ID {id} has been deleted successfully.");
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while deleting invoice with ID {id}.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");
            }
        }

        [Authorize(Roles = "Admin,User,Receptionist")]
        [HttpPost("AddNew", Name = "AddInvoice")]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult AddInvoice([FromBody] InvoiceDTO invoiceDTO)
        {
            if (invoiceDTO == null)
                return BadRequest("Invoice data is required.");
            try
            {
                clsInvoice invoice = new clsInvoice
                {
                    Date = invoiceDTO.Date,
                    Amount = invoiceDTO.Amount,
                    Method = invoiceDTO.Method,
                    Status = invoiceDTO.Status
                };
                bool isAdded = invoice.Save();
                if (!isAdded)
                    return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while adding the invoice.");

                LogAudit("Invoice", "Created", invoice.ID);
                return CreatedAtAction("GetInvoiceById", new { id = invoice.ID }, invoice.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while adding a new invoice.");
                return StatusCode(StatusCodes.Status500InternalServerError, $"An error occurred: {ex.Message}");
            }


        }

        [Authorize(Roles = "Admin,User,Receptionist")]
        [HttpPut("{id}", Name = "UpdateInvoice")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult UpdateInvoice(int id, [FromBody] InvoiceDTO invoiceDTO)
        {
            if (id <= 0 || invoiceDTO == null || id <=0)
                return BadRequest("Invalid ID or invoice data.");
            try
            {
                var existingInvoice = clsInvoice.Find(id);
                if (existingInvoice == null)
                    return NotFound($"Invoice with ID {id} not found.");
                existingInvoice.Date = invoiceDTO.Date;
                existingInvoice.Amount = invoiceDTO.Amount;
                existingInvoice.Method = invoiceDTO.Method;
                existingInvoice.Status = invoiceDTO.Status;
                bool isUpdated = existingInvoice.Save();
                if (!isUpdated)
                    return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while updating the invoice.");

                LogAudit("Invoice", "Updated", id);
                return Ok(existingInvoice.DTO);
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while updating invoice with ID {id}.");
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
