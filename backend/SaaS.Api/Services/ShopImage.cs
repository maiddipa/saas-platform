using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SaaS.Api.Services;

public static class ShopImage
{
    public static async Task<(string Url, string PublicId)?> UploadAsync(IConfiguration config, IHttpClientFactory clients, ILogger logger, Guid companyId, IFormFile file)
    {
        var cloud = config["Cloudinary:CloudName"]; var key = config["Cloudinary:ApiKey"]; var secret = config["Cloudinary:ApiSecret"];
        if (string.IsNullOrWhiteSpace(cloud) || string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(secret)) return null;
        var publicId = $"shops/{companyId:N}/{Guid.NewGuid():N}";
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var signature = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"public_id={publicId}&timestamp={timestamp}{secret}"))).ToLowerInvariant();
        try
        {
            using var client = clients.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(40);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(publicId), "public_id");
            form.Add(new StringContent(timestamp), "timestamp");
            form.Add(new StringContent(key), "api_key");
            form.Add(new StringContent(signature), "signature");
            using var stream = file.OpenReadStream();
            form.Add(new StreamContent(stream), "file", "product-image");
            using var response = await client.PostAsync($"https://api.cloudinary.com/v1_1/{Uri.EscapeDataString(cloud)}/image/upload", form);
            if (!response.IsSuccessStatusCode) { logger.LogWarning("Cloudinary upload HTTP {Status}.", (int)response.StatusCode); return null; }
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var url = json.RootElement.GetProperty("secure_url").GetString();
            var id = json.RootElement.GetProperty("public_id").GetString();
            return url is not null && id is not null && ApiHelpers.ValidUrl(url) ? (url, id) : null;
        }
        catch (Exception ex) { logger.LogWarning("Cloudinary upload failed: {ErrorType}.", ex.GetType().Name); return null; }
    }
}
