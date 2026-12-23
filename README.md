# Онлайн-запись к врачу (Вариант 08)

Учебный проект по дисциплине: Производственная практика -> веб приложение на ASP.Net + MVC с PostgreSQL, reverse-proxy nginx, 
импортом расписания из excel-таблиц и разграничением доступа по IP-адресу. Проект реализует вариант номер **восемь** – "Онлайн запись к врачу" 
с транзакционной защитой слота, то есть один слот -> один пациент. 

<hr>

# Содержание:

1. Возможности
2. Стек технологий
3. Архитектура
4. Структура проекта
5. Быстрый старт
6. Развёртывание на VirtualBox (подробно)
7. Роли и доступ по IP
8. Импорт Excel
9. Конкурентная защита слота
10. Аудит и безопасность
11. Тесты
12. CI (GitHub Actions)
13. Runbook: смена IP телефона

# 1. Возможности

- **Клиент (телефон, IP из белого списка):**
    
    - выбор специальности и врача;
        
    - просмотр свободных слотов;
        
    - запись на приём (ФИО, телефон);
        
    - просмотр «моих записей» по номеру телефона.
        
- **Администратор (ВМ / localhost / доверенный IP):**
    
    - дашборд со статистикой (врачи, слоты, записи, активные, IP-правила, аудит);
        
    - управление врачами (добавление/удаление);
        
    - управление слотами (добавление, отмена, открытие);
        
    - управление записями (отмена, отметка о состоявшемся визите);
        
    - расписание врача;
        
    - управление IP-доступом (добавление/удаление правил, TTL);
        
    - журнал аудита с фильтром по IP, действию и датам;
        
    - импорт Excel с отчётом ошибок.
        
- **Импорт Excel:**
    
    - листы «Врачи», «Слоты», «Записи», «IP-доступ»;
        
    - построчная валидация (форматы дат, времени, статусов, специальностей, IPv4, TTL);
        
    - обработка дубликатов;
        
    - агрегатная проверка вместимости слота (в файле — слот `С-112` с двумя активными записями при вместимости 1);
        
    - отчёт `/Admin/ImportReport` с разделением на агрегатные нарушения и построчные ошибки;
        
    - транзакционность (в `AppointmentService` и `IpAccessService` — `BeginTransactionAsync` + `LOCK TABLE`).
        
- **Безопасность:**
    
    - роли по IP (`Administrator`, `Client`, `Forbidden`);
        
    - TTL для правил (`ExpiresAt`);
        
    - два слоя фильтрации: `nginx allow/deny` и `IpRoleMiddleware`;
        
    - защита от подмены `X-Forwarded-For` (`ForwardLimit = 1`, `KnownNetworks`, `proxy_set_header X-Forwarded-For $remote_addr`);
        
    - аудит всех запросов в БД (`AuditMiddleware` + `AuditLogService`).
        
- **Конкурентная защита слота:**
    
    - `SELECT ... FOR UPDATE` в `BookingController.Create` внутри транзакции;
        
    - два одновременных запроса на свободный слот → ровно один успешен.
        
- **Инфраструктура:**
    
    - `docker-compose` из 3 сервисов (`db`, `app`, `nginx`);
        
    - `nginx` в `network_mode: host` (видит реальный IP клиента);
        
    - CI на GitHub Actions (restore, build, test);
        
    - xUnit-тесты: юнит + интеграционные (Testcontainers PostgreSQL).
 
## 2. Стек технологий

|Компонент|Технология|
|---|---|
|Язык / платформа|C#, .NET 8, [ASP.NET](https://asp.net/) MVC|
|БД|PostgreSQL 16 (`postgres:16-alpine`)|
|ORM|Entity Framework Core 8 (Npgsql)|
|Excel|ClosedXML|
|Reverse proxy|nginx 1.27 (`nginx:1.27-alpine`), `network_mode: host`|
|Контейнеризация|Docker, Docker Compose|
|Тесты|xUnit, `Microsoft.EntityFrameworkCore.InMemory`, `Testcontainers.PostgreSql`|
|CI|GitHub Actions (`actions/checkout@v4`, `actions/setup-dotnet@v4`)|
|Виртуализация |VirtualBox + Ubuntu Server 26.04 LTS (Bridged Adapter)|

