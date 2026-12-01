using backend.Common;
using backend.Data;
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

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// The React dev server calls the API from another origin.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

// Configure the HTTP request pipeline.
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// Product images, served the same way Django served MEDIA_URL.
var mediaRoot = Path.GetFullPath(
    builder.Configuration["Media:RootPath"] ?? "media", builder.Environment.ContentRootPath);
Directory.CreateDirectory(mediaRoot);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(mediaRoot),
    RequestPath = MediaUrls.RequestPath,
});

app.UseCors();

app.UseAuthorization();

app.MapControllers();

app.Run();
