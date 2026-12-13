namespace EventsService.Application.Interfaces.Auth
{
    public interface IPasswordHasher
    {
        public string Hash(string password);
        public PasswordVerification Verify(string password, string passwordHash);
    }
}
