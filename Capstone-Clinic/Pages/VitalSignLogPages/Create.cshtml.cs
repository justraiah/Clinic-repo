
using Capstone_Clinic.Data;
using Capstone_Clinic.Helpers;
using Capstone_Clinic.Models;
using Capstone_Clinic.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Capstone_Clinic.Pages.VitalSignLogPages;

public class CreateModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly IoTDevicePresence _devicePresence;

    public CreateModel(
        AppDbContext context,
        IoTDevicePresence devicePresence)
    {
        _context = context;
        _devicePresence = devicePresence;
    }

    public string StudentNumber { get; set; } = "";
    public string StudentName { get; set; } = "";
    public string IoTDeviceStatus { get; set; } = "Checking...";

    [BindProperty]
    public VitalSignLog VitalSignLog { get; set; } = new();

    [BindProperty]
    public int SelectedClinicPatientId { get; set; }

    [BindProperty]
    public bool PatientPreselected { get; set; }

    public SelectList ClinicPatientList { get; set; } = default!;

    // ---------------------------------------------------------
    // PATIENT INFORMATION
    // ---------------------------------------------------------

    private async Task<ClinicPatient?> GetClinicPatientAsync(int clinicPatientId)
    {
        return await _context.ClinicPatients
            .AsNoTracking()
            .Include(cp => cp.Student)
            .FirstOrDefaultAsync(cp =>
                cp.ClinicPatientId == clinicPatientId);
    }

    private void SetPatientInformation(ClinicPatient clinicPatient)
    {
        StudentName = !string.IsNullOrWhiteSpace(clinicPatient.FullName)
            ? clinicPatient.FullName
            : clinicPatient.Student?.FullName ?? "";

        StudentNumber = !string.IsNullOrWhiteSpace(clinicPatient.Identifier)
            ? clinicPatient.Identifier
            : clinicPatient.Student?.StudentNumber ?? "";

        SelectedClinicPatientId = clinicPatient.ClinicPatientId;
    }

    private async Task<bool> LoadClinicPatientAsync(int clinicPatientId)
    {
        if (clinicPatientId <= 0)
            return false;

        var clinicPatient = await GetClinicPatientAsync(clinicPatientId);

        if (clinicPatient == null)
        {
            StudentName = "";
            StudentNumber = "";
            SelectedClinicPatientId = 0;
            return false;
        }

        SetPatientInformation(clinicPatient);
        return true;
    }

    private async Task<bool> LoadMedicalRecordPatientAsync(int medicalRecordId)
    {
        var medicalRecord = await _context.MedicalRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(m =>
                m.MedicalRecordId == medicalRecordId);

        if (medicalRecord == null)
            return false;

        return await LoadClinicPatientAsync(
            medicalRecord.ClinicPatientId);
    }

    private async Task LoadClinicPatientListAsync()
    {
        var patients = await _context.ClinicPatients
            .AsNoTracking()
            .Include(cp => cp.Student)
            .OrderBy(cp => cp.FullName)
            .ThenBy(cp => cp.Student != null
                ? cp.Student.FullName
                : "")
            .ToListAsync();

        var options = patients.Select(cp =>
        {
            var name = !string.IsNullOrWhiteSpace(cp.FullName)
                ? cp.FullName
                : cp.Student?.FullName ?? "Unnamed Patient";

            var identifier = !string.IsNullOrWhiteSpace(cp.Identifier)
                ? cp.Identifier
                : cp.Student?.StudentNumber ?? "No ID";

            return new
            {
                cp.ClinicPatientId,
                Display = $"{identifier} - {name} ({cp.PatientType})"
            };
        }).ToList();

        ClinicPatientList = new SelectList(
            options,
            nameof(ClinicPatient.ClinicPatientId),
            "Display",
            SelectedClinicPatientId
        );
    }

    private async Task PrepareStandaloneFormAsync()
    {
        await LoadClinicPatientListAsync();
    }

    private async Task RestorePatientContextAsync()
    {
        if (VitalSignLog.MedicalRecordId.HasValue)
        {
            await LoadMedicalRecordPatientAsync(
                VitalSignLog.MedicalRecordId.Value);

            return;
        }

        if (PatientPreselected && SelectedClinicPatientId > 0)
        {
            var loaded = await LoadClinicPatientAsync(
                SelectedClinicPatientId);

            if (loaded)
                return;
        }

        PatientPreselected = false;
        await PrepareStandaloneFormAsync();
    }

    // ---------------------------------------------------------
    // PAGE INITIALIZATION
    // ---------------------------------------------------------

    public async Task<IActionResult> OnGetAsync(
        int? medicalRecordId,
        int? selectedClinicPatientId)
    {
        await CheckIoTDeviceStatusAsync();

        VitalSignLog = new VitalSignLog
        {
            MedicalRecordId = medicalRecordId,
            RecordedAt = TimeHelper.Now,
            MeasurementStage = "Pre"
        };

        if (medicalRecordId.HasValue)
        {
            var loaded = await LoadMedicalRecordPatientAsync(
                medicalRecordId.Value);

            if (!loaded)
            {
                ModelState.AddModelError(
                    "",
                    "The patient associated with this Medical Record could not be found.");
            }

            return Page();
        }

        if (selectedClinicPatientId.HasValue &&
            selectedClinicPatientId.Value > 0)
        {
            PatientPreselected = true;

            var loaded = await LoadClinicPatientAsync(
                selectedClinicPatientId.Value);

            if (loaded)
                return Page();

            PatientPreselected = false;

            ModelState.AddModelError(
                "",
                "The selected patient could not be found. Please select a patient from the list.");
        }

        await PrepareStandaloneFormAsync();

        return Page();
    }

    // ---------------------------------------------------------
    // SAVE VITAL SIGNS
    // ---------------------------------------------------------

    public async Task<IActionResult> OnPostAsync()
    {
        await CheckIoTDeviceStatusAsync();

        if (VitalSignLog == null)
        {
            VitalSignLog = new VitalSignLog();

            ModelState.AddModelError(
                "",
                "The vital-sign form could not be processed. Please try again.");

            await RestorePatientContextAsync();
            return Page();
        }

        ClinicPatient? clinicPatient = null;

        // Consultation-linked recording
        if (VitalSignLog.MedicalRecordId.HasValue)
        {
            var medicalRecord = await _context.MedicalRecords
                .FirstOrDefaultAsync(m =>
                    m.MedicalRecordId == VitalSignLog.MedicalRecordId.Value);

            if (medicalRecord == null)
            {
                ModelState.AddModelError(
                    "",
                    "Medical Record not found.");
            }
            else
            {
                clinicPatient = await _context.ClinicPatients
                    .FirstOrDefaultAsync(cp =>
                        cp.ClinicPatientId == medicalRecord.ClinicPatientId);

                if (clinicPatient == null)
                {
                    ModelState.AddModelError(
                        "",
                        "The patient associated with this Medical Record could not be found.");
                }
            }
        }
        else
        {
            // Standalone recording
            if (SelectedClinicPatientId <= 0)
            {
                ModelState.AddModelError(
                    nameof(SelectedClinicPatientId),
                    "Please select a patient.");
            }
            else
            {
                clinicPatient = await _context.ClinicPatients
                    .FirstOrDefaultAsync(cp =>
                        cp.ClinicPatientId == SelectedClinicPatientId);

                if (clinicPatient == null)
                {
                    ModelState.AddModelError(
                        nameof(SelectedClinicPatientId),
                        "Selected patient not found.");
                }
            }
        }

        // Validate all submitted measurements
        if (!ModelState.IsValid)
        {
            await RestorePatientContextAsync();
            return Page();
        }

        if (clinicPatient == null)
        {
            ModelState.AddModelError(
                "",
                "Patient could not be identified.");

            await RestorePatientContextAsync();
            return Page();
        }

        // Require Time In before saving
        if (!VitalSignLog.TimeIn.HasValue)
        {
            ModelState.AddModelError(
                "",
                "Please start patient monitoring before saving vital signs.");

            await RestorePatientContextAsync();
            return Page();
        }

        // Set required patient and recording information
        VitalSignLog.ClinicPatientId = clinicPatient.ClinicPatientId;
        VitalSignLog.StaffId = 1;
        VitalSignLog.RecordedAt = TimeHelper.Now;
        VitalSignLog.MeasurementStage = "Pre";

        // Evaluate initial vital signs
        VitalSignEvaluator.Evaluate(VitalSignLog);

        _context.VitalSignLogs.Add(VitalSignLog);

        // Create an alert for abnormal vital signs
        if (VitalSignLog.Status == "Warning" ||
            VitalSignLog.Status == "Critical")
        {
            var firstRemark = VitalSignLog.Remarks
                .Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?.Trim();

            var alert = new Alert
            {
                VitalSignLog = VitalSignLog,
                AlertType = string.IsNullOrWhiteSpace(firstRemark)
                    ? "Abnormal Vital Signs"
                    : firstRemark,
                AlertMessage = VitalSignLog.Remarks,
                Status = "Active",
                CreatedAt = TimeHelper.Now
            };

            _context.Alerts.Add(alert);
        }

        await _context.SaveChangesAsync();

        // Critical notification
        if (VitalSignLog.Status == "Critical")
        {
            var patientName = !string.IsNullOrWhiteSpace(clinicPatient.FullName)
                ? clinicPatient.FullName
                : clinicPatient.Student?.FullName ?? "patient";

            TempData["CriticalAlertMessage"] =
                $"Critical vital signs detected for {patientName}. " +
                VitalSignLog.Remarks;
        }

        // Return to consultation when linked to a Medical Record
        if (VitalSignLog.MedicalRecordId.HasValue)
        {
            return RedirectToPage(
                "/MedicalRecordPages/Details",
                new { id = VitalSignLog.MedicalRecordId.Value });
        }

        TempData["SuccessMessage"] =
            "Vital signs recorded successfully.";

        return RedirectToPage("/VitalSignLogPages/Index");
    }

    // ---------------------------------------------------------
    // IOT DEVICE STATUS
    // ---------------------------------------------------------

    private Task CheckIoTDeviceStatusAsync()
    {
        IoTDeviceStatus = _devicePresence.IsOnline()
            ? "Connected"
            : "Offline";

        return Task.CompletedTask;
    }
}
