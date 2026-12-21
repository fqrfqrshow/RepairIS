using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// ===================== КОНФИГУРАЦИЯ =====================
const string JwtKey = "RepairIS_Super_Secret_Key_2026_Course_Work_0123456789";
const string JwtIssuer = "RepairIS";
const string JwtAudience = "RepairIS";

// Строка подключения к PostgreSQL
// Строка подключения к PostgreSQL: из конфигурации (appsettings.json или переменная окружения в Docker)
var ConnectionString = builder.Configuration.GetConnectionString("Default")
    ?? "Host=localhost;Port=5432;Database=repairis;Username=postgres;Password=18102006";

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(ConnectionString));

// Аутентификация JWT
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = JwtIssuer,
            ValidateAudience = true,
            ValidAudience = JwtAudience,
            ValidateLifetime = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtKey)),
            ValidateIssuerSigningKey = true,
            ClockSkew = TimeSpan.Zero,
            NameClaimType = ClaimTypes.NameIdentifier,
            RoleClaimType = ClaimTypes.Role
        };
    });

builder.Services.AddAuthorization();

// Swagger с поддержкой Bearer
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "RepairIS API", Version = "1.0.0" });
    c.AddSecurityDefinition("bearerAuth", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "JWT из POST /api/v1/auth/login"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "bearerAuth"
                }
            },
            Array.Empty<string>()
        }
    });
    c.OperationFilter<DefaultResponsesOperationFilter>();
});

// Ошибки в формате problem+json (требование 1.2.6)
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never);

var app = builder.Build();

// ===================== ОБРАБОТКА ОШИБОК =====================
app.UseExceptionHandler(a => a.Run(async context =>
{
    context.Response.StatusCode = 500;
    context.Response.ContentType = "application/problem+json";
    await context.Response.WriteAsJsonAsync(new
    {
        type = "https://repairis.local/problems/internal-error",
        title = "Внутренняя ошибка сервера",
        status = 500,
        detail = "Произошла непредвиденная ошибка."
    });
}));

app.UseAuthentication();
app.UseAuthorization();

app.UseSwagger();
app.UseSwaggerUI();

// ===================== НАВИГАЦИЯ =====================
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
app.MapGet("/api/v1", () => Results.Redirect("/swagger")).ExcludeFromDescription();

// ===================== АУТЕНТИФИКАЦИЯ =====================

app.MapPost("/api/v1/auth/register", async (RegisterDto dto, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.Login) || dto.Login.Length < 3)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["login"] = ["Логин должен содержать минимум 3 символа."] });
    if (string.IsNullOrWhiteSpace(dto.Password) || dto.Password.Length < 6)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["password"] = ["Пароль должен содержать минимум 6 символов."] });
    if (string.IsNullOrWhiteSpace(dto.Name))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Укажите имя или название организации."] });

    var exists = await db.Users.AnyAsync(u => u.Login == dto.Login);
    if (exists)
        return Results.Problem(statusCode: 409, title: "Конфликт", detail: "Пользователь с таким логином уже существует.");

    var user = new User
    {
        Login = dto.Login,
        PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password),
        Name = dto.Name,
        Email = dto.Email ?? "",
        Phone = dto.Phone ?? "",
        Role = "Client",
        IsActive = true,
        CreatedAt = DateTime.UtcNow
    };
    db.Users.Add(user);
    await db.SaveChangesAsync();

    return Results.Created($"/api/v1/users/{user.Id}", new { user.Id, user.Login, user.Name, user.Role });
});

