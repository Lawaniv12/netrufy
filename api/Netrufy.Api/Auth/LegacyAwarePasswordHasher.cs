using Microsoft.AspNetCore.Identity;
using Netrufy.Api.Data;

namespace Netrufy.Api.Auth;

/// <summary>
/// Accepts the bcrypt hashes that Supabase Auth stored, so imported users keep their passwords.
/// A successful bcrypt login is rehashed into ASP.NET Identity's format automatically.
/// </summary>
public class LegacyAwarePasswordHasher : PasswordHasher<AppUser>
{
    public override PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
    {
        if (hashedPassword.StartsWith("$2", StringComparison.Ordinal))
        {
            try
            {
                return BCrypt.Net.BCrypt.Verify(providedPassword, hashedPassword)
                    ? PasswordVerificationResult.SuccessRehashNeeded
                    : PasswordVerificationResult.Failed;
            }
            catch (BCrypt.Net.SaltParseException)
            {
                return PasswordVerificationResult.Failed;
            }
        }
        return base.VerifyHashedPassword(user, hashedPassword, providedPassword);
    }
}
