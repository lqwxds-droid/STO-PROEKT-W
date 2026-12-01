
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
    options.UseSqlite(connectionString, sqliteOptions =>
    {
        // Оптимизация для deploy окружения:
        // 1. Timeout 10 сек для блокировки
        sqliteOptions.CommandTimeout(10);
        // 2. Используем WAL mode для лучшего concurrency
        sqliteOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
    }));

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
        Console.WriteLine("🔐 Testing database connection...");
        var dbContext = services.GetRequiredService<ApplicationDbContext>();

        // Основной тест: быстрое подключение к БД (5 сек timeout)
        using (var testCts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            var canConnect = await dbContext.Database.CanConnectAsync(testCts.Token);
            if (!canConnect)
            {
                throw new InvalidOperationException("Database connection test failed!");
            }
        }

        Console.WriteLine("✓ Database connection successful");

        // Выполнение миграций
        Console.WriteLine("🔄 Performing database migrations...");

        // Добавляем timeout для миграций (15 секунд максимум)
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        {
            Console.WriteLine("⏳ Starting migrations with 15s timeout...");
            var migrationTask = dbContext.Database.MigrateAsync(cts.Token);
            await migrationTask;
        }

        Console.WriteLine($"✅ SQLite database initialized: {dbPath}");
    }
    catch (OperationCanceledException ex)
    {
        Console.WriteLine($"⚠️ DATABASE MIGRATION TIMEOUT: {ex.Message}");
        throw new TimeoutException("Database migration took too long. Check database file permissions and SQLite file system access.", ex);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"❌ DATABASE ERROR: {ex.Message}");
        Console.WriteLine($"   Full exception: {ex}");
        throw;
    }
}

// ==========================================
// SEED
// ==========================================

Console.WriteLine("=== DATABASE SEED STARTING ===");

try
{
    using (var scope = app.Services.CreateScope())
    {
        var services = scope.ServiceProvider;

        // Timeout 30 секунд для seed (если еще не создано)
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        {
            Console.WriteLine("⏳ Starting seed with 30s timeout...");
            var seedTask = DbInitializer.SeedAsync(services, builder.Configuration, cts.Token);
            await seedTask;
        }
    }
    Console.WriteLine("=== DATABASE SEED COMPLETED ===");
}
catch (OperationCanceledException ex)
{
    Console.WriteLine($"⚠️ DATABASE SEED TIMEOUT: {ex.Message}");
    Console.WriteLine("   Consider extending timeout or reviewing data operations");
    // Не выбрасываем исключение, продолжаем работу приложения
    Console.WriteLine("   Application will continue startup despite seed timeout");
}
catch (Exception ex)
{
    Console.WriteLine($"❌ SEED INITIALIZATION ERROR: {ex.Message}");
    Console.WriteLine($"   Stack trace: {ex.StackTrace}");
    throw;
}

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