app.MapPost("/api/v1/auth/login", async (LoginDto dto, AppDbContext db) =>
{
    var user = await db.Users.FirstOrDefaultAsync(u => u.Login == dto.Login && u.IsActive);
    if (user is null || !BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash))
        return Results.Problem(statusCode: 401, title: "unauthorized", detail: "Неверный логин или пароль");

    var claims = new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, user.Id.ToString()),
        new(ClaimTypes.Role, user.Role),
        new("name", user.Name)
    };
    var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtKey));
    var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
    var expires = DateTime.UtcNow.AddHours(1);

    var token = new JwtSecurityToken(
        issuer: JwtIssuer,
        audience: JwtAudience,
        claims: claims,
        expires: expires,
        signingCredentials: creds);

    return Results.Ok(new
    {
        token = new JwtSecurityTokenHandler().WriteToken(token),
        expiresIn = 3600,
        role = user.Role
    });
});

// ===================== СТАНКИ =====================

// Справочник станков: Cache-Control на 24 часа (1.2.5.1)
app.MapGet("/api/v1/machines", (HttpContext ctx, AppDbContext db) =>
{
    ctx.Response.Headers.CacheControl = "public, max-age=86400";
    return Results.Ok(db.Machines.ToList());
});

app.MapGet("/api/v1/machines/{id:int}", (AppDbContext db, int id) =>
{
    var machine = db.Machines.FirstOrDefault(m => m.Id == id);
    return machine is not null ? Results.Ok(machine) : Results.NotFound();
});

app.MapPost("/api/v1/machines", [Authorize(Roles = "Manager")] async (MachineCreateDto dto, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.Model) || string.IsNullOrWhiteSpace(dto.SerialNumber))
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["model"] = ["Укажите модель и серийный номер."]
        });

    var machine = new Machine
    {
        Model = dto.Model,
        SerialNumber = dto.SerialNumber,
        Manufacturer = dto.Manufacturer ?? "",
        CreatedAt = DateTime.UtcNow
    };
    db.Machines.Add(machine);
    await db.SaveChangesAsync();
    return Results.Created($"/api/v1/machines/{machine.Id}", machine);
});

// ===================== МАСТЕРА =====================

// Cache-Control на справочник мастеров (1.2.5.1)
app.MapGet("/api/v1/masters", [Authorize] (HttpContext ctx, AppDbContext db) =>
{
    ctx.Response.Headers.CacheControl = "public, max-age=86400";
    return Results.Ok(db.Users.Where(u => u.Role == "Master" && u.IsActive)
        .Select(u => new { u.Id, u.Name, u.Phone, u.Email }).ToList());
});

app.MapPost("/api/v1/masters", [Authorize(Roles = "Manager")] async (MasterCreateDto dto, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.Login) || string.IsNullOrWhiteSpace(dto.Password))
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["login"] = ["Укажите логин и пароль мастера."]
        });

    var exists = await db.Users.AnyAsync(u => u.Login == dto.Login);
    if (exists)
        return Results.Problem(statusCode: 409, title: "Конфликт", detail: "Пользователь с таким логином уже существует.");

    var master = new User
    {
        Login = dto.Login,
        PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password),
        Name = dto.Name,
        Email = dto.Email ?? "",
        Phone = dto.Phone ?? "",
        Role = "Master",
        IsActive = true,
        CreatedAt = DateTime.UtcNow
    };
    db.Users.Add(master);
    await db.SaveChangesAsync();
    return Results.Created($"/api/v1/masters/{master.Id}", new { master.Id, master.Name, master.Role });
});

app.MapDelete("/api/v1/masters/{id:int}", [Authorize(Roles = "Manager")] async (AppDbContext db, int id) =>
{
    var master = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.Role == "Master");
    if (master is null) return Results.NotFound();
    master.IsActive = false; // мягкое удаление: не ломаем ссылки из заявок
    await db.SaveChangesAsync();
    return Results.NoContent();
});

// ===================== ПОЛЬЗОВАТЕЛИ =====================

app.MapGet("/api/v1/users", [Authorize(Roles = "Manager")] (AppDbContext db) =>
    Results.Ok(db.Users.Select(u => new { u.Id, u.Login, u.Name, u.Email, u.Phone, u.Role, u.IsActive, u.CreatedAt }).ToList()));

