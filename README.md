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
14. Сценарий демонстрации на защите
15. Известные ограничения
16. Команда

# Возможности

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
 
## Стек технологий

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

# Архитектура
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

# Структура проекта

<img width="285" height="1175" alt="image" src="https://github.com/user-attachments/assets/4f337979-e114-4611-8143-4b0e00850b16" />

# Быстрый страрт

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

# 4. Доступ

- С самой VM: `http://127.0.0.1/` (роль `Administrator`, так как `127.0.0.1` → админ).
    
- С Windows-хоста: `http://<IP_VM>/` (нужно добавить IP хоста в `allow` nginx и в `/Admin/IpAccess`).
    
- С телефона: `http://<IP_VM>/` (аналогично).











































