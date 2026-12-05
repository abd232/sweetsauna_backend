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
///   mocean-from, mocean-to ("+" and country code, e.g. +970593077392), mocean-text, mocean-resp-format=json
/// Success = messages[0].status == 0.
///
/// Settings (never commit the token — use user-secrets or environment variables):
///   Mocean:ApiToken   your API token
///   Mocean:From       sender name shown on the phone (default "SweetSauna")
/// </summary>
public sealed class MoceanSmsSender : ISmsSender
{
    public const string Endpoint = "https://rest.moceanapi.com/rest/2/sms";

    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<MoceanSmsSender> _logger;

    public MoceanSmsSender(
        HttpClient httpClient,
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<MoceanSmsSender> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _environment = environment;
        _logger = logger;
    }

    public async Task<string?> SendAsync(string internationalNumber, string text, CancellationToken ct)
    {
        var apiToken = _configuration["Mocean:ApiToken"];
        var from = _configuration["Mocean:From"] ?? "SweetSauna";
        // internationalNumber already has the country code (972 or 970, see
        // PhoneNumbers.ToInternational), so only the "+" is added: "+972501234567".
        var to = "+" + internationalNumber;

        _logger.LogInformation("SMS: starting. To: {To}, From: {From}", to, from);

        if (string.IsNullOrWhiteSpace(apiToken))
        {
            _logger.LogError("SMS: Mocean:ApiToken is missing.");
            return "SMS service not configured";
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["mocean-from"] = from,
                ["mocean-to"] = to,
                ["mocean-text"] = text,
                // No mocean-charset: Mocean detects Arabic by itself (same as the old working SchoolPortal code).
                ["mocean-resp-format"] = "json",
            }),
        };
        request.Headers.Authorization = new("Bearer", apiToken);

        // The text contains the sign-in code, so it's only logged while developing.
        if (_environment.IsDevelopment())
            _logger.LogInformation("SMS: sending to Mocean. To: {To}, From: {From}, Text: #{Text}#", to, from, text);
        else
            _logger.LogInformation("SMS: sending to Mocean. To: {To}, From: {From}", to, from);

        try
        {
            using var response = await _httpClient.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            // Mocean's full answer (no token or code in it) — the most useful line when something fails.
            _logger.LogInformation("SMS: Mocean response. HTTP {StatusCode}, Body: {Body}", (int)response.StatusCode, body);

            using var json = JsonDocument.Parse(body);
            var message = json.RootElement.GetProperty("messages")[0];
            var status = message.GetProperty("status").GetInt32();
            if (status == 0)
            {
                _logger.LogInformation("SMS: sent successfully to {To}", to);
                return null;
            }

            var error = message.TryGetProperty("err_msg", out var e) ? e.GetString() : $"status {status}";
            _logger.LogError("SMS: Mocean refused. To: {To}, Status: {Status}, Error: {Error}", to, status, error);
            return error;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException
                                       or InvalidOperationException or IndexOutOfRangeException or TaskCanceledException)
        {
            _logger.LogError(ex, "SMS: request to Mocean failed. To: {To}", to);
            return "SMS service unavailable";
        }
    }
}

/// <summary>
/// Development only, when no Mocean token is set: writes the SMS to the backend console instead of sending it.
/// </summary>
public sealed class ConsoleSmsSender : ISmsSender
{
    private readonly ILogger<ConsoleSmsSender> _logger;

    public ConsoleSmsSender(ILogger<ConsoleSmsSender> logger)
    {
        _logger = logger;
    }

    public Task<string?> SendAsync(string internationalNumber, string text, CancellationToken ct)
    {
        _logger.LogWarning("DEV SMS (not sent, no Mocean:ApiToken) to {Number}: {Text}", internationalNumber, text);
        return Task.FromResult<string?>(null);
    }
}
