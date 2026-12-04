using System.Text.Json;

namespace backend.Features.Customers;

/// <summary>Sends a text message. Returns null on success, or an error message.</summary>
public interface ISmsSender
{
    Task<string?> SendAsync(string internationalNumber, string text, CancellationToken ct);
}

/// <summary>
/// Sends SMS through MoceanAPI (https://moceanapi.com/docs/):
///   POST https://rest.moceanapi.com/rest/2/sms   (form fields, header "Authorization: Bearer &lt;token&gt;")
///   mocean-from, mocean-to (country code, no "+"), mocean-text, mocean-resp-format=json
/// Success = messages[0].status == 0.
///
/// Settings (never commit the token — use user-secrets or environment variables):
///   Mocean:ApiToken   your API token
///   Mocean:From       sender name shown on the phone (default "SweetSauna")
/// </summary>
public sealed class MoceanSmsSender(HttpClient http, IConfiguration config, ILogger<MoceanSmsSender> log) : ISmsSender
{
    public const string Endpoint = "https://rest.moceanapi.com/rest/2/sms";

    public async Task<string?> SendAsync(string internationalNumber, string text, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["mocean-from"] = config["Mocean:From"] ?? "SweetSauna",
                // internationalNumber already has the country code (972 or 970, see
                // PhoneNumbers.ToInternational), so only the "+" is added: "+972501234567".
                ["mocean-to"] = "+" + internationalNumber,
                ["mocean-text"] = text,
                ["mocean-charset"] = "UTF-8", // Arabic → sent as Unicode automatically
                ["mocean-resp-format"] = "json",
            }),
        };
        request.Headers.Authorization = new("Bearer", config["Mocean:ApiToken"]);

        try
        {
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            using var json = JsonDocument.Parse(body);
            var message = json.RootElement.GetProperty("messages")[0];
            var status = message.GetProperty("status").GetInt32();
            if (status == 0) return null;

            var error = message.TryGetProperty("err_msg", out var e) ? e.GetString() : $"status {status}";
            log.LogError("Mocean SMS failed: {Status} {Error}", status, error);
            return error;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException
                                       or InvalidOperationException or IndexOutOfRangeException or TaskCanceledException)
        {
            log.LogError(ex, "Mocean SMS request failed");
            return "SMS service unavailable";
        }
    }
}

/// <summary>
/// Development only, when no Mocean token is set: writes the SMS to the backend console instead of sending it.
/// </summary>
public sealed class ConsoleSmsSender(ILogger<ConsoleSmsSender> log) : ISmsSender
{
    public Task<string?> SendAsync(string internationalNumber, string text, CancellationToken ct)
    {
        log.LogWarning("DEV SMS (not sent, no Mocean:ApiToken) to {Number}: {Text}", internationalNumber, text);
        return Task.FromResult<string?>(null);
    }
}