// ===================== ЗАЯВКИ =====================
// ВАЖНО: маршруты /my и /assigned объявлены ДО /{id:int}

app.MapGet("/api/v1/requests/my", [Authorize] (HttpContext ctx, AppDbContext db) =>
{
    var userId = GetUserId(ctx);
    var requests = db.Requests
        .Where(r => r.ClientId == userId)
        .OrderByDescending(r => r.CreatedAt)
        .ToList();
    return Results.Ok(requests);
});

app.MapGet("/api/v1/requests/assigned", [Authorize] (HttpContext ctx, AppDbContext db) =>
{
    var userId = GetUserId(ctx);
    var requests = db.Requests
        .Where(r => r.MasterId == userId)
        .OrderByDescending(r => r.CreatedAt)
        .ToList();
    return Results.Ok(requests);
});

// === ИЗМЕНЕНО: фильтрация по статусу, мастеру и диапазону дат выполняется на сервере ===
app.MapGet("/api/v1/requests", [Authorize(Roles = "Manager")] (AppDbContext db,
    string? status, int? masterId, DateTime? dateFrom, DateTime? dateTo) =>
{
    var query = db.Requests.AsQueryable();
    if (!string.IsNullOrWhiteSpace(status))
        query = query.Where(r => r.Status == status);
    if (masterId.HasValue)
        query = query.Where(r => r.MasterId == masterId.Value);
    if (dateFrom.HasValue)
        query = query.Where(r => r.CreatedAt >= dateFrom.Value);
    if (dateTo.HasValue)
        query = query.Where(r => r.CreatedAt <= dateTo.Value);
    return Results.Ok(query.OrderByDescending(r => r.CreatedAt).ToList());
});

app.MapGet("/api/v1/requests/{id:int}", [Authorize] (HttpContext ctx, AppDbContext db, int id) =>
{
    var request = db.Requests.FirstOrDefault(r => r.Id == id);
    if (request is null) return Results.NotFound();

    var userId = GetUserId(ctx);
    var role = ctx.User.FindFirst(ClaimTypes.Role)!.Value;

    var allowed = role == "Manager"
                  || (role == "Client" && request.ClientId == userId)
                  || (role == "Master" && request.MasterId == userId);
    if (!allowed) return Results.Forbid();

    return Results.Ok(request);
});

app.MapPost("/api/v1/requests", [Authorize(Roles = "Client")] async (HttpContext ctx, RequestCreateDto dto, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.Description) || dto.Description.Length < 10)
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["description"] = ["Опишите неисправность (минимум 10 символов)."]
        });
    if (!await db.Machines.AnyAsync(m => m.Id == dto.MachineId))
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["machineId"] = ["Станок с таким идентификатором не найден."]
        });

    var userId = GetUserId(ctx);
    var request = new Request
    {
        MachineId = dto.MachineId,
        ClientId = userId,
        Status = "pending",
        Description = dto.Description,
        ContactPhone = dto.ContactPhone ?? "",
        ContactEmail = dto.ContactEmail ?? "",
        InspectionMethod = string.IsNullOrWhiteSpace(dto.InspectionMethod) ? "visit" : dto.InspectionMethod,
        Priority = dto.Priority is > 0 and <= 5 ? dto.Priority.Value : 2,
        CreatedAt = DateTime.UtcNow
    };
    db.Requests.Add(request);
    db.RequestHistories.Add(new RequestHistory
    {
        RequestId = request.Id,
        Status = "pending",
        ChangedByUserId = userId,
        ChangedAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync();
    return Results.Created($"/api/v1/requests/{request.Id}", request);
});

