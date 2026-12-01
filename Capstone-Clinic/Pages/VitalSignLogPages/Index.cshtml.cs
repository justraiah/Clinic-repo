
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Capstone_Clinic.Data;
using Capstone_Clinic.Models;

namespace Capstone_Clinic.Pages.VitalSignLogPages;

public class IndexModel : PageModel
{
    private readonly AppDbContext _context;

    public IndexModel(AppDbContext context)
    {
        _context = context;
    }

    public List<VitalSignDisplayModel> VitalSigns { get; set; } = new();
    public List<StudentVitalSummary> StudentSummaries { get; set; } = new();

    public int? MedicalRecordId { get; set; }
    public int? ClinicPatientId { get; set; }

    public string StudentName { get; set; } = "";
    public int TotalVisits { get; set; }
    public int CriticalVisits { get; set; }
    public string LatestStatus { get; set; } = "";
    public DateTime? LastVisitDate { get; set; }

    public async Task OnGetAsync(int? medicalRecordId, int? clinicPatientId)
    {
        MedicalRecordId = medicalRecordId;
        ClinicPatientId = clinicPatientId;

        // If opened through a Medical Record, resolve the patient.
        if (medicalRecordId.HasValue)
        {
            var medicalRecord = await _context.MedicalRecords
                .Where(m => m.MedicalRecordId == medicalRecordId.Value)
                .Select(m => new
                {
                    m.ClinicPatientId
                })
                .FirstOrDefaultAsync();

            if (medicalRecord == null)
            {
                VitalSigns = new();
                return;
            }

            ClinicPatientId = medicalRecord.ClinicPatientId;
        }

        // Patient-specific history.
        if (ClinicPatientId.HasValue)
        {
            var patient = await _context.ClinicPatients
                .Include(cp => cp.Student)
                .FirstOrDefaultAsync(cp => cp.ClinicPatientId == ClinicPatientId.Value);

            if (patient == null)
            {
                VitalSigns = new();
                return;
            }

            StudentName = !string.IsNullOrWhiteSpace(patient.FullName)
                ? patient.FullName
                : patient.Student?.FullName ?? "Patient";

            // Get the latest reassessment status for each vital-sign record.
            var latestReassessments = await _context.VitalSignReassessments
                .Where(r => _context.VitalSignLogs
                    .Any(v => v.VitalSignLogId == r.VitalSignLogId &&
                               v.ClinicPatientId == ClinicPatientId.Value))
                .GroupBy(r => r.VitalSignLogId)
                .Select(g => g.OrderByDescending(r => r.ReassessmentNumber).First())
                .ToDictionaryAsync(r => r.VitalSignLogId, r => r.Status);

            // Load vital-sign records first, then map them in memory.
            var records = await _context.VitalSignLogs
                .Where(v => v.ClinicPatientId == ClinicPatientId.Value)
                .OrderByDescending(v => v.RecordedAt)
                .ToListAsync();

            VitalSigns = records.Select(v => new VitalSignDisplayModel
            {
                VitalSignLogId = v.VitalSignLogId,
                Student = patient.Identifier
                    ?? (patient.Student != null ? patient.Student.StudentNumber : ""),
                Temperature = v.Temperature,
                HeartRate = v.HeartRate,
                RespiratoryRate = v.RespiratoryRate,
                OxygenSaturation = v.OxygenSaturation,
                SystolicBP = v.SystolicBP,
                DiastolicBP = v.DiastolicBP,
                RecordedAt = v.RecordedAt,
                StaffId = v.StaffId,

                // Use reassessment status when available.
                Status = latestReassessments.ContainsKey(v.VitalSignLogId)
                    ? latestReassessments[v.VitalSignLogId]
                    : v.Status,

                Remarks = v.Remarks,
                VisitReason = v.VisitReason
            }).ToList();

            SetHistorySummary();
            return;
        }

        // General Vital Sign Logs: summarize by ClinicPatient,
        // including standalone and consultation-linked records.
        var patients = await _context.ClinicPatients
            .Include(cp => cp.Student)
            .ToListAsync();

        var allRecords = await _context.VitalSignLogs
            .OrderByDescending(v => v.RecordedAt)
            .ToListAsync();

        // Get the latest reassessment status for every vital-sign record.
        var allReassessmentStatuses = await _context.VitalSignReassessments
            .ToListAsync();

        var reassessmentStatusLookup = allReassessmentStatuses
            .GroupBy(r => r.VitalSignLogId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(r => r.ReassessmentNumber)
                      .First().Status
            );

        StudentSummaries = patients
            .Select(patient =>
            {
                var patientRecords = allRecords
                    .Where(v => v.ClinicPatientId == patient.ClinicPatientId)
                    .OrderByDescending(v => v.RecordedAt)
                    .ToList();

                var latest = patientRecords.FirstOrDefault();

                // Latest status of the patient's most recent vital-sign record.
                var summaryLatestStatus = latest == null
                    ? "No Records"
                    : reassessmentStatusLookup.TryGetValue(
                        latest.VitalSignLogId, out var summaryReassessedStatus)
                        ? summaryReassessedStatus
                        : latest.Status;

                // Count records whose effective status is Critical.
                var summaryCriticalCount = patientRecords.Count(v =>
                    reassessmentStatusLookup.TryGetValue(
                        v.VitalSignLogId, out var recordReassessedStatus)
                        ? recordReassessedStatus == "Critical"
                        : v.Status == "Critical");

                return new StudentVitalSummary
                {
                    ClinicPatientId = patient.ClinicPatientId,

                    MedicalRecordId = _context.MedicalRecords
                        .Where(m => m.ClinicPatientId == patient.ClinicPatientId)
                        .OrderByDescending(m => m.MedicalRecordId)
                        .Select(m => (int?)m.MedicalRecordId)
                        .FirstOrDefault(),

                    StudentName = !string.IsNullOrWhiteSpace(patient.FullName)
                        ? patient.FullName
                        : patient.Student?.FullName ?? "Patient",

                    StudentNumber = !string.IsNullOrWhiteSpace(patient.Identifier)
                        ? patient.Identifier
                        : patient.Student?.StudentNumber ?? "",

                    LastRecorded = latest?.RecordedAt ?? default,
                    LatestStatus = summaryLatestStatus,
                    TotalRecords = patientRecords.Count,
                    CriticalCount = summaryCriticalCount
                };
            })
            .Where(s => s.TotalRecords > 0)
            .OrderByDescending(s => s.LastRecorded)
            .ToList();
    }

