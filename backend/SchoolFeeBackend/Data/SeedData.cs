using Microsoft.EntityFrameworkCore;
using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Data;

public static class SeedData
{
    /// <param name="clock">Business clock (IST); defaults to the system clock. The demo data is dated relative to it.</param>
    public static void Initialize(SchoolFeeContext context, SchoolClock? clock = null)
    {
        // Demo data is not a user action: it was never audited, and the automatic audit trail must not log it either.
        using var noAudit = context.Audit.Suppress();

        // Startup has no signed-in user, so the tenant filter would hide every school: "is the database empty?" must see all.
        if (context.Schools.IgnoreQueryFilters().Any())
        {
            EnsureDefaultUsers(context);
            return;
        }

        var today = (clock ?? SchoolClock.System).Today;
        var seedAcademicYear = GetAcademicYearText(today, 4);
        // Demo charges/payments are placed in the first months of the seeded academic year (they were hard-coded to
        // April-July 2026, so a database seeded from April 2027 on had charges outside the year they were labelled with).
        var seedAcademicStart = GetAcademicYearStartDate(today, 4);
        DateOnly SeedDate(int monthOffset, int day) => seedAcademicStart.AddMonths(monthOffset).AddDays(day - 1);

        var school = new School
        {
            Id = "sch-rohtas",
            Name = "Rohtas Public School",
            ReceiptPrefix = "RPS",
            Address = "Moresarai, Sasaram, Rohtas",
            AcademicYearStartMonth = 4,
            CurrentAcademicYear = seedAcademicYear,
            Status = "Active",
        };

        var classes = new List<ClassRoom>
        {
            new() { Id = "cls-nur", SchoolId = school.Id, Name = "Nursery", SortOrder = 1 },
            new() { Id = "cls-lkg", SchoolId = school.Id, Name = "LKG", SortOrder = 2 },
            new() { Id = "cls-ukg", SchoolId = school.Id, Name = "UKG", SortOrder = 3 },
            new() { Id = "cls-1", SchoolId = school.Id, Name = "Class 1", SortOrder = 4 },
            new() { Id = "cls-2", SchoolId = school.Id, Name = "Class 2", SortOrder = 5 },
        };

        var chargeTypes = new List<ChargeType>
        {
            new() { Id = "ct-tuition", Name = "Tuition", IsRecurringMonthly = true },
            new() { Id = "ct-transport", Name = "Transport", IsRecurringMonthly = true },
            new() { Id = "ct-exam", Name = "Exam Fee", IsRecurringMonthly = false },
            new() { Id = "ct-uniform", Name = "Uniform", IsRecurringMonthly = false },
            new() { Id = "ct-books", Name = "Books", IsRecurringMonthly = false },
        };

        var chargeRules = new List<ChargeRule>
        {
            new() { Id = "cr-1", SchoolId = school.Id, ClassId = null, ClassName = "All", ChargeTypeId = "ct-exam", ChargeTypeName = "Exam Fee", MonthIndex = 6, Amount = 500, Mandatory = true, Remarks = "Half-yearly exam", AcademicYear = seedAcademicYear },
            new() { Id = "cr-2", SchoolId = school.Id, ClassId = null, ClassName = "All", ChargeTypeId = "ct-exam", ChargeTypeName = "Exam Fee", MonthIndex = 12, Amount = 500, Mandatory = true, Remarks = "Annual exam", AcademicYear = seedAcademicYear },
            new() { Id = "cr-3", SchoolId = school.Id, ClassId = "cls-1", ClassName = "Class 1", ChargeTypeId = "ct-books", ChargeTypeName = "Books", MonthIndex = 1, Amount = 1200, Mandatory = true, Remarks = "Book set", AcademicYear = seedAcademicYear },
        };

        var transportFees = new List<TransportFee>
        {
            new() { Id = "tf-1", SchoolId = school.Id, Area = "Moresarai", MonthlyFee = 300, Notes = "Nearest route" },
            new() { Id = "tf-2", SchoolId = school.Id, Area = "Dehri", MonthlyFee = 350, Notes = "Main town" },
            new() { Id = "tf-3", SchoolId = school.Id, Area = "Sasaram Town", MonthlyFee = 400, Notes = "Zone 1" },
            new() { Id = "tf-4", SchoolId = school.Id, Area = "Not Using Transport", MonthlyFee = 0, Notes = "No transport" },
        };

        var feeStructures = new List<FeeStructure>
        {
            new() { Id = "fs-1", SchoolId = school.Id, ClassId = "cls-nur", ClassName = "Nursery", MonthlyTuitionFee = 500, Notes = null },
            new() { Id = "fs-2", SchoolId = school.Id, ClassId = "cls-lkg", ClassName = "LKG", MonthlyTuitionFee = 500, Notes = null },
            new() { Id = "fs-3", SchoolId = school.Id, ClassId = "cls-ukg", ClassName = "UKG", MonthlyTuitionFee = 500, Notes = null },
            new() { Id = "fs-4", SchoolId = school.Id, ClassId = "cls-1", ClassName = "Class 1", MonthlyTuitionFee = 500, Notes = null },
            new() { Id = "fs-5", SchoolId = school.Id, ClassId = "cls-2", ClassName = "Class 2", MonthlyTuitionFee = 500, Notes = null },
            new() { Id = "fs-6", SchoolId = school.Id, ClassId = "cls-3", ClassName = "Class 3", MonthlyTuitionFee = 550, Notes = null },
            new() { Id = "fs-7", SchoolId = school.Id, ClassId = "cls-4", ClassName = "Class 4", MonthlyTuitionFee = 550, Notes = null },
            new() { Id = "fs-8", SchoolId = school.Id, ClassId = "cls-5", ClassName = "Class 5", MonthlyTuitionFee = 550, Notes = null },
            new() { Id = "fs-9", SchoolId = school.Id, ClassId = "cls-6", ClassName = "Class 6", MonthlyTuitionFee = 550, Notes = null },
        };

        var villages = new[] { "Moresarai", "Dehri", "Sasaram Town", "Kargahar", "Nokha" };
        var firstNames = new[] { "Aarav", "Vivaan", "Ishaan", "Anaya", "Diya", "Saanvi", "Krishna", "Riya", "Aditya", "Priya", "Rohan", "Ananya", "Kabir", "Meera", "Arjun" };
        var lastNames = new[] { "Kumar", "Singh", "Sharma", "Yadav", "Prasad", "Verma", "Rai", "Chaudhary", "Gupta" };

        var rand = new Random(42);
        static T Pick<T>(T[] values, Random rnd) => values[rnd.Next(values.Length)];

        var students = new List<Student>();
        var tuitionByClass = new Dictionary<string, decimal>
        {
            ["cls-nur"] = 800,
            ["cls-lkg"] = 850,
            ["cls-ukg"] = 900,
            ["cls-1"] = 1000,
            ["cls-2"] = 1050,
        };

        for (var index = 0; index < 60; index++)
        {
            var cls = classes[rand.Next(classes.Count)];
            var transportOpted = rand.NextDouble() > 0.45;
            students.Add(new Student
            {
                Id = $"stu-{index + 1}",
                SchoolId = school.Id,
                AdmissionNo = 1001 + index,
                Name = $"{Pick(firstNames, rand)} {Pick(lastNames, rand)}",
                ClassId = cls.Id,
                ClassName = cls.Name,
                Dob = new DateOnly(2019, 6, 15),
                FatherName = $"{Pick(lastNames, rand)} {Pick(lastNames, rand)}",
                Gender = rand.NextDouble() > 0.5 ? "Male" : "Female",
                Village = Pick(villages, rand),
                ContactNo = $"9{rand.Next(100000000, 1000000000):D9}",
                TransportOpted = transportOpted,
                AdmissionDate = seedAcademicStart.AddYears(-1),
                Status = "Active",
            });
        }

        var studentCharges = new List<StudentCharge>();
        var chargeSeq = 1;
        var monthsSoFar = Enumerable.Range(0, 4).Select(offset => SeedDate(offset, 1)).ToArray();

        foreach (var student in students)
        {
            foreach (var ym in monthsSoFar)
            {
                studentCharges.Add(new StudentCharge
                {
                    Id = $"sc-{chargeSeq++}",
                    SchoolId = school.Id,
                    StudentId = student.Id,
                    ChargeTypeId = "ct-tuition",
                    ChargeTypeName = "Tuition",
                    Description = $"Tuition — {IsoDate.MonthKey(ym)}",
                    Amount = tuitionByClass[student.ClassId],
                    DueDate = ym.AddDays(4),
                    AcademicYear = seedAcademicYear,
                    Status = "Active",
                });

                if (student.TransportOpted)
                {
                    studentCharges.Add(new StudentCharge
                    {
                        Id = $"sc-{chargeSeq++}",
                        SchoolId = school.Id,
                        StudentId = student.Id,
                        ChargeTypeId = "ct-transport",
                        ChargeTypeName = "Transport",
                        Description = $"Transport — {IsoDate.MonthKey(ym)}",
                        Amount = 400,
                        DueDate = ym.AddDays(4),
                        AcademicYear = seedAcademicYear,
                        Status = "Active",
                    });
                }
            }

            if (student.ClassId == "cls-1")
            {
                studentCharges.Add(new StudentCharge
                {
                    Id = $"sc-{chargeSeq++}",
                    SchoolId = school.Id,
                    StudentId = student.Id,
                    ChargeTypeId = "ct-books",
                    ChargeTypeName = "Books",
                    Description = "Book set",
                    Amount = 1200,
                    DueDate = SeedDate(1, 10),
                    AcademicYear = seedAcademicYear,
                    Status = "Active",
                });
            }
        }

        var payments = new List<Payment>();
        var paymentAllocations = new List<PaymentAllocation>();
        var receiptSeq = 1;

        foreach (var student in students)
        {
            if (rand.NextDouble() <= 0.25)
            {
                continue;
            }

            var chargesForStudent = studentCharges.Where(c => c.StudentId == student.Id).ToList();
            var totalDue = chargesForStudent.Sum(c => c.Amount);
            var payFraction = 0.3m + (decimal)rand.NextDouble() * 0.7m;
            var amountToAllocate = Math.Round(totalDue * payFraction / 50) * 50;
            var allocations = new List<PaymentAllocation>();
            var remaining = amountToAllocate;

            foreach (var charge in chargesForStudent.OrderBy(c => c.DueDate))
            {
                if (remaining <= 0)
                {
                    break;
                }

                var applied = Math.Min(remaining, charge.Amount);
                allocations.Add(new PaymentAllocation
                {
                    Id = $"pa-{charge.Id}",
                    StudentChargeId = charge.Id,
                    ChargeTypeName = charge.ChargeTypeName,
                    AmountApplied = applied,
                });
                remaining -= applied;
            }

            amountToAllocate -= remaining;
            if (amountToAllocate <= 0)
            {
                continue;
            }

            var payment = new Payment
            {
                Id = $"pay-{student.Id}",
                SchoolId = school.Id,
                StudentId = student.Id,
                StudentName = student.Name,
                AdmissionNo = student.AdmissionNo,
                ClassName = student.ClassName,
                ReceiptNo = PaymentService.FormatReceiptNo(school.ReceiptPrefix, receiptSeq),
                // Never in the future (early in a new academic year the fourth month has not come yet).
                PaymentDate = SeedDate(3, 10) <= today ? SeedDate(3, 10) : today,
                AmountReceived = amountToAllocate,
                ConcessionGiven = rand.NextDouble() > 0.85 ? 200 : 0,
                Mode = Pick(new[] { "Cash", "UPI", "Cheque", "Bank Transfer" }, rand),
                ReceivedBy = "staff.meena",
                Status = "Active",
                Allocations = allocations,
            };

            payments.Add(payment);
            paymentAllocations.AddRange(allocations.Select(a => { a.PaymentId = payment.Id; return a; }));
            receiptSeq++;
        }

        context.Schools.Add(school);
        context.ClassRooms.AddRange(classes);
        // The built-in types may already exist (EnsureBuiltInChargeTypes runs on every startup).
        var existingChargeTypeIds = context.ChargeTypes.Select(t => t.Id).ToHashSet();
        context.ChargeTypes.AddRange(chargeTypes.Where(t => !existingChargeTypeIds.Contains(t.Id)));
        context.ChargeRules.AddRange(chargeRules);
        context.TransportFees.AddRange(transportFees);
        context.FeeStructures.AddRange(feeStructures.Where(f => classes.Any(c => c.Id == f.ClassId)));
        context.Students.AddRange(students);
        context.StudentCharges.AddRange(studentCharges);
        context.Payments.AddRange(payments);
        // The school's receipt sequence continues after the seeded receipts.
        context.ReceiptCounters.Add(new ReceiptCounter { SchoolId = school.Id, LastNumber = receiptSeq - 1 });

        // Allocations are inserted through Payment.Allocations. EnsureDefaultUsers saves, so re-adding them here
        // (context.PaymentAllocations.AddRange) marked the saved rows as new again and seeding a fresh database
        // failed with a duplicate PaymentAllocations_pkey.
        EnsureDefaultUsers(context);

        context.SaveChanges();
    }

