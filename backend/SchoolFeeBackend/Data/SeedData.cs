using SchoolFeeBackend.Application.Services;
using SchoolFeeBackend.Entities;

namespace SchoolFeeBackend.Data;

public static class SeedData
{
    public static void Initialize(SchoolFeeContext context)
    {
        if (context.Schools.Any())
        {
            EnsureDefaultUsers(context);
            return;
        }

        var seedAcademicYear = GetAcademicYearText(DateTime.UtcNow, 4);

        var school = new School
        {
            Id = "sch-rohtas",
            Name = "Rohtas Public School",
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
                Dob = "2019-06-15",
                FatherName = $"{Pick(lastNames, rand)} {Pick(lastNames, rand)}",
                Gender = rand.NextDouble() > 0.5 ? "Male" : "Female",
                Village = Pick(villages, rand),
                ContactNo = $"9{rand.Next(100000000, 1000000000):D9}",
                TransportOpted = transportOpted,
                AdmissionDate = "2025-04-01",
                Status = "Active",
            });
        }

        var studentCharges = new List<StudentCharge>();
        var chargeSeq = 1;
        var monthsSoFar = new[] { "2026-04", "2026-05", "2026-06", "2026-07" };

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
                    Description = $"Tuition — {ym}",
                    Amount = tuitionByClass[student.ClassId],
                    DueDate = $"{ym}-05",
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
                        Description = $"Transport — {ym}",
                        Amount = 400,
                        DueDate = $"{ym}-05",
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
                    DueDate = "2026-05-10",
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
                ReceiptNo = $"RPS-{receiptSeq.ToString().PadLeft(5, '0')}",
                PaymentDate = "2026-07-10",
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
        context.ChargeTypes.AddRange(chargeTypes);
        context.ChargeRules.AddRange(chargeRules);
        context.Students.AddRange(students);
        context.StudentCharges.AddRange(studentCharges);
        context.Payments.AddRange(payments);

        EnsureDefaultUsers(context);
        context.PaymentAllocations.AddRange(paymentAllocations);

        context.SaveChanges();
    }

    public static void EnsureDefaultUsers(SchoolFeeContext context)
    {
        var passwordService = new PasswordService();
        var defaultUsers = new List<(string Username, string Role, string? SchoolId, string Password, bool Active)>
        {
            ("vishnu.admin", "SuperAdmin", null, "Super@2026!", true),
            ("admin.rps", "Admin", context.Schools.FirstOrDefault()?.Id, "Admin@2026!", true),
            ("staff.meena", "Staff", context.Schools.FirstOrDefault()?.Id, "Staff@2026!", true),
        };

        foreach (var (username, role, schoolId, password, active) in defaultUsers)
        {
            var user = context.AppUsers.FirstOrDefault(existing => existing.Username == username);
            if (user is null)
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
                continue;
            }

            user.Role = role;
            user.SchoolId = schoolId;
            user.Active = active;
            user.Password = passwordService.HashPassword(password);
            user.LastLogin ??= null;
        }

        context.SaveChanges();
    }

    private static DateTime GetAcademicYearStartDate(DateTime now, int startMonth)
    {
        var year = now.Month < startMonth ? now.Year - 1 : now.Year;
        return new DateTime(year, startMonth, 1);
    }

    private static string GetAcademicYearText(DateTime now, int startMonth)
    {
        var academicStart = GetAcademicYearStartDate(now, startMonth);
        return $"{academicStart:yyyy}-{academicStart.AddYears(1):yy}";
    }
}
