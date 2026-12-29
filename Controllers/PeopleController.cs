using BackendClinicProject.GlobalClasses;
using ClinicBusinessLogic;
using ClinicDTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;

namespace BackendClinicProject
{
    [Route("api/[controller]")]
    [ApiController]
    public class PeopleController : ControllerBase
    {
        [Authorize(Roles = "Admin , User , Receptionist")]
        [HttpGet("AllPeople", Name = "GetAllPeople")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<IEnumerable<PeopleDTO>> GetAllPeople()
        {
            try
            {
                List<PeopleDTO> people = clsPerson.GetAllPeople();
                if (people == null || people.Count == 0)
                {
                    return NotFound("No people found.");
                }
                else
                    return Ok(people);
            }
            catch (Exception ex)
            {
            
                clsLogger.LogException(ex, "Error occurred while retrieving all people.");
                return StatusCode(500, "An error occurred while retrieving the data from the server.");
            }
        }

        [Authorize(Roles = "Admin , User , Receptionist , Doctor , Patient")]
        [HttpGet("{id}", Name = "GetPersonByID")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<PeopleDTO> GetPersonByID(int id)
        {
            if (id <= 0)
            {
                return BadRequest("Invalid ID. ID must be greater than zero.");
            }

            try
            {
                clsPerson? Person = clsPerson.Find(id);
                if (Person == null)
                {
                    return NotFound("No people found.");
                }
                else
                {
                    if(!User.IsInRole("Admin"))
                    {
                        if(int.Parse(User.FindFirst("PersonID")?.Value ?? "0") != Person.PersonID)
                        {
                            return StatusCode(StatusCodes.Status403Forbidden,
                                "You are not authorized to access this person's information.");
                        }
                    }
                }


                    return Ok(Person.ToDTO());
                
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while retrieving person with ID: {id}.");
                return StatusCode(500, "An error occurred while retrieving the data from the server.");
            }
        }

        [Authorize(Roles = "Admin , User , Receptionist")]
        [HttpPost("AddNew", Name = "AddPerson")]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<PeopleDTO> AddPerson(PeopleDTO newPersonDTO)
        {
            if (newPersonDTO == null || string.IsNullOrEmpty(newPersonDTO.FirstName) || string.IsNullOrEmpty(newPersonDTO.LastName))
            {
                return BadRequest("Invalid input. First name and last name are required.");
            }
            try
            {
                clsPerson newPerson = new clsPerson
                {
                    FirstName = newPersonDTO.FirstName,
                    SecondName = newPersonDTO.SecondName,
                    LastName = newPersonDTO.LastName,
                    Phone = newPersonDTO.Phone,
                    Email = newPersonDTO.Email
                };

                if (newPerson.Save())
                {
                    LogAudit("Person", "Created", newPerson.PersonID);
                    return CreatedAtRoute("GetPersonByID", new { id = newPerson.PersonID }, newPerson.ToDTO());
                }
                else
                {
                    return StatusCode(500, "An error occurred while saving the new person to the database.");
                }
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, "Error occurred while adding a new person.");
                return StatusCode(500, "An error occurred while processing the request.");
            }
        }

        [Authorize(Roles = "Admin , User , Receptionist , Doctor , Patient")]
        [HttpPut("{id}", Name = "UpdatePerson")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult<PeopleDTO> UpdatePerson(int id, PeopleDTO updatedPersonDTO)
        {
            if (id <= 0 || updatedPersonDTO == null || string.IsNullOrEmpty(updatedPersonDTO.FirstName) || string.IsNullOrEmpty(updatedPersonDTO.LastName))
            {
                return BadRequest("Invalid input. ID must be greater than zero, and first name and last name are required.");
            }
            try
            {
                clsPerson? Updateperson = clsPerson.Find(id);
                if (Updateperson == null)
                {
                    return NotFound("Person not found.");
                }
                if (!User.IsInRole("Admin"))
                {
                    if (int.Parse(User.FindFirst("PersonID")?.Value ?? "0") != Updateperson.PersonID)
                    {
                        return StatusCode(StatusCodes.Status403Forbidden,
                            "You are not authorized to access this person's information.");
                    }
                }
                Updateperson.FirstName = updatedPersonDTO.FirstName;
                Updateperson.SecondName = updatedPersonDTO.SecondName;
                Updateperson.LastName = updatedPersonDTO.LastName;
                Updateperson.Phone = updatedPersonDTO.Phone;
                Updateperson.Email = updatedPersonDTO.Email;

                if (Updateperson.Save())
                {
                    LogAudit("Person", "Updated", id);
                    return Ok(Updateperson.ToDTO());
                }
                else
                {
                    return StatusCode(500, "An error occurred while updating the person in the database.");
                }
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while updating person with ID: {id}.");
                return StatusCode(500, "An error occurred while processing the request.");
            }
        }

        [Authorize(Roles = "Admin")]
        [HttpDelete("{id}", Name = "DeletePerson")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public ActionResult DeletePerson(int id)
        {
            if (id <= 0)
                return BadRequest($"InVaild ID {id}");
            try
            {
                if (clsPerson.Find(id) == null)
                {
                    return NotFound($"Person with ID {id} not found.");
                }

                if (clsPerson.DeletePerson(id))
                {
                    LogAudit("Person", "Deleted", id);
                    return Ok($"Person with ID {id} has been deleted.");
                }
                else
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while executing delete.");
                }
            }
            catch (Exception ex)
            {
                clsLogger.LogException(ex, $"Error occurred while deleting person with ID: {id}.");
                return StatusCode(StatusCodes.Status500InternalServerError, "An error occurred while executing delete.");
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