    public static void EnsureDefaultUsers(SchoolFeeContext context)
    {
        // Seeded accounts were never audited (no acting user); keep it that way.
        using var noAudit = context.Audit.Suppress();

        // Bootstrap accounts are only created for an empty user table. Existing accounts are never touched:
        // previously every startup reset these users' passwords to the well-known defaults below, re-activated
        // them and reassigned their role/school, undoing password changes and deactivations.
        // Startup has no signed-in user: the tenant filter would hide every account, so check the whole table.
        if (context.AppUsers.IgnoreQueryFilters().Any())
        {
            return;
        }

        // On a fresh database the seeded school is only tracked (not yet saved) when this runs, so check Local first;
        // querying the database alone would leave the school-scoped accounts without a school.
        var defaultSchoolId = context.Schools.Local.FirstOrDefault()?.Id
            ?? context.Schools.IgnoreQueryFilters().OrderBy(s => s.Id).Select(s => s.Id).FirstOrDefault();

        var passwordService = new PasswordService();
        var defaultUsers = new List<(string Username, string Role, string? SchoolId, string Password, bool Active)>
        {
            ("vishnu.admin", "SuperAdmin", null, "Super@2026!", true),
        };

        // School-scoped accounts without a school can do nothing (TenantScope is fail-closed), so only create them with one.
        if (!string.IsNullOrWhiteSpace(defaultSchoolId))
        {
            defaultUsers.Add(("admin.rps", "Admin", defaultSchoolId, "Admin@2026!", true));
            defaultUsers.Add(("staff.meena", "Staff", defaultSchoolId, "Staff@2026!", true));
        }

        foreach (var (username, role, schoolId, password, active) in defaultUsers)
        {
            context.AppUsers.Add(new AppUser
            {
                Id = Guid.NewGuid().ToString(),
                Username = username,
                Role = role,
                SchoolId = schoolId,
                Password = passwordService.HashPassword(password),
                Active = active,
                LastLogin = null,
            });
        }

        context.SaveChanges();
    }

