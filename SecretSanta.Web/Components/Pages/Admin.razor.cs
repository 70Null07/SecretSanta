using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using SecretSanta.Web.Localization;
using SecretSanta.Web.Models;

namespace SecretSanta.Web.Components.Pages;

public partial class Admin
{
    [Inject] private IHttpClientFactory ClientFactory { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    private bool authorized, busy = true, saving, failed, showUsers = true;
    private string token = "", search = "", message = "", formError = "";
    private int userId, page = 1;
    private AdminPage<AdminUserDto> users = new();
    private AdminPage<GameListDto> games = new();
    private AdminUserDto? editUser;
    private GameListDto? pendingDelete;
    private int Total => showUsers ? users.Total : games.Total;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        try
        {
            token = await JS.InvokeAsync<string?>("localStorage.getItem", "authToken") ?? "";
            int.TryParse(await JS.InvokeAsync<string?>("localStorage.getItem", "userId"), out userId);
            await LoadAsync();
        }
        catch { message = Localizer["ConnectionError"]; failed = true; busy = false; }
        StateHasChanged();
    }

    private HttpClient Client()
    {
        var client = ClientFactory.CreateClient("api");
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private async Task LoadAsync()
    {
        busy = true;
        try
        {
            using var client = Client();
            using var validation = await client.GetAsync("api/auth/validate");
            authorized = validation.IsSuccessStatusCode &&
                (await validation.Content.ReadFromJsonAsync<AccountStatus>())?.IsAdmin == true;
            if (!authorized) { users = new(); games = new(); return; }
            var resource = showUsers ? "users" : "games";
            using var response = await client.GetAsync($"api/admin/{resource}?page={page}&search={Uri.EscapeDataString(search.Trim())}");
            if (!response.IsSuccessStatusCode)
            {
                failed = true;
                message = Localizer[await ApiErrorReader.ReadCodeAsync(response)];
                if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
                    authorized = false;
                return;
            }
            if (showUsers) users = await response.Content.ReadFromJsonAsync<AdminPage<AdminUserDto>>() ?? new();
            else games = await response.Content.ReadFromJsonAsync<AdminPage<GameListDto>>() ?? new();
        }
        catch { message = Localizer["ConnectionError"]; failed = true; }
        finally { busy = false; }
    }

    private async Task SwitchAsync(bool value) { showUsers = value; page = 1; search = ""; message = ""; await LoadAsync(); }
    private async Task SearchAsync() { page = 1; message = ""; await LoadAsync(); }
    private async Task SearchKeyAsync(KeyboardEventArgs e) { if (e.Key == "Enter" && !busy) await SearchAsync(); }
    private async Task ChangePageAsync(int delta) { page += delta; await LoadAsync(); }
    private void CloseEdit() { editUser = null; formError = ""; }
    private void CloseDelete() { pendingDelete = null; formError = ""; }

    private async Task SaveUserAsync()
    {
        if (editUser is null || saving) return;
        saving = true;
        formError = "";
        try
        {
            using var client = Client();
            using var response = await client.PutAsJsonAsync($"api/admin/users/{editUser.UserId}", editUser);
            if (!response.IsSuccessStatusCode) { formError = Localizer[await ApiErrorReader.ReadCodeAsync(response)]; return; }
            CloseEdit();
            message = Localizer["ChangesSaved"];
            failed = false;
            await LoadAsync();
        }
        catch { formError = Localizer["ConnectionError"]; }
        finally { saving = false; }
    }

    private async Task DeleteGameAsync()
    {
        if (pendingDelete is null || saving) return;
        saving = true;
        formError = "";
        try
        {
            using var client = Client();
            using var response = await client.DeleteAsync($"api/admin/games/{pendingDelete.GameId}");
            if (!response.IsSuccessStatusCode) { formError = Localizer[await ApiErrorReader.ReadCodeAsync(response)]; return; }
            CloseDelete();
            message = Localizer["GameDeleted"];
            failed = false;
            if (games.Items.Count == 1 && page > 1) page--;
            await LoadAsync();
        }
        catch { formError = Localizer["ConnectionError"]; }
        finally { saving = false; }
    }
}
