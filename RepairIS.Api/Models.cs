using System.ComponentModel.DataAnnotations;

namespace RepairIS.Api;

// ---------- Пользователи (роли: Manager, Master, Client) ----------
public class User
{
    public int Id { get; set; }

    [Required, MaxLength(50)]
    public string Login { get; set; } = "";

    [Required]
    public string PasswordHash { get; set; } = "";   // только BCrypt-хеш, пароль не храним (1.2.7)

    [MaxLength(150)]
    public string Name { get; set; } = "";

    [MaxLength(150)]
    public string Email { get; set; } = "";

    [MaxLength(30)]
    public string Phone { get; set; } = "";

    [Required, MaxLength(20)]
    public string Role { get; set; } = "Client";

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ---------- Станки ----------
public class Machine
{
    public int Id { get; set; }

    [Required, MaxLength(200)]
    public string Model { get; set; } = "";

    [MaxLength(100)]
    public string SerialNumber { get; set; } = "";

    [MaxLength(100)]
    public string Manufacturer { get; set; } = "";

    public int? OwnerId { get; set; }   // клиент-владелец (необязательно)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<Request> Requests { get; set; } = new();
}

// ---------- Заявка на ремонт ----------
public class Request
{
    public int Id { get; set; }

    public int MachineId { get; set; }
    public Machine? Machine { get; set; }

    public int ClientId { get; set; }
    public User? Client { get; set; }

    public int? MasterId { get; set; }
    public User? Master { get; set; }

    [Required, MaxLength(20)]
    public string Status { get; set; } = "pending";

    [Required, MaxLength(2000)]
    public string Description { get; set; } = "";

    [MaxLength(30)]
    public string ContactPhone { get; set; } = "";

    [MaxLength(150)]
    public string ContactEmail { get; set; } = "";

    [MaxLength(20)]
    public string InspectionMethod { get; set; } = "visit";  // visit (выезд мастера) | self (сам привезёт)

    public int Priority { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }

    public List<RequestHistory> History { get; set; } = new();
}

// ---------- История изменений статуса (прецедент 1.1.3.2) ----------
public class RequestHistory
{
    public int Id { get; set; }

    public int RequestId { get; set; }
    public Request? Request { get; set; }

    [Required, MaxLength(20)]
    public string Status { get; set; } = "";

    public int? ChangedByUserId { get; set; }
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
}

// ---------- Осмотр (прецедент 1.1.3.12) ----------
public class Inspection
{
    public int Id { get; set; }

    public int RequestId { get; set; }
    public Request? Request { get; set; }

    public int MasterId { get; set; }
    public User? Master { get; set; }

    [Required, MaxLength(2000)]
    public string Description { get; set; } = "";

    [MaxLength(2000)]
    public string WorkRequired { get; set; } = "";

    [MaxLength(2000)]
    public string PartsNeeded { get; set; } = "";

    public double LaborHours { get; set; }
    public decimal EstimatedCost { get; set; }
    public DateTime InspectionDate { get; set; } = DateTime.UtcNow;
}

// ---------- Смета (прецедент 1.1.3.7) ----------
public class Estimate
{
    public int Id { get; set; }

    public int RequestId { get; set; }
    public Request? Request { get; set; }

    public decimal WorkCost { get; set; }
    public decimal PartsCost { get; set; }
    public decimal LogisticsCost { get; set; }
    public decimal ExtraCost { get; set; }
    public bool IsConfirmed { get; set; }   // true = подтверждена, false = отклонена/не рассмотрена
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
