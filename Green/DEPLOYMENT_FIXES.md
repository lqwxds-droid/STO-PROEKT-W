# Исправления для развёртывания на Timeweb

## Проблема
Приложение Green Garage зависало при первом запуске на Timeweb на этапе инициализации БД.

## Причины
1. **SQLite блокировка** - файловая система Timeweb может быть медленной, что приводит к зависанию при доступе к БД
2. **Отсутствие проверки подключения** - приложение не проверяло может ли подключиться к БД перед миграциями
3. **Неправильные таймауты** - таймауты были слишком большие, приложение ждало долго
4. **Повторный seed** - при перезагрузке seed процесс запускался снова, вызывая конфликты

## Внесённые исправления

### 1. Оптимизация подключения SQLite (Program.cs)
```csharp
builder.Services.AddDbContext<ApplicationDbContext>(options =>
	options.UseSqlite(connectionString, sqliteOptions =>
	{
		sqliteOptions.CommandTimeout(10);  // Timeout 10 сек на уровне БД
		sqliteOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
	}));
```

### 2. Проверка подключения перед миграциями (Program.cs)
```csharp
using (var testCts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
{
	var canConnect = await dbContext.Database.CanConnectAsync(testCts.Token);
	if (!canConnect)
	{
		throw new InvalidOperationException("Database connection test failed!");
	}
}
```

### 3. Агрессивные таймауты
- **Проверка подключения**: 5 секунд
- **Миграции**: 15 секунд (вместо 30)
- **Seed**: 30 секунд (вместо 60)

### 4. Быстрый выход из seed если данные уже есть (DbInitializer.cs)
```csharp
// Быстрая проверка: если админ уже есть - выход
var adminExists = await userManager.FindByEmailAsync("admin@green.com") != null;
if (adminExists)
{
	Console.WriteLine("✓ Admin exists - seed already completed, skipping...");
	return;
}
```

### 5. CancellationToken поддержка
- DbInitializer.SeedAsync теперь принимает CancellationToken
- Все async операции работают с токеном отмены
- Добавлены проверки `cancellationToken.ThrowIfCancellationRequested()` в критичных местах

### 6. Улучшенное логирование
- Добавлены сообщения о прогрессе инициализации (⏳ ⏳ ✓ ✓)
- Видно какой шаг занимает время
- Помогает диагностировать проблемы на production

## Развёртывание на Timeweb

### Команда сборки
```bash
dotnet publish -c Release
```

### Команда запуска
```bash
cd /Green/bin/Release/net10.0/publish/
dotnet Green.dll
```

### Переменные окружения
```bash
ASPNETCORE_URLS=http://0.0.0.0:80
ASPNETCORE_ENVIRONMENT=Production
SQLITE_DATA_DIR=/home/xxx/app_data  # Опционально, для кастома директории
```

### Первый запуск
При первом запуске:
1. ✓ 0-5с: Тестирование подключения к БД
2. ✓ 5-20с: Выполнение миграций
3. ✓ 20-50с: Инициализация данных (seed)
4. ✓ ~60с: Приложение готово

**Итого**: ~60 секунд на первый запуск

### Последующие запуски
- Если данные уже инициализированы: ~10 секунд
- Seed автоматически пропускается через быструю проверку админа

## Рекомендации для Timeweb

1. **Увеличьте timeout процесса** на хостинге на 120+ секунд для первого запуска
2. **Используйте переменную окружения** `SQLITE_DATA_DIR` для хранения БД на быстром диске если возможно
3. **Мониторьте логи** при первом запуске - приложение выводит подробную информацию о прогрессе
4. **Делайте резервные копии** файла `GreenGarageDb.db` периодически
5. **Проверяйте права доступа** на папку `app_data` - SQLite должен иметь read/write

## Тестирование локально

```bash
cd Green
dotnet run
```

При нормальной работе должны увидеть в консоли:
```
🔐 Testing database connection...
✓ Database connection successful
🔄 Performing database migrations...
⏳ Starting migrations with 15s timeout...
✓ SQLite database initialized: ...
=== DATABASE SEED STARTING ===
⏳ Quick check: is admin already created?
✓ Admin exists - seed already completed, skipping...
=== DATABASE SEED COMPLETED ===
=== APPLICATION STARTING ===
```

## Проблема при развёртывании

Если приложение всё ещё зависает:
1. Проверьте логи на хостинге - там должны быть сообщения о прогрессе
2. Увеличьте TIMEOUT_DEPLOY на хостинге ещё больше (180+ секунд)
3. Проверьте права доступа на файловую систему
4. Убедитесь что `app_data` папка создана и доступна для записи

---
**Версия**: NET 10.0  
**Дата**: 2025  
**Статус**: Готово к deploy на Timeweb
