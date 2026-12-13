using EventsService.Application.Interfaces.Auth;
using Microsoft.AspNetCore.Identity;
using System.Security.Cryptography;
using System.Text;
using IPasswordHasher = EventsService.Application.Interfaces.Auth.IPasswordHasher;

namespace EventsService.Infrastructure.Security
{
    public sealed class IdentityPasswordHasher : IPasswordHasher
    {
        private readonly PasswordHasher<object> _hasher = new();

        // The built-in Identity hasher operates only on the password and hash.
        public string Hash(string password) => _hasher.HashPassword(null!, password);

        public PasswordVerification Verify(string password, string passwordHash)
        {
            // Existing accounts store a 32-byte SHA-256 digest encoded as 64 hex characters.
            if (passwordHash.Length == 64 && passwordHash.All(char.IsAsciiHexDigitUpper))
            {
                var legacyHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));
                return CryptographicOperations.FixedTimeEquals(legacyHash, Convert.FromHexString(passwordHash))
                    ? PasswordVerification.SuccessRehashNeeded
                    : PasswordVerification.Failed;
            }

            try
            {
                return _hasher.VerifyHashedPassword(null!, passwordHash, password) switch
                {
                    PasswordVerificationResult.Success => PasswordVerification.Success,
                    PasswordVerificationResult.SuccessRehashNeeded => PasswordVerification.SuccessRehashNeeded,
                    _ => PasswordVerification.Failed
                };
            }
            catch (FormatException)
            {
                return PasswordVerification.Failed;
            }
        }
    }
}
