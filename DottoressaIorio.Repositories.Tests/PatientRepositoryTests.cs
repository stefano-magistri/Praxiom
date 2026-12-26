using System.Globalization;
using DottoressaIorio.Data;
using DottoressaIorio.Models;
using DottoressaIorio.Repositories;
using Microsoft.EntityFrameworkCore;

namespace DottoressaIorio.App.Repository.Tests.Repositories;

/// <summary>
///     Contains unit tests for the PatientRepository class, testing patient-specific repository operations.
/// </summary>
[Trait("Category", "Unit")]
public class PatientRepositoryTests : IDisposable, IAsyncDisposable
{
    private readonly ApplicationDbContext _context;

    private readonly List<Patient> data = new()
    {
        new Patient
        {
            PatientId = 1, FirstName = "John", LastName = "Doe", CreatedDate = DateTime.Now,
            DateOfBirth = DateTime.ParseExact("10/02/1981", "dd/MM/yyyy", CultureInfo.InvariantCulture),
            Email = "s@s.com"
        },
        new Patient
        {
            PatientId = 2, FirstName = "Jane", LastName = "Smith", CreatedDate = DateTime.Now,
            DateOfBirth = DateTime.ParseExact("01/12/2002", "dd/MM/yyyy", CultureInfo.InvariantCulture),
            Email = "s@s1.com"
        },
        new Patient
        {
            PatientId = 3,
            FirstName = "Deleted",
            LastName = "Patient",
            Deleted = true,
            CreatedDate = DateTime.Now.AddMonths(-1),
            DateOfBirth = DateTime.ParseExact("18/12/1990", "dd/MM/yyyy", CultureInfo.InvariantCulture),
            EditDate = DateTime.Now,
            Email = "s@s2.com"
        }
    };

