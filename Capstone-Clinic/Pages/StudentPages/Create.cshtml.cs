using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Capstone_Clinic.Models;
using Capstone_Clinic.Data;

namespace Capstone_Clinic.Pages.StudentPages;

public class CreateModel : PageModel
{
    private readonly AppDbContext _context;

    public CreateModel(AppDbContext context)
    {
        _context = context;
    }

    public IActionResult OnGet()
    {
        return Page();
    }

    [BindProperty]
    public Capstone_Clinic.Models.Student Student { get; set; } = default!;

    // To protect from overposting attacks, see https://aka.ms/RazorPagesCRUD.
    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        // Automatically generate a Patient ID if left blank.
        if (string.IsNullOrWhiteSpace(Student.StudentNumber))
        {
            Student.StudentNumber = $"CLINIC-{Guid.NewGuid().ToString("N")[..8].ToUpper()}";
        }

        // Keep optional fields as empty strings to satisfy the existing database columns.
        Student.Course ??= "";
        Student.YearLevel ??= "";
        Student.StudentNumber ??= "";

        _context.Students.Add(Student);

        var clinicPatient = new ClinicPatient
        {
            PatientType = "Student",
            Student = Student
        };

        _context.ClinicPatients.Add(clinicPatient);

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] = "✅ Student registered successfully.";

        return RedirectToPage("/Student/Search",
            new { studentNumber = Student.StudentNumber });
    }
}
