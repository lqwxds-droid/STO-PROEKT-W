
using Green.Data;
using Green.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ==========================================
// SQLITE
// ==========================================

var dataDirectory = Environment.GetEnvironmentVariable("SQLITE_DATA_DIR");

if (string.IsNullOrWhiteSpace(dataDirectory))
{
    dataDirectory = Path.Combine(
        builder.Environment.ContentRootPath,
        "app_data"
    );
}

Directory.CreateDirectory(dataDirectory);

var dbPath = Path.Combine(dataDirectory, "GreenGarageDb.db");
var connectionString = $"Data Source={dbPath}";

Console.WriteLine($"CONTENT ROOT: {builder.Environment.ContentRootPath}");
Console.WriteLine($"SQLITE DATA DIR: {dataDirectory}");
Console.WriteLine($"SQLITE FULL PATH: {dbPath}");
Console.WriteLine($"DIRECTORY EXISTS: {Directory.Exists(dataDirectory)}");

// ==========================================
// DATABASE
// ==========================================

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlite(connectionString));

// ==========================================
// IDENTITY
// ==========================================

builder.Services.AddDefaultIdentity<ApplicationUser>(options =>
{
    options.SignIn.RequireConfirmedAccount = false;

    options.Password.RequireDigit = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequireUppercase = true;
    options.Password.RequiredLength = 8;

    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
})
.AddRoles<IdentityRole>()
.AddEntityFrameworkStores<ApplicationDbContext>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
});

// ==========================================
// MVC
// ==========================================

builder.Services.AddControllersWithViews();
builder.Services.AddRazorPages();

// ==========================================
// APPLICATION
// ==========================================

// Порт должен поступать от платформы через ASPNETCORE_URLS.
// Если переменная не задана, используем стандартный HTTP-порт.
var urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");

if (string.IsNullOrWhiteSpace(urls))
{
    builder.WebHost.UseUrls("http://0.0.0.0:8080");
}

var app = builder.Build();

Console.WriteLine("=== APPLICATION BUILT ===");

// ==========================================
// MIGRATIONS
// ==========================================

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;

    try
    {
        var dbContext = services.GetRequiredService<ApplicationDbContext>();

        await dbContext.Database.MigrateAsync();

        Console.WriteLine($"SQLite database initialized: {dbPath}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"DATABASE ERROR: {ex}");
        throw;
    }
}

// ==========================================
// SEED
// ==========================================

Console.WriteLine("=== DATABASE SEED STARTING ===");

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;

    await DbInitializer.SeedAsync(services, builder.Configuration);
}

Console.WriteLine("=== DATABASE SEED COMPLETED ===");

// ==========================================
// HTTP PIPELINE
// ==========================================

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// Не перенаправляем HTTP на локальный HTTPS-порт.
// HTTPS обычно завершается на стороне платформы.
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapRazorPages();

Console.WriteLine("=== APPLICATION STARTING ===");

app.Run();