    /// <summary>
    ///     Initializes a new instance of the PatientRepositoryTests class.
    ///     Sets up an in-memory database for testing.
    /// </summary>
    public PatientRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()) // Use a unique database name for each test
            .Options;
        _context = new ApplicationDbContext(options);
        _context.Database.EnsureCreated(); // Ensure database is created
    }

    /// <summary>
    ///     Asynchronously disposes of the test resources.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
    }

    /// <summary>
    ///     Disposes of the test resources.
    /// </summary>
    public void Dispose()
    {
        _context.Dispose();
    }

    /// <summary>
    ///     Checks the exact ordered result, including exclusion of nonmatches and deleted patients.
    /// </summary>
    /// <param name="searchTerm">The term to search for.</param>
    /// <param name="expectedIds">The only patients that should be returned, in order.</param>
    [Theory]
    [InlineData("John", 1)]
    [InlineData(null, 1, 2)]
    [InlineData("NonExistent")]
    [InlineData("Deleted")]
    [InlineData("jane", 2)]
    [InlineData("jane smith", 2)]
    [InlineData("smith jane", 2)]
    public async Task SearchPatientsAsync_ShouldReturnExpectedResults(string? searchTerm, params int[] expectedIds)
    {
        var result = await SearchPatientsAsync(searchTerm);
        Assert.Equal(expectedIds, result.Select(patient => patient.PatientId));
    }

    [Theory]
    [InlineData("John", 1)]
    [InlineData("jane smith", 2)]
    [InlineData("", 2, 1)]
    public async Task SearchPatientsWithTherapiesAsync_ShouldUseSameFilteringRulesAsPatientsList(
        string searchTerm, params int[] expectedIds)
    {
        await SeedPatientsAsync();
        _context.Therapies.AddRange(
            new Therapy
            {
                TherapyId = 10,
                PatientId = 1,
                Description = "Therapy A",
                CreatedDate = DateTime.UtcNow.AddDays(-2)
            },
            new Therapy
            {
                TherapyId = 11,
                PatientId = 2,
                Description = "Therapy B",
                CreatedDate = DateTime.UtcNow.AddDays(-1)
            });
        await _context.SaveChangesAsync();

        _context.ChangeTracker.Clear();
        var repository = new PatientRepository(_context);
        var listResults = await repository.SearchPatientsAsync(searchTerm);
        Assert.Equal(expectedIds, listResults.Select(p => p.PatientId));
        _context.ChangeTracker.Clear();
        var exportResults = await repository.SearchPatientsWithTherapiesAsync(searchTerm);

        Assert.Equal(expectedIds, exportResults.Select(p => p.PatientId));
        Assert.All(exportResults, patient =>
        {
            var therapy = Assert.Single(patient.Therapies);
            Assert.Equal(patient.PatientId, therapy.PatientId);
            Assert.Equal(patient.PatientId == 1 ? 10 : 11, therapy.TherapyId);
            Assert.Equal(patient.PatientId == 1 ? "Therapy A" : "Therapy B", therapy.Description);
        });
    }

    /// <summary>
    ///     Tests that the GetAllOrderedAsync method returns all non-deleted patients ordered by latest visit date.
    /// </summary>
    [Fact]
    public async Task GetAllOrderedAsync_ShouldPrioritizeMostRecentlyVisitedPatientsAndKeepNeverVisitedLast()
    {
        await SeedPatientsAsync();
        _context.Patients.Add(new Patient
        {
            PatientId = 4,
            FirstName = "Anna",
            LastName = "Zero",
            CreatedDate = DateTime.Now,
            DateOfBirth = DateTime.ParseExact("02/01/1992", "dd/MM/yyyy", CultureInfo.InvariantCulture),
            Email = "anna@example.test"
        });
        _context.Therapies.AddRange(
            new Therapy
            {
                TherapyId = 10,
                PatientId = 1,
                Description = "Older visit",
                CreatedDate = new DateTime(2026, 3, 1)
            },
            new Therapy
            {
                TherapyId = 11,
                PatientId = 2,
                Description = "Latest visit",
                CreatedDate = new DateTime(2026, 3, 5)
            });
        await _context.SaveChangesAsync();

        var repository = new PatientRepository(_context);
        var result = await repository.GetAllOrderedAsync();

        Assert.Equal([2, 1, 4], result.Select(patient => patient.PatientId));
    }

    /// <summary>
    ///     Tests that the PatientExistsAsync method correctly identifies whether a patient exists based on their details.
    /// </summary>
    /// <param name="firstName">The first name to check.</param>
    /// <param name="lastName">The last name to check.</param>
    /// <param name="dob">The date of birth to check.</param>
    /// <param name="expectedResult">The expected result of the existence check.</param>
    [Theory]
    [InlineData("John", "Doe", "10/02/1981", true)]
    [InlineData("  john ", " doe  ", "10/02/1981", true)]
    [InlineData("John", "Doe", "10/02/1982", false)] // Wrong date of birth
    [InlineData("NonExistent", "Person", "01/01/2000", false)]
    [InlineData("Deleted", "Patient", "18/12/1990", false)]
    [InlineData("Jane", "Smith", "01/12/2002", true)]
    public async Task PatientExistsAsync_ShouldReturnExpectedResult(string firstName, string lastName, string dob,
        bool expectedResult)
    {
        var patient = new Patient
        {
            FirstName = firstName,
            LastName = lastName,
            DateOfBirth = DateTime.ParseExact(dob, "dd/MM/yyyy", CultureInfo.InvariantCulture)
        };

        var result = await PatientExistsAsync(patient);

        Assert.Equal(expectedResult, result);
    }

    /// <summary>
    ///     Helper method to test patient search functionality.
    /// </summary>
    /// <param name="searchTerm">The term to search for.</param>
    /// <returns>A list of patients matching the search criteria.</returns>
    private async Task<IList<Patient>> SearchPatientsAsync(string? searchTerm = null)
    {
        await SeedPatientsAsync();

        var repository = new PatientRepository(_context);
        var result = await repository.SearchPatientsAsync(searchTerm);

        return result;
    }

    /// <summary>
    ///     Helper method to test retrieving all ordered patients.
    /// </summary>
    /// <returns>A list of all non-deleted patients ordered by last name and first name.</returns>
    private async Task<IList<Patient>> GetAllOrderedAsync()
    {
        await SeedPatientsAsync();

        var repository = new PatientRepository(_context);
        var result = await repository.GetAllOrderedAsync();

        return result;
    }

    /// <summary>
    ///     Helper method to test patient existence check.
    /// </summary>
    /// <param name="patient">The patient to check for existence.</param>
    /// <returns>True if the patient exists, false otherwise.</returns>
    private async Task<bool> PatientExistsAsync(Patient patient)
    {
        await SeedPatientsAsync();

        var repository = new PatientRepository(_context);
        var result = await repository.PatientExistsAsync(patient);

        return result;
    }

    private async Task SeedPatientsAsync()
    {
        _context.Patients.AddRange(data);
        await _context.SaveChangesAsync();
    }
}
