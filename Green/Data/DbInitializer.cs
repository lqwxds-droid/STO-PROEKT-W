using Green.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Green.Data;

public static class DbInitializer
{
    public static async Task SeedAsync(IServiceProvider serviceProvider, IConfiguration configuration, CancellationToken cancellationToken = default)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        Console.WriteLine("📋 Starting database seed initialization...");

        try
        {
            // Создание ролей
            string[] roles = ["Admin", "Employee", "Client"];
            foreach (var role in roles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!await roleManager.RoleExistsAsync(role))
                {
                    var result = await roleManager.CreateAsync(new IdentityRole(role));
                    if (!result.Succeeded)
                    {
                        throw new InvalidOperationException($"Не удалось создать роль {role}: {string.Join(", ", result.Errors.Select(error => error.Description))}");
                    }
                    Console.WriteLine($"  ✓ Роль '{role}' создана");
                }
            }

            // Получаем пароль администратора
            var adminPassword = configuration["InitialAdmin:Password"];
            if (string.IsNullOrWhiteSpace(adminPassword))
            {
                throw new InvalidOperationException("⚠️ Задайте InitialAdmin:Password через секреты или переменные окружения перед запуском.");
            }

            // Создание тестовых пользователей (только если их нет)
            var seedUsers = new (string Email, string FullName, string Role, UserRole UserRole)[]
            {
                ("admin@green.com", "Администратор", "Admin", UserRole.Admin),
                ("master@green.com", "Мастер", "Employee", UserRole.Employee),
                ("client@green.com", "Клиент", "Client", UserRole.Client)
            };

            foreach (var seedUser in seedUsers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var existingUser = await userManager.FindByEmailAsync(seedUser.Email);
                if (existingUser == null)
                {
                    var user = new ApplicationUser
                    {
                        UserName = seedUser.Email,
                        Email = seedUser.Email,
                        FullName = seedUser.FullName,
                        Role = seedUser.UserRole,
                        EmailConfirmed = true
                    };

                    var result = await userManager.CreateAsync(user, adminPassword);
                    if (!result.Succeeded)
                    {
                        throw new InvalidOperationException($"Не удалось создать пользователя {seedUser.Email}: {string.Join(", ", result.Errors.Select(error => error.Description))}");
                    }

                    // Назначение роли
                    result = await userManager.AddToRoleAsync(user, seedUser.Role);
                    if (!result.Succeeded)
                    {
                        throw new InvalidOperationException($"Не удалось назначить роль {seedUser.Role} пользователю {seedUser.Email}");
                    }

                    Console.WriteLine($"  ✓ Пользователь '{seedUser.Email}' создан с ролью '{seedUser.Role}'");
                }
                else
                {
                    Console.WriteLine($"  ℹ Пользователь '{seedUser.Email}' уже существует");
                }
            }

            // Заполнение базового каталога услуг
            cancellationToken.ThrowIfCancellationRequested();
            if (!await context.ServiceCatalogs.AnyAsync(cancellationToken))
            {
                Console.WriteLine("  ⏳ Инициализация каталога услуг...");
                context.ServiceCatalogs.AddRange(
                    new ServiceCatalog { Name = "Компьютерная диагностика", Description = "Полное сканирование электронных систем автомобиля", Price = 1500 },
                    new ServiceCatalog { Name = "Замена моторного масла и фильтра", Description = "Замена масла, масляного и воздушного фильтров", Price = 2500 },
                    new ServiceCatalog { Name = "Обслуживание тормозной системы", Description = "Замена передних и задних тормозных колодок", Price = 4000 },
                    new ServiceCatalog { Name = "Заправка и диагностика кондиционера", Description = "Проверка герметичности и заправка фреоном", Price = 3000 }
                );

                await context.SaveChangesAsync(cancellationToken);
                Console.WriteLine("  ✓ Услуги платного каталога добавлены");
            }

            // Добавление базовых услуг (если их нет)
            var basicServices = new ServiceCatalog[]
            {
                new() { Name = "Замена колёс", Description = "Снятие и установка колёс автомобиля", Price = 0 },
                new() { Name = "Осмотр ТО", Description = "Базовый осмотр автомобиля перед техническим обслуживанием", Price = 0 },
                new() { Name = "Осмотр электриком", Description = "Проверка электрооборудования автомобиля", Price = 0 },
                new() { Name = "Замена масла", Description = "Замена моторного масла; стоимость уточняется после осмотра", Price = 0 }
            };

            var basicServiceNames = basicServices.Select(service => service.Name).ToArray();
            cancellationToken.ThrowIfCancellationRequested();
            var existingBasicServices = await context.ServiceCatalogs
                .Where(service => basicServiceNames.Contains(service.Name))
                .ToListAsync(cancellationToken);
            var missingBasicServices = new List<ServiceCatalog>();
            foreach (var basicService in basicServices)
            {
                var existingService = existingBasicServices.FirstOrDefault(service =>
                    string.Equals(service.Name, basicService.Name, StringComparison.OrdinalIgnoreCase));

                if (existingService == null)
                    missingBasicServices.Add(basicService);
            }

            if (missingBasicServices.Count > 0)
            {
                context.ServiceCatalogs.AddRange(missingBasicServices);
                await context.SaveChangesAsync(cancellationToken);
                Console.WriteLine($"  ✓ {missingBasicServices.Count} базовых услуг добавлено");
            }

            Console.WriteLine("✅ Database seed initialization completed successfully");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ SEED ERROR: {ex.Message}");
            Console.WriteLine($"   Stack trace: {ex.StackTrace}");
            throw;
        }
    }
}
