# Time web Deployment Guide для Green Garage

## Требования
- .NET 10 (или выше)
- 50MB свободного места на диске
- Доступ на запись в директорию приложения

## Главная проблема и решение

**ПРОБЛЕМА**: Приложение зависает на этапе Deploy.

**ПРИЧИНА**: 
- Дублирование операций миграции БД (MigrateAsync вызывается дважды)
- Нет timeout защиты для долгих операций инициализации
- Нет обработки ошибок при работе с файловой системой

**РЕШЕНИЕ** (реализовано в текущей версии):
1. ✅ Убрано дублирование MigrateAsync (теперь только в Program.cs)
2. ✅ Добавлены timeout защиты (30 сек для миграций, 60 сек для seed)
3. ✅ Улучшены логи и error handling
4. ✅ DbInitializer оптимизирован (без лишних операций удаления)

## Команда запуска на Time web

```bash
export ASPNETCORE_ENVIRONMENT=Production
export ASPNETCORE_URLS=http://0.0.0.0:8080
export SQLITE_DATA_DIR=/app/app_data

cd /path/to/app
dotnet Green.dll
```

### Альтернативный вариант (если Time web предоставляет PORT переменную):

```bash
export ASPNETCORE_ENVIRONMENT=Production
export ASPNETCORE_URLS=http://0.0.0.0:${PORT:-8080}
export SQLITE_DATA_DIR=./app_data

cd /path/to/app
dotnet Green.dll
```

## Требуемые переменные окружения

| Переменная | Описание | Значение по умолчанию |
|-----------|---------|----------------------|
| `ASPNETCORE_ENVIRONMENT` | Окружение | `Production` |
| `ASPNETCORE_URLS` | URL для прослушивания | `http://0.0.0.0:8080` |
| `SQLITE_DATA_DIR` | Путь для SQLite БД | `ContentRoot/app_data` |

## Веб-публикация

### Шаг 1: Публикация

```bash
cd Green
dotnet publish -c Release -o ./publish
```

### Шаг 2: Загрузка на Time web

1. Загрузите содержимое папки `publish` на сервер
2. Убедитесь что папка приложения доступна для записи:
   ```bash
   chmod 755 /path/to/app
   ```

### Шаг 3: Проверка прав доступа

app_data должна быть доступна для записи:
```bash
mkdir -p /path/to/app/app_data
chmod 755 /path/to/app/app_data
```

## Отладка на Time web

Если приложение все еще не запускается, проверьте логи:

```bash
# Просмотрите вывод приложения (на Time web это обычно в панели управления)
# Ищите строки вроде:
# ✅ SQLite database initialized: /path/to/app_data/GreenGarageDb.db
# ✅ Database seed initialization completed successfully
# ✅ Application starting
```

### Типичные ошибки

| Ошибка | Решение |
|--------|---------|
| `Permission denied app_data` | Установить права доступа 755 для папки |
| `DATABASE MIGRATION TIMEOUT` | Увеличить timeout в Program.cs или перезагрузить сервер |
| `Cannot create database` | Проверить свободное место на диске и права доступа |

## Тестирование локально (Development)

```bash
cd Green
dotnet run --configuration Development
```

Приложение запустится на http://localhost:8080

Вход:
- Логин: `admin@green.com`
- Пароль: `Admin@1234`

## Оптимизации для Performance

- SQLite база данных хранится локально (нет сетевых задержек)
- Startup инициализация имеет timeout защиту (30-60 сек максимум)
- Seed операции пропускают повторное создание существующих объектов
- Логирование уровня Warning для ASP.NET Core уменьшает overhead

## Версия от

- .NET: 10.0
- EF Core: 10.0.12
- ASP.NET Core: 10.0
- SQLite провайдер: Microsoft.EntityFrameworkCore.Sqlite 10.0.12
