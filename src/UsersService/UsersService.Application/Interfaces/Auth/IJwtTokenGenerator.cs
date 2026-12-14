using UsersService.Domain.Models;

namespace UsersService.Application.Interfaces.Auth
{
    public interface IJwtTokenGenerator
    {
        public string Generate(User user);
    }
}
