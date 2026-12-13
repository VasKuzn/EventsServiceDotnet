using UsersService.Application.DataTransferObjects.Auth;
using UsersService.Application.Interfaces.Auth;
using UsersService.Domain.Models;
using UsersService.Domain.SystemExceptions;

namespace UsersService.Application.Services
{
    public sealed class AuthService(IUserRepository userRepository, IPasswordHasher passwordHasher, IJwtTokenGenerator tokenGenerator) : IAuthService
    {
        public Task<bool> UserExistsAsync(Guid id, CancellationToken ct) => userRepository.ExistsAsync(id, ct);

        public async Task RegisterAsync(RegisterUserDto credentials, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(credentials.Password))
                throw new ValidationException("Password is required.", nameof(credentials.Password));

            var user = User.Create(credentials.Login, passwordHasher.Hash(credentials.Password), credentials.Role);
            if (!await userRepository.TryCreateAsync(user, ct))
                throw new ValidationException("Login is already in use.", nameof(credentials.Login));
        }

        public async Task<TokenResponseDto> LoginAsync(LoginDto credentials, CancellationToken ct)
        {
            var user = await userRepository.FindByLoginAsync(credentials.Login, ct);
            if (user is null)
                throw new ValidationException("Invalid login or password.");

            var verification = passwordHasher.Verify(credentials.Password, user.PasswordHash);
            if (verification == PasswordVerification.Failed)
                throw new ValidationException("Invalid login or password.");

            if (verification == PasswordVerification.SuccessRehashNeeded)
                await userRepository.UpdatePasswordHashAsync(user.Id, user.PasswordHash, passwordHasher.Hash(credentials.Password), ct);

            return new TokenResponseDto(tokenGenerator.Generate(user));
        }
    }
}