app.MapDelete("/api/v1/requests/{id:int}", [Authorize] async (HttpContext ctx, AppDbContext db, int id) =>
{
    var request = await db.Requests.FirstOrDefaultAsync(r => r.Id == id);
    if (request is null) return Results.NotFound();

    var userId = GetUserId(ctx);
    var role = ctx.User.FindFirst(ClaimTypes.Role)!.Value;

    if (role != "Manager" && !(role == "Client" && request.ClientId == userId))
        return Results.Forbid();
    if (role != "Manager" && request.Status != "pending")
        return Results.Problem(statusCode: 409, title: "Конфликт",
            detail: "Удалить можно только заявку в статусе «новая».");

    db.Requests.Remove(request);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.MapPut("/api/v1/requests/{id:int}/status", [Authorize] async (HttpContext ctx, AppDbContext db, int id, StatusUpdateDto dto) =>
{
    var request = await db.Requests.FirstOrDefaultAsync(r => r.Id == id);
    if (request is null) return Results.NotFound();

    var userId = GetUserId(ctx);
    var role = ctx.User.FindFirst(ClaimTypes.Role)!.Value;

    // Менять статус может менеджер или назначенный мастер
    var allowed = role == "Manager"
                  || (role == "Master" && request.MasterId == userId);
    if (!allowed) return Results.Forbid();

    // Статус machine_accepted («Станок принят»)
    var validStatuses = new[] { "pending", "assigned", "machine_accepted", "in_progress", "completed" };
    if (!validStatuses.Contains(dto.Status))
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["status"] = [$"Статус должен быть одним из: {string.Join(", ", validStatuses)}."]
        });

    // Валидация переходов статусов (1.2.4.2)
    var allowedTransitions = new Dictionary<string, string[]>
    {
        ["pending"] = new[] { "assigned", "rejected" },
        ["assigned"] = new[] { "machine_accepted", "in_progress", "pending" },
        ["machine_accepted"] = new[] { "in_progress", "pending" },
        ["in_progress"] = new[] { "completed", "pending" },
        ["completed"] = Array.Empty<string>()
    };
    if (!allowedTransitions.TryGetValue(request.Status, out var nextStatuses)
        || !nextStatuses.Contains(dto.Status))
    {
        return Results.Problem(statusCode: 409, title: "Конфликт",
            detail: $"Недопустимый переход статуса: из «{request.Status}» в «{dto.Status}».");
    }

    request.Status = dto.Status;
    if (dto.Status == "completed") request.CompletedAt = DateTime.UtcNow;

    db.RequestHistories.Add(new RequestHistory
    {
        RequestId = request.Id,
        Status = dto.Status,
        ChangedByUserId = userId,
        ChangedAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync();
    return Results.Ok(request);
});

app.MapPut("/api/v1/requests/{id:int}/assign", [Authorize(Roles = "Manager")] async (HttpContext ctx, AppDbContext db, int id, AssignDto dto) =>
{
    var request = await db.Requests.FirstOrDefaultAsync(r => r.Id == id);
    if (request is null) return Results.NotFound();

    var master = await db.Users.FirstOrDefaultAsync(u => u.Id == dto.MasterId && u.Role == "Master" && u.IsActive);
    if (master is null)
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["masterId"] = ["Мастер с таким идентификатором не найден."]
        });

    var managerId = GetUserId(ctx);
    request.MasterId = dto.MasterId;
    if (request.Status == "pending") request.Status = "assigned";

    db.RequestHistories.Add(new RequestHistory
    {
        RequestId = request.Id,
        Status = request.Status,
        ChangedByUserId = managerId,
        ChangedAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync();
    return Results.Ok(request);
});

// ===================== ОСМОТРЫ =====================

app.MapPost("/api/v1/inspections", [Authorize(Roles = "Master")] async (HttpContext ctx, InspectionCreateDto dto, AppDbContext db) =>
{
    var request = await db.Requests.FirstOrDefaultAsync(r => r.Id == dto.RequestId);
    if (request is null) return Results.NotFound();

    var userId = GetUserId(ctx);
    if (request.MasterId != userId)
        return Results.Forbid();

    var inspection = new Inspection
    {
        RequestId = dto.RequestId,
        MasterId = userId,
        Description = dto.Description ?? "",
        WorkRequired = dto.WorkRequired ?? "",
        PartsNeeded = dto.PartsNeeded ?? "",
        LaborHours = dto.LaborHours,
        EstimatedCost = dto.EstimatedCost,
        InspectionDate = DateTime.UtcNow
    };
    db.Inspections.Add(inspection);
    await db.SaveChangesAsync();
    return Results.Created($"/api/v1/inspections/{inspection.Id}", inspection);
});

// ===================== СМЕТЫ =====================

app.MapPost("/api/v1/estimates", [Authorize(Roles = "Manager")] async (EstimateCreateDto dto, AppDbContext db) =>
{
    var request = await db.Requests.FirstOrDefaultAsync(r => r.Id == dto.RequestId);
    if (request is null) return Results.NotFound();

    var exists = await db.Estimates.AnyAsync(e => e.RequestId == dto.RequestId);
    if (exists)
        return Results.Problem(statusCode: 409, title: "Конфликт",
            detail: "Смета для этой заявки уже существует.");

    var estimate = new Estimate
    {
        RequestId = dto.RequestId,
        WorkCost = dto.WorkCost,
        PartsCost = dto.PartsCost,
        LogisticsCost = dto.LogisticsCost,
        ExtraCost = dto.ExtraCost,
        IsConfirmed = false,
        CreatedAt = DateTime.UtcNow
    };
    db.Estimates.Add(estimate);
    await db.SaveChangesAsync();
    return Results.Created($"/api/v1/estimates/{estimate.Id}", estimate);
});

app.MapGet("/api/v1/estimates/request/{requestId:int}", [Authorize] (HttpContext ctx, AppDbContext db, int requestId) =>
{
    var request = db.Requests.FirstOrDefault(r => r.Id == requestId);
    if (request is null)
    {
        return Results.NotFound();
    }

    var userId = GetUserId(ctx);
    var role = ctx.User.FindFirst(ClaimTypes.Role)!.Value;

    var allowed = role == "Manager"
                  || (role == "Client" && request.ClientId == userId)
                  || (role == "Master" && request.MasterId == userId);
    if (!allowed)
    {
        return Results.Forbid();
    }

    var estimate = db.Estimates.FirstOrDefault(e => e.RequestId == requestId);
    return estimate is not null ? Results.Ok(estimate) : Results.NotFound();
});

app.MapPut("/api/v1/estimates/{id:int}/confirm", [Authorize(Roles = "Client")] async (HttpContext ctx, AppDbContext db, int id) =>
{
    var estimate = await db.Estimates.FirstOrDefaultAsync(e => e.Id == id);
    if (estimate is null)
    {
        return Results.NotFound();
    }

    var userId = GetUserId(ctx);
    var request = await db.Requests.FirstOrDefaultAsync(r => r.Id == estimate.RequestId);
    if (request is null || request.ClientId != userId)
    {
        return Results.Forbid();
    }

    if (estimate.IsConfirmed)
        return Results.Problem(statusCode: 409, title: "Конфликт",
            detail: "Смета уже подтверждена.");

    estimate.IsConfirmed = true;
    request.Status = "assigned";

    db.RequestHistories.Add(new RequestHistory
    {
        RequestId = request.Id,
        Status = "assigned",
        ChangedByUserId = userId,
        ChangedAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync();
    return Results.Ok(estimate);
});

app.MapPut("/api/v1/estimates/{id:int}/reject", [Authorize(Roles = "Client")] async (HttpContext ctx, AppDbContext db, int id) =>
{
    var estimate = await db.Estimates.FirstOrDefaultAsync(e => e.Id == id);
    if (estimate is null) return Results.NotFound();

    var userId = GetUserId(ctx);
    var request = await db.Requests.FirstOrDefaultAsync(r => r.Id == estimate.RequestId);
    if (request is null || request.ClientId != userId) return Results.Forbid();

    if (estimate.IsConfirmed)
        return Results.Problem(statusCode: 409, title: "Конфликт",
            detail: "Смета уже подтверждена и не может быть отклонена.");

    request.Status = "pending";

    db.RequestHistories.Add(new RequestHistory
    {
        RequestId = request.Id,
        Status = "pending",
        ChangedByUserId = userId,
        ChangedAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync();
    return Results.Ok(estimate);
});

// ===================== ЗАПУСК + СИДЕР =====================

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();

    if (!db.Users.Any(u => u.Login == "manager"))
    {
        db.Users.Add(new User
        {
            Login = "manager",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("manager"),
            Name = "Главный менеджер",
            Email = "manager@repairis.local",
            Phone = "+7-000-000-00-01",
            Role = "Manager",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.SaveChanges();
    }
}

app.Run();

// ===================== ХЕЛПЕРЫ И DTO =====================

static int GetUserId(HttpContext ctx) =>
    int.Parse(ctx.User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

record LoginDto(string Login, string Password);
record RegisterDto(string Login, string Password, string Name, string? Email, string? Phone);
record MachineCreateDto(string Model, string SerialNumber, string? Manufacturer);
record MasterCreateDto(string Name, string Login, string Password, string? Phone, string? Email);
record RequestCreateDto(string Description, string? InspectionMethod, int MachineId, int? Priority,
    string? ContactPhone, string? ContactEmail);
record StatusUpdateDto(string Status);
record AssignDto(int MasterId);
record InspectionCreateDto(int RequestId, string Description, string WorkRequired,
    string PartsNeeded, double LaborHours, decimal EstimatedCost);
record EstimateCreateDto(int RequestId, decimal WorkCost, decimal PartsCost,
    decimal LogisticsCost, decimal ExtraCost);

// ===================== МОДЕЛИ ДАННЫХ =====================

class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<Request> Requests => Set<Request>();
    public DbSet<Estimate> Estimates => Set<Estimate>();
    public DbSet<Inspection> Inspections => Set<Inspection>();
    public DbSet<RequestHistory> RequestHistories => Set<RequestHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>().HasIndex(u => u.Login).IsUnique();
        modelBuilder.Entity<Request>().HasOne<Machine>().WithMany().HasForeignKey(r => r.MachineId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Request>().HasOne<User>().WithMany().HasForeignKey(r => r.ClientId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Request>().HasOne<User>().WithMany().HasForeignKey(r => r.MasterId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

class User
{
    public int Id { get; set; }
    public string Login { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Role { get; set; } = "";
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

class Machine
{
    public int Id { get; set; }
    public string Model { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public int? OwnerId { get; set; }
    public DateTime CreatedAt { get; set; }
}

class Request
{
    public int Id { get; set; }
    public int MachineId { get; set; }
    public int ClientId { get; set; }
    public int? MasterId { get; set; }
    public string Status { get; set; } = "pending";
    public string Description { get; set; } = "";
    public string ContactPhone { get; set; } = "";
    public string ContactEmail { get; set; } = "";
    public string InspectionMethod { get; set; } = "visit";
    public int Priority { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

class Estimate
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public decimal WorkCost { get; set; }
    public decimal PartsCost { get; set; }
    public decimal LogisticsCost { get; set; }
    public decimal ExtraCost { get; set; }
    public bool IsConfirmed { get; set; }
    public DateTime CreatedAt { get; set; }
}

class Inspection
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int MasterId { get; set; }
    public string Description { get; set; } = "";
    public string WorkRequired { get; set; } = "";
    public string PartsNeeded { get; set; } = "";
    public double LaborHours { get; set; }
    public decimal EstimatedCost { get; set; }
    public DateTime InspectionDate { get; set; }
}

class RequestHistory
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public string Status { get; set; } = "";
    public int? ChangedByUserId { get; set; }
    public DateTime ChangedAt { get; set; }
}
