using System.ComponentModel.DataAnnotations;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using SecretSanta.Web.Localization;
using SecretSanta.Web.Models;

namespace SecretSanta.Web.Components.Pages;

public partial class Game : IAsyncDisposable
{
    [Inject] private IHttpClientFactory ClientFactory { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private NavigationManager Nav { get; set; } = null!;
    [Parameter] public int GameId { get; set; }
    private GameListDto? game;
    private List<UserGiftDto> myGifts = [];
    private ReceiverGiftDto assignment = new();
    private GiftForm giftForm = new();
    private string token = "", error = "", notice = "", inviteLink = "";
    private int userId, loadedGameId;
    private bool loading = true, canManage, isParticipant, savingGift, inviteBusy, copied, showDraw, drawing, noticeError;
    private readonly CancellationTokenSource stop = new();
    private Task? refreshTask;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender && loadedGameId == GameId) return;
        loadedGameId = GameId;
        try
        {
            token = await JS.InvokeAsync<string?>("localStorage.getItem", "authToken") ?? "";
            int.TryParse(await JS.InvokeAsync<string?>("localStorage.getItem", "userId"), out userId);
            inviteLink = "";
            if (string.IsNullOrEmpty(token)) error = Localizer["unauthorized"];
            else
            {
                await LoadAsync();
                refreshTask ??= RefreshAsync();
            }
        }
        catch { error = Localizer["ConnectionError"]; }
        loading = false;
        StateHasChanged();
    }

    private HttpClient Client()
    {
        var client = ClientFactory.CreateClient("api");
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private async Task RefreshAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(stop.Token))
                await InvokeAsync(async () => { await LoadAsync(); StateHasChanged(); });
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    private async Task LoadAsync()
    {
        try
        {
            using var client = Client();
            using var response = await client.GetAsync($"api/games/{GameId}", stop.Token);
            if (!response.IsSuccessStatusCode)
            {
                game = null;
                error = Localizer[await ApiErrorReader.ReadCodeAsync(response)];
                return;
            }
            game = await response.Content.ReadFromJsonAsync<GameListDto>(stop.Token);
            if (game is null) { error = Localizer["game_not_found"]; return; }
            var status = await client.GetFromJsonAsync<AccountStatus>("api/auth/validate", stop.Token);
            canManage = game.CreatorId == userId || status?.IsAdmin == true;
            isParticipant = game.Members.Any(x => x.UserId == userId);
            if (isParticipant)
            {
                myGifts = await client.GetFromJsonAsync<List<UserGiftDto>>($"api/gifts/{GameId}/gifts", stop.Token) ?? [];
                if (game.IsDrawn)
                    assignment = await client.GetFromJsonAsync<ReceiverGiftDto>($"api/assignments/giver/{GameId}", stop.Token) ?? new();
            }
            error = "";
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch { error = Localizer["ConnectionError"]; }
    }

    private async Task AddGiftAsync()
    {
        if (savingGift) return;
        savingGift = true;
        try
        {
            using var client = Client();
            using var response = await client.PostAsJsonAsync($"api/gifts/{GameId}/gifts", giftForm);
            if (await SucceededAsync(response))
            {
                giftForm = new();
                await LoadAsync();
                notice = Localizer["WishSaved"];
            }
        }
        catch { ConnectionError(); }
        finally { savingGift = false; }
    }

    private async Task DeleteGiftAsync(int id)
    {
        savingGift = true;
        try
        {
            using var client = Client();
            using var response = await client.DeleteAsync($"api/gifts/{GameId}/gifts/{id}");
            if (await SucceededAsync(response)) await LoadAsync();
        }
        catch { ConnectionError(); }
        finally { savingGift = false; }
    }

    private async Task CreateInviteAsync()
    {
        inviteBusy = true;
        try
        {
            using var client = Client();
            using var response = await client.PostAsync($"api/games/{GameId}/invite", null);
            if (await SucceededAsync(response))
            {
                var data = await response.Content.ReadFromJsonAsync<InviteResult>();
                if (data is not null) inviteLink = $"{Nav.BaseUri}mygames?inviteToken={Uri.EscapeDataString(data.InviteToken)}";
            }
        }
        catch { ConnectionError(); }
        finally { inviteBusy = false; }
    }

    private async Task CopyInviteAsync()
    {
        try { copied = await JS.InvokeAsync<bool>("secretSanta.copyText", inviteLink); }
        catch { copied = false; }
        notice = copied ? Localizer["InviteCopied"] : Localizer["ManualCopyHint"];
        noticeError = false;
    }

    private async Task StartDrawAsync()
    {
        if (drawing) return;
        drawing = true;
        try
        {
            using var client = Client();
            using var response = await client.PostAsync($"api/assignments/draw/{GameId}", null);
            if (await SucceededAsync(response)) notice = Localizer["DrawSuccess"];
            showDraw = false;
            await LoadAsync();
        }
        catch { ConnectionError(); }
        finally { drawing = false; }
    }

    private async Task<bool> SucceededAsync(HttpResponseMessage response)
    {
        noticeError = !response.IsSuccessStatusCode;
        if (noticeError) notice = Localizer[await ApiErrorReader.ReadCodeAsync(response)];
        return !noticeError;
    }

    private void ConnectionError() { notice = Localizer["ConnectionError"]; noticeError = true; }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        if (refreshTask is not null) await refreshTask;
        stop.Dispose();
    }

    private sealed class GiftForm
    {
        [Required, MaxLength(300)] public string GiftName { get; set; } = "";
        [Required, MaxLength(300)] public string DeliveryMethod { get; set; } = "";
    }
}
