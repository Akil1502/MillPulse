namespace MillPulse.Api.Users;

public sealed class AuthOptions
{
    public const string Section = "Auth";

    /// <summary>
    /// Seeds one demo account per role and lets the sign-in page sign in with them at a click. For the public demo
    /// and development only: anyone can then act as a manager.
    /// </summary>
    public bool Demo { get; set; }

    /// <summary>A first manager account, created at startup if no manager exists yet. Leave empty to skip.</summary>
    public BootstrapUser? Bootstrap { get; set; }

    public sealed class BootstrapUser
    {
        public string? UserName { get; set; }
        public string? DisplayName { get; set; }
        public string? Password { get; set; }
    }
}

/// <summary>The machine gateway's shared key (here the simulator), sent in the X-Gateway-Key header.</summary>
public sealed class GatewayOptions
{
    public const string Section = "Gateway";

    public string? Key { get; set; }
}