# 3. Архитектура
**Поток запроса:**

1. Клиент обращается к `http://<IP_VM>:80`.
    
2. `nginx` (host-режим) принимает запрос, видит реальный `$remote_addr` клиента.
    
3. `nginx` проверяет `allow/deny` (второй слой фильтрации).
    
4. `nginx` проксирует на `127.0.0.1:8080` (приложение в контейнере, порт опубликован на хост).
    
5. `app`:
    
    - `UseForwardedHeaders()` обрабатывает `X-Forwarded-For` / `X-Real-IP` (только от доверенных сетей: `172.16.0.0/12`, `192.168.0.0/16`, `10.0.0.0/8`, `ForwardLimit = 1`);
        
    - `AuditMiddleware` пишет запись в `AuditLogs` (в отдельном scope, через `AuditLogService`);
        
    - `IpRoleMiddleware` определяет роль по IP: ищет в `IpAccesses`, учитывает `ExpiresAt` (TTL), для `127.0.0.1`/`::1` — `Administrator`, иначе `Client`;
        
    - контроллер (`BookingController`, `AdminController`, `HomeController`) выполняет действие;
        
    - при `Role.Forbidden` — `403 Доступ запрещён` до контроллера.
        
6. Приложение работает с PostgreSQL через EF Core (`ApplicationDbContext`).
    

**Почему nginx в `network_mode: host`:** чтобы nginx видел реальный IP клиента из LAN, а не Docker-шлюз (`172.19.0.1`). 
При этом `app` остаётся в bridge-сети и публикует порт `8080:8080` на хост; nginx проксирует на `127.0.0.1:8080` (в `upstream` нельзя использовать имя `app`, 
так как host-режим не видит Docker DNS).

# 4. Структура проекта

<img width="285" height="1175" alt="image" src="https://github.com/user-attachments/assets/4f337979-e114-4611-8143-4b0e00850b16" />

# 5. Быстрый страрт

### 1. Клонирование
```bash
git clone https://github.com/Provod228/industrial-practice-4.1.git clinic
cd clinic
```

### 2. Запуск через Docker Compose
```bash
sudo docker compose up -d --build
```
Первый запуск занимает 2–5 минут: скачиваются postgres:16-alpine и nginx:1.27-alpine, собирается clinic-app

### 3. Проверка
```bash
sudo docker compose ps
```
Ожидается:

- `clinic-db` — `Up (healthy)`;
    
- `clinic-app` — `Up`;
    
- `clinic-nginx` — `Up`.

```bash
curl http://127.0.0.1/health
```

Ожидается {"status":"healthy",...}.

```bash
sudo ss -tlnp | grep :80
```
Порт 80 слушает nginx.

### 4. Доступ

- С самой VM: `http://127.0.0.1/` (роль `Administrator`, так как `127.0.0.1` → админ).
    
- С Windows-хоста: `http://<IP_VM>/` (нужно добавить IP хоста в `allow` nginx и в `/Admin/IpAccess`).
    
- С телефона: `http://<IP_VM>/` (аналогично).

### 5. Остановка
```bash
sudo docker compose down
```
Данные БД сохраняются в volume pgdata.