    private void SetHistorySummary()
    {
        TotalVisits = VitalSigns.Count;
        CriticalVisits = VitalSigns.Count(v => v.Status == "Critical");

        var latest = VitalSigns
            .OrderByDescending(v => v.RecordedAt)
            .FirstOrDefault();

        if (latest != null)
        {
            LatestStatus = latest.Status;
            LastVisitDate = latest.RecordedAt;
        }
    }

    public class StudentVitalSummary
    {
        public int ClinicPatientId { get; set; }
        public int? MedicalRecordId { get; set; }

        public int StudentId { get; set; }
        public string StudentName { get; set; } = "";
        public string StudentNumber { get; set; } = "";

        public DateTime LastRecorded { get; set; }
        public string LatestStatus { get; set; } = "";
        public int TotalRecords { get; set; }
        public int CriticalCount { get; set; }
    }

    public class VitalSignDisplayModel
    {
        public int VitalSignLogId { get; set; }
        public string Student { get; set; } = "";
        public double Temperature { get; set; }
        public int HeartRate { get; set; }
        public int RespiratoryRate { get; set; }
        public int OxygenSaturation { get; set; }
        public int SystolicBP { get; set; }
        public int DiastolicBP { get; set; }
        public DateTime RecordedAt { get; set; }
        public int StaffId { get; set; }
        public string Status { get; set; } = "";
        public string Remarks { get; set; } = "";
        public string VisitReason { get; set; } = "";
    }
}
