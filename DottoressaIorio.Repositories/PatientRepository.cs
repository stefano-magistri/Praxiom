using DottoressaIorio.Data;
using DottoressaIorio.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using static DottoressaIorio.Data.ApplicationDbContext;

namespace DottoressaIorio.Repositories;

/// <summary>
///     Repository class for managing patient data with specialized querying capabilities.
/// </summary>
public class PatientRepository : GenericRepository<Patient>
{
    private readonly ApplicationDbContext context;

    /// <summary>
    ///     Initializes a new instance of the PatientRepository class.
    /// </summary>
    /// <param name="context">The database context to use for operations.</param>
    public PatientRepository(ApplicationDbContext context) : base(context)
    {
        this.context = context;
        if (context.Database.IsSqlite())
        {
            var connection = (SqliteConnection)context.Database.GetDbConnection();
            connection.CreateFunction<string, string>(nameof(PatientNameLower), PatientNameLower, isDeterministic: true);
        }
    }

    /// <summary>
    ///     Creates a base query for patients that excludes deleted records and orders by latest visit date descending.
    /// </summary>
    /// <returns>An IQueryable of patients with therapies loaded and the specified ordering applied.</returns>
    private IQueryable<Patient> BaseQuery()
    {
        return context.Patients
            .Include(x => x.Therapies)
            .OrderByDescending(x => x.Therapies.Max(t => (DateTime?)t.CreatedDate).HasValue)
            .ThenByDescending(x => x.Therapies.Max(t => (DateTime?)t.CreatedDate))
            .ThenBy(x => x.LastName)
            .ThenBy(x => x.FirstName)
            .ThenBy(x => x.PatientId);
    }

    /// <summary>
    ///     Retrieves all non-deleted patients ordered by latest visit date descending.
    /// </summary>
    /// <returns>A list of all active patients ordered for the patient list.</returns>
    public async Task<IList<Patient>> GetAllOrderedAsync()
    {
        return await BaseQuery().ToListAsync();
    }

    /// <summary>
    ///     Searches for patients based on a search term that can match first name, last name, or full name.
    /// </summary>
    /// <param name="searchTerm">The term to search for in patient names.</param>
    /// <returns>A list of patients matching the search criteria.</returns>
    public async Task<IList<Patient>> SearchPatientsAsync(string searchTerm)
    {
        return await ApplySearch(BaseQuery(), searchTerm).ToListAsync();
    }

    public async Task<(IList<Patient> Patients, int TotalCount)> SearchPatientPageAsync(
        string searchTerm, int offset, int pageSize)
    {
        var query = ApplySearch(BaseQuery(), searchTerm);
        var total = await query.CountAsync();
        if (offset >= total)
            return (Array.Empty<Patient>(), total);

        var page = await query.Skip(offset).Take(pageSize).ToListAsync();
        return (page, total);
    }

    /// <summary>
    ///     Searches for patients using the same filtering rules as the list view and includes therapies for export.
    /// </summary>
    /// <param name="searchTerm">The term to search for in patient names.</param>
    /// <returns>A list of matching patients with their therapies loaded.</returns>
    public async Task<IList<Patient>> SearchPatientsWithTherapiesAsync(string searchTerm)
    {
        return await SearchPatientsAsync(searchTerm);
    }

    /// <summary>
    ///     Checks if a patient with the same first name, last name, and date of birth already exists.
    /// </summary>
    /// <param name="patient">The patient to check for existence.</param>
    /// <returns>True if a matching patient exists, false otherwise.</returns>
    public async Task<bool> PatientExistsAsync(Patient patient)
    {
        var normalizedFirstName = NormalizeSearchToken(patient.FirstName);
        var normalizedLastName = NormalizeSearchToken(patient.LastName);
        var dateOfBirth = patient.DateOfBirth;

        return await context.Patients.AnyAsync(p =>
            p.DateOfBirth == dateOfBirth &&
            PatientNameLower(p.FirstName) == normalizedFirstName &&
            PatientNameLower(p.LastName) == normalizedLastName);
    }

    public Task<int> CountAsync()
    {
        return context.Patients.CountAsync();
    }

    private static string NormalizeSearchToken(string? value)
    {
        return PatientNameLower((value ?? string.Empty).Trim());
    }

    private static IQueryable<Patient> ApplySearch(IQueryable<Patient> query, string? searchTerm)
    {
        var normalizedSearchTerm = NormalizeSearchToken(searchTerm);
        if (string.IsNullOrEmpty(normalizedSearchTerm))
        {
            return query;
        }

        var names = normalizedSearchTerm.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // Tokens contain no spaces, so none can match across the separator.
        return names.Aggregate(query, (current, name) => current.Where(p =>
            PatientNameLower(p.FirstName + " " + p.LastName).Contains(name)));
    }
}