    /// <summary>
    /// Every environment, on every startup: creates the built-in charge types (<see cref="BuiltInChargeTypes"/>: tuition,
    /// transport, admission) that are missing, by their fixed ids. Charge generation writes charges with these ids, and
    /// the charge pickers list the ChargeTypes table, so a production database (which never runs the demo seed) needs them
    /// too. Idempotent; existing rows are never changed. A built-in whose name is already taken by another (user-created)
    /// type is skipped with a warning rather than creating two types with one name.
    /// </summary>
    /// <returns>The ids of the types created.</returns>
    public static IReadOnlyList<string> EnsureBuiltInChargeTypes(SchoolFeeContext context, ILogger? logger = null)
    {
        var existing = context.ChargeTypes.Select(t => new { t.Id, t.Name }).ToList();
        var created = new List<string>();
        foreach (var builtIn in BuiltInChargeTypes.All)
        {
            if (existing.Any(t => t.Id == builtIn.Id))
            {
                continue;
            }

            var sameName = existing.FirstOrDefault(t => string.Equals(t.Name.Trim(), builtIn.Name, StringComparison.OrdinalIgnoreCase));
            if (sameName is not null)
            {
                logger?.LogWarning(
                    "Built-in charge type '{BuiltInId}' was not created: the name '{Name}' is already used by charge type '{ExistingId}'.",
                    builtIn.Id, builtIn.Name, sameName.Id);
                continue;
            }

            // New instances: BuiltInChargeTypes.All is shared and must never be tracked by a context.
            context.ChargeTypes.Add(new ChargeType { Id = builtIn.Id, Name = builtIn.Name, IsRecurringMonthly = builtIn.IsRecurringMonthly });
            created.Add(builtIn.Id);
        }

        if (created.Count > 0)
        {
            try
            {
                context.SaveChanges();
            }
            catch (DbUpdateException) when (created.All(id => context.ChargeTypes.AsNoTracking().Any(t => t.Id == id)))
            {
                // Another instance starting at the same time created them first.
                context.ChangeTracker.Clear();
                return Array.Empty<string>();
            }

            logger?.LogInformation("Created built-in charge types: {Ids}.", string.Join(", ", created));
        }

        return created;
    }

