using backend.Common;
using backend.Data;
using backend.Features.Auth;
using backend.Features.Customers;
using backend.Features.Shop;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// Database: PostgreSQL via EF Core + Npgsql.
// Set the connection string with user-secrets or the ConnectionStrings__DefaultConnection env var; never commit it.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? (EF.IsDesignTime
        ? "Host=localhost;Database=sweet_sauna" // `dotnet ef migrations add` doesn't connect
        : throw new InvalidOperationException(
            "Missing ConnectionStrings:DefaultConnection. Run: dotnet user-secrets set \"ConnectionStrings:DefaultConnection\"\"Host=...;Database=...;Username=...;Password=...\""));

builder.Services.AddDbContext<AppDbContext>(options => options
    .UseNpgsql(connectionString)
    .UseSnakeCaseNamingConvention());

// Login, 2FA, session cookies, admin policy, CSRF, rate limiting — see Features/Auth/AuthSetup.cs.
builder.Services.AddAppAuth();
// Customer sign-in with phone + SMS code, remembered devices — see Features/Customers/CustomerAuth.cs.
builder.Services.AddCustomerAuth(builder.Configuration, builder.Environment);

builder.Services.AddControllers(options =>
{
    // Validation error keys use the JSON (camelCase) names, e.g. "arabicName", so the admin form can
    // show each message under its field.
    options.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider());
    // Every POST / PUT / DELETE must carry the anti-forgery token.
    options.AddCsrfValidation();
});
builder.Services.AddProblemDetails();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// The React dev server calls the API from another origin.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()));

// Product images live here (same layout as Django's MEDIA_ROOT); ImageStorage saves admin uploads into it.
var mediaRoot = Path.GetFullPath(
    builder.Configuration["Media:RootPath"] ?? "media", builder.Environment.ContentRootPath);
builder.Services.AddSingleton(new ImageStorage(mediaRoot));

// WhatsApp number + public site address (appsettings "Shop") — see Features/Shop/ShopOptions.cs.
builder.Services.Configure<ShopOptions>(builder.Configuration.GetSection(ShopOptions.Section));

var app = builder.Build();

// `dotnet run -- create-admin <username>`: create an admin account from the server, then exit.
// There is no sign-up page for admins.
if (args is ["create-admin", var adminUserName])
{
    Environment.ExitCode = await AdminCommands.CreateAdminAsync(app.Services, adminUserName);
    return;
}

// `dotnet run -- reset-admin <username>`: new password + 2FA set up again (forgotten password / lost codes).
if (args is ["reset-admin", var resetUserName])
{
    Environment.ExitCode = await AdminCommands.ResetAdminAsync(app.Services, resetUserName);
    return;
}

// `dotnet run -- shrink-images`: shrink the product images uploaded before uploads were shrunk automatically.
if (args is ["shrink-images"])
{
    Environment.ExitCode = await backend.Features.Admin.ShrinkImagesCommand.RunAsync(app.Services);
    return;
}

// Configure the HTTP request pipeline.
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// Product images, served the same way Django served MEDIA_URL.
Directory.CreateDirectory(mediaRoot);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(mediaRoot),
    RequestPath = MediaUrls.RequestPath,
});

app.UseCors();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();

app.Run();
