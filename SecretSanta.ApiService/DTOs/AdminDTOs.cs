using System.ComponentModel.DataAnnotations;

namespace SecretSanta.ApiService.DTOs;

public sealed record ParticipantDto(int UserId, string DisplayName);

public sealed class UpdateUserRequest
{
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
}

public sealed record AdminUserDto(int UserId, string DisplayName, string? RealName,
    string? Email, bool IsAdmin, bool IsBlocked, int GameCount);

public static class GameMapping
{
    public static GameListDto ToDto(Game game) => new()
    {
        GameId = game.GameId,
        Name = game.Name,
        CreatedAt = game.CreatedAt,
        IsDrawn = game.IsDrawn,
        AutoStartAt = game.AutoStartAt,
        CreatorId = game.CreatorId,
        GiftCost = game.GiftCost,
        Participants = game.UserGames.OrderBy(x => x.UserId).Select(x => x.User.DisplayName).ToList(),
        Members = game.UserGames.OrderBy(x => x.UserId)
            .Select(x => new ParticipantDto(x.UserId, x.User.DisplayName)).ToList()
    };
}
