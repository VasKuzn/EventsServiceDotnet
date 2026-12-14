using UsersService.Application.DataTransferObjects.Auth;
using UsersService.Application.Interfaces.Auth;
using UsersService.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace UsersService.Presentation.Controllers
{
    [ApiController]
    [AllowAnonymous]
    [Route("auth")]
    public sealed class AuthController(IAuthService authService, IConfiguration configuration, IWebHostEnvironment environment) : ControllerBase
    {
        [HttpPost("register")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> Register(RegisterUserDto credentials, CancellationToken ct)
        {
            if (credentials.Role == UserRole.Admin &&
                (!environment.IsDevelopment() || !configuration.GetValue<bool>("Registration:AllowAdmin")))
            {
                return Problem(statusCode: StatusCodes.Status403Forbidden, title: "Admin registration is disabled.");
            }

            await authService.RegisterAsync(credentials, ct);
            return NoContent();
        }

        [HttpPost("login")]
        [ProducesResponseType(typeof(TokenResponseDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Login(LoginDto credentials, CancellationToken ct)
        {
            return Ok(await authService.LoginAsync(credentials, ct));
        }
    }
}
