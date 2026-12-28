using Microsoft.AspNetCore.Identity;

public sealed class ApplicationUser : IdentityUser
{
    public required string FullName { get; set; }
    public string? ProfilePhoto { get; set; }
    public bool IsActive { get; set; } = true;
}
