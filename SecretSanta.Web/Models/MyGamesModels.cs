namespace SecretSanta.Web.Models;

public sealed class UserGiftDto
{
    public int UserGiftId { get; set; }
    public string GiftName { get; set; } = string.Empty;
    public string DeliveryMethod { get; set; } = string.Empty;
}

public sealed class ReceiverGiftDto
{
    // Property names match the current API response contract.
    public string RecieverName { get; set; } = string.Empty;
    public List<UserGiftDto> RecieverGifts { get; set; } = [];
}

public sealed class GameListDto
{
    public int GameId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public bool IsDrawn { get; set; }
    public DateTime? AutoStartAt { get; set; }
    public bool IsAnonymous { get; set; }
    public int CreatorId { get; set; }
    public int GiftCost { get; set; }
    public List<string> Participants { get; set; } = [];
    public List<ParticipantDto> Members { get; set; } = [];
}

public sealed class CreateGameRequest
{
    public string Name { get; set; } = string.Empty;
    public int GiftCost { get; set; }
    public DateTimeOffset? AutoStartAt { get; set; }
}

public sealed record ParticipantDto(int UserId, string DisplayName);

public sealed class AccountStatus
{
    public bool Valid { get; set; }
    public bool IsAdmin { get; set; }
}

internal sealed class InviteResult
{
    public string InviteToken { get; set; } = string.Empty;
}

