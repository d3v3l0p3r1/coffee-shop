using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CoffeeShop.Web.Shared;

namespace CoffeeShop.Admin.Api;

/// <summary>
/// Typed client for the back office: Catalog's admin, store, staff and audit endpoints (T22), and Payments' day close and tips export (T27). Failures are
/// <see cref="ApiException"/> with the server's message and field errors (mapped onto the form fields).
/// </summary>
public sealed class AdminApi(HttpClient http)
{
    private const string Catalog = "api/catalog";

    public Uri BaseAddress => http.BaseAddress!;

    /// <summary>An image URL of the API (relative to the host) as the browser loads it.</summary>
    public string ImageUrl(string url) => new Uri(BaseAddress, url).ToString();

    // Categories

    public Task<List<Category>> GetCategoriesAsync(CancellationToken ct = default) => GetAsync<List<Category>>($"{Catalog}/admin/categories", ct);

    public Task<Category> CreateCategoryAsync(CategoryRequest body, CancellationToken ct = default) => SendAsync<Category>(HttpMethod.Post, $"{Catalog}/admin/categories", body, ct);

    public Task<Category> UpdateCategoryAsync(Guid id, CategoryRequest body, CancellationToken ct = default) => SendAsync<Category>(HttpMethod.Put, $"{Catalog}/admin/categories/{id}", body, ct);

    /// <summary>Deactivates the category; 409 while it still has live items.</summary>
    public Task DeleteCategoryAsync(Guid id, CancellationToken ct = default) => SendAsync(HttpMethod.Delete, $"{Catalog}/admin/categories/{id}", null, ct);

    // Items

    public Task<List<Item>> GetItemsAsync(bool includeDeleted = false, CancellationToken ct = default) =>
        GetAsync<List<Item>>($"{Catalog}/admin/items" + (includeDeleted ? "?includeDeleted=true" : ""), ct);

    public Task<Item> GetItemAsync(Guid id, CancellationToken ct = default) => GetAsync<Item>($"{Catalog}/admin/items/{id}", ct);

    /// <summary>Creates the item; the client id makes a retry harmless.</summary>
    public Task<Item> CreateItemAsync(ItemRequest body, CancellationToken ct = default) => SendAsync<Item>(HttpMethod.Post, $"{Catalog}/admin/items", body, ct);

    public Task<Item> UpdateItemAsync(Guid id, ItemRequest body, CancellationToken ct = default) => SendAsync<Item>(HttpMethod.Put, $"{Catalog}/admin/items/{id}", body, ct);

    /// <summary>Soft delete; 409 while the item is part of a live combo.</summary>
    public Task DeleteItemAsync(Guid id, CancellationToken ct = default) => SendAsync(HttpMethod.Delete, $"{Catalog}/admin/items/{id}", null, ct);

    public Task SetAvailabilityAsync(Guid id, bool isAvailable, string? reason = null, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Patch, $"{Catalog}/admin/items/{id}/availability", new AvailabilityRequest(isAvailable, reason), ct);

