# Исправление зависания миграций SQLite на Timeweb - v2

## Проблема
Приложение зависает на этапе выполнения миграций базы данных SQLite в deploy на Timeweb.

**Логи зависания:**
```
CONTENT ROOT: /app/Green
SQLITE DATA DIR: /app/Green/app_data
DIRECTORY EXISTS: True
SQLITE FULL PATH: /app/Green/app_data/GreenGarageDb.db
=== APPLICATION BUILT ===
🔄 Performing database migrations...
[ЗАВИСАЕТ ТУТ]
```

## Причины
1. **SQLite WAL журнал не инициализирован** - при первом запуске журнал создаётся лениво, что может вызвать блокировку
2. **Опции синхронизации файлов** - Timeweb имеет медленную FS, полная синхронизация вызывает timeout
3. **Блокировка БД файла** - несколько попыток доступа одновременно могут привести к deadlock
4. **Нет инициализации соединения** - DbContext может ждать инициализации на медленной FS

## Внесённые критичные исправления

### 1. Оптимизированная строка подключения (Program.cs, line 26)
```csharp
var connectionString = $"Data Source={dbPath};Journal Mode=Wal;Synchronous=Normal;BusyTimeout=5000";
```

**Объяснение параметров:**
- `Journal Mode=Wal` - используем Write-Ahead Logging для лучшего concurrency
- `Synchronous=Normal` - не ждём полной синхронизации (быстрее на медленной FS)
- `BusyTimeout=5000` - ждём 5 сек если БД заблокирована (вместо immediate fail)

### 2. Инициализация WAL журнала (Program.cs, lines 121-135)
```csharp
// ОЧЕНЬ ВАЖНО: Инициализируем WAL журнал
Console.WriteLine("  > Initializing SQLite WAL journal...");
try
{
	var connection = dbContext.Database.GetDbConnection();
	await connection.OpenAsync();
	await connection.CloseAsync();
	Console.WriteLine("  > WAL journal initialized");
}
catch (Exception ex)
{
	Console.WriteLine($"  ⚠️ WAL initialization warning: {ex.Message}");
}
```

**Зачем:** Это явно инициализирует WAL файлы (`-wal` и `-shm`) ДО попытки миграций.

### 3. Детальное логирование
Добавлены логи на каждом шаге чтобы видеть где точно зависает:
- Получение DbContext
- Инициализация WAL
- Проверка подключения
- Начало миграций
- Завершение каждого этапа

### 4. Параметры DbContext (Program.cs, lines 37-45)
```csharp
builder.Services.AddDbContext<ApplicationDbContext>(options =>
	options.UseSqlite(connectionString, sqliteOptions =>
	{
		sqliteOptions.CommandTimeout(10);
		sqliteOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
	}));
```

## Плюсы этого подхода

| Параметр | Эффект |
|----------|--------|
| WAL Mode | Позволяет читать во время записи, не блокирует FS |
| BusyTimeout | Даёт БД время захватить блокировку вместо instant fail |
| Synchronous=Normal | Балансирует между надежностью и скоростью |
| WAL инициализация | Избегает lazy initialization при первой операции |
| QuerySplitting | Разделяет сложные запросы на несколько простых |

## Ожидаемые времена загрузки

### Первый запуск
```
🔐 Testing database connection...
  > Getting DbContext...                     [~100ms]
  > DbContext obtained successfully
  > Initializing SQLite WAL journal...      [~200ms]
  > WAL journal initialized
  > Creating CancellationTokenSource...     [~50ms]
  > Calling CanConnectAsync...
  > CanConnectAsync returned: True          [~500ms - 1s]

✓ Database connection successful

🔄 Performing database migrations...
  > Creating CancellationTokenSource...     [~50ms]
⏳ Starting migrations with 15s timeout...
  > Calling MigrateAsync...
  > MigrateAsync called, awaiting task...   [5-10s]
  > MigrateAsync completed successfully

✓ SQLite database initialized

=== DATABASE SEED STARTING ===
⏳ Quick check: is admin already created?
✓ Admin exists - seed already completed, skipping...
=== DATABASE SEED COMPLETED ===

=== APPLICATION STARTING ===
```

**Итого: ~10-15 сек на первый запуск** (вместо бесконечного зависания)

### Последующие запуски
- ~2-3 сек (WAL журнал уже создан, seed пропускается)

## Если всё ещё зависает

### Шаг 1: Проверьте логи
Посмотрите на выводе какой последний логируемый шаг. Это укажет где зависает.

**Если зависает на:**
- `Getting DbContext` → проблема с инжекцией или конфигурацией
- `Initializing WAL journal` → проблема с доступом к файловой системе
- `CanConnectAsync` → проблема с подключением к БД
- `Calling MigrateAsync` → проблема с самими миграциями

### Шаг 2: Проверьте права доступа
```bash
ls -la /app/Green/app_data/
# Должны быть -rw-rw-r-- или -rw-r--r--
```

Если нет - дайте права:
```bash
chmod 755 /app/Green/app_data/
```

### Шаг 3: Проверьте место на диске
```bash
df -h /app/
# Должно быть не менее 100MB свободного места
```

### Шаг 4: Если есть старые файлы БД
```bash
# Удалите старые файлы если они повреждены
rm -f /app/Green/app_data/GreenGarageDb.db*
```

## Развёртывание на Timeweb

### Команда запуска (с таймаутом)
```bash
timeout 120 dotnet Green.dll
```

Используйте timeout 120 сек для первого запуска чтобы дать приложению время инициализироваться.

### Переменные окружения
```bash
export ASPNETCORE_URLS=http://0.0.0.0:80
export ASPNETCORE_ENVIRONMENT=Production
export SQLITE_DATA_DIR=/home/xxx/app_data  # Опционально
```

### Проверка после развёртывания
1. Откройте приложение в браузере
2. Проверьте логи (должны видеть все шаги инициализации)
3. Попробуйте войти с admin@green.com / Admin@1234
4. Если работает - всё успешно развёрнуто

## Технические детали

### Почему WAL помогает
Write-Ahead Logging изменяет архитектуру SQLite с:
```
[Write Lock] → [DB File] → [Read]
```

На:
```
[WAL File] → [Readers allowed] → [Checkpoint] → [DB File]
```

Это позволяет **читать данные во время записи**, что критично для веб-приложений.

### Почему Synchronous=Normal
- **Full** - очень надежно но медленно (ждёт disk sync)
- **Normal** - ждёт только метаданных sync, данные на диске (рекомендуется для большинства случаев)
- **Off** - очень быстро но потеря питания может повредить БД

Для Timeweb выбираем **Normal** - баланс между надежностью и скоростью.

### Почему BusyTimeout=5000
SQLite при попытке записи очень быстро возвращает SQLITE_BUSY если БД заблокирована.
С `BusyTimeout=5000` (5 сек) SQLite будет ждать 5 сек прежде чем вернуть ошибку.

---
**Версия**: v2 - с инициализацией WAL  
**Дата**: 2025  
**Статус**: Пищем исправлять бесконечное зависание на Timeweb Deploy
