using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace RepairIS.Api;

// ---------- Мостик между C# и PostgreSQL ----------
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    // Каждое свойство = таблица в базе
    public DbSet<User> Users => Set<User>();
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<Request> Requests => Set<Request>();
    public DbSet<RequestHistory> RequestHistories => Set<RequestHistory>();
    public DbSet<Inspection> Inspections => Set<Inspection>();
    public DbSet<Estimate> Estimates => Set<Estimate>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        // Связи между таблицами (внешние ключи)
        mb.Entity<Request>()
          .HasOne(r => r.Machine).WithMany(m => m.Requests).HasForeignKey(r => r.MachineId)
          .OnDelete(DeleteBehavior.Restrict);

        mb.Entity<Request>()
          .HasOne(r => r.Client).WithMany().HasForeignKey(r => r.ClientId)
          .OnDelete(DeleteBehavior.Restrict);

        mb.Entity<Request>()
          .HasOne(r => r.Master).WithMany().HasForeignKey(r => r.MasterId)
          .OnDelete(DeleteBehavior.Restrict);

        mb.Entity<RequestHistory>()
          .HasOne(h => h.Request).WithMany(r => r.History).HasForeignKey(h => h.RequestId)
          .OnDelete(DeleteBehavior.Cascade);

        mb.Entity<Inspection>()
          .HasOne(i => i.Request).WithMany().HasForeignKey(i => i.RequestId)
          .OnDelete(DeleteBehavior.Cascade);

        mb.Entity<Inspection>()
          .HasOne(i => i.Master).WithMany().HasForeignKey(i => i.MasterId)
          .OnDelete(DeleteBehavior.Restrict);

        mb.Entity<Estimate>()
          .HasOne(e => e.Request).WithMany().HasForeignKey(e => e.RequestId)
          .OnDelete(DeleteBehavior.Cascade);

        // Логин уникален — двух одинаковых не будет
        mb.Entity<User>().HasIndex(u => u.Login).IsUnique();
    }
}

// ---------- Автоматическое наполнение базы при первом запуске ----------
public static class DbSeeder
{
    public static void Seed(IServiceProvider services)
    {
        // DbContext — scoped-сервис: достаём его из scope,
        // а не из корневого провайдера (иначе InvalidOperationException)
        using var scope = services.CreateScope();
        using var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Создаёт все таблицы, если их ещё нет
        db.Database.EnsureCreated();

        // Учётка менеджера при первом запуске (1.2.1): manager/manager, пароль — хеш
        if (!db.Users.Any(u => u.Login == "manager"))
        {
            db.Users.Add(new User
            {
                Login = "manager",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("manager"),
                Name = "Главный менеджер",
                Email = "manager@repair.ru",
                Phone = "+79990000001",
                Role = "Manager"
            });
            db.SaveChanges();
        }
    }
}