    /// <summary>JPEG, PNG or WebP up to 5 MB; the server stores 800 px and 200 px WebP copies.</summary>
    public async Task<ImageResponse> UploadImageAsync(Guid itemId, Stream content, string fileName, string contentType, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Catalog}/admin/items/{itemId}/image") { Content = form };
        using var response = await SendRawAsync(request, ct);
        return await ReadAsync<ImageResponse>(response, ct);
    }

    // Modifier groups

    public Task<List<ModifierGroup>> GetModifierGroupsAsync(CancellationToken ct = default) => GetAsync<List<ModifierGroup>>($"{Catalog}/admin/modifier-groups", ct);

    public Task<ModifierGroup> CreateModifierGroupAsync(ModifierGroupRequest body, CancellationToken ct = default) =>
        SendAsync<ModifierGroup>(HttpMethod.Post, $"{Catalog}/admin/modifier-groups", body, ct);

    public Task<ModifierGroup> UpdateModifierGroupAsync(Guid id, ModifierGroupRequest body, CancellationToken ct = default) =>
        SendAsync<ModifierGroup>(HttpMethod.Put, $"{Catalog}/admin/modifier-groups/{id}", body, ct);

    /// <summary>Deletes the group and removes it from its items.</summary>
    public Task DeleteModifierGroupAsync(Guid id, CancellationToken ct = default) => SendAsync(HttpMethod.Delete, $"{Catalog}/admin/modifier-groups/{id}", null, ct);

    // Store

    /// <summary>The caller's store with today's business date, rates and rule table (any signed-in role).</summary>
    public Task<Store> GetCurrentStoreAsync(CancellationToken ct = default) => GetAsync<Store>($"{Catalog}/stores/current", ct);

    /// <summary>Owner or Admin.</summary>
    public Task<Store> UpdateStoreAsync(StoreRequest body, CancellationToken ct = default) => SendAsync<Store>(HttpMethod.Put, $"{Catalog}/stores/{body.Id}", body, ct);

    /// <summary>Adds or changes a future rate (Owner); today's and past rates answer 409.</summary>
    public Task<Store> AddTaxRateAsync(Guid storeId, TaxRate rate, CancellationToken ct = default) =>
        SendAsync<Store>(HttpMethod.Post, $"{Catalog}/stores/{storeId}/tax-rates", rate, ct);

    public Task DeleteTaxRateAsync(Guid storeId, DateOnly effectiveFrom, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"{Catalog}/stores/{storeId}/tax-rates/{effectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}", null, ct);

    /// <summary>Replaces the whole category × mode matrix (Owner).</summary>
    public Task<Store> SetTaxRulesAsync(Guid storeId, IReadOnlyList<TaxRule> rules, CancellationToken ct = default) =>
        SendAsync<Store>(HttpMethod.Put, $"{Catalog}/stores/{storeId}/tax-rules", new TaxRulesRequest(rules), ct);

    // Staff

    public Task<List<StaffMember>> GetStaffAsync(CancellationToken ct = default) => GetAsync<List<StaffMember>>($"{Catalog}/staff", ct);

    public Task<StaffMember> CreateStaffAsync(CreateStaffRequest body, CancellationToken ct = default) => SendAsync<StaffMember>(HttpMethod.Post, $"{Catalog}/staff", body, ct);

    public Task<StaffMember> UpdateStaffAsync(Guid id, UpdateStaffRequest body, CancellationToken ct = default) =>
        SendAsync<StaffMember>(HttpMethod.Put, $"{Catalog}/staff/{id}", body, ct);

    public Task SetPinAsync(Guid id, string pin, CancellationToken ct = default) => SendAsync(HttpMethod.Post, $"{Catalog}/staff/{id}/pin", new SetPinRequest(pin), ct);

    // Audit

    /// <summary>Owner: the catalog audit log of the store, newest first, 50 per page.</summary>
    public Task<AuditPage> GetAuditAsync(AuditQuery query, Guid? cursor = null, CancellationToken ct = default)
    {
        var parts = new List<string>();
        void Add(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                parts.Add($"{name}={Uri.EscapeDataString(value.Trim())}");
            }
        }

        Add("entity", query.Entity);
        Add("entityId", query.EntityId);
        Add("actor", query.Actor);
        Add("from", query.From?.ToString("O", CultureInfo.InvariantCulture));
        Add("to", query.To?.ToString("O", CultureInfo.InvariantCulture));
        Add("cursor", cursor?.ToString());
        return GetAsync<AuditPage>($"{Catalog}/admin/audit" + (parts.Count > 0 ? "?" + string.Join('&', parts) : ""), ct);
    }

    // Day close (Payments, T27)

    private const string DayCloses = "api/payments/day-closes";

    /// <summary>Manager: the X report of a day (default today), what stops its close, and the Z report in force.</summary>
    public Task<DayPreview> GetDayPreviewAsync(DateOnly? businessDate = null, CancellationToken ct = default) =>
        GetAsync<DayPreview>($"{DayCloses}/preview" + (businessDate is { } d ? $"?businessDate={Day(d)}" : ""), ct);

    /// <summary>Manager: closes the day; 409 with the reasons while drawers are open or a card payment runs.</summary>
    public Task<DayCloseInfo> CloseDayAsync(DateOnly? businessDate, CancellationToken ct = default) =>
        SendAsync<DayCloseInfo>(HttpMethod.Post, DayCloses, new CloseDayRequest(businessDate), ct);

    /// <summary>Owner: reopens a closed day; the version is kept as superseded.</summary>
    public Task<DayCloseInfo> ReopenDayAsync(Guid id, string reason, CancellationToken ct = default) =>
        SendAsync<DayCloseInfo>(HttpMethod.Post, $"{DayCloses}/{id}/reopen", new ReopenDayRequest(reason), ct);

    /// <summary>Manager: every version of the days in the range, newest first (at most 93 days).</summary>
    public Task<List<DayCloseInfo>> GetDayClosesAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        GetAsync<List<DayCloseInfo>>($"{DayCloses}?from={Day(from)}&to={Day(to)}", ct);

    /// <summary>The Z report PDF of a day close.</summary>
    public Task<byte[]> GetDayClosePdfAsync(Guid id, CancellationToken ct = default) => GetBytesAsync($"{DayCloses}/{id}.pdf", ct);

    /// <summary>Tips per staff and day for payroll, as CSV (UTF-8 with BOM).</summary>
    public Task<byte[]> GetTipsCsvAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        GetBytesAsync($"api/payments/exports/tips?from={Day(from)}&to={Day(to)}&format=csv", ct);

    // Sales tax report (Payments, T28)

    private const string SalesTax = "api/payments/reports/sales-tax";

    /// <summary>Manager: the period's figures from the closed Z reports.</summary>
    public Task<SalesTaxReport> GetSalesTaxAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        GetAsync<SalesTaxReport>($"{SalesTax}?from={Day(from)}&to={Day(to)}", ct);

    /// <summary>The same report as <c>csv</c> or <c>pdf</c>.</summary>
    public Task<byte[]> GetSalesTaxFileAsync(DateOnly from, DateOnly to, string format, CancellationToken ct = default) =>
        GetBytesAsync($"{SalesTax}?from={Day(from)}&to={Day(to)}&format={format}", ct);

    public Task<List<SalesTaxSignoff>> GetSalesTaxSignoffsAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        GetAsync<List<SalesTaxSignoff>>($"{SalesTax}/signoffs?from={Day(from)}&to={Day(to)}", ct);

    /// <summary>Owner: records the accountant's review of the period.</summary>
    public Task<SalesTaxSignoff> SignOffSalesTaxAsync(SalesTaxSignoffRequest body, CancellationToken ct = default) =>
        SendAsync<SalesTaxSignoff>(HttpMethod.Post, $"{SalesTax}/signoffs", body, ct);

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task<byte[]> GetBytesAsync(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await SendRawAsync(request, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await SendRawAsync(request, ct);
        return await ReadAsync<T>(response, ct);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, body.GetType(), options: CoffeeShopApi.Json) };
        using var response = await SendRawAsync(request, ct);
        return await ReadAsync<T>(response, ct);
    }

    private async Task SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: CoffeeShopApi.Json);
        }

        using var response = await SendRawAsync(request, ct);
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw await ApiException.FromAsync(response, ct);
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.Content.ReadFromJsonAsync<T>(CoffeeShopApi.Json, ct) ?? throw new ApiException(response.StatusCode, "The server sent an empty answer.");
}
