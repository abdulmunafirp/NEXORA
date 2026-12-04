namespace Nexora.Identity.Domain.Passwords;

/// <summary>One failed password rule: a stable code and a message that is safe to show.</summary>
/// <param name="Code">Rule code, e.g. <c>password.too_short</c>.</param>
/// <param name="Message">Human-readable description of the rule.</param>
public sealed record PasswordRuleViolation(string Code, string Message);

/// <summary>
/// Password policy (IdentityAndAuthentication.md §1.2, Q2): length, character classes and "must not contain the
/// username". The history rule needs the stored hashes and is checked by the change-password use case.
/// </summary>
/// <param name="MinimumLength">Minimum number of characters (default 12).</param>
/// <param name="MaximumLength">Maximum number of characters (default 128).</param>
public sealed record PasswordPolicy(int MinimumLength = 12, int MaximumLength = 128)
{
    /// <summary>Returns every rule the password breaks (empty when it complies).</summary>
    public IReadOnlyList<PasswordRuleViolation> Check(string password, string username)
    {
        var violations = new List<PasswordRuleViolation>();
        password ??= string.Empty;
        if (password.Length < MinimumLength)
        {
            violations.Add(new("password.too_short", $"The password must be at least {MinimumLength} characters long."));
        }

        if (password.Length > MaximumLength)
        {
            violations.Add(new("password.too_long", $"The password must be at most {MaximumLength} characters long."));
        }

        AddIfMissing(violations, password.Any(char.IsUpper), "password.uppercase_required", "The password must contain an upper-case letter.");
        AddIfMissing(violations, password.Any(char.IsLower), "password.lowercase_required", "The password must contain a lower-case letter.");
        AddIfMissing(violations, password.Any(char.IsDigit), "password.digit_required", "The password must contain a digit.");
        AddIfMissing(violations, password.Any(IsSpecial), "password.special_required", "The password must contain a special character.");

        if (!string.IsNullOrWhiteSpace(username) && password.Contains(username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            violations.Add(new("password.contains_username", "The password must not contain the username."));
        }

        return violations;
    }

    private static bool IsSpecial(char c) => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c);

    private static void AddIfMissing(List<PasswordRuleViolation> violations, bool present, string code, string message)
    {
        if (!present)
        {
            violations.Add(new(code, message));
        }
    }
}
