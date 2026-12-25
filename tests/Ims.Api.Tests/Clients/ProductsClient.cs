using Ims.Api.Tests.Harness;
using Ims.Application.Features.Catalog;

namespace Ims.Api.Tests.Clients;

public sealed class ProductsClient(ApiClient api)
{
    public Task<ApiResponse> ListAsync(string? search = null, bool? active = null, Guid? categoryId = null, int page = 1, int pageSize = 50)
    {
        var query = $"?page={page}&pageSize={pageSize}";
        if (search is not null) query += $"&search={Uri.EscapeDataString(search)}";
        if (active is not null) query += $"&active={active.ToString()!.ToLowerInvariant()}";
        if (categoryId is not null) query += $"&categoryId={categoryId}";
        return api.GetAsync("/api/products" + query);
    }

    public Task<ApiResponse> GetAsync(Guid id) => api.GetAsync($"/api/products/{id}");
    public Task<ApiResponse> LookupAsync(string code) => api.GetAsync($"/api/products/lookup?code={Uri.EscapeDataString(code)}");

    /// <summary>Looks a code up and returns the product; fails the test when no product owns it.</summary>
    public async Task<ProductDto> FindAsync(string code)
    {
        var result = (await LookupAsync(code)).Data<ProductLookupResult>();
        Assert.True(result.Found, $"No product owns the code '{code}'.");
        return result.Product!;
    }
    public Task<ApiResponse> CreateAsync(ProductSaveRequest request) => api.PostAsync("/api/products", request);

    /// <summary>A save with an <c>If-Match</c> header: the given token, or the product's current one when a test does not care.</summary>
    public Task<ApiResponse> UpdateAsync(Guid id, ProductSaveRequest request, string? ifMatch = null) => UpdateRawAsync(id, request, ifMatch);

    /// <summary>The same with a body the contract does not know (extra keys).</summary>
    public async Task<ApiResponse> UpdateRawAsync(Guid id, object body, string? ifMatch = null)
    {
        ifMatch ??= await CurrentTokenAsync(id);
        return await api.SendAsync(HttpMethod.Put, $"/api/products/{id}", body, r => r.Headers.TryAddWithoutValidation("If-Match", Quote(ifMatch)));
    }

    /// <summary>A save with NO If-Match header at all, to test that the server demands one (428).</summary>
    public Task<ApiResponse> UpdateWithoutIfMatchAsync(Guid id, ProductSaveRequest request) => api.PutAsync($"/api/products/{id}", request);

    /// <summary>The token the product has now (the ETag of a read); a placeholder when it cannot be read, so a 403 or 404 still comes from the endpoint and not from a missing header.</summary>
    private async Task<string> CurrentTokenAsync(Guid id) => (await GetAsync(id)).Header("ETag") ?? "unreadable";

    private static string Quote(string token) => token == "*" || token.StartsWith('"') ? token : $"\"{token}\"";
}
