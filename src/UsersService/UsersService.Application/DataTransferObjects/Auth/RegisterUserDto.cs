using System.ComponentModel.DataAnnotations;
using UsersService.Domain.Enums;
using UsersService.Domain.Models;

namespace UsersService.Application.DataTransferObjects.Auth
{
    public sealed record RegisterUserDto
    {
        [Required, MaxLength(User.LoginMaxLength)]
        public required string Login { get; init; }

        [Required]
        public required string Password { get; init; }

        public UserRole Role { get; init; } = UserRole.User;
    }
}
