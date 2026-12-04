using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Responses;

namespace Nexora.BuildingBlocks.Web.Controllers;

/// <summary>
/// Base class for REST controllers. Controllers only translate HTTP to application commands and queries
/// and wrap results in the standard response envelope; they contain no business logic.
/// </summary>
[ApiController]
[Produces("application/json")]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status500InternalServerError)]
public abstract class ApiControllerBase : ControllerBase
{
    /// <summary>200 OK with the payload in the envelope.</summary>
    protected ActionResult<ApiResponse<T>> OkResponse<T>(T data, string message = ApiResponse.DefaultSuccessMessage) =>
        Ok(ApiResponse.Ok(data, StatusCodes.Status200OK, message));

    /// <summary>201 Created with a Location header and the payload in the envelope.</summary>
    protected ActionResult<ApiResponse<T>> CreatedResponse<T>(string location, T data, string message = "Created successfully") =>
        Created(location, ApiResponse.Ok(data, StatusCodes.Status201Created, message));
}
