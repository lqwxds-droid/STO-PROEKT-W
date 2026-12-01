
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
// Минимальная строка подключения для SQLite .NET
// Все оптимизации (WAL, busy_timeout, etc) будут применены PRAGMA командами после открытия подключения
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
        Console.WriteLine("  > Getting DbContext...");
        var dbContext = services.GetRequiredService<ApplicationDbContext>();
        Console.WriteLine("  > DbContext obtained successfully");

        // ОЧЕНЬ ВАЖНО: Инициализируем WAL журнал
        Console.WriteLine("  > Initializing SQLite WAL journal...");
        try
        {
            // Откроем БД и включим WAL режим через PRAGMA команды
            var connection = dbContext.Database.GetDbConnection();
            await connection.OpenAsync();

            // Выполняем PRAGMA команды для оптимизации SQLite
            // ВАЖНО: НЕ закрываем подключение сразу чтобы настройки сохранились
            using (var cmd = connection.CreateCommand())
            {
                // Включаем WAL режим (Write-Ahead Logging) для mejor concurrency
                cmd.CommandText = "PRAGMA journal_mode=WAL;";
                var result = await cmd.ExecuteScalarAsync();
                Console.WriteLine($"    > PRAGMA journal_mode=WAL executed (result: {result})");

                // Установим более безопасный режим синхронизации
                cmd.CommandText = "PRAGMA synchronous=NORMAL;";
                result = await cmd.ExecuteScalarAsync();
                Console.WriteLine($"    > PRAGMA synchronous=NORMAL executed (result: {result})");

                // Установим busy_timeout (в миллисекундах)
                cmd.CommandText = "PRAGMA busy_timeout=5000;";
                result = await cmd.ExecuteScalarAsync();
                Console.WriteLine($"    > PRAGMA busy_timeout=5000 executed (result: {result})");
            }

            // НЕ закрываем - оставляем подключение открытым если можно, или закрываем аккуратно
            await connection.CloseAsync();
            Console.WriteLine("  > WAL journal initialized successfully");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  ⚠️ WAL initialization warning: {ex.Message}");
        }

        // Основной тест: быстрое подключение к БД (5 сек timeout)
        Console.WriteLine("  > Creating CancellationTokenSource for connection test...");
        using (var testCts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            Console.WriteLine("  > Calling CanConnectAsync...");
            var canConnect = await dbContext.Database.CanConnectAsync(testCts.Token);
            Console.WriteLine($"  > CanConnectAsync returned: {canConnect}");
            if (!canConnect)
            {
                throw new InvalidOperationException("Database connection test failed!");
            }
        }

        Console.WriteLine("✓ Database connection successful");

        // Выполнение миграций
        Console.WriteLine("🔄 Performing database migrations...");

        // Добавляем timeout для миграций (15 секунд максимум)
        Console.WriteLine("  > Creating CancellationTokenSource for migrations...");
        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        {
            Console.WriteLine("⏳ Starting migrations with 15s timeout...");
            Console.WriteLine("  > Calling MigrateAsync...");
            var migrationTask = dbContext.Database.MigrateAsync(cts.Token);
            Console.WriteLine("  > MigrateAsync called, awaiting task...");
            await migrationTask;
            Console.WriteLine("  > MigrateAsync completed successfully");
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