    /// <summary>
    /// Non-Development bootstrap: creates a single SuperAdmin from configuration (Bootstrap:SuperAdminUsername /
    /// Bootstrap:SuperAdminPassword, e.g. env vars Bootstrap__SuperAdminUsername / Bootstrap__SuperAdminPassword)
    /// only when there are no users at all. Never creates demo data or well-known credentials, and never throws for
    /// missing/invalid settings: it logs a warning and skips so the app can still start.
    /// </summary>
    public static void EnsureBootstrapSuperAdmin(SchoolFeeContext context, IConfiguration configuration, PasswordService passwordService, ILogger logger)
    {
        // Startup has no signed-in user: the tenant filter would hide every account, so check the whole table.
        if (context.AppUsers.IgnoreQueryFilters().Any())
        {
            return;
        }

        var username = configuration["Bootstrap:SuperAdminUsername"]?.Trim();
        var password = configuration["Bootstrap:SuperAdminPassword"];

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            logger.LogWarning(
                "No user accounts exist and no bootstrap SuperAdmin is configured, so nobody can sign in. " +
                "Set Bootstrap__SuperAdminUsername and Bootstrap__SuperAdminPassword and restart to create the first SuperAdmin.");
            return;
        }

        if (username.Length < 3)
        {
            logger.LogWarning("Bootstrap SuperAdmin was not created: Bootstrap:SuperAdminUsername must be at least 3 characters long.");
            return;
        }