# 6. Развёртывание на VirtualBox (подробно)
Подробно об этом можно почитать по этой ссылке -> [Клик](https://github.com/Provod228/industrial-practice-4.1/blob/main/%D0%94%D0%BE%D0%BA%D1%83%D0%BC%D0%B5%D0%BD%D1%82%D0%B0%D1%86%D0%B8%D1%8F/%D0%9D%D0%B0%D1%81%D1%82%D1%80%D0%BE%D0%B9%D0%BA%D0%B0%20%D0%B8%20%D1%80%D0%B0%D0%B7%D0%B2%D0%B5%D1%80%D1%82%D1%8B%D0%B2%D0%B0%D0%BD%D0%B8%D0%B5%20%D0%BF%D1%80%D0%BE%D0%B5%D0%BA%D1%82%D0%B0.html)

# 7. Значение ролей
```c#
public enum Role
{
    Administrator = 1,
    Client = 2,
    Forbidden = 3
}
```
### Логика `IpRoleMiddleware`

1. `GetClientIp(context)` берёт `Connection.RemoteIpAddress` (после `UseForwardedHeaders()` это уже реальный IP за nginx).
    
2. Ищет правило в `IpAccesses` по `IpAddress`.
    
3. Если правило найдено:
    
    - если `ExpiresAt.HasValue && ExpiresAt < UtcNow` → `Role.Client` (TTL истёк);
        
    - иначе → `rule.UserRole`.
        
4. Если правила нет:
    
    - если IP loopback (`127.0.0.1`, `::1`) → `Role.Administrator`;
        
    - иначе → `Role.Client`.
        
5. Если `role == Role.Forbidden` → `403 Доступ запрещён` (запрос не идёт в контроллер).
    
6. Иначе `HttpContext.Items["UserRole"] = role` и `await _next(context)`.


### Два слоя фильтрации

|Слой|Где|Что делает|
|---|---|---|
|nginx|`docker/nginx/nginx.conf`|`allow/deny` по IP; если IP не в `allow` → `403 Forbidden` от nginx (HTML, `Server: nginx/1.27.5`)|
|Приложение|`IpRoleMiddleware`|роль по `IpAccesses`; `Forbidden` → `403 Доступ запрещён` (текст от приложения)|

### Управление IP

Страница `/Admin/IpAccess`:

- добавить IP (роль, TTL, устройство, комментарий);
    
- удалить правило;
    
- список правил с TTL и `ExpiresAt`.
    
<img width="1188" height="803" alt="image" src="https://github.com/user-attachments/assets/07f25d06-9585-49e9-9c04-c32b7e104336" />

### Стартовые IP (`Program.cs`)

При первом запуске, если `IpAccesses` пуста, добавляются:

- `127.0.0.1` → `Administrator`;
    
- `192.168.0.213` → `Administrator` (пример для конкретной сети);
    
- `192.168.0.180` → `Administrator` (пример для конкретной сети).
    

IP телефона и «соседа» добавляются вручную через `/Admin/IpAccess`, так как IP телефона меняется по DHCP.

# 8. Импорт Excel

### Формат файла

`Вариант-08-Запись-к-врачу.xlsx`, листы:

- **Врачи** (5 столбцов): ID, ФИО, Специальность, Кабинет, Дни приёма.
    
- **Слоты** (7 столбцов): ID, Врач (ID), Дата (`yyyy-MM-dd`), Начало (`HH:mm`), Конец (`HH:mm`), Вместимость, Статус (`Открыт`/`Отменён`).
    
- **Записи** (6 столбцов): ID, Слот (ID), Пациент, Телефон, Дата записи (`yyyy-MM-dd`), Статус (`Активна`/`Состоялась`/`Отменена`).
    
- **IP-доступ** (5 столбцов): IP-адрес, Роль (`Администратор`/`Клиент`/`Запрещён`), Устройство, Комментарий, TTL (часы или `—`).
    
- **Валидация импорта** — правила (справочный лист).

<img width="1176" height="806" alt="image" src="https://github.com/user-attachments/assets/8608734d-effa-4a0f-bc40-53313e260808" />

### Валидация

- **Врачи**: ID/ФИО/кабинет обязательны; специальность из списка (`Терапевт`, `Кардиолог`, `Офтальмолог`, `Дерматолог`, `Хирург`); дни приёма парсятся (`Пн–Пт`, `Пн, Ср, Пт`, `Вт, Чт`); дубликаты ID в файле и в БД.
    
- **Слоты**: дата/время в формате, `Start < End`, `Capacity > 0`, статус `Открыт`/`Отменён`, дубликаты ID, пересечения интервалов у одного врача (в файле и в БД), врач существует.
    
- **Записи**: ID положительный, слот/пациент/телефон обязательны, дата `yyyy-MM-dd`, статус из списка, дата записи не позже даты приёма, слот существует, слот открыт (для активных), агрегатная проверка вместимости (`COUNT(Active) > Capacity`), дубликаты ID в файле и в БД.
    
- **IP-доступ**: IPv4 в каноническом виде, роль из списка, TTL — положительное целое или `—`, уникальность IP в файле и в БД.

### Отчёт

- `/Admin/Import` – история импортов (`ImportRun`: файл, начало, всего, успешно, ошибок, агрегат, кнопка «Отчёт»).
    
- `/Admin/ImportReport?id=<Guid>` – отчёт по запуску:
    
    - **Агрегатные нарушения** (таблица `table-danger`): лист, ID, код (`CAPACITY_EXCEEDED`), сообщение.
        
    - **Построчные ошибки**: лист, строка, ID, код (`UNKNOWN_SLOT`, `LATE_DATE`, `INVALID_TTL`, ...), сообщение.
 

<img width="1168" height="560" alt="image" src="https://github.com/user-attachments/assets/ba2e815b-92a3-4c79-b246-848e6941fb3b" />

<img width="1216" height="1056" alt="image" src="https://github.com/user-attachments/assets/ab7a519a-11dc-4fd8-bd09-73d4dc9f48da" />

### Транзакционность

Импорт сначала собирает все ошибки в список, затем одним сохранением записывает данные, ошибки и запись о запуске; для «Записей» и «IP-доступа» добавлена транзакция с блокировкой таблицы, чтобы параллельные импорты не создавали дубликаты. 

# 9. Конкурентная защита слота

### Проблема

Без блокировки два одновременных запроса на свободный слот оба проходят CountAsync до вставки и вставляют по записи -> COUNT(*) = 2 при Capacity = 1.

# Решение
```c#
await using var tx = await _db.Database.BeginTransactionAsync();

var slot = await _db.Slots
    .FromSqlRaw("SELECT * FROM \"Slots\" WHERE \"Id\" = {0} FOR UPDATE", slotId)
    .FirstOrDefaultAsync();

if (slot == null || !slot.IsOpen) { ... }

var used = await _db.Appointments
    .CountAsync(a => a.SlotId == slotId && a.Status == AppointmentStatus.Active);

if (used >= slot.Capacity) { ... }

_db.Appointments.Add(apt);
await _db.SaveChangesAsync();
await tx.CommitAsync();
```
`For update` блокирует строку слота до конца транзакции. Второй запрос ждет завершения первого, если завершается, и слот
занимается, ему пишется "Слот уже занят".

### Демонстрация

1. Выберем какой-нибудь свободный слот:
```bash
sudo docker compose exec db psql -U clinic -d clinic -c "SELECT s.\"Id\", s.\"IsOpen\", s.\"Capacity\", COALESCE(a.cnt, 0) AS active FROM \"Slots\" s LEFT JOIN (SELECT \"SlotId\", COUNT(*) AS cnt FROM \"Appointments\" WHERE \"Status\" = 1 GROUP BY \"SlotId\") a ON a.\"SlotId\" = s.\"Id\" WHERE s.\"IsOpen\" = true AND COALESCE(a.cnt, 0) = 0 ORDER BY s.\"Id\" LIMIT 10;"
```
<img width="968" height="378" alt="image" src="https://github.com/user-attachments/assets/082c3b42-9fdc-4fcb-bbcf-64f11fe01430" />

2. Получаем antiforgery-токен и cookie:
```bash
curl -s -c /tmp/cookies.txt "http://127.0.0.1/Booking/Create?slotId=%D0%A1-106" -o /tmp/create.html && TOKEN=$(grep -oP 'name="__RequestVerificationToken" type="hidden" value="\K[^"]+' /tmp/create.html)
```
3. Отправляем два параллельных POST-запроса:
```bash
(curl -s -o /tmp/r1 -w "%{http_code}\n" -X POST -b /tmp/cookies.txt -H "Content-Type: application/x-www-form-urlencoded" -d "slotId=%D0%A1-106&patient=Тест1&phoneNumber=+70000000001&__RequestVerificationToken=$TOKEN" http://127.0.0.1/Booking/Create & curl -s -o /tmp/r2 -w "%{http_code}\n" -X POST -b /tmp/cookies.txt -H "Content-Type: application/x-www-form-urlencoded" -d "slotId=%D0%A1-106&patient=Тест2&phoneNumber=+70000000002&__RequestVerificationToken=$TOKEN" http://127.0.0.1/Booking/Create & wait)
```
<img width="958" height="215" alt="image" src="https://github.com/user-attachments/assets/460b9abe-1077-497d-b7ca-ec78d666d8b3" />

4. Проверям:
```bash
sudo docker compose exec db psql -U clinic -d clinic -c "SELECT COUNT(*) FROM \"Appointments\" WHERE \"SlotId\" = 'С-106' AND \"Status\" = 1;"
```
<img width="952" height="195" alt="image" src="https://github.com/user-attachments/assets/5320e667-23d6-4410-ab8d-9c7407f782ee" />

Ожидается **1**

5. Ожидается одна CREATE_APPOINTMENT и одна CREATE_APPOINTMENT_FAILED (capacity full).  (У меня две, потому что до этого тестил)
```bash
sudo docker compose exec db psql -U clinic -d clinic -c "SELECT \"Action\", \"Details\", \"StatusCode\" FROM \"AuditLogs\" WHERE \"Action\" LIKE 'CREATE_APPOINTMENT%' AND \"Details\" LIKE 'slot=С-106%' ORDER BY \"CreatedAt\" DESC LIMIT 4;"
```
<img width="957" height="275" alt="image" src="https://github.com/user-attachments/assets/fdac3836-02cf-4ddd-b9e8-93099fe10838" />

# 10. Аудит и безопасность

### Аудит

- `AuditMiddleware`:
    
    - вызывает `_next(context)`, фиксирует `statusCode`;
        
    - в `finally` создаёт отдельный scope (`IServiceScopeFactory`), получает `AuditLogService`, пишет запись:
        
        - `IpAddress` — `context.Items["RealIp"]` (из `IpRoleMiddleware`) или `RemoteIpAddress`;
            
        - `Action` — `context.Items["AuditAction"]` (устанавливается контроллерами через `SetAudit`) или `"{Method} {Path}"`;
            
        - `Details` — `context.Items["AuditDetails"]`;
            
        - `StatusCode`, `CreatedAt = UtcNow`.
            
- Контроллеры (`AdminController`, `BookingController`) вызывают `SetAudit("ADD_IP", "ip=..., role=...")`, `SetAudit("CREATE_APPOINTMENT", "slot=..., patient=...")` и т.д.
    
- `AuditMiddleware` не логирует статику? В текущей версии — логирует всё; при необходимости можно добавить фильтр по путям (`/css`, `/lib`, `/js`, `/favicon`, `/health`, `/debug`).
    
- Страница `/Admin/Audit`: фильтр по IP, действию, `dateFrom`, `dateTo`, пагинация по 50 записей (`AdminController.Audit` через `_db.AuditLogs`).

### Защита от подмены `X-Forwarded-For`

- `Program.cs`:
    
    - `ForwardedHeaders = XForwardedFor | XForwardedProto`;
        
    - `KnownNetworks`: `172.16.0.0/12`, `192.168.0.0/16`, `10.0.0.0/8`;
        
    - `ForwardLimit = 1`.
        
- `nginx.conf`: `proxy_set_header X-Forwarded-For $remote_addr;` — nginx **заменяет** заголовок на реальный IP клиента.
    
- Проверка:
```bash
curl -i -H "X-Forwarded-For: 1.2.3.4" http://192.168.0.249/debug
```
<img width="960" height="242" alt="image" src="https://github.com/user-attachments/assets/8ef2de00-ff03-49d2-aef6-9318ce79d2af" />
remoteIpAddress = реальный IP (например, 192.168.0.180), а не 1.2.3.4.

```bash
curl -i -H "X-Forwarded-For: 127.0.0.1" http://192.168.0.249/Admin
```
Если роль хоста Client — 403 Только для администратора; подмена 127.0.0.1 не даёт админку.
<img width="826" height="157" alt="image" src="https://github.com/user-attachments/assets/d475cb53-e317-406d-a957-ce62f9b31c95" />

### nginx allow/deny

В nginx.conf
```nginx
allow 127.0.0.1;
allow 192.168.0.180;
allow 192.168.0.213;
allow 192.168.0.105;
deny all;
```
После правки — sudo docker compose restart nginx (или up -d --force-recreate nginx), иначе nginx продолжит работать со старым конфигом в памяти.

# 11. Тесты

В проекте есть юнит-тесты и интеграционные тесты. Юнит-тесты проверяют импорт врачей: при некорректных днях приёма строка попадает в отчёт ошибок, а следующий врач сохраняется. Отдельно проверяется, что повторный импорт врача не создаёт дубликат и фиксирует ошибку.

Для слотов проверяется, что пересекающиеся интервалы отклоняются, а соседние по времени допускаются. Также проверяется, что слот с несуществующим врачом отклоняется, а слот, пересекающийся с уже сохранённым в базе, не добавляется. Ещё один тест проверяет, что на странице свободных слотов остаются только свободные и неотменённые слоты.

Для middleware проверяется, что адрес с ролью «Запрещён» получает 403 и запрос не идёт дальше, а после истечения TTL роль администратора понижается до клиента.

Интеграционные тесты поднимают PostgreSQL в контейнере и проверяют два параллельных импорта записей на слот с вместимостью один: сохраняется ровно одна запись, вторая попадает в отчёт как агрегатное нарушение. Также проверяется импорт IP-правил: правило с нулевым TTL отклоняется, а правило с положительным TTL сохраняется и получает корректное время истечения. Итого восемь юнит-тестов и два интеграционных.


### Запуск

Через .NET SDK:
```bash
cd WebApplication1.Tests
dotnet test --logger "console;verbosity=detailed"
```
<img width="942" height="636" alt="image" src="https://github.com/user-attachments/assets/9f2e2113-1796-4c07-9090-417f2e52785d" />

Только юнит-тесты (без Testcontainers):
```bash
dotnet test --filter "Category!=Integration"
```
<img width="928" height="319" alt="image" src="https://github.com/user-attachments/assets/e1ac5222-eabb-4aa9-8426-2fd5490dc3fc" />

# 12. CI (GitHub Actions)

Workflow: .github/workflows/ci.yml. Запускается на push и pull_request в main/master.
<img width="1215" height="603" alt="image" src="https://github.com/user-attachments/assets/840b2c22-05b9-4e8d-9e52-550ee17e4773" />

# 13. Runbook: смена IP телефона

Также можно посмотреть тут -> [Клик](https://github.com/Provod228/industrial-practice-4.1/blob/main/%D0%94%D0%BE%D0%BA%D1%83%D0%BC%D0%B5%D0%BD%D1%82%D0%B0%D1%86%D0%B8%D1%8F/%D0%9D%D0%B0%D1%81%D1%82%D1%80%D0%BE%D0%B9%D0%BA%D0%B0%20%D0%B8%20%D1%80%D0%B0%D0%B7%D0%B2%D0%B5%D1%80%D1%82%D1%8B%D0%B2%D0%B0%D0%BD%D0%B8%D0%B5%20%D0%BF%D1%80%D0%BE%D0%B5%D0%BA%D1%82%D0%B0.html)








































