using System.ComponentModel.DataAnnotations;

namespace SecretSanta.Web.Models;

public sealed class AdminUserDto
{
    public int UserId { get; set; }
    [Required, StringLength(100, MinimumLength = 2)]
    public string DisplayName { get; set; } = "";
    [StringLength(200)] public string? RealName { get; set; }
    [EmailAddress, StringLength(320)] public string? Email { get; set; }
    private string? newPassword;
    [StringLength(200, MinimumLength = 8)]
    [RegularExpression(@"[\s\S]*\S[\s\S]*")]
    public string? NewPassword
    {
        get => newPassword;
        set => newPassword = string.IsNullOrEmpty(value) ? null : value;
    }
    public bool IsAdmin { get; set; }
    public bool IsBlocked { get; set; }
    public int GameCount { get; set; }

    public AdminUserDto Copy() => (AdminUserDto)MemberwiseClone();
}

public sealed class AdminPage<T>
{
    public List<T> Items { get; set; } = [];
    public int Total { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}