        // Same strength rules as UserService.CreateUserAsync.
        if (password.Length < 8 || !password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit))
        {
            logger.LogWarning(
                "Bootstrap SuperAdmin was not created: Bootstrap:SuperAdminPassword must be at least 8 characters and include uppercase, lowercase, and numeric characters.");
            return;
        }

        // Not audited, as before: there is no acting user at startup (the warning below records it in the logs).
        using var noAudit = context.Audit.Suppress();
        context.AppUsers.Add(new AppUser
        {
            Id = Guid.NewGuid().ToString(),
            Username = username,
            Role = "SuperAdmin",
            SchoolId = null,
            Password = passwordService.HashPassword(password),
            Active = true,
            LastLogin = null,
        });
        context.SaveChanges();

        logger.LogWarning(
            "Created bootstrap SuperAdmin '{Username}'. Sign in, change its password, and remove the Bootstrap__SuperAdminPassword setting.",
            username);
    }

    private static DateOnly GetAcademicYearStartDate(DateOnly today, int startMonth)
    {
        var year = today.Month < startMonth ? today.Year - 1 : today.Year;
        return new DateOnly(year, startMonth, 1);
    }

    private static string GetAcademicYearText(DateOnly today, int startMonth)
    {
        var academicStart = GetAcademicYearStartDate(today, startMonth);
        return $"{academicStart.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)}-{(academicStart.Year + 1) % 100:00}";
    }
}
